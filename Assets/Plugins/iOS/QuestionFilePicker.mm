#import <UIKit/UIKit.h>
#import <objc/runtime.h>

extern "C" void UnitySendMessage(const char *objectName, const char *methodName, const char *message);

static char kQuestionPickerDelegateKey;

@interface QuestionHtmlPickerDelegate : NSObject <UIDocumentPickerDelegate>
@property(nonatomic, copy) NSString *receiver;
@property(nonatomic, copy) NSString *pathCallback;
@property(nonatomic, copy) NSString *errorCallback;
@end

@implementation QuestionHtmlPickerDelegate
- (void)documentPicker:(UIDocumentPickerViewController *)controller didPickDocumentsAtURLs:(NSArray<NSURL *> *)urls {
    NSURL *source = urls.firstObject;
    if (source == nil) {
        UnitySendMessage(self.receiver.UTF8String, self.pathCallback.UTF8String, "");
        return;
    }

    NSString *extension = source.pathExtension.lowercaseString;
    NSSet *supported = [NSSet setWithArray:@[@"html", @"htm", @"xhtml", @"json", @"xml", @"txt", @"gift", @"csv", @"pdf"]];
    if (![supported containsObject:extension]) {
        UnitySendMessage(self.receiver.UTF8String, self.errorCallback.UTF8String, "檔案格式不支援，請選擇 HTML、JSON、Moodle XML、GIFT/TXT、XHTML、CSV 或 PDF。");
        return;
    }

    BOOL accessed = [source startAccessingSecurityScopedResource];
    NSString *name = source.lastPathComponent;
    NSURL *destination = [NSURL fileURLWithPath:[NSTemporaryDirectory() stringByAppendingPathComponent:name]];
    NSError *error = nil;
    [[NSFileManager defaultManager] removeItemAtURL:destination error:nil];
    BOOL copied = [[NSFileManager defaultManager] copyItemAtURL:source toURL:destination error:&error];
    if (accessed) [source stopAccessingSecurityScopedResource];

    if (copied) UnitySendMessage(self.receiver.UTF8String, self.pathCallback.UTF8String, destination.path.UTF8String);
    else UnitySendMessage(self.receiver.UTF8String, self.errorCallback.UTF8String, error.localizedDescription.UTF8String);
}

- (void)documentPickerWasCancelled:(UIDocumentPickerViewController *)controller {
    UnitySendMessage(self.receiver.UTF8String, self.pathCallback.UTF8String, "");
}
@end

static UIViewController *QuestionPickerPresenter(void) {
    UIWindow *window = UIApplication.sharedApplication.keyWindow;
    if (@available(iOS 13.0, *)) {
        for (UIScene *scene in UIApplication.sharedApplication.connectedScenes) {
            if (![scene isKindOfClass:[UIWindowScene class]]) continue;
            for (UIWindow *candidate in ((UIWindowScene *)scene).windows) {
                if (candidate.isKeyWindow) { window = candidate; break; }
            }
        }
    }
    UIViewController *presenter = window.rootViewController;
    while (presenter.presentedViewController != nil) presenter = presenter.presentedViewController;
    return presenter;
}

extern "C" void QuestionFilePickerOpen(const char *receiver, const char *pathCallback, const char *errorCallback) {
    dispatch_async(dispatch_get_main_queue(), ^{
        QuestionHtmlPickerDelegate *delegate = [QuestionHtmlPickerDelegate new];
        delegate.receiver = [NSString stringWithUTF8String:receiver ?: ""];
        delegate.pathCallback = [NSString stringWithUTF8String:pathCallback ?: ""];
        delegate.errorCallback = [NSString stringWithUTF8String:errorCallback ?: ""];

        UIDocumentPickerViewController *picker = [[UIDocumentPickerViewController alloc]
            initWithDocumentTypes:@[@"public.item"]
            inMode:UIDocumentPickerModeImport];
        picker.delegate = delegate;
        picker.allowsMultipleSelection = NO;
        objc_setAssociatedObject(picker, &kQuestionPickerDelegateKey, delegate, OBJC_ASSOCIATION_RETAIN_NONATOMIC);

        UIViewController *presenter = QuestionPickerPresenter();
        if (presenter != nil) [presenter presentViewController:picker animated:YES completion:nil];
        else UnitySendMessage(delegate.receiver.UTF8String, delegate.errorCallback.UTF8String, "無法開啟檔案總管。");
    });
}
