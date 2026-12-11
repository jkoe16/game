using System;
using System.Threading.Tasks;
using PartyWorld.Auth;
using PartyWorld.Sandbox;
using PartyWorld.UI;
using UnityEngine;

namespace PartyWorld.Game
{
    /// <summary>
    /// 시작점. 명령줄에 --server가 있으면 전용 서버, 아니면 로그인 → (처음이면 프로필 만들기) → 시작 메뉴.
    /// 서버 인자: --server --port=7777 --max-players=24 --auth=firebase|dev --service-account=키파일
    ///   (--auth 기본값: Firebase 설정이 있으면 firebase. 서비스 계정은 GOOGLE_APPLICATION_CREDENTIALS 로도 지정)
    /// 클라이언트 인자 (테스트 봇용, 개발 인증 서버에만 접속됨): --connect=ws://주소:7777/ --nickname=이름 --bot=walker
    /// </summary>
    public class Bootstrap : MonoBehaviour
    {
        enum Screen { Loading, Login, Profile, Menu, LinkEmail }

        FirebaseAuth Auth => FirebaseAuth.Instance;
        PlayerData Data => PlayerData.Instance;

        Screen _screen = Screen.Loading;
        bool _busy;
        bool _offline; // 로그인 없이 혼자 놀기
        string _message = "";
        bool _messageIsError;

        string _email = "";
        string _password = "";
        string _nickname = "";
        int _color;
        int _hat;
        string _url;

        GameClient _client;
        GameServer _server;
        MovementSandbox _sandbox;
        float _fps;
        float _fpsTimer;
        int _fpsFrames;

        async void Start()
        {
            Application.targetFrameRate = 60;
            if (HasArg("--server"))
            {
                StartServer();
                return;
            }
            _url = ArgValue("--connect") ?? DefaultUrl();
            if (ArgValue("--connect") != null)
            {
                _nickname = ArgValue("--nickname") ?? "봇" + UnityEngine.Random.Range(1000, 9999);
                _offline = true;
                _screen = Screen.Menu;
                Join(false, "dev-guest", ArgValue("--bot") ?? "");
                return;
            }
            if (!Auth.IsConfigured)
            {
                // Firebase 설정이 없는 빌드: 개발 서버 전용 (토큰 확인 안 하는 서버에만 들어갈 수 있음)
                _nickname = "플레이어" + UnityEngine.Random.Range(1000, 9999);
                _screen = Screen.Menu;
                return;
            }
            await Run("자동 로그인 중…", async () =>
            {
                if (await Auth.RestoreSession()) await AfterLogin();
                else _screen = Screen.Login;
            });
        }

        void StartServer()
        {
            Application.runInBackground = true;
            _server = new GameObject("GameServer").AddComponent<GameServer>();
            if (int.TryParse(ArgValue("--port"), out int port)) _server.Port = port;
            if (int.TryParse(ArgValue("--max-players"), out int max)) _server.MaxPlayers = Mathf.Clamp(max, 1, 64);
            _server.AuthMode = ArgValue("--auth") ?? (FirebaseConfig.Default.IsReady ? "firebase" : "dev");
            if (_server.AuthMode != "firebase" && _server.AuthMode != "dev")
            {
                Debug.LogError("[SERVER] --auth must be firebase or dev");
                Application.Quit(1);
                return;
            }
            _server.ServiceAccountPath = ArgValue("--service-account") ?? Environment.GetEnvironmentVariable("GOOGLE_APPLICATION_CREDENTIALS") ?? "";
            if (!_server.StartServer()) Application.Quit(1);
        }

        /// <summary>웹 빌드는 페이지를 연 주소의 7777 포트, 그 밖은 내 PC</summary>
        static string DefaultUrl()
        {
            string page = Application.absoluteURL;
            if (!string.IsNullOrEmpty(page) && Uri.TryCreate(page, UriKind.Absolute, out Uri u) && (u.Scheme == "http" || u.Scheme == "https"))
            {
                return (u.Scheme == "https" ? "wss://" : "ws://") + u.Host + ":" + Net.NetConfig.DefaultPort + "/";
            }
            return "ws://127.0.0.1:" + Net.NetConfig.DefaultPort + "/";
        }

        // ------------------------------------------------------------------ 로그인 흐름

