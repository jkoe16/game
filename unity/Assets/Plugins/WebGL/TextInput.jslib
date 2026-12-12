// 웹 입력 칸: 캔버스 위에 진짜 <input>을 겹쳐 놓는다.
// Unity가 캔버스에 그린 입력 칸에서는 한글 조합이 안 되고 휴대폰 키보드도 안 뜬다.
// 휴대폰은 사용자가 <input>을 직접 눌러야만 키보드를 띄우므로, 칸이 보이는 동안 계속 겹쳐 둔다.
var PwTextInput = {
  $pwInputs: {},

  // kind: 0 일반, 1 이메일, 2 비밀번호, 3 방 코드(영문 대문자·숫자), 4 주소. 위치는 캔버스 크기에 대한 비율(0~1)
  PW_InputShow: function (idPtr, x, y, w, h, fontRatio, kind, maxLength, enabled, placeholderPtr) {
    var id = UTF8ToString(idPtr);
    var canvas = Module["canvas"];
    var it = pwInputs[id];
    if (!it) {
      var el = document.createElement("input");
      it = pwInputs[id] = { el: el, version: 0, key: "" };
      el.type = kind === 2 ? "password" : kind === 1 ? "email" : "text";
      el.autocomplete = kind === 2 ? "current-password" : kind === 1 ? "email" : "off";
      el.autocapitalize = kind === 3 ? "characters" : "off";
      el.spellcheck = false;
      el.enterKeyHint = "done";
      el.style.cssText = "position:absolute;box-sizing:border-box;margin:0;padding:0 .5em;border:1px solid rgba(255,255,255,.6);" +
        "border-radius:6px;background:#48547c;color:#fff;font-family:system-ui,'Malgun Gothic','Apple SD Gothic Neo','Noto Sans KR',sans-serif;";
      var changed = function () {
        if (kind === 3) {
          var clean = el.value.toUpperCase().replace(/[^A-Z0-9]/g, "");
          if (clean !== el.value) el.value = clean;
        }
        it.version++;
      };
      // 한글 조합 중에 값을 고치면 글자가 깨지므로 방 코드 정리는 조합이 끝난 뒤에 한다
      el.addEventListener("input", function (e) { if (!(kind === 3 && e.isComposing)) changed(); });
      el.addEventListener("compositionend", changed);
      el.addEventListener("keydown", function (e) { if (e.key === "Enter" && !e.isComposing) el.blur(); });
      el.addEventListener("blur", function () { window.scrollTo(0, 0); }); // 휴대폰 키보드가 밀어 올린 화면 되돌리기
      if (!canvas.pwBlurHook) {
        canvas.pwBlurHook = true;
        canvas.addEventListener("pointerdown", function () {
          for (var k in pwInputs) if (document.activeElement === pwInputs[k].el) pwInputs[k].el.blur();
        });
      }
      canvas.parentElement.appendChild(el);
    }
    // 매 프레임 불리므로 바뀐 것이 있을 때만 화면을 고친다
    var key = [x, y, w, h, fontRatio, canvas.clientWidth, canvas.clientHeight, maxLength, enabled].join();
    if (key === it.key) return;
    it.key = key;
    var st = it.el.style;
    st.left = x * 100 + "%"; st.top = y * 100 + "%"; st.width = w * 100 + "%"; st.height = h * 100 + "%";
    // 아이폰은 글자가 16px보다 작으면 누를 때 화면을 확대한다
    var touch = navigator.maxTouchPoints > 0;
    st.fontSize = Math.max(touch ? 16 : 10, fontRatio * canvas.clientHeight) + "px";
    st.display = "block";
    it.el.placeholder = UTF8ToString(placeholderPtr);
    it.el.maxLength = maxLength;
    it.el.disabled = !enabled;
  },

  PW_InputHide: function (idPtr) {
    var id = UTF8ToString(idPtr);
    var it = pwInputs[id];
    if (!it || it.el.style.display === "none") return;
    it.key = "";
    var focused = document.activeElement === it.el;
    it.el.style.display = "none";
    if (focused) { it.el.blur(); Module["canvas"].focus(); }
  },

  PW_InputSet: function (idPtr, ptr) {
    var id = UTF8ToString(idPtr);
    var it = pwInputs[id];
    if (it) it.el.value = UTF8ToString(ptr);
  },

  // 사용자가 글자를 바꿀 때마다 늘어난다 (바뀌었을 때만 글자를 읽어 가게)
  PW_InputVersion: function (idPtr) {
    var id = UTF8ToString(idPtr); 
    return pwInputs[id] ? pwInputs[id].version : 0;
  },

  PW_InputGet: function (idPtr) {
    var id = UTF8ToString(idPtr);
    var s = pwInputs[id] ? pwInputs[id].el.value : "";
    var size = lengthBytesUTF8(s) + 1;
    var buf = _malloc(size);
    stringToUTF8(s, buf, size);
    return buf; // Unity가 문자열로 바꾼 뒤 해제한다
  },

  PW_InputFocused: function () {
    for (var k in pwInputs) if (document.activeElement === pwInputs[k].el) return 1;
    return 0;
  }
};
autoAddDeps(PwTextInput, "$pwInputs");
mergeInto(LibraryManager.library, PwTextInput);
