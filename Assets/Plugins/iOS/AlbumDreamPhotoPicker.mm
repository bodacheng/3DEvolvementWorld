// iOS 14+ system picker. Only explicitly selected image data crosses into Unity.
#import <UIKit/UIKit.h>
#import <PhotosUI/PhotosUI.h>
#import <ImageIO/ImageIO.h>
#import <Vision/Vision.h>

extern "C" void UnitySendMessage(const char *, const char *, const char *);

// Vision runs on-device. The result discards image coordinates and body points;
// it never detects identity, emotion, age, ethnicity, or other personal traits.
static CGFloat ADPointDistance(VNRecognizedPoint *a, VNRecognizedPoint *b, CGFloat imageAspect)
{
    if (!a || !b || a.confidence < 0.5 || b.confidence < 0.5) return -1;
    CGFloat dx = (a.location.x - b.location.x) * imageAspect;
    CGFloat dy = a.location.y - b.location.y;
    return sqrt(dx * dx + dy * dy);
}
static NSArray *ADSubjects(CGImageRef image)
{
    if (!image) return @[];
    @try {
        CGFloat imageAspect = (CGFloat)CGImageGetWidth(image) / MAX(1u, CGImageGetHeight(image));
        VNDetectHumanRectanglesRequest *humans = [VNDetectHumanRectanglesRequest new];
        BOOL fullBody = NO;
        if (@available(macOS 12.0, iOS 15.0, *)) { humans.upperBodyOnly = NO; fullBody = YES; }
        VNDetectHumanBodyPoseRequest *poses = [VNDetectHumanBodyPoseRequest new];
        VNRecognizeAnimalsRequest *animals = [VNRecognizeAnimalsRequest new];
        // Revision 1 consistently supports cats and dogs on iOS 14/macOS 11.
        animals.revision = VNRecognizeAnimalsRequestRevision1;
        VNImageRequestHandler *handler = [[VNImageRequestHandler alloc] initWithCGImage:image options:@{}];
        if (![handler performRequests:@[humans, poses, animals] error:nil]) return @[];
        NSMutableArray *result = [NSMutableArray new];
        for (VNDetectedObjectObservation *human in humans.results) {
            if (human.confidence < 0.65 || result.count >= 4) continue;
            CGRect box = human.boundingBox;
            CGFloat aspect = box.size.width * imageAspect / MAX(0.01, box.size.height);
            CGFloat limb = 0.75;
            // Associate pose to this detected box only; do not transfer a second
            // person's proportions to the first person in a group photograph.
            for (VNHumanBodyPoseObservation *pose in poses.results) {
                NSDictionary *points = [pose recognizedPointsForGroupKey:VNHumanBodyPoseObservationJointsGroupNameAll error:nil];
                VNRecognizedPoint *root = points[VNHumanBodyPoseObservationJointNameRoot];
                if (!root || root.confidence < 0.5 || !CGRectContainsPoint(box, root.location)) continue;
                VNRecognizedPoint *neck = points[VNHumanBodyPoseObservationJointNameNeck];
                CGFloat torso = ADPointDistance(root, neck, imageAspect);
                CGFloat upper = ADPointDistance(points[VNHumanBodyPoseObservationJointNameLeftHip], points[VNHumanBodyPoseObservationJointNameLeftKnee], imageAspect);
                CGFloat lower = ADPointDistance(points[VNHumanBodyPoseObservationJointNameLeftKnee], points[VNHumanBodyPoseObservationJointNameLeftAnkle], imageAspect);
                if (torso > 0.04 && upper > 0 && lower > 0) limb = MIN(1.5, MAX(0.2, (upper + lower) / (torso * 2)));
                break;
            }
            [result addObject:@{@"kind":@"human", @"confidence":@(human.confidence), @"bodyAspect":@(MIN(3., MAX(.2, aspect))), @"limbRatio":@(limb), @"proportionsMeasured":@(fullBody)}];
        }
        for (VNRecognizedObjectObservation *animal in animals.results) {
            if (result.count >= 4) break;
            VNClassificationObservation *label = animal.labels.firstObject;
            if (!label || label.confidence < 0.65 || animal.confidence < 0.65) continue;
            CGRect box = animal.boundingBox;
            CGFloat aspect = box.size.width * imageAspect / MAX(0.01, box.size.height);
            [result addObject:@{@"kind":@"quadruped", @"confidence":@(MIN(label.confidence, animal.confidence)), @"bodyAspect":@(MIN(3., MAX(.2, aspect))), @"limbRatio":@0.75, @"proportionsMeasured":@YES}];
        }
        return result;
    } @catch (NSException *exception) { return @[]; }
}

