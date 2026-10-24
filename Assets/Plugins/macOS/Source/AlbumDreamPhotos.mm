// macOS 11+: explicit PhotoKit consent, then an explicitly selected album (up to 64 local thumbnails).
#import <AppKit/AppKit.h>
#import <Photos/Photos.h>
#import <ImageIO/ImageIO.h>
#import <Vision/Vision.h>
#import <dlfcn.h>

using ADMessageCallback = void (*)(const char *, const char *);
static ADMessageCallback messageCallback = nullptr;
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

static void ADEmit(NSString *receiver, NSString *request, NSString *kind, NSString *image, NSString *message, NSArray *subjects = nil, NSUInteger total = 0, NSUInteger selected = 0, NSUInteger processed = 0)
{
    NSMutableDictionary *event = [@{@"requestId": request ?: @"", @"kind": kind} mutableCopy];
    if (image) event[@"image"] = image;
    if (subjects) event[@"subjects"] = subjects;
    if (message) event[@"message"] = message;
    event[@"total"] = @(MIN(total, (NSUInteger)INT_MAX));
    event[@"selected"] = @(selected);
    event[@"processed"] = @(processed);
    NSData *json = [NSJSONSerialization dataWithJSONObject:event options:0 error:nil];
    if (!json || !receiver.length) return;
    NSString *text = [[NSString alloc] initWithData:json encoding:NSUTF8StringEncoding];
    if (messageCallback) { messageCallback(receiver.UTF8String, text.UTF8String); return; }
    using UnityMessage = void (*)(const char *, const char *, const char *);
    UnityMessage send = (UnityMessage)dlsym(RTLD_DEFAULT, "UnitySendMessage");
    if (send) send(receiver.UTF8String, "OnAlbumPhotoEvent", text.UTF8String);
}

