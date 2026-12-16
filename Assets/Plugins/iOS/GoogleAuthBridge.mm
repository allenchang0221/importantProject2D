#import <AuthenticationServices/AuthenticationServices.h>
#import <UIKit/UIKit.h>

extern "C" void UnitySendMessage(const char *objectName, const char *methodName, const char *message);

@interface GoogleAuthPresentationProvider : NSObject <ASWebAuthenticationPresentationContextProviding>
@end

@implementation GoogleAuthPresentationProvider
- (ASPresentationAnchor)presentationAnchorForWebAuthenticationSession:(ASWebAuthenticationSession *)session API_AVAILABLE(ios(13.0)) {
    for (UIScene *scene in UIApplication.sharedApplication.connectedScenes) {
        if (![scene isKindOfClass:[UIWindowScene class]]) continue;
        for (UIWindow *window in ((UIWindowScene *)scene).windows) {
            if (window.isKeyWindow) return window;
        }
    }
    return UIApplication.sharedApplication.keyWindow ?: [UIWindow new];
}
@end

static ASWebAuthenticationSession *gAuthSession = nil;
static GoogleAuthPresentationProvider *gPresentationProvider = nil;

extern "C" void GoogleAuthStartIOS(
    const char *receiverPtr,
    const char *callbackMethodPtr,
    const char *errorMethodPtr,
    const char *authUrlPtr,
    const char *callbackSchemePtr)
{
    NSString *receiver = [NSString stringWithUTF8String:receiverPtr ?: ""];
    NSString *callbackMethod = [NSString stringWithUTF8String:callbackMethodPtr ?: "OnMobileAuthRedirect"];
    NSString *errorMethod = [NSString stringWithUTF8String:errorMethodPtr ?: "OnMobileAuthError"];
    NSString *authUrlStr = [NSString stringWithUTF8String:authUrlPtr ?: ""];
    NSString *scheme = [NSString stringWithUTF8String:callbackSchemePtr ?: ""];

    dispatch_async(dispatch_get_main_queue(), ^{
        if (gAuthSession != nil) {
            [gAuthSession cancel];
            gAuthSession = nil;
        }

        NSURL *url = [NSURL URLWithString:authUrlStr];
        if (url == nil || scheme.length == 0) {
            UnitySendMessage(receiver.UTF8String, errorMethod.UTF8String, "無效的 Google 登入網址或回呼設定。");
            return;
        }

        ASWebAuthenticationSession *session = [[ASWebAuthenticationSession alloc]
            initWithURL:url
            callbackURLScheme:scheme
            completionHandler:^(NSURL * _Nullable callbackURL, NSError * _Nullable error) {
                gAuthSession = nil;
                if (error != nil) {
                    if (error.code == ASWebAuthenticationSessionErrorCodeCanceledLogin) {
                        UnitySendMessage(receiver.UTF8String, errorMethod.UTF8String, "已取消 Google 登入。");
                    } else {
                        UnitySendMessage(receiver.UTF8String, errorMethod.UTF8String, error.localizedDescription.UTF8String);
                    }
                    return;
                }
                if (callbackURL == nil) {
                    UnitySendMessage(receiver.UTF8String, errorMethod.UTF8String, "未收到 Google 授權回呼。");
                    return;
                }
                UnitySendMessage(receiver.UTF8String, callbackMethod.UTF8String, callbackURL.absoluteString.UTF8String);
            }];

        if (@available(iOS 13.0, *)) {
            if (gPresentationProvider == nil) gPresentationProvider = [GoogleAuthPresentationProvider new];
            session.presentationContextProvider = gPresentationProvider;
            session.prefersEphemeralWebBrowserSession = NO;
        }

        gAuthSession = session;
        if (![session start]) {
            gAuthSession = nil;
            UnitySendMessage(receiver.UTF8String, errorMethod.UTF8String, "無法啟動 iOS 瀏覽器驗證畫面。");
        }
    });
}

extern "C" void GoogleAuthCancelIOS(void) {
    dispatch_async(dispatch_get_main_queue(), ^{
        if (gAuthSession != nil) {
            [gAuthSession cancel];
            gAuthSession = nil;
        }
    });
}
