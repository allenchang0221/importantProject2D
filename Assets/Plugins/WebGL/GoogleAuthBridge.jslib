mergeInto(LibraryManager.library, {
  GoogleAuthStartWebGL: function (receiverPtr, tokenCallbackPtr, errorCallbackPtr, clientIdPtr, scopePtr, promptPtr) {
    var receiver = UTF8ToString(receiverPtr);
    var tokenCallback = UTF8ToString(tokenCallbackPtr);
    var errorCallback = UTF8ToString(errorCallbackPtr);
    var clientId = UTF8ToString(clientIdPtr);
    var scope = UTF8ToString(scopePtr);
    var prompt = UTF8ToString(promptPtr);

    // Unity may cancel an attempt while the script or the Google popup is still open.
    if (Module['cancelGoogleLogin']) Module['cancelGoogleLogin']();
    var script = null;
    var timer = null;
    var active = true;

    function stopLoading(remove) {
      clearTimeout(timer);
      if (!script) return;
      script.removeEventListener('load', onLoad);
      script.removeEventListener('error', onError);
      if (remove) script.remove();
      script = null;
    }

    function cancel() {
      active = false;
      stopLoading(true);
      delete Module['cancelGoogleLogin'];
    }

    function finish(method, payload) {
      if (!active) return;
      cancel();
      SendMessage(receiver, method, payload);
    }

    function friendlyOAuthError(code, detail) {
      if (code === 'access_denied' || code === 'popup_closed') return '已取消 Google 登入。';
      if (code === 'popup_failed_to_open') return '瀏覽器封鎖了 Google 登入視窗，請允許彈出式視窗後再試。';
      if (code === 'disallowed_useragent') return 'Google 不允許在應用程式內建瀏覽器登入，請用 Chrome 或 Safari 開啟遊戲網址。';
      if (code === 'origin_mismatch') return '此網站網址尚未加入 Google Web Client 的「已授權 JavaScript 來源」。';
      if (code === 'invalid_client') return 'Google Web Client ID 無效，請檢查登入設定並重新部署。';
      return detail || code || 'Google 登入失敗，請重試。';
    }

    function ready() {
      return window.google && window.google.accounts && window.google.accounts.oauth2;
    }

    function onError() {
      finish(errorCallback, '無法載入 Google 登入服務，請檢查網路後再試一次。');
    }

    function onLoad() {
      if (!active) return;
      if (!ready()) {
        onError();
        return;
      }
      stopLoading(false);
      finish(errorCallback, 'Google 登入元件剛載入完成，請再點一次登入。');
    }

    function startTokenFlow() {
      try {
        var client = window.google.accounts.oauth2.initTokenClient({
          client_id: clientId,
          scope: scope,
          callback: function (resp) {
            if (!resp || resp.error || !resp.access_token) {
              var err = friendlyOAuthError(resp && resp.error, resp && resp.error_description);
              finish(errorCallback, String(err));
              return;
            }
            var payload = JSON.stringify({
              access_token: resp.access_token,
              scope: resp.scope || '',
              expires_in: resp.expires_in || 3600
            });
            finish(tokenCallback, payload);
          },
          error_callback: function (err) {
            var reason = friendlyOAuthError(err && err.type, err && err.message);
            finish(errorCallback, String(reason));
          }
        });
        client.requestAccessToken({ prompt: prompt || 'select_account' });
      } catch (e) {
        finish(errorCallback, '啟動 WebGL Google 登入失敗：' + (e && e.message ? e.message : String(e)));
      }
    }

    Module['cancelGoogleLogin'] = cancel;
    var host = window.location.hostname;
    var localhost = host === 'localhost' || host === '127.0.0.1' || host === '::1' || host === '[::1]';
    if (window.location.protocol !== 'https:' && !localhost) {
      finish(errorCallback, '手機版 Google 登入需要使用 HTTPS 網址開啟遊戲；請勿使用 HTTP 網址或直接開啟本機檔案。');
      return;
    }

    if (ready()) {
      startTokenFlow();
      return;
    }

    script = document.getElementById('google-gsi-client-script');
    var create = !script;
    if (create) {
      script = document.createElement('script');
      script.id = 'google-gsi-client-script';
      script.src = 'https://accounts.google.com/gsi/client';
      script.async = true;
    }
    script.addEventListener('load', onLoad);
    script.addEventListener('error', onError);
    timer = setTimeout(onError, 15000);
    if (create) document.head.appendChild(script);
  },

  GoogleAuthCancelWebGL: function () {
    if (Module['cancelGoogleLogin']) Module['cancelGoogleLogin']();
  }
});
