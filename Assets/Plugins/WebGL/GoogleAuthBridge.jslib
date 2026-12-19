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
      startTokenFlow();
    }

    function startTokenFlow() {
      try {
        var client = window.google.accounts.oauth2.initTokenClient({
          client_id: clientId,
          scope: scope,
          callback: function (resp) {
            if (!resp || resp.error || !resp.access_token) {
              var err = (resp && (resp.error_description || resp.error)) || 'Google 登入未取得存取權杖。';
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
            var reason = (err && (err.message || err.type)) || '已取消或無法開啟 Google 登入視窗。';
            if (err && err.type === 'popup_closed') reason = '已取消 Google 登入。';
            if (err && err.type === 'popup_failed_to_open') reason = '請允許此網站開啟彈出式視窗後再試一次。';
            finish(errorCallback, String(reason));
          }
        });
        client.requestAccessToken({ prompt: prompt || 'select_account' });
      } catch (e) {
        finish(errorCallback, '啟動 WebGL Google 登入失敗：' + (e && e.message ? e.message : String(e)));
      }
    }

    Module['cancelGoogleLogin'] = cancel;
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
