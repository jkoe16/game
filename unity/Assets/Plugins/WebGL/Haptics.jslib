// 휴대폰 진동 (안드로이드 브라우저). 아이폰 브라우저처럼 지원하지 않으면 조용히 넘어간다.
mergeInto(LibraryManager.library, {
  PW_Vibrate: function (ms) {
    try { if (navigator.vibrate) navigator.vibrate(ms); } catch (e) {}
  }
});
