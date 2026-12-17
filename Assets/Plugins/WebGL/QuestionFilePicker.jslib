mergeInto(LibraryManager.library, {
  QuestionFilePickerOpen: function (receiverPtr, contentCallbackPtr, errorCallbackPtr) {
    var receiver = UTF8ToString(receiverPtr);
    var contentCallback = UTF8ToString(contentCallbackPtr);
    var errorCallback = UTF8ToString(errorCallbackPtr);
    var input = document.createElement('input');
    input.type = 'file';
    input.accept = '.html,.htm,.xhtml,.json,.xml,.txt,.gift,.csv,.pdf,text/html,application/json,application/xml,application/pdf,text/plain';
    input.style.display = 'none';
    document.body.appendChild(input);
    input.onchange = function () {
      var file = input.files && input.files[0];
      if (!file) {
        document.body.removeChild(input);
        return;
      }
      var reader = new FileReader();
      reader.onload = function () {
        try {
          var bytes = new Uint8Array(reader.result);
          var binary = '';
          for (var i = 0; i < bytes.length; i += 32768)
            binary += String.fromCharCode.apply(null, bytes.subarray(i, i + 32768));
          SendMessage(receiver, contentCallback, file.name + '\n' + btoa(binary));
        } catch (error) {
          SendMessage(receiver, errorCallback, '讀取題庫檔案失敗。');
        }
        document.body.removeChild(input);
      };
      reader.onerror = function () {
        SendMessage(receiver, errorCallback, '讀取題庫檔案失敗。');
        document.body.removeChild(input);
      };
      reader.readAsArrayBuffer(file);
    };
    input.click();
  }
});
