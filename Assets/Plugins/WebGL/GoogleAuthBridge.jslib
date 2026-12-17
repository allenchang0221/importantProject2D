mergeInto(LibraryManager.library, {
  GoogleAuthStartWebGL: function (receiverPtr, tokenCallbackPtr, errorCallbackPtr, clientIdPtr, scopePtr, promptPtr) {
    var receiver = UTF8ToString(receiverPtr);
    var tokenCallback = UTF8ToString(tokenCallbackPtr);
    var errorCallback = UTF8ToString(errorCallbackPtr);
    var clientId = UTF8ToString(clientIdPtr);
    var scope = UTF8ToString(scopePtr);
    var prompt = UTF8ToString(promptPtr);

    function startTokenFlow() {
      try {
        var client = window.google.accounts.oauth2.initTokenClient({
          client_id: clientId,
          scope: scope,
          callback: function (resp) {
            if (!resp || resp.error || !resp.access_token) {
              var err = (resp && (resp.error_description || resp.error)) || 'Google 登入未取得存取權杖。';
              SendMessage(receiver, errorCallback, String(err));
              return;
            }
            var payload = JSON.stringify({
              access_token: resp.access_token,
              scope: resp.scope || '',
              expires_in: resp.expires_in || 3600
            });
            SendMessage(receiver, tokenCallback, payload);
          },
          error_callback: function (err) {
            var reason = (err && (err.message || err.type)) || '已取消或無法開啟 Google 登入視窗。';
            SendMessage(receiver, errorCallback, String(reason));
          }
        });
        client.requestAccessToken({ prompt: prompt || 'select_account' });
      } catch (e) {
        SendMessage(receiver, errorCallback, '啟動 WebGL Google 登入失敗：' + (e && e.message ? e.message : String(e)));
      }
    }

    if (window.google && window.google.accounts && window.google.accounts.oauth2) {
      startTokenFlow();
      return;
    }

    var existing = document.getElementById('google-gsi-client-script');
    if (existing) {
      existing.addEventListener('load', startTokenFlow, { once: true });
      existing.addEventListener('error', function () {
        SendMessage(receiver, errorCallback, '無法載入 Google 登入腳本（accounts.google.com）。');
      }, { once: true });
      return;
    }

    var script = document.createElement('script');
    script.id = 'google-gsi-client-script';
    script.src = 'https://accounts.google.com/gsi/client';
    script.async = true;
    script.defer = true;
    script.onload = startTokenFlow;
    script.onerror = function () {
      SendMessage(receiver, errorCallback, '無法載入 Google 登入腳本（accounts.google.com）。');
    };
    document.head.appendChild(script);
  },

  GoogleAuthRevokeWebGL: function (tokenPtr) {
    try {
      var token = UTF8ToString(tokenPtr);
      if (token && window.google && window.google.accounts && window.google.accounts.oauth2) {
        window.google.accounts.oauth2.revoke(token, function () {});
      }
    } catch (e) {}
  }
});