        /// <summary>오래 걸리는 작업 하나를 돌린다 (그동안 버튼 잠금). 예외가 나도 화면이 멈추지 않게.</summary>
        async Task Run(string busyText, Func<Task> work)
        {
            if (_busy) return;
            _busy = true;
            SetMessage(busyText, false);
            try
            {
                await work();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                SetMessage("오류가 났어요: " + ex.Message, true);
            }
            finally
            {
                _busy = false;
                if (_message == busyText) _message = "";
            }
        }

        void SetMessage(string text, bool isError)
        {
            _message = text;
            _messageIsError = isError;
        }

        async Task Login(Func<Task<AuthResult>> how)
        {
            await Run("로그인 중…", async () =>
            {
                AuthResult r = await how();
                if (!r.Ok)
                {
                    SetMessage(r.Error, true);
                    return;
                }
                _password = "";
                await AfterLogin();
            });
        }

        async Task AfterLogin()
        {
            _offline = false;
            string err = await Data.LoadProfile();
            if (err != "")
            {
                SetMessage("프로필을 불러오지 못했어요 (" + err + "). 잠시 뒤 다시 해 주세요.", true);
                _screen = Screen.Login;
                return;
            }
            await Data.LoadStats();
            if (!Data.HasProfile)
            {
                _nickname = "";
                _color = UnityEngine.Random.Range(0, Appearance.BodyColors.Length);
                _hat = 0;
                _screen = Screen.Profile;
                return;
            }
            _nickname = Data.Nickname;
            _color = Data.Color;
            _hat = Data.Hat;
            _screen = Screen.Menu;
        }

        async Task SaveProfile()
        {
            await Run("저장 중…", async () =>
            {
                string err = await Data.SaveProfile(_nickname, _color, _hat);
                if (err == "bad_nickname")
                {
                    SetMessage("닉네임은 2~16자, 한글·영문·숫자·_ 만 쓸 수 있어요", true);
                    return;
                }
                if (err != "")
                {
                    SetMessage("저장하지 못했어요 (" + err + ")", true);
                    return;
                }
                _screen = Screen.Menu;
                SetMessage("저장했어요", false);
            });
        }

        void SignOut()
        {
            Auth.SignOut();
            Data.Clear();
            _email = _password = "";
            _screen = Screen.Login;
            SetMessage("로그아웃했어요", false);
        }

        async void JoinOnline()
        {
            if (_offline || !Auth.IsConfigured)
            {
                Join(false, "dev-guest");
                return;
            }
            await Run("접속 준비 중…", async () =>
            {
                string token = await Auth.GetValidIdToken();
                if (token == "")
                {
                    SignOut();
                    SetMessage("로그인이 만료되었어요. 다시 로그인해 주세요.", true);
                    return;
                }
                Join(false, token);
            });
        }

        void Join(bool offline, string token, string bot = "")
        {
            string nick = GameServer.SanitizeNickname(_nickname);
            if (nick == "")
            {
                SetMessage("닉네임은 2~16자, 한글·영문·숫자·_ 만 쓸 수 있어요", true);
                return;
            }
            _message = "";
            _client = new GameObject("GameClient").AddComponent<GameClient>();
            _client.Url = _url.Trim();
            _client.Nickname = nick;
            _client.Token = token;
            _client.ColorIndex = _color;
            _client.HatIndex = _hat;
            _client.Offline = offline;
            _client.BotMode = bot;
        }

        async void BackToMenu()
        {
            if (_client != null)
            {
                _client.Leave();
                string status = _client.Status;
                string reason = _client.RejectReason;
                Destroy(_client.gameObject);
                _client = null;
                SetMessage(RejectText(reason, status), reason != "");
            }
            if (_sandbox != null)
            {
                foreach (GameObject go in FindObjectsByType<GameObject>(FindObjectsSortMode.None))
                {
                    if (go.transform.parent == null && go != gameObject) Destroy(go);
                }
                _sandbox = null;
            }
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            // 게임이 장면 카메라를 지웠으므로 메뉴 배경용 카메라를 다시 만든다
            if (Camera.main == null)
            {
                var cam = new GameObject("Main Camera").AddComponent<Camera>();
                cam.tag = "MainCamera";
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.38f, 0.62f, 0.98f);
            }
            if (!_offline && Auth.IsSignedIn) await Data.LoadStats(); // 방금 플레이한 기록 반영
        }