static NSString *ADThumbnail(NSImage *image, NSArray **subjects = nil)
{
    if (!image || image.size.width <= 0 || image.size.height <= 0) return nil;
    NSRect bounds = NSMakeRect(0, 0, image.size.width, image.size.height);
    CGImageRef source = [image CGImageForProposedRect:&bounds context:nil hints:nil];
    if (!source) return nil;
    if (subjects) *subjects = ADSubjects(source);
    CGFloat scale = MIN(1.0, 128.0 / MAX(CGImageGetWidth(source), CGImageGetHeight(source)));
    size_t width = MAX(1, (size_t)(CGImageGetWidth(source) * scale));
    size_t height = MAX(1, (size_t)(CGImageGetHeight(source) * scale));
    CGColorSpaceRef colors = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
    CGContextRef context = CGBitmapContextCreate(nil, width, height, 8, width * 4, colors, kCGImageAlphaPremultipliedLast | kCGBitmapByteOrder32Big);
    CGColorSpaceRelease(colors);
    if (!context) return nil;
    CGContextSetInterpolationQuality(context, kCGInterpolationHigh);
    CGContextDrawImage(context, CGRectMake(0, 0, width, height), source);
    CGImageRef thumbnail = CGBitmapContextCreateImage(context);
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

@interface ADMacImport : NSObject
@property(nonatomic, copy) NSString *receiver;
@property(nonatomic, copy) NSString *request;
@property(nonatomic, strong) NSArray<PHAsset *> *assets;
@property(nonatomic) NSUInteger index;
@property(nonatomic) NSUInteger token;
@property(nonatomic) NSUInteger imported;
@property(nonatomic) NSUInteger total;
@property(nonatomic, strong) NSArray *collections;
@property(nonatomic, strong) NSAlert *chooser;
@property(nonatomic) NSUInteger processingToken;
@property(nonatomic) int limit;
@property(nonatomic) PHImageRequestID imageRequest;
@property(nonatomic) BOOL finished;
- (void)authorize;
- (void)chooseAlbum;
- (void)loadAssets:(PHAssetCollection *)collection;
- (void)next;
- (void)finish:(NSString *)kind message:(NSString *)message;
@end
static ADMacImport *activeImport;

@implementation ADMacImport
- (void)finish:(NSString *)kind message:(NSString *)message
{
    if (self.finished) return;
    self.finished = YES;
    if (self.imageRequest != PHInvalidImageRequestID) [[PHImageManager defaultManager] cancelImageRequest:self.imageRequest];
    self.imageRequest = PHInvalidImageRequestID;
    self.assets = nil;
    if (self.chooser.window.sheetParent) [NSApp endSheet:self.chooser.window returnCode:NSAlertSecondButtonReturn];
    self.chooser = nil;
    self.collections = nil;
    ADEmit(self.receiver, self.request, kind, nil, message);
    if (activeImport == self) activeImport = nil;
}
- (void)authorize
{
    if (![[NSBundle mainBundle] objectForInfoDictionaryKey:@"NSPhotoLibraryUsageDescription"]) {
        [self finish:@"error" message:@"This app build is missing its Photos permission description."];
        return;
    }
    PHAuthorizationStatus status = [PHPhotoLibrary authorizationStatusForAccessLevel:PHAccessLevelReadWrite];
    if (status == PHAuthorizationStatusAuthorized || status == PHAuthorizationStatusLimited) { [self chooseAlbum]; return; }
    if (status != PHAuthorizationStatusNotDetermined) {
        [self finish:@"denied" message:@"Photos access is not allowed. You can change it in macOS Privacy & Security."];
        return;
    }
    __weak ADMacImport *weakSelf = self;
    [PHPhotoLibrary requestAuthorizationForAccessLevel:PHAccessLevelReadWrite handler:^(PHAuthorizationStatus authorized) {
        dispatch_async(dispatch_get_main_queue(), ^{
            ADMacImport *session = weakSelf;
            if (!session || session.finished) return;
            if (authorized == PHAuthorizationStatusAuthorized || authorized == PHAuthorizationStatusLimited) [session chooseAlbum];
            else [session finish:@"denied" message:@"Photos access was not granted."];
        });
    }];
}
- (void)chooseAlbum
{
    if (self.finished) return;
    PHFetchResult<PHAssetCollection *> *albums = [PHAssetCollection fetchAssetCollectionsWithType:PHAssetCollectionTypeAlbum subtype:PHAssetCollectionSubtypeAny options:nil];
    NSMutableArray *collections = [NSMutableArray new];
    [albums enumerateObjectsUsingBlock:^(PHAssetCollection *album, NSUInteger index, BOOL *stop) { [collections addObject:album]; }];
    [collections sortUsingComparator:^NSComparisonResult(PHAssetCollection *a, PHAssetCollection *b) {
        return [(a.localizedTitle ?: @"") localizedStandardCompare:(b.localizedTitle ?: @"")];
    }];
    // The library is an explicit selectable source, never an automatic fallback.
    [collections addObject:NSNull.null];
    self.collections = collections;
    NSPopUpButton *choices = [[NSPopUpButton alloc] initWithFrame:NSMakeRect(0, 0, 420, 30) pullsDown:NO];
    for (NSUInteger index = 0; index < collections.count; index++) {
        id collection = collections[index];
        NSString *title = collection == NSNull.null ? @"已授权图库（全部可访问照片）" : (((PHAssetCollection *)collection).localizedTitle ?: @"未命名相册");
        // Duplicate album names must remain distinct menu entries and indices.
        [choices addItemWithTitle:[NSString stringWithFormat:@"%lu. %@", (unsigned long)index + 1, title]];
    }
    NSAlert *alert = [NSAlert new];
    alert.messageText = @"选择用于生成世界的相册";
    alert.informativeText = @"仅合并你在这里选择的相册。至少需要 2 张本地可用照片；超过 64 张时均匀抽样。不会下载云端照片，也不会保存原图或相册名称。";
    alert.accessoryView = choices;
    [alert addButtonWithTitle:@"读取所选相册"];
    [alert addButtonWithTitle:@"取消"];
    NSWindow *window = NSApp.keyWindow ?: NSApp.mainWindow;
    if (!window) { [self finish:@"error" message:@"No active window can show the album chooser."]; return; }
    self.chooser = alert;
    __weak ADMacImport *weakSelf = self;
    [alert beginSheetModalForWindow:window completionHandler:^(NSModalResponse response) {
        ADMacImport *session = weakSelf;
        if (!session || session.finished) return;
        session.chooser = nil;
        if (response != NSAlertFirstButtonReturn) { [session finish:@"cancel" message:nil]; return; }
        NSInteger index = choices.indexOfSelectedItem;
        if (index < 0 || (NSUInteger)index >= session.collections.count) { [session finish:@"error" message:nil]; return; }
        id selection = session.collections[index];
        session.collections = nil;
        [session loadAssets:selection == NSNull.null ? nil : selection];
    }];
}
- (void)loadAssets:(PHAssetCollection *)collection
{
    PHFetchOptions *options = [PHFetchOptions new];
    options.includeHiddenAssets = NO;
    options.predicate = [NSPredicate predicateWithFormat:@"mediaType == %d", PHAssetMediaTypeImage];
    PHFetchResult<PHAsset *> *result = collection
        ? [PHAsset fetchAssetsInAssetCollection:collection options:options]
        : [PHAsset fetchAssetsWithMediaType:PHAssetMediaTypeImage options:options];
    NSUInteger count = result.count;
    if (count < 2) { [self finish:@"error" message:@"The selected album needs at least two accessible photos."]; return; }
    NSUInteger limit = MIN((NSUInteger)self.limit, count);
    NSMutableArray *assets = [NSMutableArray arrayWithCapacity:limit];
    // Cover the entire chosen collection, rather than only its first images.
    for (NSUInteger i = 0; i < limit; ++i)
        [assets addObject:[result objectAtIndex:limit <= 1 ? 0 : (NSUInteger)((uint64_t)i * (count - 1) / (limit - 1))]];
    self.assets = assets;
    self.total = count;
    ADEmit(self.receiver, self.request, @"collection", nil, nil, nil, count, limit, 0);
    [self next];
}
- (void)next
{
    if (self.finished) return;
    ADEmit(self.receiver, self.request, @"progress", nil, nil, nil, self.total, self.assets.count, self.index);
    if (self.index >= self.assets.count) {
        [self finish:self.imported ? @"complete" : @"error" message:self.imported ? nil : @"No local thumbnails were available. Download photos in Photos and try again."];
        return;
    }
    NSUInteger token = ++self.token;
    PHAsset *asset = self.assets[self.index++];
    PHImageRequestOptions *options = [PHImageRequestOptions new];
    options.networkAccessAllowed = NO;
    options.deliveryMode = PHImageRequestOptionsDeliveryModeHighQualityFormat;
    options.resizeMode = PHImageRequestOptionsResizeModeExact;
    __weak ADMacImport *weakSelf = self;
    self.imageRequest = [[PHImageManager defaultManager] requestImageForAsset:asset targetSize:CGSizeMake(512, 512) contentMode:PHImageContentModeAspectFit options:options resultHandler:^(NSImage *image, NSDictionary *info) {
        // PhotoKit may call more than once; a token and degraded flag admit one image.
        if ([info[PHImageResultIsDegradedKey] boolValue]) return;
        dispatch_async(dispatch_get_main_queue(), ^{
            ADMacImport *session = weakSelf;
            if (!session || session.finished || session.token != token) return;
            if (session.processingToken == token) return;
            session.processingToken = token;
            session.imageRequest = PHInvalidImageRequestID;
            // Keep inference off the UI thread. The token is only consumed once
            // encoding finishes, so timeout/cancel can invalidate pending work.
            dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{
                @autoreleasepool {
                    NSArray *subjects = nil;
                    NSString *encoded = ADThumbnail(image, &subjects);
                    dispatch_async(dispatch_get_main_queue(), ^{
                        ADMacImport *completed = weakSelf;
                        if (!completed || completed.finished || completed.token != token) return;
                        ++completed.token;
                        if (encoded) { ++completed.imported; ADEmit(completed.receiver, completed.request, @"photo", encoded, nil, subjects); }
                        [completed next];
                    });
                }
            });
        });
    }];
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 12 * NSEC_PER_SEC), dispatch_get_main_queue(), ^{
        ADMacImport *session = weakSelf;
        if (!session || session.finished || session.token != token) return;
        ++session.token;
        [[PHImageManager defaultManager] cancelImageRequest:session.imageRequest];
        session.imageRequest = PHInvalidImageRequestID;
        [session next];
    });
}
@end

