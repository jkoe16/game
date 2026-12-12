// 클립보드 복사 (웹): 초대 링크 복사용. 클릭 처리 중에 불려야 브라우저가 허락한다.
mergeInto(LibraryManager.library, {
  PW_CopyText: function (ptr) {
    var text = UTF8ToString(ptr);
    try {
      if (navigator.clipboard && navigator.clipboard.writeText) {
        navigator.clipboard.writeText(text).catch(function () { window.prompt("복사해 주세요", text); });
        return;
      }
    } catch (e) {}
    var ta = document.createElement("textarea");
    ta.value = text;
    document.body.appendChild(ta);
    ta.select();
    try { document.execCommand("copy"); } catch (e) {}
    document.body.removeChild(ta);
  }
});