        static string RejectText(string reason, string status)
        {
            switch (reason)
            {
                case "": return status;
                case "logged_in_elsewhere": return "다른 기기에서 같은 계정으로 접속해서 나왔어요.";
                case "auth_failed": return "로그인 확인에 실패했어요. 다시 로그인해 주세요.";
                case "room_full": return "광장이 꽉 찼어요. 잠시 뒤 다시 해 주세요.";
                case "version_mismatch": return "게임 버전이 서버와 달라요. 새로고침해 주세요.";
                case "bad_nickname": return "닉네임을 쓸 수 없어요.";
                default: return "서버가 접속을 거절했어요: " + reason;
            }
        }

        // ------------------------------------------------------------------ 화면

        void Update()
        {
            _fpsFrames++;
            _fpsTimer += Time.unscaledDeltaTime;
            if (_fpsTimer >= 0.5f)
            {
                _fps = _fpsFrames / _fpsTimer;
                _fpsFrames = 0;
                _fpsTimer = 0f;
            }
            if (_server != null && Time.frameCount % 600 == 0) Debug.Log("[SERVER] " + _server.Report());
            // 서버가 거절했거나 내보냈으면 (다른 기기 접속 등) 이유를 들고 메뉴로
            if (_client != null && _client.RejectReason != "") BackToMenu();
        }

        void OnGUI()
        {
            if (_server != null) return;
            float s = Mathf.Max(1f, UnityEngine.Screen.height / 720f);
            if (_client != null || _sandbox != null)
            {
                DrawInGame(s);
                return;
            }
            float w = Mathf.Min(600 * s, UnityEngine.Screen.width - 40 * s);
            float x = (UnityEngine.Screen.width - w) * 0.5f;
            float y = UnityEngine.Screen.height * 0.08f;
            GUI.color = new Color(0.1f, 0.12f, 0.25f, 0.65f);
            GUI.DrawTexture(new Rect(x - 20 * s, y - 20 * s, w + 40 * s, UnityEngine.Screen.height * 0.84f + 40 * s), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(x, y, w, 56 * s), "3D PARTY WORLD (Unity)", UiStyle.Label(Mathf.RoundToInt(32 * s), Color.white, TextAnchor.MiddleCenter));
            y += 66 * s;
            GUI.enabled = !_busy;
            switch (_screen)
            {
                case Screen.Loading: break;
                case Screen.Login: y = DrawLogin(x, y, w, s); break;
                case Screen.Profile: y = DrawProfile(x, y, w, s); break;
                case Screen.Menu: y = DrawMenu(x, y, w, s); break;
                case Screen.LinkEmail: y = DrawLinkEmail(x, y, w, s); break;
            }
            GUI.enabled = true;
            if (_message != "")
            {
                Color c = _messageIsError ? new Color(1f, 0.7f, 0.6f) : new Color(0.85f, 0.95f, 1f);
                var style = UiStyle.Label(Mathf.RoundToInt(18 * s), c, TextAnchor.UpperCenter);
                style.wordWrap = true;
                GUI.Label(new Rect(x, y + 6 * s, w, 70 * s), _message, style);
            }
        }

        float Field(string label, ref string value, float x, float y, float w, float s, bool password = false)
        {
            GUI.Label(new Rect(x, y, w, 28 * s), label, UiStyle.Label(Mathf.RoundToInt(18 * s), Color.white));
            y += 28 * s;
            var r = new Rect(x, y, w, 42 * s);
            GUIStyle st = UiStyle.TextField(Mathf.RoundToInt(20 * s));
            value = password ? GUI.PasswordField(r, value, '●', 128, st) : GUI.TextField(r, value, 254, st);
            return y + 50 * s;
        }

        static bool Button(Rect r, string text, float s, int size = 22) => GUI.Button(r, text, UiStyle.Button(Mathf.RoundToInt(size * s)));

