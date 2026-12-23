mergeInto(LibraryManager.library, {
  // Браузер разрешает выбор файла только по настоящему клику, поэтому показываем HTML-окно поверх игры.
  LC_OpenFile: function (objectPtr, methodPtr, acceptPtr) {
    var target = UTF8ToString(objectPtr), method = UTF8ToString(methodPtr), accept = UTF8ToString(acceptPtr);
    if (document.getElementById('lc-open')) return;
    var box = document.createElement('div');
    box.id = 'lc-open';
    box.style.cssText = 'position:fixed;top:16px;left:50%;transform:translateX(-50%);z-index:1000;background:#fff;color:#000;padding:16px;border-radius:8px;box-shadow:0 4px 24px rgba(0,0,0,.5);font:14px sans-serif';
    var input = document.createElement('input');
    input.type = 'file';
    input.accept = accept;
    var cancel = document.createElement('button');
    cancel.textContent = 'Отмена';
    cancel.onclick = function () { box.remove(); };
    input.onchange = function () {
      var file = input.files[0];
      if (!file) return;
      if (file.type.indexOf('image/') === 0) {
        // картинку уменьшаем до 2048 px и передаём как base64 JPEG
        var img = new Image(), url = URL.createObjectURL(file);
        img.onload = function () {
          var k = Math.min(1, 2048 / Math.max(img.width, img.height));
          var canvas = document.createElement('canvas');
          canvas.width = Math.round(img.width * k);
          canvas.height = Math.round(img.height * k);
          var ctx = canvas.getContext('2d');
          ctx.fillStyle = '#fff';
          ctx.fillRect(0, 0, canvas.width, canvas.height);
          ctx.drawImage(img, 0, 0, canvas.width, canvas.height);
          SendMessage(target, method, file.name + '\n' + canvas.toDataURL('image/jpeg', 0.85).split(',')[1]);
          URL.revokeObjectURL(url);
          box.remove();
        };
        img.src = url;
        return;
      }
      var reader = new FileReader();
      reader.onload = function () {
        var bytes = new Uint8Array(reader.result), text;
        try { text = new TextDecoder('utf-8', { fatal: true }).decode(bytes); }
        catch (e) { text = new TextDecoder('windows-1251').decode(bytes); }
        SendMessage(target, method, file.name + '\n' + text);
        box.remove();
      };
      reader.readAsArrayBuffer(file);
    };
    box.appendChild(input);
    box.appendChild(cancel);
    document.body.appendChild(box);
  },

  LC_Download: function (namePtr, textPtr) {
    var url = URL.createObjectURL(new Blob([UTF8ToString(textPtr)], { type: 'application/octet-stream' }));
    var a = document.createElement('a');
    a.href = url;
    a.download = UTF8ToString(namePtr);
    document.body.appendChild(a);
    a.click();
    a.remove();
    setTimeout(function () { URL.revokeObjectURL(url); }, 1000);
  }
});
