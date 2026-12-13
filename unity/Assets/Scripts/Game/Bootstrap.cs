using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using PartyWorld.Auth;
using PartyWorld.Net;
using PartyWorld.Sandbox;
using PartyWorld.Sound;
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
        string _roomCode = "";
        string _inviteNote = ""; // 초대 링크(?room=코드)로 들어왔을 때 안내
        readonly GameHud _hud = new GameHud();
        readonly ServerWake _wake = new ServerWake();
        GameAudio _audio;
        bool _soundOpen; // 소리 설정 창
        readonly List<System.Diagnostics.Process> _localServers = new List<System.Diagnostics.Process>();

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
#if UNITY_WEBGL && !UNITY_EDITOR
            // 브라우저가 Esc로 마우스를 풀면 게임도 풀린 것으로 본다 (기본값이면 다음 클릭이 버튼 대신 다시 잠그기가 된다)
            WebGLInput.stickyCursorLock = false;
#endif
            GraphicsTuning.Init();
            if (!Application.isBatchMode) _audio = gameObject.AddComponent<GameAudio>();
            _url = ArgValue("--connect") ?? DefaultUrl();
            _ = _wake.Ensure(_url); // 로그인하는 동안 잠든 서버를 미리 깨운다
            string invited = GameHud.InvitedRoom();
            if (invited != "")
            {
                _roomCode = invited;
                _inviteNote = $"초대받은 방: {invited} → \"방 입장\"을 눌러 주세요";
            }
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
            _server.ModeId = ArgValue("--mode") ?? "lobby";
            _server.ModeCfg = ModeArgs(_server.ModeId);
            if (ArgValue("--port") == null && Modes.ModeRegistry.Has(_server.ModeId)) _server.Port = Modes.ModeRegistry.Modes[_server.ModeId].Port;
            if (ArgValue("--max-players") == null && Modes.ModeRegistry.Has(_server.ModeId)) _server.MaxPlayers = Modes.ModeRegistry.Modes[_server.ModeId].MaxPlayers;
            _server.ServiceAccountPath = ArgValue("--service-account") ?? Environment.GetEnvironmentVariable("GOOGLE_APPLICATION_CREDENTIALS") ?? "";
            if (!_server.StartServer()) Application.Quit(1);
        }

        /// <summary>미니게임에 사람이 모자라면 봇으로 이만큼 채운다</summary>
        const int DefaultFill = 4;

        /// <summary>
        /// 모드 인자: --min-players --wait --countdown --round --results (초, 테스트용 단축)
        /// --bots=4 (사람이 모자라면 봇으로 채울 전체 인원, 0 = 봇 없음)
        /// --lobby=:7777 (결과 후 돌아갈 로비, 미니게임 기본값 :7777) --routes=all 또는 obstacle_race=:7781,survival=:7782 (로비 포털)
        /// </summary>
        static Modes.ModeConfig ModeArgs(string modeId)
        {
            var c = new Modes.ModeConfig();
            if (int.TryParse(ArgValue("--min-players"), out int mp)) c.MinPlayers = Mathf.Clamp(mp, 1, 64);
            if (float.TryParse(ArgValue("--wait"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float w)) c.WaitSec = w;
            if (float.TryParse(ArgValue("--countdown"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float cd)) c.CountdownSec = cd;
            if (float.TryParse(ArgValue("--round"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float r)) c.RoundSec = r;
            if (float.TryParse(ArgValue("--results"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float rs)) c.ResultsSec = rs;
            c.FillTo = int.TryParse(ArgValue("--bots"), out int fill) ? Mathf.Clamp(fill, 0, 8) : modeId == "lobby" ? 0 : DefaultFill;
            c.Lobby = ArgValue("--lobby") ?? (modeId == "lobby" ? "" : ":" + Net.NetConfig.DefaultPort);
            if (c.Lobby == "none") c.Lobby = "";
            string routes = ArgValue("--routes") ?? "";
            if (routes == "all") c.Routes = Modes.ModeRegistry.DefaultRoutes();
            else if (routes == "gateway")
            {
                // 게이트웨이 뒤: 같은 공개 주소의 경로로 안내 (방이면 "/r/K7QP/racing")
                string prefix = (ArgValue("--route-prefix") ?? "").TrimEnd('/');
                foreach (string m in Modes.ModeRegistry.Modes.Keys)
                {
                    if (m != "lobby") c.Routes[m] = prefix + "/" + m;
                }
            }
            else
            {
                foreach (string part in routes.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = part.IndexOf('=');
                    if (eq > 0 && Modes.ModeRegistry.Has(part.Substring(0, eq))) c.Routes[part.Substring(0, eq)] = part.Substring(eq + 1);
                }
            }
            return c;
        }

        /// <summary>https 웹 페이지는 클라우드 서버, http 웹 페이지(집 안 LAN)는 페이지를 연 주소의 7777 포트, 그 밖은 내 PC</summary>
        static string DefaultUrl()
        {
            string page = Application.absoluteURL;
            if (!string.IsNullOrEmpty(page) && Uri.TryCreate(page, UriKind.Absolute, out Uri u) && (u.Scheme == "http" || u.Scheme == "https"))
            {
                // https 페이지는 ws:// 로 접속할 수 없어서 LAN 서버를 쓸 수 없다 → 클라우드 게이트웨이
                if (u.Scheme == "https") return Net.NetConfig.CloudUrl;
                return "ws://" + u.Host + ":" + Net.NetConfig.DefaultPort + "/";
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
                _color = Appearance.RandomFreeColor();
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

        /// <summary>kind: "quick" 빠른 매칭 / "create" 방 만들기 / "room" 방 코드 입장</summary>
        async void JoinOnline(string kind = "quick")
        {
            await Run(kind == "create" ? "방 만드는 중…" : "접속 준비 중…", async () =>
            {
                string url = _url.Trim();
                // 서버가 잠들어 있으면 방 확인·만들기가 실패하므로 켜질 때까지 기다린다 (남은 안내는 메뉴 아래 줄에 나온다)
                bool awake = await _wake.Ensure(url);
                if (this == null) return;
                if (!awake)
                {
                    SetMessage("서버가 응답하지 않아요. 잠시 뒤 다시 해 주세요", true);
                    return;
                }
                GatewayApi.Answer a = kind == "create" ? await GatewayApi.CreateRoom(url, new System.Random())
                    : kind == "room" ? await GatewayApi.CheckRoom(url, _roomCode)
                    : await GatewayApi.QuickMatch(url);
                if (this == null) return;
                if (a.Error != "")
                {
                    SetMessage(a.Error, true);
                    return;
                }
                if (_offline || !Auth.IsConfigured)
                {
                    Join(false, "dev-guest", "", a.Url);
                    return;
                }
                string token = await Auth.GetValidIdToken();
                if (this == null) return;
                if (token == "")
                {
                    SignOut();
                    SetMessage("로그인이 만료되었어요. 다시 로그인해 주세요.", true);
                    return;
                }
                Join(false, token, "", a.Url);
            });
        }

        void Join(bool offline, string token, string bot = "", string url = null, string offlineMode = "lobby")
        {
            string nick = GameServer.SanitizeNickname(_nickname);
            if (nick == "")
            {
                SetMessage("닉네임은 2~16자, 한글·영문·숫자·_ 만 쓸 수 있어요", true);
                return;
            }
            _message = "";
            _client = new GameObject("GameClient").AddComponent<GameClient>();
            _client.Url = url ?? _url.Trim();
            _client.Nickname = nick;
            _client.Token = token;
            _client.ColorIndex = _color;
            _client.HatIndex = _hat;
            _client.Offline = offline;
            _client.BotMode = bot;
            _client.OfflineModeId = offlineMode;
            _client.TransferRequested += (newUrl, target) => _ = Transfer(newUrl, bot);
            // 오프라인 연습: 광장의 미니게임 문·라운드 끝 → 새 오프라인 클라이언트로 그 모드를 연다
            _client.OfflineTransferRequested += mode =>
            {
                if (_client == null) return;
                string tk = _client.Token;
                Destroy(_client.gameObject);
                _client = null;
                Join(true, tk, bot, null, mode);
            };
        }

        /// <summary>로비 포털·라운드 종료로 다른 서버에 옮겨 감: 같은 닉네임·계정으로 새 주소에 접속</summary>
        async Task Transfer(string url, string bot)
        {
            if (_client == null) return;
            string token = _client.Token;
            Destroy(_client.gameObject);
            _client = null;
            if (token != "dev-guest" && !token.StartsWith("dev:"))
            {
                token = await Auth.GetValidIdToken();
                if (this == null) return;
                if (token == "")
                {
                    SetMessage("로그인이 만료되었어요. 다시 로그인해 주세요.", true);
                    return;
                }
            }
            Join(false, token, bot, url);
        }

        /// <summary>
        /// 내 PC로 서버 열기 (Godot "내 PC로 서버 열기" 이식, PC 빌드 전용): 이 게임 파일을 서버로 6개(광장 + 미니게임 5개) 띄우고 접속한다.
        /// 같은 와이파이 친구는 서버 주소에 이 PC 주소를 넣고 들어온다. 로그인 확인은 하지 않는다(dev), 기록은 남지 않는다.
        /// </summary>
        async void HostLocal()
        {
            if (Application.isEditor)
            {
                SetMessage("에디터에서는 쓸 수 없어요. PC 빌드에서 눌러 주세요.", true);
                return;
            }
            if (_localServers.Count == 0)
            {
                string exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                foreach (string mode in Modes.ModeRegistry.Modes.Keys)
                {
                    string args = $"-batchmode -nographics --server --auth=dev --mode={mode}" + (mode == "lobby" ? " --routes=all" : "");
                    try
                    {
                        _localServers.Add(System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true }));
                    }
                    catch (Exception ex)
                    {
                        SetMessage("서버를 켜지 못했어요: " + ex.Message, true);
                        StopLocalServers();
                        return;
                    }
                }
                Debug.Log($"[MAIN] spawned {_localServers.Count} local servers");
            }
            _url = "ws://127.0.0.1:" + Net.NetConfig.DefaultPort + "/";
            string lan = LanAddress();
            await Run("내 PC 서버를 켜는 중…", async () =>
            {
                await Task.Delay(2500); // 서버가 포트를 여는 시간
                string token = !_offline && Auth.IsSignedIn ? await Auth.GetValidIdToken() : "";
                Join(false, token != "" ? token : "dev-guest");
            });
            if (lan != "") _hud.Toast($"친구는 서버 주소에 ws://{lan}:{Net.NetConfig.DefaultPort}/ 를 넣고 \"빠른 매칭\"을 눌러요", 10f);
        }

        /// <summary>이 PC의 같은 와이파이 주소 (없으면 "")</summary>
        static string LanAddress()
        {
            try
            {
                using (var sock = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Dgram, 0))
                {
                    sock.Connect("8.8.8.8", 65530); // 실제로 보내지는 않음: 나가는 길의 내 주소만 알아낸다
                    return (sock.LocalEndPoint as System.Net.IPEndPoint)?.Address.ToString() ?? "";
                }
            }
            catch
            {
                return "";
            }
        }

        void StopLocalServers()
        {
            foreach (System.Diagnostics.Process p in _localServers)
            {
                try
                {
                    if (!p.HasExited) p.Kill();
                }
                catch (Exception) { }
            }
            _localServers.Clear();
        }

        void OnApplicationQuit() => StopLocalServers();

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
            TextInput.EndFrame();
            if (_audio != null) _audio.Follow(_client);
            _fpsFrames++;
            _fpsTimer += Time.unscaledDeltaTime;
            if (_fpsTimer >= 0.5f)
            {
                _fps = _fpsFrames / _fpsTimer;
                if (_client != null && _client.LocalBody != null) GraphicsTuning.Watch(_fps, _fpsTimer);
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
            float s = UiStyle.MenuScale;
            if (_client != null || _sandbox != null)
            {
                DrawInGame(UiStyle.HudScale);
                return;
            }
            PartyWorld.UI.MenuBackdrop.Draw(s);
            float w = Mathf.Min(600 * s, UnityEngine.Screen.width - 40 * s);
            float x = (UnityEngine.Screen.width - w) * 0.5f;
            float y = UnityEngine.Screen.height * 0.08f;
            UiStyle.Panel(new Rect(x - 24 * s, y - 20 * s, w + 48 * s, UnityEngine.Screen.height * 0.84f + 40 * s), UiStyle.PanelColor);
            UiStyle.Text(new Rect(x, y - 4 * s, w, 56 * s), "3D PARTY WORLD", Mathf.RoundToInt(38 * s), new Color(1f, 0.86f, 0.45f), TextAnchor.MiddleCenter);
            y += 50 * s;
            GUI.Label(new Rect(x, y, w, 24 * s), "친구들과 함께하는 하늘 위 파티 게임", UiStyle.Label(Mathf.RoundToInt(17 * s), new Color(1f, 0.85f, 0.92f), TextAnchor.MiddleCenter));
            // 업데이트가 실제로 반영됐는지 확인하는 빌드 버전 (패널 오른쪽 아래)
            GUI.Label(new Rect(x, y - 70 * s + UnityEngine.Screen.height * 0.84f + 18 * s, w + 14 * s, 20 * s), "버전 " + BuildInfo.Version,
                UiStyle.Label(Mathf.RoundToInt(13 * s), new Color(1, 1, 1, 0.55f), TextAnchor.LowerRight));
            // 서버 상태는 패널 맨 아래 안쪽 (켜지는 동안 고장으로 보이지 않게)
            GUI.Label(new Rect(x, y - 50 * s + UnityEngine.Screen.height * 0.84f - 18 * s, w, 30 * s), _wake.Label(),
                UiStyle.Label(Mathf.RoundToInt(18 * s), _wake.Status == ServerWake.State.Ready ? new Color(0.8f, 1f, 0.8f) : new Color(1f, 0.95f, 0.7f), TextAnchor.MiddleCenter));
            y += 30 * s;
            if (Button(new Rect(UnityEngine.Screen.width - 96 * s, 3 * s, 88 * s, 32 * s), "소리", s, 17)) _soundOpen = !_soundOpen;
            GUI.enabled = !_busy;
            // 웹의 입력 칸은 캔버스 위에 떠 있어서 창을 겹쳐 그릴 수 없다 → 화면 내용을 바꿔 그린다
            if (_soundOpen) y = DrawSound(x, y, w, s);
            else switch (_screen)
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
                var style = new GUIStyle(UiStyle.Label(Mathf.RoundToInt(18 * s), c, TextAnchor.UpperCenter)) { wordWrap = true };
                GUI.Label(new Rect(x, y + 6 * s, w, 70 * s), _message, style);
            }
        }

        float Field(string label, ref string value, float x, float y, float w, float s, TextInput.Kind kind = TextInput.Kind.Text)
        {
            GUI.Label(new Rect(x, y, w, 28 * s), label, UiStyle.Label(Mathf.RoundToInt(18 * s), Color.white));
            y += 28 * s;
            var r = new Rect(x, y, w, 42 * s);
            int max = kind == TextInput.Kind.Password ? 128 : 254;
            value = TextInput.Field(_screen + label, r, value, max, Mathf.RoundToInt(20 * s), kind);
            return y + 50 * s;
        }

        static bool Button(Rect r, string text, float s, int size = 22, bool primary = false)
        {
            bool pressed = GUI.Button(r, text, UiStyle.Button(Mathf.RoundToInt(size * s), primary));
            if (pressed) GameAudio.Play(Sfx.Click);
            return pressed;
        }

        /// <summary>소리 설정: 배경음악·효과음 크기 (0~10, 이 기기에 저장)</summary>
        float DrawSound(float x, float y, float w, float s)
        {
            int music = VolumeRow("배경음악", GameAudio.MusicVolume, x, y, w, s);
            y += 84 * s;
            int sfx = VolumeRow("효과음", GameAudio.SfxVolume, x, y, w, s);
            y += 84 * s;
            if (music != GameAudio.MusicVolume || sfx != GameAudio.SfxVolume) GameAudio.SetVolume(music, sfx);
            if (Button(new Rect(x, y, w, 50 * s), "닫기", s)) _soundOpen = false;
            return y + 58 * s;
        }

        static int VolumeRow(string label, int value, float x, float y, float w, float s)
        {
            GUI.Label(new Rect(x, y, w, 28 * s), $"{label}  {(value == 0 ? "끔" : value.ToString())}", UiStyle.Label(Mathf.RoundToInt(18 * s), Color.white));
            y += 30 * s;
            float side = 56 * s, gap = 10 * s, h = 44 * s;
            if (Button(new Rect(x, y, side, h), "－", s)) value--;
            if (Button(new Rect(x + w - side, y, side, h), "＋", s)) value++;
            float barW = w - 2 * (side + gap), cell = barW / GameAudio.MaxVolume;
            for (int i = 0; i < GameAudio.MaxVolume; i++)
            {
                GUI.color = i < value ? new Color(1f, 0.55f, 0.72f) : new Color(1f, 1f, 1f, 0.2f);
                GUI.DrawTexture(new Rect(x + side + gap + i * cell + 2 * s, y + 8 * s, cell - 4 * s, h - 16 * s), Texture2D.whiteTexture);
            }
            GUI.color = Color.white;
            return Mathf.Clamp(value, 0, GameAudio.MaxVolume);
        }

        float DrawLogin(float x, float y, float w, float s)
        {
            y = Field("이메일", ref _email, x, y, w, s, TextInput.Kind.Email);
            y = Field("비밀번호 (6자 이상)", ref _password, x, y, w, s, TextInput.Kind.Password);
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
            if (Button(new Rect(x, y, w, 52 * s), "게스트로 시작", s, 22, true)) _ = Login(Auth.SignInAnonymous);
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
            y = Picker("몸 색", Appearance.ColorNames, ref _color, x, y, w, s, Appearance.BodyColors[_color], Appearance.ColorLevel(_color));
            y = Picker("모자", Appearance.HatNames, ref _hat, x, y, w, s, null, Appearance.HatLevel(_hat));
            float half = (w - 10 * s) * 0.5f;
            if (Data.HasProfile && Button(new Rect(x, y, half, 50 * s), "취소", s))
            {
                _nickname = Data.Nickname;
                _color = Data.Color;
                _hat = Data.Hat;
                _screen = Screen.Menu;
            }
            Rect save = Data.HasProfile ? new Rect(x + half + 10 * s, y, half, 50 * s) : new Rect(x, y, w, 50 * s);
            int need = Mathf.Max(Appearance.ColorLevel(_color), Appearance.HatLevel(_hat));
            if (need > Data.Level) UiStyle.Text(save, $"Lv {need}에 열려요", Mathf.RoundToInt(20 * s), new Color(1f, 0.75f, 0.6f), TextAnchor.MiddleCenter);
            else if (Button(save, "저장", s, 22, true)) _ = SaveProfile();
            return y + 58 * s;
        }

        float Picker(string label, string[] names, ref int index, float x, float y, float w, float s, Color? swatch, int needLevel)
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
            bool locked = needLevel > Data.Level;
            GUI.Label(new Rect(x + 60 * s, y, w - 120 * s, 44 * s), names[index] + (locked ? $"  (Lv {needLevel})" : ""),
                UiStyle.Label(Mathf.RoundToInt(22 * s), locked ? new Color(1f, 0.75f, 0.6f) : Color.white, TextAnchor.MiddleCenter));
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
                    $"Lv {Data.Level}  (경험치 {xp} · {MiniJson.Long(Data.Stats, "matches")}판 · {MiniJson.Long(Data.Stats, "wins")}승)", info);
                y += 32 * s;
                DrawXpBar(xp, x, y, w, s);
                y += 48 * s;
            }
            else
            {
                y = Field("닉네임", ref _nickname, x, y, w, s);
            }
            y = Field("서버 주소", ref _url, x, y, w, s, TextInput.Kind.Url);
            if (Button(new Rect(x, y, w, 56 * s), "빠른 매칭 (공개 광장)", s, 26, true)) JoinOnline("quick");
            y += 64 * s;
            float half = (w - 10 * s) * 0.5f;
            // 친구 방: 코드를 만들어 친구에게 알려 주거나, 받은 코드로 입장 (클라우드 서버에서)
            _roomCode = TextInput.Field("room", new Rect(x, y, half, 48 * s), _roomCode, 8, Mathf.RoundToInt(22 * s), TextInput.Kind.RoomCode, "방 코드");
            float q = (half - 10 * s) * 0.5f;
            if (Button(new Rect(x + half + 10 * s, y, q, 48 * s), "방 입장", s, 20)) JoinOnline("room");
            if (Button(new Rect(x + half + 20 * s + q, y, q, 48 * s), "방 만들기", s, 20)) JoinOnline("create");
            y += 56 * s;
            if (_inviteNote != "")
            {
                GUI.Label(new Rect(x, y - 4 * s, w, 24 * s), _inviteNote, UiStyle.Label(Mathf.RoundToInt(16 * s), new Color(1f, 0.92f, 0.6f), TextAnchor.MiddleCenter));
                y += 24 * s;
            }
            float third = (w - 20 * s) / 3f;
            // 혼자 연습: 광장(미니게임 문으로 각 게임 연습) · 레이스 바로 연습 · 이동 시험장
            if (Button(new Rect(x, y, third, 48 * s), "혼자 광장", s, 20)) Join(true, "");
            if (Button(new Rect(x + third + 10 * s, y, third, 48 * s), "레이스 연습", s, 20)) Join(true, "", "", null, "obstacle_race");
            if (Button(new Rect(x + 2 * (third + 10 * s), y, third, 48 * s), "이동 시험장", s, 20))
            {
                _sandbox = new GameObject("MovementSandbox").AddComponent<MovementSandbox>();
                _sandbox.ShowHud = false;
                _message = "";
            }
            y += 56 * s;
            if (Application.platform != RuntimePlatform.WebGLPlayer && Application.platform != RuntimePlatform.Android
                && Button(new Rect(x, y, w, 44 * s), "내 PC로 서버 열기 (같은 와이파이 친구와)", s, 18))
            {
                HostLocal();
            }
            if (Application.platform != RuntimePlatform.WebGLPlayer && Application.platform != RuntimePlatform.Android) y += 52 * s;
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

        /// <summary>다음 레벨까지의 막대와 다음 보상 안내</summary>
        void DrawXpBar(long xp, float x, float y, float w, float s)
        {
            var bar = new Rect(x, y, w, 12 * s);
            GUI.color = new Color(0.1f, 0.12f, 0.25f, 0.8f);
            GUI.DrawTexture(bar, Texture2D.whiteTexture);
            GUI.color = new Color(1f, 0.8f, 0.35f);
            GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * Progression.Progress(xp), bar.height), Texture2D.whiteTexture);
            GUI.color = Color.white;
            int next = Appearance.NextRewardLevel(Data.Level);
            string text = next > 0
                ? $"Lv {next} 보상: {Appearance.RewardAt(next)}  (경험치 {Progression.XpForLevel(next) - xp} 더)"
                : "보상을 모두 열었어요!";
            GUI.Label(new Rect(x, y + 16 * s, w, 24 * s), text, UiStyle.Label(Mathf.RoundToInt(16 * s), new Color(1f, 0.88f, 0.6f), TextAnchor.MiddleCenter));
        }

        float DrawLinkEmail(float x, float y, float w, float s)
        {
            y = Field("이메일", ref _email, x, y, w, s, TextInput.Kind.Email);
            y = Field("비밀번호 (6자 이상)", ref _password, x, y, w, s, TextInput.Kind.Password);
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

        /// <summary>친구 방이면 "방 K7QP · " (친구에게 알려 줄 코드)</summary>
        string RoomLabel()
        {
            string code = GatewayApi.RoomCodeOf(_client.Url);
            return code != "" ? $"방 {code}  ·  " : "";
        }

        void DrawInGame(float s)
        {
            string info = _client != null
                ? $"{RoomLabel()}{_client.Status}   인원 {(_client.Welcomed ? _client.Remotes.Count + 1 : 0)}   FPS {_fps:0}"
                : $"이동 시험장   FPS {_fps:0}";
            UiStyle.Text(new Rect(12 * s, 8 * s, UnityEngine.Screen.width - 240 * s, 34 * s), info, Mathf.RoundToInt(20 * s), Color.white);
            if (Button(new Rect(UnityEngine.Screen.width - 120 * s, 8 * s, 108 * s, 40 * s), "메뉴", s, 20))
            {
                _soundOpen = false;
                BackToMenu();
                return;
            }
            if (Button(new Rect(UnityEngine.Screen.width - 208 * s, 8 * s, 80 * s, 40 * s), "소리", s, 18)) _soundOpen = !_soundOpen;
            float y = 40 * s;
            if (_client != null)
            {
                y = _hud.DrawInfo(s, _client, y, _fps);
                // 친구 방이면 초대 링크 복사 (?room=코드 링크로 들어오면 바로 그 방 코드가 채워진다)
                string code = _client.Offline ? "" : GatewayApi.RoomCodeOf(_client.Url);
                if (code != "" && Button(new Rect(UnityEngine.Screen.width - 386 * s, 8 * s, 170 * s, 40 * s), "초대 링크 복사", s, 18))
                {
                    string link = GameHud.InviteLink(code);
                    Clipboard.Copy(link);
                    _hud.Toast("복사했어요! 친구에게 보내 주세요\n" + link);
                }
                DrawModeHud(s, y);
            }
            if (_client != null && _client.Welcomed && !TouchControls.IsTouchActive)
            {
                UiStyle.Text(new Rect(12 * s, UnityEngine.Screen.height - 38 * s, UnityEngine.Screen.width, 30 * s),
                    $"WASD 이동 · Space 점프{(_client.CanShove ? " · E 밀치기" : "")} · 1~4 감정표현 · 클릭: 시점 회전 · Esc: 마우스 풀기",
                    Mathf.RoundToInt(17 * s), new Color(1, 1, 1, 0.92f));
            }
            if (_client != null) _hud.DrawOverlays(s, _client);
            if (_soundOpen)
            {
                float w = Mathf.Min(460 * s, UnityEngine.Screen.width - 60 * s), x = (UnityEngine.Screen.width - w) * 0.5f, top = UnityEngine.Screen.height * 0.5f - 120 * s;
                UiStyle.Panel(new Rect(x - 20 * s, top - 18 * s, w + 40 * s, 254 * s), UiStyle.PanelColor);
                DrawSound(x, top, w, s);
            }
            // 버튼이 쓰지 않은 클릭만 여기까지 온다 → 시점 회전용으로 마우스를 잠근다
            else if (Event.current.type == EventType.MouseDown && !TouchControls.IsTouchActive)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        /// <summary>미니게임 화면: 모드 이름·단계·남은 시간, 순위표, 결과, 가운데 큰 알림</summary>
        void DrawModeHud(float s, float y)
        {
            float sw = UnityEngine.Screen.width, sh = UnityEngine.Screen.height;
            if (_client.Announce != "" && Time.realtimeSinceStartup < _client.AnnounceUntil)
            {
                UiStyle.Text(new Rect(0, sh * 0.2f, sw, 60 * s), _client.Announce, Mathf.RoundToInt(34 * s), new Color(1f, 0.92f, 0.45f), TextAnchor.MiddleCenter);
            }
            Dictionary<string, object> st = _client.ModeState;
            if (st == null || MiniJson.Str(st, "mode") == "lobby") return;
            string phase = MiniJson.Str(st, "phase");
            int left = Mathf.Max(0, Mathf.CeilToInt((MiniJson.Long(st, "phase_end_tick") - _client.LatestTick) / 60f));
            string line;
            switch (phase)
            {
                case "waiting":
                    line = MiniJson.Long(st, "phase_end_tick") > 0 ? $"곧 시작해요 {left}초" : $"참가자를 기다리는 중 (최소 {MiniJson.Long(st, "min_players")}명)";
                    break;
                case "countdown": line = $"출발 준비! {left}"; break;
                case "playing": line = $"남은 시간 {left / 60}:{left % 60:00}"; break;
                case "results": line = $"결과 발표 ({left}초 뒤 이동)"; break;
                default: line = phase; break;
            }
            UiStyle.Text(new Rect(12 * s, y, sw * 0.6f, 36 * s), MiniJson.Str(st, "title") + "  ·  " + line, Mathf.RoundToInt(26 * s), new Color(1f, 0.9f, 0.45f));
            y += 38 * s;
            string ev = MiniJson.Str(MiniJson.Obj(st, "extra"), "event");
            if (ev != "")
            {
                UiStyle.Text(new Rect(12 * s, y, sw * 0.6f, 28 * s), "이벤트: " + ev, Mathf.RoundToInt(19 * s), new Color(0.8f, 0.94f, 1f));
                y += 28 * s;
            }
            if (phase == "waiting" || phase == "countdown") DrawRules(MiniJson.Str(st, "rules"), s, sw, sh);
            if (phase == "playing" && MiniJson.Str(st, "mode") == "coop") DrawCoopProgress(MiniJson.Obj(st, "extra"), s, sw);
            if (st.TryGetValue("board", out object bo) && bo is List<object> board)
            {
                float by = 60 * s, bw = 300 * s, row = 28 * s;
                int mine = MyBoardLine(board);
                if (phase == "playing" && mine >= 0 && board.Count > 1 && MiniJson.Str(st, "mode") != "coop")
                {
                    UiStyle.Text(new Rect(sw - bw - 12 * s, by, bw - 8 * s, 56 * s), $"{mine + 1}위", Mathf.RoundToInt(46 * s), GameHud.MedalColor(mine + 1), TextAnchor.MiddleRight);
                    by += 62 * s;
                }
                if (board.Count > 0) UiStyle.Panel(new Rect(sw - bw - 12 * s, by, bw, Mathf.Min(board.Count, 8) * row + 14 * s), new Color(0.16f, 0.17f, 0.36f, 0.55f));
                by += 7 * s;
                for (int i = 0; i < board.Count && i < 8; i++)
                {
                    GUI.Label(new Rect(sw - bw, by, bw - 20 * s, row), board[i] as string ?? "", UiStyle.Label(Mathf.RoundToInt(18 * s), i == mine ? new Color(1f, 0.86f, 0.45f) : Color.white, TextAnchor.MiddleLeft));
                    by += row;
                }
            }
            if (phase == "results" && st.TryGetValue("results", out object ro) && ro is List<object> results)
            {
                float w = Mathf.Min(520 * s, sw - 40 * s), x = (sw - w) * 0.5f, ry = sh * 0.3f;
                UiStyle.Panel(new Rect(x - 16 * s, ry - 12 * s, w + 32 * s, (results.Count + 1) * 34 * s + 24 * s), UiStyle.PanelColor);
                GUI.Label(new Rect(x, ry, w, 34 * s), "순위", UiStyle.Label(Mathf.RoundToInt(26 * s), new Color(1f, 0.6f, 0.75f), TextAnchor.MiddleCenter));
                foreach (object o in results)
                {
                    if (!(o is Dictionary<string, object> r)) continue;
                    ry += 34 * s;
                    bool me = MiniJson.Long(r, "peer_id") == _client.MyId;
                    bool win = r.TryGetValue("win", out object wv) && wv is bool wb && wb;
                    int rank = (int)MiniJson.Long(r, "rank");
                    // Godot 처럼 1~3위는 메달 색, 나는 분홍
                    string text = $"<color=#{ColorUtility.ToHtmlStringRGB(GameHud.MedalColor(rank))}>{rank}위</color>   {MiniJson.Str(r, "nickname")}{(me ? " (나)" : "")}   {MiniJson.Str(r, "score")} · +{MiniJson.Long(r, "xp")}XP{(win ? "  ★" : "")}";
                    var rs = new GUIStyle(UiStyle.Label(Mathf.RoundToInt(20 * s), me ? new Color(1f, 0.65f, 0.8f) : Color.white, TextAnchor.MiddleCenter)) { richText = true };
                    GUI.Label(new Rect(x, ry, w, 32 * s), text, rs);
                }
            }
        }

        /// <summary>시작 전에 화면 가운데 아래에 놀이 방법을 크게 보여 준다 (문장마다 한 줄)</summary>
        static void DrawRules(string rules, float s, float sw, float sh)
        {
            if (rules == "") return;
            string[] lines = System.Text.RegularExpressions.Regex.Split(rules, @"(?<=\S[.!?])\s+");
            float w = Mathf.Min(760 * s, sw - 40 * s), x = (sw - w) * 0.5f, h = lines.Length * 30 * s, y = sh * 0.6f;
            UiStyle.Panel(new Rect(x - 16 * s, y - 12 * s, w + 32 * s, h + 24 * s), new Color(0.16f, 0.17f, 0.36f, 0.72f));
            foreach (string line in lines)
            {
                GUI.Label(new Rect(x, y, w, 30 * s), line, UiStyle.Label(Mathf.RoundToInt(19 * s), Color.white, TextAnchor.MiddleCenter));
                y += 30 * s;
            }
        }

        /// <summary>순위표에서 내 줄 (없으면 -1). 줄 모양은 "1. 닉네임  점수"</summary>
        int MyBoardLine(List<object> board)
        {
            for (int i = 0; i < board.Count; i++)
                if (board[i] is string t && t.StartsWith($"{i + 1}. {_client.Nickname}  ")) return i;
            return -1;
        }

        /// <summary>협동: 빛나는 발판을 몇 개 밟았고 얼마나 버텼는지 (화면 위 가운데)</summary>
        static void DrawCoopProgress(Dictionary<string, object> extra, float s, float sw)
        {
            int steps = (int)MiniJson.Long(extra, "steps");
            if (steps == 0) return; // 다 깼거나 예전 서버
            int on = 0;
            if (extra.TryGetValue("occupied", out object o) && o is List<object> occ)
            {
                foreach (object v in occ) if (v is bool b && b) on++;
            }
            long need = MiniJson.Long(extra, "required");
            float w = Mathf.Min(320 * s, sw - 40 * s), x = (sw - w) * 0.5f, y = 112 * s;
            string round = steps > 1 ? $"   ({MiniJson.Long(extra, "step") + 1}/{steps})" : "";
            UiStyle.Panel(new Rect(x - 14 * s, y - 6 * s, w + 28 * s, 64 * s), new Color(0.16f, 0.17f, 0.36f, 0.7f));
            GUI.Label(new Rect(x, y, w, 28 * s), $"빛나는 발판 {on}/{need}{round}", UiStyle.Label(Mathf.RoundToInt(20 * s), Color.white, TextAnchor.MiddleCenter));
            GUI.color = new Color(0.1f, 0.12f, 0.25f, 0.8f);
            GUI.DrawTexture(new Rect(x, y + 30 * s, w, 16 * s), Texture2D.whiteTexture);
            GUI.color = on >= need ? new Color(0.45f, 0.95f, 0.5f) : new Color(1f, 0.6f, 0.3f);
            GUI.DrawTexture(new Rect(x + 2 * s, y + 32 * s, (w - 4 * s) * Mathf.Clamp01(MiniJson.Long(extra, "hold") / 100f), 12 * s), Texture2D.whiteTexture);
            GUI.color = Color.white;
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
