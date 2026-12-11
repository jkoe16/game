using System.Runtime.InteropServices;
using System.Threading.Tasks;
using UnityEngine;

namespace PartyWorld.Auth
{
    /// <summary>
    /// 웹 빌드 Google 로그인 (GoogleAuth.jslib 의 팝업으로 Google ID 토큰을 받아 FirebaseAuth로 로그인/연결).
    /// PC·휴대폰 앱의 Google 로그인은 아직 없다 (Godot 판도 데스크톱 OAuth 설정이 비어 있음).
    /// </summary>
    public class WebGoogleAuth : MonoBehaviour
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void PwGoogleSignIn(string apiKey, string authDomain, bool linkMode, string obj, string method);
#endif

        public static bool IsSupported => Application.platform == RuntimePlatform.WebGLPlayer;

        TaskCompletionSource<AuthResult> _tcs;

        public static async Task<AuthResult> SignIn(FirebaseAuth auth)
        {
            if (!IsSupported) return new AuthResult { Ok = false, Code = "GOOGLE_NOT_READY", Error = "Google 로그인은 지금은 웹에서만 됩니다." };
            var go = new GameObject("WebGoogleAuth");
            var self = go.AddComponent<WebGoogleAuth>();
            self._tcs = new TaskCompletionSource<AuthResult>();
#if UNITY_WEBGL && !UNITY_EDITOR
            PwGoogleSignIn(auth.Config.apiKey, auth.Config.AuthDomain, auth.IsSignedIn && auth.IsAnonymous, go.name, nameof(OnJsResult));
#endif
            AuthResult r = await self._tcs.Task;
            Destroy(go);
            if (!r.Ok) return r;
            return await auth.SignInWithGoogleIdToken(r.Code); // Code 칸에 ID 토큰을 담아 왔다
        }

        // jslib 이 SendMessage로 부른다
        void OnJsResult(string json)
        {
            var j = MiniJson.ParseObject(json);
            string token = MiniJson.Str(j, "id_token");
            if (j != null && j.TryGetValue("ok", out object ok) && ok is bool b && b && token != "")
            {
                _tcs.TrySetResult(new AuthResult { Ok = true, Code = token });
                return;
            }
            _tcs.TrySetResult(new AuthResult { Ok = false, Code = "GOOGLE_WEB", Error = Message(MiniJson.Str(j, "code"), MiniJson.Str(j, "message")) });
        }

        static string Message(string code, string raw)
        {
            switch (code)
            {
                case "auth/popup-blocked": return "팝업이 차단되었습니다. 브라우저에서 팝업을 허용한 뒤 다시 눌러 주세요.";
                case "auth/popup-closed-by-user":
                case "auth/cancelled-popup-request": return "Google 로그인 창이 닫혔습니다.";
                case "auth/unauthorized-domain": return "이 사이트 주소가 Firebase 승인 도메인에 없습니다. (Firebase 콘솔 → Authentication → 설정 → 승인된 도메인)";
                case "auth/network-request-failed": return "인증 서버에 연결할 수 없습니다. 인터넷 연결을 확인해 주세요.";
            }
            return "Google 로그인 오류 (" + (code != "" ? code : raw) + ")";
        }
    }
}
