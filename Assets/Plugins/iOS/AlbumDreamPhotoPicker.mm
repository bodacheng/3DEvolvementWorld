// iOS 14+: explicit PhotoKit authorization and album selection, then bounded local-only thumbnails.
#import <UIKit/UIKit.h>
#import <Photos/Photos.h>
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
    if (json && receiver.length) UnitySendMessage(receiver.UTF8String, "OnAlbumPhotoEvent", [[NSString alloc] initWithData:json encoding:NSUTF8StringEncoding].UTF8String);
}

// PhotoKit provides a bounded local image. UIKit applies its orientation before
// on-device subject detection; only a fresh 128px metadata-free PNG enters Unity.
static NSString *ADThumbnail(UIImage *image, NSArray **subjects)
{
    if (!image || image.size.width <= 0 || image.size.height <= 0) return nil;
    CGFloat inputScale = MIN(1.0, 512.0 / MAX(image.size.width, image.size.height));
    CGSize size = CGSizeMake(MAX(1, floor(image.size.width * inputScale)), MAX(1, floor(image.size.height * inputScale)));
    UIGraphicsImageRendererFormat *format = [UIGraphicsImageRendererFormat defaultFormat];
    format.scale = 1;
    format.opaque = NO;
    UIGraphicsImageRenderer *renderer = [[UIGraphicsImageRenderer alloc] initWithSize:size format:format];
    UIImage *normalized = [renderer imageWithActions:^(UIGraphicsImageRendererContext *context) {
        [image drawInRect:CGRectMake(0, 0, size.width, size.height)];
    }];
    CGImageRef source = normalized.CGImage;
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

@class ADAlbumImport;
@interface ADAlbumListController : UITableViewController
@property(nonatomic, weak) ADAlbumImport *session;
@end

@interface ADAlbumImport : NSObject
@property(nonatomic, copy) NSString *receiver;
@property(nonatomic, copy) NSString *request;
@property(nonatomic, strong) NSArray *collections;
@property(nonatomic, strong) NSArray<PHAsset *> *assets;
@property(nonatomic, strong) UINavigationController *navigation;
@property(nonatomic) NSUInteger index;
@property(nonatomic) NSUInteger token;
@property(nonatomic) NSUInteger imported;
@property(nonatomic) NSUInteger total;
@property(nonatomic) NSUInteger processingToken;
@property(nonatomic) int limit;
@property(nonatomic) PHImageRequestID imageRequest;
@property(nonatomic) BOOL finished;
- (void)authorize;
- (void)chooseAlbum;
- (void)selectCollection:(NSInteger)index;
- (void)loadAssets:(PHAssetCollection *)collection;
- (void)next;
- (void)finish:(NSString *)kind message:(NSString *)message;
@end
static ADAlbumImport *activeImport;

@implementation ADAlbumListController
- (void)viewDidLoad
{
    [super viewDidLoad];
    self.title = @"选择一个相册";
    self.navigationItem.prompt = @"本机合并 2–64 张；较大相册均匀抽样";
    self.navigationItem.leftBarButtonItem = [[UIBarButtonItem alloc] initWithBarButtonSystemItem:UIBarButtonSystemItemCancel target:self action:@selector(cancel)];
}
- (void)cancel { [self.session finish:@"cancel" message:nil]; }
- (NSInteger)tableView:(UITableView *)tableView numberOfRowsInSection:(NSInteger)section { return self.session.collections.count; }
- (UITableViewCell *)tableView:(UITableView *)tableView cellForRowAtIndexPath:(NSIndexPath *)indexPath
{
    UITableViewCell *cell = [tableView dequeueReusableCellWithIdentifier:@"Album"];
    if (!cell) cell = [[UITableViewCell alloc] initWithStyle:UITableViewCellStyleSubtitle reuseIdentifier:@"Album"];
    id collection = self.session.collections[indexPath.row];
    cell.textLabel.text = collection == NSNull.null ? @"已授权图库（全部可访问照片）" : (((PHAssetCollection *)collection).localizedTitle ?: @"未命名相册");
    cell.detailTextLabel.text = @"点选后批量读取；仅使用已下载到本机的图片";
    cell.accessoryType = UITableViewCellAccessoryDisclosureIndicator;
    return cell;
}
- (void)tableView:(UITableView *)tableView didSelectRowAtIndexPath:(NSIndexPath *)indexPath
{
    [self.session selectCollection:indexPath.row];
}
@end

@implementation ADAlbumImport
- (void)finish:(NSString *)kind message:(NSString *)message
{
    if (self.finished) return;
    self.finished = YES;
    if (self.imageRequest != PHInvalidImageRequestID) [[PHImageManager defaultManager] cancelImageRequest:self.imageRequest];
    self.imageRequest = PHInvalidImageRequestID;
    if (self.navigation.presentingViewController) [self.navigation dismissViewControllerAnimated:YES completion:nil];
    self.navigation = nil;
    self.collections = nil;
    self.assets = nil;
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
    if (status != PHAuthorizationStatusNotDetermined) { [self finish:@"denied" message:nil]; return; }
    __weak ADAlbumImport *weakSelf = self;
    [PHPhotoLibrary requestAuthorizationForAccessLevel:PHAccessLevelReadWrite handler:^(PHAuthorizationStatus authorized) {
        dispatch_async(dispatch_get_main_queue(), ^{
            ADAlbumImport *session = weakSelf;
            if (!session || session.finished) return;
            if (authorized == PHAuthorizationStatusAuthorized || authorized == PHAuthorizationStatusLimited) [session chooseAlbum];
            else [session finish:@"denied" message:nil];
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
    // Limited access may expose no album metadata. Still require the user to
    // explicitly select the authorized subset, never silently scan the library.
    [collections addObject:NSNull.null];
    self.collections = collections;
    UIWindow *window = nil;
    for (UIScene *scene in UIApplication.sharedApplication.connectedScenes) {
        if (scene.activationState != UISceneActivationStateForegroundActive || ![scene isKindOfClass:UIWindowScene.class]) continue;
        for (UIWindow *candidate in ((UIWindowScene *)scene).windows) if (candidate.isKeyWindow) window = candidate;
    }
    // Unity players may use classic UIApplication lifecycle without scenes.
    if (!window) for (UIWindow *candidate in UIApplication.sharedApplication.windows)
        if (candidate.isKeyWindow) { window = candidate; break; }
    if (!window) window = UIApplication.sharedApplication.windows.firstObject;
    UIViewController *presenter = window.rootViewController;
    while (presenter.presentedViewController) presenter = presenter.presentedViewController;
    if (!presenter) { [self finish:@"error" message:@"No active window can show the album chooser."]; return; }
    ADAlbumListController *list = [[ADAlbumListController alloc] initWithStyle:UITableViewStylePlain];
    list.session = self;
    self.navigation = [[UINavigationController alloc] initWithRootViewController:list];
    self.navigation.modalPresentationStyle = UIModalPresentationFullScreen;
    [presenter presentViewController:self.navigation animated:YES completion:nil];
}
- (void)selectCollection:(NSInteger)index
{
    if (self.finished || index < 0 || (NSUInteger)index >= self.collections.count) return;
    id collection = self.collections[index];
    self.collections = nil;
    __weak ADAlbumImport *weakSelf = self;
    [self.navigation dismissViewControllerAnimated:YES completion:^{
        ADAlbumImport *session = weakSelf;
        if (!session || session.finished) return;
        session.navigation = nil;
        [session loadAssets:collection == NSNull.null ? nil : collection];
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
        [self finish:self.imported ? @"complete" : @"error" message:self.imported ? nil : @"No local thumbnails were available."];
        return;
    }
    NSUInteger token = ++self.token;
    PHAsset *asset = self.assets[self.index++];
    PHImageRequestOptions *options = [PHImageRequestOptions new];
    options.networkAccessAllowed = NO;
    options.deliveryMode = PHImageRequestOptionsDeliveryModeHighQualityFormat;
    options.resizeMode = PHImageRequestOptionsResizeModeExact;
    __weak ADAlbumImport *weakSelf = self;
    self.imageRequest = [[PHImageManager defaultManager] requestImageForAsset:asset targetSize:CGSizeMake(512, 512) contentMode:PHImageContentModeAspectFit options:options resultHandler:^(UIImage *image, NSDictionary *info) {
        if ([info[PHImageResultIsDegradedKey] boolValue]) return;
        dispatch_async(dispatch_get_main_queue(), ^{
            ADAlbumImport *session = weakSelf;
            if (!session || session.finished || session.token != token || session.processingToken == token) return;
            session.processingToken = token;
            session.imageRequest = PHInvalidImageRequestID;
            dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{
                @autoreleasepool {
                    NSArray *subjects = nil;
                    NSString *encoded = ADThumbnail(image, &subjects);
                    dispatch_async(dispatch_get_main_queue(), ^{
                        ADAlbumImport *completed = weakSelf;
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
        ADAlbumImport *session = weakSelf;
        if (!session || session.finished || session.token != token) return;
        ++session.token;
        if (session.imageRequest != PHInvalidImageRequestID) [[PHImageManager defaultManager] cancelImageRequest:session.imageRequest];
        session.imageRequest = PHInvalidImageRequestID;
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
            if (activeImport) { ADEmit(receiver, request, @"error", nil, @"An album import is already running."); return; }
            ADAlbumImport *session = [ADAlbumImport new];
            session.receiver = receiver;
            session.request = request;
            session.limit = MAX(2, MIN(64, maxPhotos));
            session.imageRequest = PHInvalidImageRequestID;
            activeImport = session;
            [session authorize];
        } else ADEmit(receiver, request, @"error", nil, @"Album selection requires iOS 14 or newer.");
    });
}
extern "C" __attribute__((visibility("default"))) void AlbumDream_CancelPhotos(const char *requestId)
{
    NSString *request = requestId ? [NSString stringWithUTF8String:requestId] : @"";
    dispatch_async(dispatch_get_main_queue(), ^{
        if ([activeImport.request isEqualToString:request]) [activeImport finish:@"cancel" message:nil];
    });
}
