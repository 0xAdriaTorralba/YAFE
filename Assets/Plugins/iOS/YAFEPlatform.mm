// Native side of YAFE.Platform (Assets/YAFE/Platform): haptic feedback and the system share sheet.
// The C# wrappers call these functions only in the iOS player (#if UNITY_IOS && !UNITY_EDITOR).
#import <UIKit/UIKit.h>

extern UIViewController* UnityGetGLViewController();
extern "C" void UnitySendMessage(const char* obj, const char* method, const char* msg);

static NSString* YAFEString(const char* s) {
    return (s != NULL && s[0] != '\0') ? [NSString stringWithUTF8String:s] : nil;
}

// ---------------------------------------------------------------- Language

// The language of the app that iOS selected ("ca", "es", "en"): the first one of the device list that the app has. Il2cpp
// frees the string.
extern "C" char* YAFE_AppLanguage(void) {
    NSString* code = [[NSBundle mainBundle] preferredLocalizations].firstObject;
    return code != nil ? strdup(code.UTF8String) : NULL;
}

// ---------------------------------------------------------------- Haptics

static UISelectionFeedbackGenerator* yafeSelection;
static UIImpactFeedbackGenerator* yafeImpactLight;
static UIImpactFeedbackGenerator* yafeImpactMedium;
static UINotificationFeedbackGenerator* yafeNotification;

// kind: 0 selection, 1 light impact, 2 medium impact, 3 success.
extern "C" void YAFE_Haptics_Play(int kind) {
    void (^play)(void) = ^{
        switch (kind) {
            case 0:
                if (yafeSelection == nil) yafeSelection = [[UISelectionFeedbackGenerator alloc] init];
                [yafeSelection selectionChanged];
                [yafeSelection prepare];
                break;
            case 1:
                if (yafeImpactLight == nil) yafeImpactLight = [[UIImpactFeedbackGenerator alloc] initWithStyle:UIImpactFeedbackStyleLight];
                [yafeImpactLight impactOccurred];
                [yafeImpactLight prepare];
                break;
            case 2:
                if (yafeImpactMedium == nil) yafeImpactMedium = [[UIImpactFeedbackGenerator alloc] initWithStyle:UIImpactFeedbackStyleMedium];
                [yafeImpactMedium impactOccurred];
                [yafeImpactMedium prepare];
                break;
            case 3:
                if (yafeNotification == nil) yafeNotification = [[UINotificationFeedbackGenerator alloc] init];
                [yafeNotification notificationOccurred:UINotificationFeedbackTypeSuccess];
                [yafeNotification prepare];
                break;
            default:
                break;
        }
    };
    if ([NSThread isMainThread]) play(); else dispatch_async(dispatch_get_main_queue(), play);
}

// ---------------------------------------------------------------- Share sheet

// Opens UIActivityViewController with the text, the URL and the image file that are not empty. anchorX/anchorY:
// the popover anchor on iPad, as a fraction of the Unity view from the top-left corner. The result goes to
// gameObject.method: "shared", "copied" or "cancelled". Returns false when there is nothing to share or no view.
extern "C" bool YAFE_Share(const char* text, const char* url, const char* imagePath, float anchorX, float anchorY,
                           const char* gameObject, const char* method) {
    NSString* textValue = YAFEString(text);
    NSString* urlValue = YAFEString(url);
    NSString* pathValue = YAFEString(imagePath);
    NSString* target = YAFEString(gameObject);
    NSString* callback = YAFEString(method);

    NSMutableArray* items = [NSMutableArray array];
    if (textValue != nil) [items addObject:textValue];
    if (urlValue != nil) {
        NSURL* link = [NSURL URLWithString:urlValue];
        [items addObject:(link != nil ? (id)link : (id)urlValue)];
    }
    if (pathValue != nil) {
        UIImage* image = [UIImage imageWithContentsOfFile:pathValue];
        if (image != nil) [items addObject:image];
        else NSLog(@"[YAFE-Share] no image at %@", pathValue);
    }
    if (items.count == 0) return false;

    UIViewController* root = UnityGetGLViewController();
    if (root == nil) return false;
    UIViewController* presenter = root;
    while (presenter.presentedViewController != nil) presenter = presenter.presentedViewController;

    UIActivityViewController* sheet = [[UIActivityViewController alloc] initWithActivityItems:items applicationActivities:nil];
    sheet.completionWithItemsHandler = ^(UIActivityType activityType, BOOL completed, NSArray* returnedItems, NSError* error) {
        NSString* result = @"cancelled";
        if (completed) result = [activityType isEqualToString:UIActivityTypeCopyToPasteboard] ? @"copied" : @"shared";
        if (error != nil) NSLog(@"[YAFE-Share] %@", error);
        NSLog(@"[YAFE-Share] result=%@ activity=%@", result, activityType ?: @"none");
        if (target != nil && callback != nil) UnitySendMessage(target.UTF8String, callback.UTF8String, result.UTF8String);
    };

    // iPad (and iPhone in a regular-width window) shows the sheet as a popover, which needs an anchor.
    UIPopoverPresentationController* popover = sheet.popoverPresentationController;
    if (popover != nil) {
        UIView* view = root.view;
        CGRect bounds = view.bounds;
        CGFloat x = MIN(MAX(anchorX, 0.0f), 1.0f) * bounds.size.width;
        CGFloat y = MIN(MAX(anchorY, 0.0f), 1.0f) * bounds.size.height;
        popover.sourceView = view;
        popover.sourceRect = CGRectMake(x - 1.0, y - 1.0, 2.0, 2.0);
        popover.permittedArrowDirections = UIPopoverArrowDirectionAny;
    }
    [presenter presentViewController:sheet animated:YES completion:nil];
    NSLog(@"[YAFE-Share] sheet open: %lu item(s), popover=%d", (unsigned long)items.count, popover != nil ? 1 : 0);
    return true;
}
