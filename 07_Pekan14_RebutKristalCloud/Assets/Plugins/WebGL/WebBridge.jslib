// Jembatan kecil antara game (C#) dan halaman web (JavaScript) untuk build WebGL.
mergeInto(LibraryManager.library, {
  // Menyalin teks (misalnya link undangan) ke clipboard browser.
  WebCopyToClipboard: function (ptr) {
    var text = UTF8ToString(ptr);
    try {
      if (navigator.clipboard && navigator.clipboard.writeText) {
        navigator.clipboard.writeText(text);
      } else {
        var ta = document.createElement("textarea");
        ta.value = text;
        document.body.appendChild(ta);
        ta.select();
        document.execCommand("copy");
        document.body.removeChild(ta);
      }
    } catch (e) { console.log("Clipboard gagal: " + e); }
  },

  // Informasi browser untuk ditampilkan di HUD (contoh: "Chrome di macOS").
  WebUserAgent: function () {
    var ua = navigator.userAgent || "";
    var size = lengthBytesUTF8(ua) + 1;
    var buf = _malloc(size);
    stringToUTF8(ua, buf, size);
    return buf;
  }
});