extern "C" __attribute__((visibility("default"))) void AlbumDream_SetMessageCallback(ADMessageCallback callback) { messageCallback = callback; }
extern "C" __attribute__((visibility("default"))) void AlbumDream_PickPhotos(const char *gameObjectName, const char *requestId, int maxPhotos)
{
    NSString *receiver = gameObjectName ? [NSString stringWithUTF8String:gameObjectName] : @"";
    NSString *request = requestId ? [NSString stringWithUTF8String:requestId] : @"";
    dispatch_async(dispatch_get_main_queue(), ^{
        if (activeImport) { ADEmit(receiver, request, @"error", nil, @"A photo import is already running."); return; }
        ADMacImport *session = [ADMacImport new];
        session.receiver = receiver;
        session.request = request;
        session.limit = MAX(2, MIN(64, maxPhotos));
        session.imageRequest = PHInvalidImageRequestID;
        activeImport = session;
        [session authorize];
    });
}
extern "C" __attribute__((visibility("default"))) void AlbumDream_CancelPhotos(const char *requestId)
{
    NSString *request = requestId ? [NSString stringWithUTF8String:requestId] : @"";
    dispatch_async(dispatch_get_main_queue(), ^{
        if ([activeImport.request isEqualToString:request]) [activeImport finish:@"cancel" message:nil];
    });
}