static void ADEmit(NSString *receiver, NSString *request, NSString *kind, NSString *image, NSString *message, NSArray *subjects = nil)
{
    NSMutableDictionary *event = [@{@"requestId": request ?: @"", @"kind": kind} mutableCopy];
    if (image) event[@"image"] = image;
    if (subjects) event[@"subjects"] = subjects;
    if (message) event[@"message"] = message;
    NSData *json = [NSJSONSerialization dataWithJSONObject:event options:0 error:nil];
    if (json && receiver.length) UnitySendMessage(receiver.UTF8String, "OnAlbumPhotoEvent", [[NSString alloc] initWithData:json encoding:NSUTF8StringEncoding].UTF8String);
}

// ImageIO decodes a small thumbnail directly. A fresh PNG contains no source EXIF,
// filename, location, person identifier, asset identifier, or other metadata.
static NSString *ADThumbnail(NSURL *url, NSArray **subjects)
{
    if (!url) return nil;
    CGImageSourceRef source = CGImageSourceCreateWithURL((__bridge CFURLRef)url, (__bridge CFDictionaryRef)@{(id)kCGImageSourceShouldCache: @NO});
    if (!source) return nil;
    CGImageRef thumbnail = CGImageSourceCreateThumbnailAtIndex(source, 0, (__bridge CFDictionaryRef)@{
        (id)kCGImageSourceCreateThumbnailFromImageAlways: @YES,
        (id)kCGImageSourceCreateThumbnailWithTransform: @YES,
        (id)kCGImageSourceThumbnailMaxPixelSize: @512,
        (id)kCGImageSourceShouldCacheImmediately: @YES
    });
    CFRelease(source);
    if (!thumbnail) return nil;
    if (subjects) *subjects = ADSubjects(thumbnail);
    // The larger recognition input remains native and is released immediately.
    CGFloat scale = MIN(1.0, 128.0 / MAX(CGImageGetWidth(thumbnail), CGImageGetHeight(thumbnail)));
    size_t width = MAX(1, (size_t)(CGImageGetWidth(thumbnail) * scale));
    size_t height = MAX(1, (size_t)(CGImageGetHeight(thumbnail) * scale));
    CGColorSpaceRef colors = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
    CGContextRef context = CGBitmapContextCreate(nil, width, height, 8, width * 4, colors, kCGImageAlphaPremultipliedLast | kCGBitmapByteOrder32Big);
    CGColorSpaceRelease(colors);
    if (!context) { CGImageRelease(thumbnail); return nil; }
    CGContextDrawImage(context, CGRectMake(0, 0, width, height), thumbnail);
    CGImageRelease(thumbnail);
    thumbnail = CGBitmapContextCreateImage(context);
    CGContextRelease(context);
    if (!thumbnail) return nil;
    NSMutableData *png = [NSMutableData data];
    CGImageDestinationRef destination = CGImageDestinationCreateWithData((__bridge CFMutableDataRef)png, CFSTR("public.png"), 1, nil);
    BOOL valid = NO;
    if (destination) {
        CGImageDestinationAddImage(destination, thumbnail, nil);
        valid = CGImageDestinationFinalize(destination);
        CFRelease(destination);
    }
    CGImageRelease(thumbnail);
    return valid && png.length <= 131072 ? [png base64EncodedStringWithOptions:0] : nil;
}

API_AVAILABLE(ios(14.0))
@interface ADPicker : NSObject <PHPickerViewControllerDelegate>
@property(nonatomic, copy) NSString *receiver;
@property(nonatomic, copy) NSString *request;
@property(nonatomic, strong) PHPickerViewController *picker;
@property(nonatomic, strong) NSArray<PHPickerResult *> *results;
@property(nonatomic, strong) NSProgress *progress;
@property(nonatomic) NSUInteger index;
@property(nonatomic) NSUInteger token;
@property(nonatomic) NSUInteger imported;
@property(nonatomic) BOOL finished;
- (void)next;
- (void)finish:(NSString *)kind message:(NSString *)message;
@end
static ADPicker *activePicker API_AVAILABLE(ios(14.0));