        float DrawLogin(float x, float y, float w, float s)
        {
            y = Field("이메일", ref _email, x, y, w, s);
            y = Field("비밀번호 (6자 이상)", ref _password, x, y, w, s, true);
            float half = (w - 10 * s) * 0.5f;
            if (Button(new Rect(x, y, half, 50 * s), "로그인", s)) _ = Login(() => Auth.SignInEmail(_email, _password));
            if (Button(new Rect(x + half + 10 * s, y, half, 50 * s), "가입하기", s)) _ = Login(() => Auth.SignUpEmail(_email, _password));
            y += 58 * s;
            if (Button(new Rect(x, y, w, 40 * s), "비밀번호를 잊었어요 (재설정 메일)", s, 17))
            {
                _ = Run("메일 보내는 중…", async () =>
                {
                    AuthResult r = await Auth.SendPasswordReset(_email);
                    SetMessage(r.Ok ? "비밀번호 재설정 메일을 보냈어요. 메일함을 확인해 주세요." : r.Error, !r.Ok);
                });
            }
            y += 56 * s;
            if (Button(new Rect(x, y, w, 52 * s), "게스트로 시작", s)) _ = Login(Auth.SignInAnonymous);
            y += 60 * s;
            if (WebGoogleAuth.IsSupported)
            {
                if (Button(new Rect(x, y, w, 52 * s), "Google로 로그인", s)) _ = Login(() => WebGoogleAuth.SignIn(Auth));
                y += 60 * s;
            }
            if (Button(new Rect(x, y, w, 42 * s), "로그인 없이 혼자 놀기", s, 18))
            {
                _offline = true;
                if (GameServer.SanitizeNickname(_nickname) == "") _nickname = "플레이어" + UnityEngine.Random.Range(1000, 9999);
                _screen = Screen.Menu;
                _message = "";
            }
            return y + 46 * s;
        }

        float DrawProfile(float x, float y, float w, float s)
        {
            GUI.Label(new Rect(x, y, w, 30 * s), Data.HasProfile ? "프로필 고치기" : "처음 오셨네요! 프로필을 만들어 주세요",
                UiStyle.Label(Mathf.RoundToInt(20 * s), new Color(1f, 0.9f, 0.6f), TextAnchor.MiddleCenter));
            y += 40 * s;
            y = Field("닉네임 (2~16자, 한글·영문·숫자·_)", ref _nickname, x, y, w, s);
            y = Picker("몸 색", Appearance.ColorNames, ref _color, x, y, w, s, Appearance.BodyColors[_color]);
            y = Picker("모자 (모양은 다음 단계에서 보여요)", Appearance.HatNames, ref _hat, x, y, w, s, null);
            float half = (w - 10 * s) * 0.5f;
            if (Data.HasProfile && Button(new Rect(x, y, half, 50 * s), "취소", s))
            {
                _nickname = Data.Nickname;
                _color = Data.Color;
                _hat = Data.Hat;
                _screen = Screen.Menu;
            }
            Rect save = Data.HasProfile ? new Rect(x + half + 10 * s, y, half, 50 * s) : new Rect(x, y, w, 50 * s);
            if (Button(save, "저장", s)) _ = SaveProfile();
            return y + 58 * s;
        }

        float Picker(string label, string[] names, ref int index, float x, float y, float w, float s, Color? swatch)
        {
            GUI.Label(new Rect(x, y, w, 28 * s), label, UiStyle.Label(Mathf.RoundToInt(18 * s), Color.white));
            y += 30 * s;
            if (Button(new Rect(x, y, 56 * s, 44 * s), "◀", s)) index = (index + names.Length - 1) % names.Length;
            if (Button(new Rect(x + w - 56 * s, y, 56 * s, 44 * s), "▶", s)) index = (index + 1) % names.Length;
            if (swatch.HasValue)
            {
                GUI.color = swatch.Value;
                GUI.DrawTexture(new Rect(x + 70 * s, y + 6 * s, 32 * s, 32 * s), Texture2D.whiteTexture);
                GUI.color = Color.white;
            }
            GUI.Label(new Rect(x + 60 * s, y, w - 120 * s, 44 * s), names[index], UiStyle.Label(Mathf.RoundToInt(22 * s), Color.white, TextAnchor.MiddleCenter));
            return y + 54 * s;
        }

