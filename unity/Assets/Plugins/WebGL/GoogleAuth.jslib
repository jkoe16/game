// 웹 빌드 Google 로그인: Firebase JS SDK(compat) 팝업으로 Google ID 토큰만 받는다.
// 실제 Firebase 로그인/계정 연결은 C# REST(FirebaseAuth.SignInWithGoogleIdToken)가 한다 → Godot 판과 같은 동작.
// 게스트 연결(linkMode): 팝업이 새 Firebase 사용자를 만들었다면 바로 지우고 토큰만 돌려준다
// (그래야 REST로 게스트 uid에 Google을 연결할 수 있다).
// 필요 설정: Firebase 콘솔 → Authentication → 설정 → 승인된 도메인에 배포 주소 추가.
mergeInto(LibraryManager.library, {
  PwGoogleSignIn: function (apiKeyPtr, authDomainPtr, linkMode, objPtr, methodPtr) {
    var apiKey = UTF8ToString(apiKeyPtr);
    var authDomain = UTF8ToString(authDomainPtr);
    var obj = UTF8ToString(objPtr);
    var method = UTF8ToString(methodPtr);
    var done = function (o) { SendMessage(obj, method, JSON.stringify(o)); };
    var V = '10.12.2';
    var load = function (src) {
      return new Promise(function (ok, fail) {
        if (document.querySelector('script[src="' + src + '"]')) { ok(); return; }
        var s = document.createElement('script');
        s.src = src; s.onload = ok; s.onerror = function () { fail({ code: 'auth/network-request-failed', message: 'sdk load' }); };
        document.head.appendChild(s);
      });
    };
    var base = 'https://www.gstatic.com/firebasejs/' + V + '/';
    var sdk = (window.firebase && window.firebase.auth) ? Promise.resolve()
      : load(base + 'firebase-app-compat.js').then(function () { return load(base + 'firebase-auth-compat.js'); });
    sdk.then(function () {
      var fb = window.firebase;
      var app = fb.apps.length ? fb.app() : fb.initializeApp({ apiKey: apiKey, authDomain: authDomain });
      var auth = app.auth();
      var p = new fb.auth.GoogleAuthProvider();
      p.setCustomParameters({ prompt: 'select_account' });
      return auth.signInWithPopup(p).then(function (res) {
        var tok = res.credential && res.credential.idToken;
        var isNew = res.additionalUserInfo && res.additionalUserInfo.isNewUser;
        var cleanup = (linkMode && isNew && res.user) ? res.user.delete() : auth.signOut();
        return Promise.resolve(cleanup).catch(function () {}).then(function () {
          done({ ok: !!tok, id_token: tok || '', code: tok ? '' : 'no-token' });
        });
      });
    }).catch(function (e) { done({ ok: false, code: (e && e.code) || '', message: String((e && e.message) || e) }); });
  }
});