@implementation ADPicker
- (void)finish:(NSString *)kind message:(NSString *)message
{
    if (self.finished) return;
    self.finished = YES;
    [self.progress cancel];
    self.progress = nil;
    self.results = nil;
    if (self.picker.presentingViewController) [self.picker dismissViewControllerAnimated:YES completion:nil];
    self.picker = nil;
    ADEmit(self.receiver, self.request, kind, nil, message);
    if (activePicker == self) activePicker = nil;
}
- (void)picker:(PHPickerViewController *)picker didFinishPicking:(NSArray<PHPickerResult *> *)results
{
    if (self.finished) return;
    [picker dismissViewControllerAnimated:YES completion:nil];
    self.picker = nil;
    if (!results.count) { [self finish:@"cancel" message:nil]; return; }
    self.results = [results subarrayWithRange:NSMakeRange(0, MIN(results.count, 12u))];
    [self next];
}
- (void)next
{
    if (self.finished) return;
    if (self.index >= self.results.count) {
        [self finish:self.imported ? @"complete" : @"error" message:self.imported ? nil : @"No selected image could be read."];
        return;
    }
    NSItemProvider *provider = self.results[self.index++].itemProvider;
    NSUInteger token = ++self.token;
    if (![provider hasItemConformingToTypeIdentifier:@"public.image"]) { [self next]; return; }
    __weak ADPicker *weakSelf = self;
    self.progress = [provider loadFileRepresentationForTypeIdentifier:@"public.image" completionHandler:^(NSURL *url, NSError *error) {
        @autoreleasepool {
            NSArray *subjects = nil;
            NSString *encoded = error ? nil : ADThumbnail(url, &subjects);
            dispatch_async(dispatch_get_main_queue(), ^{
                ADPicker *session = weakSelf;
                if (!session || session.finished || session.token != token) return;
                ++session.token; // Ignore a timer or late callback for this item.
                session.progress = nil;
                if (encoded) { ++session.imported; ADEmit(session.receiver, session.request, @"photo", encoded, nil, subjects); }
                [session next];
            });
        }
    }];
    // A damaged or cloud-only selection cannot hold the import session forever.
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 15 * NSEC_PER_SEC), dispatch_get_main_queue(), ^{
        ADPicker *session = weakSelf;
        if (!session || session.finished || session.token != token) return;
        ++session.token;
        [session.progress cancel];
        session.progress = nil;
        [session next];
    });
}
@end

extern "C" __attribute__((visibility("default"))) void AlbumDream_PickPhotos(const char *gameObjectName, const char *requestId, int maxPhotos)
{
    NSString *receiver = gameObjectName ? [NSString stringWithUTF8String:gameObjectName] : @"";
    NSString *request = requestId ? [NSString stringWithUTF8String:requestId] : @"";
    dispatch_async(dispatch_get_main_queue(), ^{
        if (@available(iOS 14.0, *)) {
            if (activePicker) { ADEmit(receiver, request, @"error", nil, @"A photo selection is already open."); return; }
            UIWindow *window = nil;
            for (UIScene *scene in UIApplication.sharedApplication.connectedScenes) {
                if (scene.activationState != UISceneActivationStateForegroundActive || ![scene isKindOfClass:UIWindowScene.class]) continue;
                for (UIWindow *candidate in ((UIWindowScene *)scene).windows) if (candidate.isKeyWindow) window = candidate;
            }
            UIViewController *presenter = window.rootViewController;
            while (presenter.presentedViewController) presenter = presenter.presentedViewController;
            if (!presenter) { ADEmit(receiver, request, @"error", nil, @"No active window can show the photo picker."); return; }
            ADPicker *session = [ADPicker new];
            session.receiver = receiver;
            session.request = request;
            // No PHPhotoLibrary parameter: the picker exposes no asset identifiers.
            PHPickerConfiguration *configuration = [PHPickerConfiguration new];
            configuration.filter = PHPickerFilter.imagesFilter;
            configuration.selectionLimit = MAX(1, MIN(12, maxPhotos));
            session.picker = [[PHPickerViewController alloc] initWithConfiguration:configuration];
            session.picker.delegate = session;
            session.picker.modalPresentationStyle = UIModalPresentationFullScreen;
            activePicker = session;
            [presenter presentViewController:session.picker animated:YES completion:nil];
        } else {
            ADEmit(receiver, request, @"error", nil, @"Photo selection requires iOS 14 or newer.");
        }
    });
}

extern "C" __attribute__((visibility("default"))) void AlbumDream_CancelPhotos(const char *requestId)
{
    NSString *request = requestId ? [NSString stringWithUTF8String:requestId] : @"";
    dispatch_async(dispatch_get_main_queue(), ^{
        if (@available(iOS 14.0, *)) if ([activePicker.request isEqualToString:request]) [activePicker finish:@"cancel" message:nil];
    });
}