        float DrawMenu(float x, float y, float w, float s)
        {
            GUIStyle info = UiStyle.Label(Mathf.RoundToInt(18 * s), new Color(0.9f, 0.95f, 1f), TextAnchor.MiddleCenter);
            if (!_offline && Auth.IsSignedIn)
            {
                long xp = Data.Xp;
                GUI.Label(new Rect(x, y, w, 28 * s), $"{_nickname}  ·  {Auth.DisplayAccount}", info);
                y += 28 * s;
                GUI.Label(new Rect(x, y, w, 28 * s),
                    $"Lv {Progression.LevelForXp(xp)}  (경험치 {xp})  ·  접속 {Data.Sessions}번  ·  광장에서 {Data.PlaySeconds / 60}분", info);
                y += 36 * s;
            }
            else
            {
                y = Field("닉네임", ref _nickname, x, y, w, s);
            }
            y = Field("서버 주소", ref _url, x, y, w, s);
            if (Button(new Rect(x, y, w, 56 * s), "광장 입장 (온라인)", s, 24)) JoinOnline();
            y += 64 * s;
            float half = (w - 10 * s) * 0.5f;
            if (Button(new Rect(x, y, half, 48 * s), "혼자 광장", s, 20)) Join(true, "");
            if (Button(new Rect(x + half + 10 * s, y, half, 48 * s), "이동 시험장", s, 20))
            {
                _sandbox = new GameObject("MovementSandbox").AddComponent<MovementSandbox>();
                _sandbox.ShowHud = false;
                _message = "";
            }
            y += 56 * s;
            if (!Auth.IsConfigured) return y;
            if (_offline)
            {
                if (Button(new Rect(x, y, w, 44 * s), "로그인하기", s, 20))
                {
                    _screen = Screen.Login;
                    _message = "";
                }
                return y + 52 * s;
            }
            float third = (w - 20 * s) / 3f;
            if (Button(new Rect(x, y, third, 44 * s), "프로필", s, 18))
            {
                _screen = Screen.Profile;
                _message = "";
            }
            if (Auth.IsAnonymous && Button(new Rect(x + third + 10 * s, y, third, 44 * s), "계정 저장", s, 18))
            {
                _screen = Screen.LinkEmail;
                SetMessage("게스트 기록을 이메일 계정에 옮겨 둬요 (다른 기기에서도 이어서)", false);
            }
            if (Button(new Rect(x + 2 * (third + 10 * s), y, third, 44 * s), "로그아웃", s, 18)) SignOut();
            return y + 52 * s;
        }

        float DrawLinkEmail(float x, float y, float w, float s)
        {
            y = Field("이메일", ref _email, x, y, w, s);
            y = Field("비밀번호 (6자 이상)", ref _password, x, y, w, s, true);
            float half = (w - 10 * s) * 0.5f;
            if (Button(new Rect(x, y, half, 50 * s), "취소", s))
            {
                _screen = Screen.Menu;
                _message = "";
            }
            if (Button(new Rect(x + half + 10 * s, y, half, 50 * s), "이메일 연결", s))
            {
                _ = Run("연결 중…", async () =>
                {
                    AuthResult r = await Auth.LinkEmail(_email, _password);
                    if (!r.Ok)
                    {
                        SetMessage(r.Error, true);
                        return;
                    }
                    _password = "";
                    _screen = Screen.Menu;
                    SetMessage("이메일 계정으로 저장했어요. 이제 이 이메일로 로그인할 수 있어요.", false);
                });
            }
            y += 58 * s;
            if (WebGoogleAuth.IsSupported && Button(new Rect(x, y, w, 48 * s), "Google 계정에 연결", s, 20))
            {
                _ = Login(() => WebGoogleAuth.SignIn(Auth));
            }
            return y + 56 * s;
        }

        void DrawInGame(float s)
        {
            string info = _client != null
                ? $"{_client.Status}   인원 {(_client.Welcomed ? _client.Remotes.Count + 1 : 0)}   FPS {_fps:0}"
                : $"이동 시험장   FPS {_fps:0}";
            GUI.Label(new Rect(12 * s, 8 * s, UnityEngine.Screen.width - 160 * s, 34 * s), info, UiStyle.Label(Mathf.RoundToInt(20 * s), Color.white));
            if (Button(new Rect(UnityEngine.Screen.width - 120 * s, 8 * s, 108 * s, 40 * s), "메뉴", s, 20)) BackToMenu();
            if (_client != null && _client.Welcomed && !TouchControls.IsTouchActive)
            {
                GUI.Label(new Rect(12 * s, UnityEngine.Screen.height - 36 * s, UnityEngine.Screen.width, 30 * s),
                    "WASD 이동 · Space 점프 · Shift 걷기 · 마우스 클릭 후 시점 회전 · 1~4 감정표현 · Esc 마우스 풀기",
                    UiStyle.Label(Mathf.RoundToInt(16 * s), new Color(1, 1, 1, 0.8f)));
            }
        }

        // ------------------------------------------------------------------ 명령줄

        static bool HasArg(string name) => Array.IndexOf(Environment.GetCommandLineArgs(), name) >= 0;

        /// <summary>--name=value 또는 --name value</summary>
        static string ArgValue(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith(name + "=", StringComparison.Ordinal)) return args[i].Substring(name.Length + 1);
                if (args[i] == name && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) return args[i + 1];
            }
            return null;
        }
    }
}
