using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace PartyWorld.Auth
{
    /// <summary>결과: Ok, 한국어 오류 문장, 오류 코드</summary>
    public struct AuthResult
    {
        public bool Ok;
        public string Error;
        public string Code;
        public static AuthResult Success => new AuthResult { Ok = true, Error = "", Code = "" };
    }

    /// <summary>
    /// Firebase Authentication 클라이언트 (REST, 웹·PC·휴대폰 공통). Godot 판 firebase_auth.gd 와 같은 동작:
    /// 게스트(익명) / 이메일 가입·로그인 / 비밀번호 재설정 메일 / 게스트→이메일·Google 연결 / Google 로그인(웹) /
    /// 자동 로그인(저장된 세션) / 토큰 자동 갱신.
    /// </summary>
    public class FirebaseAuth
    {
        public const int RefreshMarginSec = 300;
        const string SessionKey = "pw_auth_session";

        public static FirebaseAuth Instance { get; } = new FirebaseAuth(FirebaseConfig.Default);

        public readonly FirebaseConfig Config;
        public string Uid { get; private set; } = "";
        public string IdToken { get; private set; } = "";
        public string RefreshToken { get; private set; } = "";
        public long ExpiresAt { get; private set; }
        public string Email { get; private set; } = "";
        public string Provider { get; private set; } = ""; // anonymous | password | google.com
        /// <summary>false면 세션을 기기에 저장하지 않음 (테스트용)</summary>
        public bool PersistSession = true;

        public event Action Changed;

        Task<bool> _refreshing;

        public FirebaseAuth(FirebaseConfig config)
        {
            Config = config ?? new FirebaseConfig();
        }

        public bool IsConfigured => Config.IsReady;
        public bool IsSignedIn => Uid != "" && RefreshToken != "";
        public bool IsAnonymous => Provider == "anonymous";

        public string DisplayAccount
        {
            get
            {
                if (!IsSignedIn) return "로그인 안 됨";
                switch (Provider)
                {
                    case "anonymous": return "게스트 (" + Uid.Substring(0, Math.Min(6, Uid.Length)) + "…)";
                    case "google.com": return "Google: " + Email;
                    default: return Email != "" ? Email : Uid;
                }
            }
        }

        // ------------------------------------------------------------------ 로그인 방법

        public Task<AuthResult> SignInAnonymous() =>
            AuthCall("accounts:signUp", new Dictionary<string, object> { { "returnSecureToken", true } });

        public Task<AuthResult> SignUpEmail(string email, string password)
        {
            AuthResult? v = ValidateEmailPw(email, password);
            if (v != null) return Task.FromResult(v.Value);
            return AuthCall("accounts:signUp", new Dictionary<string, object>
            {
                { "email", email.Trim() }, { "password", password }, { "returnSecureToken", true },
            });
        }

        public Task<AuthResult> SignInEmail(string email, string password)
        {
            AuthResult? v = ValidateEmailPw(email, password);
            if (v != null) return Task.FromResult(v.Value);
            return AuthCall("accounts:signInWithPassword", new Dictionary<string, object>
            {
                { "email", email.Trim() }, { "password", password }, { "returnSecureToken", true },
            });
        }

        public async Task<AuthResult> SendPasswordReset(string email)
        {
            if (!LooksLikeEmail(email)) return Err("INVALID_EMAIL");
            if (!IsConfigured) return Err("NOT_CONFIGURED");
            HttpResult r = await Http.PostJson(Config.AuthBaseUrl + "/accounts:sendOobCode?key=" + Config.apiKey,
                new Dictionary<string, object> { { "requestType", "PASSWORD_RESET" }, { "email", email.Trim() } });
            return r.Ok ? AuthResult.Success : FromResponse(r);
        }

        /// <summary>게스트 계정에 이메일/비밀번호 연결 (같은 uid 유지 → 기록 보존)</summary>
        public async Task<AuthResult> LinkEmail(string email, string password)
        {
            if (!IsSignedIn || !IsAnonymous) return Err("NOT_ANONYMOUS");
            AuthResult? v = ValidateEmailPw(email, password);
            if (v != null) return v.Value;
            string tok = await GetValidIdToken();
            if (tok == "") return Err("TOKEN_EXPIRED");
            return await AuthCall("accounts:update", new Dictionary<string, object>
            {
                { "idToken", tok }, { "email", email.Trim() }, { "password", password }, { "returnSecureToken", true },
            });
        }

        /// <summary>Google ID 토큰으로 로그인 (게스트 상태면 게스트 계정에 연결)</summary>
        public async Task<AuthResult> SignInWithGoogleIdToken(string googleIdToken)
        {
            var body = new Dictionary<string, object>
            {
                { "postBody", "id_token=" + googleIdToken + "&providerId=google.com" },
                { "requestUri", "http://localhost" },
                { "returnIdpCredential", true },
                { "returnSecureToken", true },
            };
            if (IsSignedIn && IsAnonymous)
            {
                string tok = await GetValidIdToken();
                if (tok != "") body["idToken"] = tok;
            }
            return await AuthCall("accounts:signInWithIdp", body);
        }

        /// <summary>계정 지우기 (테스트 정리용. 게임 화면에는 아직 없음)</summary>
        public async Task<AuthResult> DeleteAccount()
        {
            string tok = await GetValidIdToken();
            if (tok == "") return Err("TOKEN_EXPIRED");
            HttpResult r = await Http.PostJson(Config.AuthBaseUrl + "/accounts:delete?key=" + Config.apiKey,
                new Dictionary<string, object> { { "idToken", tok } });
            if (!r.Ok) return FromResponse(r);
            SignOut();
            return AuthResult.Success;
        }

        public void SignOut()
        {
            Uid = IdToken = RefreshToken = Email = Provider = "";
            ExpiresAt = 0;
            PlayerPrefs.DeleteKey(SessionKey);
            PlayerPrefs.Save();
            Changed?.Invoke();
        }

        // ------------------------------------------------------------------ 세션

        /// <summary>저장된 세션으로 자동 로그인 (리프레시 토큰으로 새 ID 토큰). 성공 여부.</summary>
        public async Task<bool> RestoreSession()
        {
            if (!IsConfigured || !PlayerPrefs.HasKey(SessionKey)) return false;
            string plain = Decrypt(PlayerPrefs.GetString(SessionKey));
            int bar = plain?.IndexOf('|') ?? -1;
            if (bar <= 0)
            {
                SignOut();
                return false;
            }
            Uid = plain.Substring(0, bar);
            RefreshToken = plain.Substring(bar + 1);
            bool ok = await Refresh();
            if (!ok) SignOut();
            return ok;
        }

        /// <summary>서버 접속에 쓸 유효한 ID 토큰 (만료 5분 전이면 갱신). 실패 시 ""</summary>
        public async Task<string> GetValidIdToken()
        {
            if (!IsSignedIn) return "";
            if (Jwt.NowUnix >= ExpiresAt - RefreshMarginSec && !await Refresh()) return "";
            return IdToken;
        }

        public Task<bool> Refresh()
        {
            if (_refreshing != null) return _refreshing; // 동시에 여러 번 불려도 한 번만 요청
            Task<bool> t = DoRefresh();
            if (!t.IsCompleted) _refreshing = t;
            return t;
        }

        async Task<bool> DoRefresh()
        {
            try
            {
                HttpResult r = await Http.PostForm(Config.TokenBaseUrl + "/token?key=" + Config.apiKey,
                    new Dictionary<string, string> { { "grant_type", "refresh_token" }, { "refresh_token", RefreshToken } });
                if (!r.Ok || r.Json == null) return false;
                ApplyTokens(MiniJson.Str(r.Json, "id_token"), MiniJson.Str(r.Json, "refresh_token"), MiniJson.Long(r.Json, "expires_in", 3600));
                return IdToken != "";
            }
            finally
            {
                _refreshing = null;
            }
        }

        // ------------------------------------------------------------------ 내부

        async Task<AuthResult> AuthCall(string endpoint, Dictionary<string, object> body)
        {
            if (!IsConfigured) return Err("NOT_CONFIGURED");
            HttpResult r = await Http.PostJson(Config.AuthBaseUrl + "/" + endpoint + "?key=" + Config.apiKey, body);
            if (!r.Ok || r.Json == null) return FromResponse(r);
            ApplyTokens(MiniJson.Str(r.Json, "idToken"), MiniJson.Str(r.Json, "refreshToken"), MiniJson.Long(r.Json, "expiresIn", 3600));
            return IdToken == "" ? Err("NO_TOKEN") : AuthResult.Success;
        }

        void ApplyTokens(string idToken, string refresh, long expiresIn)
        {
            if (string.IsNullOrEmpty(idToken)) return;
            IdToken = idToken;
            if (!string.IsNullOrEmpty(refresh)) RefreshToken = refresh;
            ExpiresAt = Jwt.NowUnix + expiresIn;
            // 표시용 정보는 토큰 내용에서 읽는다 (믿을지는 게임 서버가 서명으로 판단)
            Dictionary<string, object> p = Jwt.UnsafePayload(idToken);
            Uid = MiniJson.Str(p, "user_id", MiniJson.Str(p, "sub", Uid));
            Email = MiniJson.Str(p, "email");
            Provider = MiniJson.Str(MiniJson.Obj(p, "firebase"), "sign_in_provider");
            SaveSession();
            Changed?.Invoke();
        }

        void SaveSession()
        {
            if (!PersistSession) return;
            string enc = Encrypt(Uid + "|" + RefreshToken);
            if (enc == null) return; // 암호화가 안 되는 기기면 저장하지 않음 (다음에 다시 로그인)
            PlayerPrefs.SetString(SessionKey, enc);
            PlayerPrefs.Save();
        }

        /// <summary>세션 암호화 키: 기기 고유값 기반 (다른 기기로 복사하면 열리지 않음). 웹은 고유값이 없어 고정값.</summary>
        static byte[] SessionKeyBytes()
        {
            string id = Application.platform == RuntimePlatform.WebGLPlayer ? "web" : SystemInfo.deviceUniqueIdentifier;
            using (SHA256 sha = SHA256.Create()) return sha.ComputeHash(Encoding.UTF8.GetBytes("3dpw-" + id));
        }

        static string Encrypt(string plain)
        {
            try
            {
                using (Aes aes = Aes.Create())
                {
                    aes.Key = SessionKeyBytes();
                    aes.GenerateIV();
                    using (ICryptoTransform enc = aes.CreateEncryptor())
                    {
                        byte[] data = Encoding.UTF8.GetBytes(plain);
                        byte[] c = enc.TransformFinalBlock(data, 0, data.Length);
                        byte[] all = new byte[aes.IV.Length + c.Length];
                        Buffer.BlockCopy(aes.IV, 0, all, 0, aes.IV.Length);
                        Buffer.BlockCopy(c, 0, all, aes.IV.Length, c.Length);
                        return Convert.ToBase64String(all);
                    }
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        static string Decrypt(string stored)
        {
            try
            {
                byte[] all = Convert.FromBase64String(stored);
                using (Aes aes = Aes.Create())
                {
                    aes.Key = SessionKeyBytes();
                    byte[] iv = new byte[16];
                    Buffer.BlockCopy(all, 0, iv, 0, 16);
                    aes.IV = iv;
                    using (ICryptoTransform dec = aes.CreateDecryptor())
                    {
                        return Encoding.UTF8.GetString(dec.TransformFinalBlock(all, 16, all.Length - 16));
                    }
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        static AuthResult? ValidateEmailPw(string email, string password)
        {
            if (!LooksLikeEmail(email)) return Err("INVALID_EMAIL");
            if (password == null || password.Length < 6) return Err("WEAK_PASSWORD");
            return null;
        }

        public static bool LooksLikeEmail(string s)
        {
            if (s == null) return false;
            string t = s.Trim();
            int at = t.IndexOf('@');
            return at > 0 && t.IndexOf('.', at) > at + 1 && !t.EndsWith(".") && t.Length <= 254 && t.IndexOf(' ') < 0;
        }

        static AuthResult FromResponse(HttpResult r)
        {
            if (r.Code == 0) return Err("NETWORK");
            string msg = "";
            Dictionary<string, object> err = MiniJson.Obj(r.Json, "error");
            if (err != null) msg = MiniJson.Str(err, "message");
            else if (r.Json != null) msg = MiniJson.Str(r.Json, "error"); // securetoken 형식
            string code = msg.Split(' ')[0].Split(':')[0].Trim();
            if (msg.StartsWith("API key not valid", StringComparison.Ordinal)) code = "API_KEY_INVALID";
            return Err(code != "" ? code : "HTTP_" + r.Code);
        }

        static readonly Dictionary<string, string> Messages = new Dictionary<string, string>
        {
            { "EMAIL_EXISTS", "이미 가입된 이메일입니다." },
            { "EMAIL_NOT_FOUND", "이메일 또는 비밀번호가 올바르지 않습니다." },
            { "INVALID_PASSWORD", "이메일 또는 비밀번호가 올바르지 않습니다." },
            { "INVALID_LOGIN_CREDENTIALS", "이메일 또는 비밀번호가 올바르지 않습니다." },
            { "INVALID_EMAIL", "이메일 형식이 올바르지 않습니다." },
            { "WEAK_PASSWORD", "비밀번호는 6자 이상이어야 합니다." },
            { "USER_DISABLED", "이용이 정지된 계정입니다." },
            { "TOO_MANY_ATTEMPTS_TRY_LATER", "시도가 너무 많습니다. 잠시 후 다시 시도해 주세요." },
            { "OPERATION_NOT_ALLOWED", "Firebase 콘솔에서 이 로그인 방법이 꺼져 있습니다." },
            { "ADMIN_ONLY_OPERATION", "Firebase 콘솔에서 이 로그인 방법이 꺼져 있습니다." },
            { "CREDENTIAL_TOO_OLD_LOGIN_AGAIN", "보안을 위해 다시 로그인해 주세요." },
            { "TOKEN_EXPIRED", "로그인이 만료되었습니다. 다시 로그인해 주세요." },
            { "INVALID_REFRESH_TOKEN", "로그인이 만료되었습니다. 다시 로그인해 주세요." },
            { "USER_NOT_FOUND", "계정을 찾을 수 없습니다. 다시 로그인해 주세요." },
            { "FEDERATED_USER_ID_ALREADY_LINKED", "이 Google 계정은 이미 다른 계정에 연결되어 있습니다." },
            { "API_KEY_INVALID", "Firebase API 키가 올바르지 않습니다. (config/firebase.cfg 확인)" },
            { "NOT_ANONYMOUS", "게스트 계정에서만 연결할 수 있습니다." },
            { "NETWORK", "인증 서버에 연결할 수 없습니다. 인터넷 연결을 확인해 주세요." },
            { "NO_TOKEN", "로그인 응답이 올바르지 않습니다." },
            { "NOT_CONFIGURED", "Firebase 설정(config/firebase.cfg)이 없습니다." },
        };

        public static AuthResult Err(string code) => new AuthResult
        {
            Ok = false,
            Code = code,
            Error = Messages.TryGetValue(code, out string m) ? m : "로그인 오류 (" + code + ")",
        };
    }
}
