using System;
using System.Collections.Generic;
using PartyWorld.CameraRig;
using PartyWorld.Maps;
using PartyWorld.Modes;
using PartyWorld.Net;
using PartyWorld.Player;
using PartyWorld.UI;
using UnityEngine;

namespace PartyWorld.Game
{
    /// <summary>
    /// 게임 클라이언트 (Godot GameClient 이식, 3단계 범위: 광장).
    /// 서버 접속 → hello → welcome을 받으면 맵·내 캐릭터·다른 플레이어를 만들고,
    /// 스냅샷으로 내 캐릭터는 보정하고 다른 플레이어는 보간한다. Offline이면 서버 없이 광장만 걸어 다닌다.
    /// 아직 없는 것: 재접속(6단계), Firebase 로그인(4단계), 미니게임 이동(5단계).
    /// </summary>
    public partial class GameClient : MonoBehaviour
    {
        public string Url = "ws://127.0.0.1:7777/";
        public string Nickname = "Player";
        public string Token = "dev-guest";
        /// <summary>외형 번호 (Auth.Appearance). 서버가 저장된 프로필로 바꿀 수 있다.</summary>
        public int ColorIndex;
        public int HatIndex;
        public bool Offline;
        /// <summary>테스트·부하 확인용 봇 ("walker"). 봇은 카메라·터치·그래픽을 만들지 않는다.</summary>
        public string BotMode = "";
        /// <summary>같은 프로세스에서 서버와 함께 도는 테스트용: 맵을 만들지 않고 서버 맵을 함께 쓴다</summary>
        public bool ShareServerMap;

        public event Action<string> StatusChanged;
        /// <summary>서버·오프라인 호스트의 알림 ("!"로 시작하면 큰 알림). 소리를 내는 데 쓴다.</summary>
        public event Action<string> NoticeShown;

        public int MyId { get; private set; }
        /// <summary>서버 빌드 버전 (welcome 에서, 예전 서버면 "-")</summary>
        public string ServerVersion { get; private set; } = "-";
        public bool Welcomed { get; private set; }
        public string RejectReason { get; private set; } = "";
        public bool Disconnected { get; private set; }
        public int SnapshotsReceived { get; private set; }
        public int EmotesReceived { get; private set; }
        public int LatestTick { get; private set; }
        public float RenderTick => _clock.RenderTick;
        /// <summary>지금 보간 지연 (틱): 인터넷이 들쭉날쭉하면 늘어난다</summary>
        public float InterpDelay => _clock.TargetDelay;
        public string Status { get; private set; } = "";
        public PlayerBody LocalBody { get; private set; }
        public LocalPlayerController Controller { get; private set; }
        public IReadOnlyDictionary<int, RemotePlayer> Remotes => _remotes;
        public readonly HashSet<int> RemoteIdsSeen = new HashSet<int>();
        public readonly List<string> Notices = new List<string>();
        /// <summary>서버 게임 모드의 공개 상태 (mode_state). 화면 HUD가 읽는다.</summary>
        public Dictionary<string, object> ModeState { get; private set; }
        public string MapId { get; private set; } = "";
        public string Announce { get; private set; } = "";
        public float AnnounceUntil { get; private set; }
        public string ModeId { get; private set; } = "";
        /// <summary>서버가 다른 서버로 옮기라고 했을 때의 새 주소 ("" = 없음)</summary>
        public string TransferUrl { get; private set; } = "";
        public string TransferTarget { get; private set; } = "";
        /// <summary>옮겨 갈 때 서버가 "너는 방장"이라고 했는지와 함께 가는 인원 (다음 서버 hello에 실어 보낸다)</summary>
        public bool TransferHost { get; private set; }
        public int TransferPartySize { get; private set; }
        /// <summary>hello에 실어 보낼 방장 표시 (이전 서버에서 방장이었음)</summary>
        public bool PartyHost;
        public int PartySize;

        /// <summary>방장 기능이 켜진 방인지 / 내가 방장인지 (서버 mode_state 기준)</summary>
        public bool PartyRoom => ModeState != null && ModeState.TryGetValue("party", out object p) && p is bool b && b;
        public int HostId => ModeState != null ? (int)Auth.MiniJson.Long(ModeState, "host") : -1;
        public bool IsHost => PartyRoom && Welcomed && HostId == MyId;

        /// <summary>방장: 미니게임을 지금 시작</summary>
        public void RequestHostStart()
        {
            if (!Offline && _ws != null && _ws.IsOpen) _ws.SendText(new ControlMessage { t = "start" }.ToJson());
        }
        /// <summary>옮겨 가야 할 때 (새 주소, 목적 모드). 받는 쪽이 이 클라이언트를 지우고 새로 만든다.</summary>
        public event Action<string, string> TransferRequested;
        /// <summary>오프라인 시작 맵 (테스트·연습용)</summary>
        public string OfflineMapId = "lobby_plaza";
        /// <summary>오프라인 연습 모드 ("lobby" = 혼자 광장, 미니게임 이름 = 바로 그 미니게임 연습)</summary>
        public string OfflineModeId = "lobby";
        /// <summary>오프라인 연습에서 다른 모드로 옮겨 갈 때 (모드 이름). 받는 쪽이 새 오프라인 클라이언트를 만든다.</summary>
        public event Action<string> OfflineTransferRequested;
        OfflineHost _offlineHost;

        readonly Dictionary<int, RemotePlayer> _remotes = new Dictionary<int, RemotePlayer>();
        readonly List<SnapshotEntry> _snap = new List<SnapshotEntry>();
        WsClient _ws;
        GameMap _map;
        ThirdPersonCamera _camera;
        TouchControls _touch;
        PlayerVisual _localVisual;
        readonly PlaybackClock _clock = new PlaybackClock();
        float _serverTickEst => _clock.ServerTick;
        float _lastSnapshotTime;
        Transform _root;

        // 재접속: 서버가 입장 때 준 세션 토큰으로 30초 안에 다시 들어오면 같은 자리를 이어받는다
        public string SessionToken { get; private set; } = "";
        public bool Reconnecting { get; private set; }
        public int Reconnects { get; private set; }
        public int ResumedCount { get; private set; }
        int _attempts;
        float _connectAt = -1f;
        bool _left;
        const int MaxAttemptsLan = 8, MaxAttemptsCloud = 45, MaxAttemptsReconnect = 25;
        bool IsCloud => Url.StartsWith("wss://");
        int MaxAttempts => Reconnecting ? MaxAttemptsReconnect : IsCloud ? MaxAttemptsCloud : MaxAttemptsLan;
        float RetryDelay => Reconnecting ? 1f : IsCloud ? 2f : 0.5f;

        void Start()
        {
            _root = new GameObject(BotMode != "" ? "Client " + Nickname : "Client").transform;
            if (Offline)
            {
                StartOffline();
                return;
            }
            SetStatus("서버에 연결하는 중...");
            Connect();
        }

        void Connect()
        {
            _attempts++;
            _ws?.Close();
            Disconnected = false;
            _ws = WsClient.Create();
            _ws.Connect(Url);
        }

        void ScheduleConnect(float delay)
        {
            _ws?.Close();
            _ws = null;
            _connectAt = Time.realtimeSinceStartup + delay;
        }

        /// <summary>갑작스러운 끊김만 재접속 (거절·추방·스스로 나감·서버 이동은 아님)</summary>
        bool CanReconnect => !Offline && !_left && RejectReason == "" && TransferUrl == "" && SessionToken != "" && (Welcomed || Reconnecting);

        void BeginReconnect(string why, float delay)
        {
            Debug.Log($"[CLIENT {MyId}] connection lost ({why}) — reconnecting");
            Reconnecting = true;
            Reconnects++;
            ResetWorld();
            _attempts = 0;
            SetStatus("연결이 끊겼어요. 다시 접속하는 중...");
            ScheduleConnect(delay);
        }

        /// <summary>화면을 비운다. 다시 입장하면 welcome으로 새로 만든다</summary>
        void ResetWorld()
        {
            Welcomed = false;
            for (int i = _root.childCount - 1; i >= 0; i--) Destroy(_root.GetChild(i).gameObject);
            if (!ShareServerMap) _map = null;
            _remotes.Clear();
            LocalBody = null;
            Controller = null;
            _localVisual = null;
            _camera = null;
            _touch = null;
        }

        /// <summary>테스트용: 나가기 알림 없이 연결을 갑자기 끊고 holdSec 뒤 재접속</summary>
        public void SimulateDrop(float holdSec)
        {
            if (!Welcomed || Offline) return;
            BeginReconnect($"simulated drop {holdSec:0.0}s", holdSec);
        }

        void OnDestroy()
        {
            _ws?.Close();
            if (_root != null) Destroy(_root.gameObject);
            PlayerVisual.HeadScale = 1f; // 방을 나가면 대왕 머리도 끝
        }

        void StartOffline()
        {
            string mode = ModeRegistry.Has(OfflineModeId) ? OfflineModeId : "lobby";
            ModeId = mode;
            LoadMap(mode == "lobby" ? OfflineMapId : ModeRegistry.Modes[mode].MapId);
            Welcomed = true;
            MyId = 1; // Godot OfflineHost 와 같은 번호 (결과표에서 "나"를 찾는 데 쓴다)
            SpawnLocal(_map.GetSpawnPoint(0));
            SetStatus(_map.DisplayName + " (오프라인)");
            // 모드 규칙을 로컬로 실행 (광장의 미니게임 문, 미니게임 연습). 봇·테스트 맵은 걷기만.
            if (BotMode == "" && Controller != null && (mode != "lobby" || OfflineMapId == "lobby_plaza"))
            {
                _offlineHost = gameObject.AddComponent<OfflineHost>();
                _offlineHost.Setup(this, _map, mode);
            }
        }

        void SetStatus(string s)
        {
            Status = s;
            StatusChanged?.Invoke(s);
        }

        // ------------------------------------------------------------------ 네트워크

        void Update()
        {
            UpdateHeadProps();
            UpdateWatch();
            UpdateWind();
            if (_connectAt >= 0f && Time.realtimeSinceStartup >= _connectAt)
            {
                _connectAt = -1f;
                Connect();
            }
            if (_ws != null)
            {
                while (_ws != null && _ws.Poll(out WsClient.Event e))
                {
                    switch (e.Kind)
                    {
                        case WsClient.EventKind.Open:
                            SendHello();
                            break;
                        case WsClient.EventKind.Text:
                            OnText(e.Text);
                            break;
                        case WsClient.EventKind.Binary:
                            OnSnapshot(e.Data);
                            break;
                        case WsClient.EventKind.Closed:
                            OnClosed();
                            break;
                    }
                }
            }
            if (Welcomed && !Offline) _clock.Advance(Time.unscaledTimeAsDouble);
            ShareRemotes();
            if (Welcomed && !Offline)
            {
                if (!Disconnected && Time.realtimeSinceStartup - _lastSnapshotTime > NetConfig.SnapshotSilenceMs / 1000f)
                {
                    if (CanReconnect) BeginReconnect($"no snapshots for {NetConfig.SnapshotSilenceMs}ms", 0.1f);
                    else
                    {
                        Disconnected = true;
                        _ws?.Close();
                        SetStatus("서버 응답이 없어요 (연결 끊김)");
                    }
                }
            }
            HandleEmoteKeys();
        }

        /// <summary>맵에 다른 사람을 그리는 시점과 자리를 알려 준다 (공을 부딪힌 사람과 같은 시점으로 그리게)</summary>
        void ShareRemotes()
        {
            if (_map == null) return;
            _map.RemoteTick = RenderTick;
            _map.RemoteBodies.Clear();
            foreach (RemotePlayer r in _remotes.Values) _map.RemoteBodies.Add(r.LastPosition);
        }

        void OnClosed()
        {
            Disconnected = true;
            if (_left || TransferUrl != "") return;
            if (CanReconnect)
            {
                if (Welcomed) BeginReconnect("server_disconnected", 0.5f);
                else if (_attempts < MaxAttempts) ScheduleConnect(RetryDelay); // 재접속 도중 입장 전에 또 끊김
                else ConnectFailed();
                return;
            }
            if (RejectReason != "") return;
            if (!Welcomed && _attempts < MaxAttempts)
            {
                // 서버가 켜지는 중일 수 있음 (클라우드 서버는 잠들었다 깨는 데 30초~1분)
                if (IsCloud) SetStatus($"서버를 깨우는 중이에요... ({_attempts}/{MaxAttempts})");
                ScheduleConnect(RetryDelay);
                return;
            }
            if (!Welcomed) ConnectFailed();
            else SetStatus("서버와 연결이 끊겼어요");
        }

        void ConnectFailed()
        {
            bool was = Reconnecting;
            Reconnecting = false;
            SetStatus(was ? "다시 접속하지 못했어요" : "서버에 연결하지 못했어요");
        }

        void SendHello()
        {
            _ws.SendText(new ControlMessage
            {
                t = "hello",
                protocol = NetConfig.ProtocolVersion,
                nickname = Nickname,
                token = Token,
                color = ColorIndex,
                hat = HatIndex,
                title = TitleId,
                rule = HostRule,
                platform = Application.isMobilePlatform ? "mobile" : "pc",
                resume = SessionToken,
                host = PartyHost,
                party_size = PartyHost ? PartySize : 0,
            }.ToJson());
            SetStatus(Reconnecting ? "다시 들어가는 중..." : "입장 요청 중...");
        }

        void OnText(string text)
        {
            if (text.Contains("\"mode_state\""))
            {
                OnModeState(text);
                return;
            }
            ControlMessage m = ControlMessage.FromJson(text);
            if (m == null) return;
            switch (m.t)
            {
                case "welcome": OnWelcome(m); break;
                case "reject":
                    RejectReason = m.reason ?? "?";
                    SetStatus("서버가 접속을 거절했어요: " + RejectReason);
                    break;
                case "joined":
                    if (Welcomed && m.player != null) SpawnRemote(m.player);
                    break;
                case "left":
                    if (_remotes.TryGetValue(m.peer_id, out RemotePlayer r))
                    {
                        Destroy(r.gameObject);
                        _remotes.Remove(m.peer_id);
                    }
                    break;
                case "emote":
                    EmotesReceived++;
                    if (m.peer_id != MyId && !IsBlocked(m.peer_id) && _remotes.TryGetValue(m.peer_id, out RemotePlayer rp) && rp.Visual != null)
                    {
                        rp.Visual.PlayEmote(m.emote);
                    }
                    break;
                case "shove":
                    OnShove(m.peer_id, m.target);
                    break;
                case "hit":
                    OnHit(m.text, m.peer_id, m.target);
                    break;
                case "transfer":
                    TransferHost = m.host;
                    TransferPartySize = m.party_size;
                    OnTransfer(m.route, m.target);
                    break;
                case "notice":
                    ShowNotice(m.text);
                    break;
                default:
                    OnSocialText(m);
                    break;
            }
        }

        /// <summary>서버(또는 오프라인 호스트)의 알림. "!"로 시작하면 화면 가운데 큰 알림.</summary>
        public void ShowNotice(string text)
        {
            Notices.Add(text);
            NoticeShown?.Invoke(text);
            if (text != null && text.StartsWith("!"))
            {
                // 화면 가운데 큰 알림 (아이템·체크포인트·이벤트)
                Announce = text.Substring(1);
                AnnounceUntil = Time.realtimeSinceStartup + 3f;
            }
            else SetStatus(text);
        }

        /// <summary>오프라인 호스트의 틱 (화면의 남은 시간 계산용)</summary>
        public void SetOfflineTick(int tick)
        {
            LatestTick = tick;
            _clock.Set(tick);
        }

        public void RequestOfflineTransfer(string modeId) => OfflineTransferRequested?.Invoke(modeId);

        void OnWelcome(ControlMessage d)
        {
            if (Welcomed) return;
            if (!string.IsNullOrEmpty(d.session)) SessionToken = d.session;
            if (d.resumed) ResumedCount++;
            Reconnecting = false;
            _attempts = 0;
            if (!IsKnownMap(d.map_id))
            {
                SetStatus("알 수 없는 맵: " + d.map_id);
                return;
            }
            Welcomed = true;
            MyId = d.peer_id;
            ServerVersion = string.IsNullOrEmpty(d.server_version) ? "-" : d.server_version;
            LatestTick = d.tick;
            _clock.Reset(LatestTick, Time.unscaledTimeAsDouble);
            _lastSnapshotTime = Time.realtimeSinceStartup;
            MapId = d.map_id;
            ModeId = d.mode_id ?? "";
            LoadMap(d.map_id);
            if (d.players != null)
            {
                foreach (PlayerInfo info in d.players)
                {
                    if (info.peer_id == MyId)
                    {
                        // 서버가 정한 닉네임·외형 (로그인 계정의 저장된 프로필)
                        Nickname = info.nickname;
                        ColorIndex = info.color;
                        HatIndex = info.hat;
                        SpawnLocal(info.pos);
                    }
                    else SpawnRemote(info);
                }
            }
            SetStatus(_map.DisplayName + " 입장 완료");
            Debug.Log($"[CLIENT {MyId}] welcomed into {d.map_id} with {_remotes.Count + 1} players");
        }

        void OnSnapshot(byte[] packet)
        {
            if (!Welcomed || !SnapshotCodec.Decode(packet, out int tick, _snap)) return;
            if (tick <= LatestTick && SnapshotsReceived > 0) return;
            LatestTick = tick;
            SnapshotsReceived++;
            _lastSnapshotTime = Time.realtimeSinceStartup;
            _clock.OnSnapshot(tick, Time.unscaledTimeAsDouble, _remotes.Count >= NetConfig.BusyRoomPlayers);
            foreach (SnapshotEntry e in _snap)
            {
                if (e.Id == MyId)
                {
                    if (LocalBody != null) LocalBody.Frozen = (e.Flags & SnapshotEntry.FlagFrozen) != 0;
                    if (Controller != null) Controller.Reconcile(e);
                }
                else if (_remotes.TryGetValue(e.Id, out RemotePlayer r))
                {
                    r.Push(e);
                    RemoteIdsSeen.Add(e.Id);
                }
            }
        }

        // ------------------------------------------------------------------ 게임 모드

        void OnModeState(string text)
        {
            if (!(Auth.MiniJson.Parse(text) is Dictionary<string, object> msg)) return;
            Dictionary<string, object> st = Auth.MiniJson.Obj(msg, "state");
            if (st == null) return;
            ApplyModeState(st);
        }

        HashSet<long> _winners = new HashSet<long>();

        /// <summary>결과 화면: 이긴 사람(나와 다른 사람 모두)이 응원 포즈를 한다. 결과 화면을 벗어나면 멈춘다</summary>
        void ApplyWinners()
        {
            if (_localVisual != null) _localVisual.SetWinning(_winners.Contains(MyId));
            foreach (var kv in _remotes)
                if (kv.Value.Visual != null) kv.Value.Visual.SetWinning(_winners.Contains(kv.Key));
        }

        /// <summary>모드 공개 상태 반영 (서버 메시지 또는 오프라인 호스트)</summary>
        public void ApplyModeState(Dictionary<string, object> st)
        {
            string before = ModeState != null ? Auth.MiniJson.Str(ModeState, "phase") : "";
            ModeState = st;
            WatchFalls(st);
            HashSet<long> winners = ResultPoses.Winners(st);
            if (!winners.SetEquals(_winners))
            {
                _winners = winners;
                ApplyWinners();
            }
            if (_map == null) return;
            if (before != "countdown" && Auth.MiniJson.Str(st, "phase") == "countdown") FaceStart(); // 출발선에 다시 세워졌다
            _map.RoundStartTick = (int)Auth.MiniJson.Long(st, "round_start_tick");
            _map.ApplyModeState(st);
            ChaosRules.Apply(_map, Auth.MiniJson.Str(Auth.MiniJson.Obj(st, "extra"), "event"));
            PlayerVisual.HeadScale = _map.BigHeads ? 2f : 1f;
            var items = new List<float[]>();
            Dictionary<string, object> extra = Auth.MiniJson.Obj(st, "extra");
            if (extra != null && extra.TryGetValue("items", out object io) && io is List<object> list)
            {
                foreach (object it in list)
                {
                    if (!(it is List<object> a) || a.Count < 5) continue;
                    var f = new float[5];
                    for (int i = 0; i < 5; i++) f[i] = Convert.ToSingle(a[i]);
                    items.Add(f);
                }
            }
            _map.RenderItems(items);
            ApplyRaceState(st);
            ApplyJellies(st);
        }

        /// <summary>서버가 다른 서버로 옮기라고 함: 같은 계정으로 새 주소에 다시 접속 (받는 쪽이 처리)</summary>
        void OnTransfer(string route, string target)
        {
            if (TransferUrl != "") return; // 이미 옮겨 가는 중 (같은 안내가 두 번 와도 한 번만)
            if (NextShow && target == "show_over") route = ShowRoute(route, ShowPlan.FirstAt(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
            string url = ResolveRoute(Url, route);
            if (url == "")
            {
                SetStatus("이동할 서버 주소가 잘못됐어요");
                return;
            }
            TransferUrl = url;
            TransferTarget = target ?? "";
            SetStatus("이동하는 중...");
            Leave();
            TransferRequested?.Invoke(url, TransferTarget);
        }

        /// <summary>":7781" = 지금 주소의 포트만 바꿈, "ws://…" / "wss://…" = 그대로</summary>
        public static string ResolveRoute(string current, string route)
        {
            if (string.IsNullOrEmpty(route)) return "";
            if (route.StartsWith("ws://") || route.StartsWith("wss://")) return route;
            // "/r/K7QP/racing": 게이트웨이의 같은 주소, 다른 경로
            if (route.StartsWith("/") && !route.StartsWith("//")) return Net.GatewayApi.WithPath(current, route);
            if (route.StartsWith(":") && int.TryParse(route.Substring(1), out int port) && port > 0 && port < 65536
                && Uri.TryCreate(current, UriKind.Absolute, out Uri u))
            {
                return new UriBuilder(u) { Port = port }.Uri.ToString();
            }
            return "";
        }

        // ------------------------------------------------------------------ 감정표현


        // ------------------------------------------------------------------ 밀치기

        float _nextShove;

        /// <summary>지금 밀치기를 쓸 수 있는 놀이인지 (광장·관전 중에는 안 됨)</summary>
        public bool CanShove
        {
            get
            {
                string mode = ModeState != null ? Auth.MiniJson.Str(ModeState, "mode") : "";
                if (mode == "" || mode == "lobby") return false;
                string phase = Auth.MiniJson.Str(ModeState, "phase");
                Dictionary<string, object> me = MyState;
                return (phase == "playing" || phase == "waiting") && Auth.MiniJson.Str(me, "status") == phase
                    && (_map == null || _map.ShoveOpen(Mathf.RoundToInt(_serverTickEst)));
            }
        }

        /// <summary>다시 밀칠 수 있을 때까지 남은 비율 (0 = 준비됨)</summary>
        public float ShoveWait => Mathf.Clamp01((_nextShove - Time.time) / ShoveCooldown);

        float ShoveCooldown => ModeState != null && Auth.MiniJson.Str(Auth.MiniJson.Obj(ModeState, "extra"), "event") == GameMode.BrawlEvent
            ? GameMode.ShoveCooldownTicks / 120f : GameMode.ShoveCooldownTicks / 60f;

        void OnInteract()
        {
            if (!CanShove || Time.time < _nextShove || LocalBody.StunTime > 0f) return;
            _nextShove = Time.time + ShoveCooldown;
            if (_localVisual != null) _localVisual.PlayShove();
            if (_map != null) _map.OnLocalShove(LocalBody.transform.position, Quaternion.Euler(0f, LocalBody.FacingYaw, 0f) * Vector3.forward);
            Sound.GameAudio.Play(Sound.Sfx.Shove);
        }

        /// <summary>오프라인 연습의 봇 상대: 온라인의 다른 사람과 같은 방식으로 보여 준다</summary>
        public void AddOfflineRemote(PlayerInfo info) => SpawnRemote(info);

        public void PushOfflineRemote(SnapshotEntry e)
        {
            if (_remotes.TryGetValue(e.Id, out RemotePlayer r)) r.Push(e);
        }

        public void ShowOfflineEmote(int peerId, int emote)
        {
            if (_remotes.TryGetValue(peerId, out RemotePlayer r) && r.Visual != null) r.Visual.PlayEmote(emote);
        }

        public void OnShove(int from, string targets)
        {
            if (from != MyId && _remotes.TryGetValue(from, out RemotePlayer r) && r.Visual != null) r.Visual.PlayShove();
            foreach (string part in (targets ?? "").Split(','))
            {
                if (!int.TryParse(part, out int id)) continue;
                PlayerVisual v = VisualOf(id);
                if (v == null) continue;
                HitBurst(v.transform.position);
                v.HitStop();
                if (from != MyId && id != MyId) continue;
                if (from == MyId && _localVisual != null) _localVisual.HitStop();
                Haptics.Buzz(id == MyId ? 60 : 25);
                if (_camera != null) _camera.Shake(0.28f);
                Sound.GameAudio.Play(Sound.Sfx.Bam);
            }
        }

        PlayerVisual VisualOf(int id) =>
            id == MyId ? _localVisual : _remotes.TryGetValue(id, out RemotePlayer o) ? o.Visual : null;

        static void HitBurst(Vector3 at)
        {
            Fx.Burst(at + Vector3.up, new Color(1f, 0.85f, 0.3f), 16, 8f, 0.26f);
            Fx.Burst(at + Vector3.up, Color.white, 6, 5f, 0.34f);
        }

        /// <summary>가까울수록 1 (멀리서 난 소리·흔들림은 작게)</summary>
        float Nearness(Vector3 at) => LocalBody == null ? 0f : Mathf.Clamp01(1.2f - Vector3.Distance(at, LocalBody.transform.position) / 25f);

        /// <summary>볼링("bowl") · 충격파("shock") · 폭탄("boom")</summary>
        public void OnHit(string kind, int from, string targets)
        {
            PlayerVisual source = VisualOf(from);
            if (source == null) return; // 모습이 없는 봇 클라이언트
            Vector3 at = source.transform.position;
            float near = Nearness(at);
            if (kind == "boom")
            {
                Fx.Burst(at + Vector3.up, new Color(1f, 0.55f, 0.15f), 30, 11f, 0.5f);
                Fx.Burst(at + Vector3.up, new Color(0.35f, 0.32f, 0.4f), 18, 6f, 0.6f);
                Fx.Burst(at + Vector3.up, new Color(1f, 0.9f, 0.4f), 14, 8f, 0.3f);
                if (_camera != null) _camera.Shake(0.6f * near);
                Sound.GameAudio.Play(Sound.Sfx.Boom, near);
                return;
            }
            if (kind == "slip")
            {
                Fx.Burst(at + Vector3.up * 0.4f, new Color(1f, 0.85f, 0.2f), 12, 6f, 0.22f);
                Sound.GameAudio.Play(Sound.Sfx.Slip, near);
                return;
            }
            if (kind == "shock") Fx.Burst(at + Vector3.up * 0.5f, new Color(0.5f, 0.8f, 1f), 24, 10f, 0.24f);
            foreach (string part in (targets ?? "").Split(','))
            {
                if (!int.TryParse(part, out int id) || !(VisualOf(id) is PlayerVisual v) || v == null) continue;
                HitBurst(v.transform.position);
                v.HitStop();
                if (id == MyId) Haptics.Buzz(60);
            }
            if (_camera != null) _camera.Shake(0.22f * near);
            Sound.GameAudio.Play(Sound.Sfx.Bam, near);
        }

        // ------------------------------------------------------------------ 레이스 아이템·슬립스트림

        Dictionary<string, object> MyState => ModeState == null ? null : Auth.MiniJson.Obj(Auth.MiniJson.Obj(ModeState, "players"), MyId.ToString());

        /// <summary>들고 쓰는 아이템이 있는 놀이인지 (레이스 경기 중)</summary>
        public bool HasItemSlot { get; private set; }
        /// <summary>들고 있는 아이템 ("" = 없음)</summary>
        public string HeldItem { get; private set; } = "";
        /// <summary>앞사람 바람을 타는 중 (조금 더 버티면 빨라진다)</summary>
        public bool Drafting { get; private set; }
        public bool LastLap { get; private set; }
        public RaceProps RaceProps { get; private set; }
        float _usedAt = -10f;
        float _windAt;

        /// <summary>방금 쓴 아이템은 서버 답을 기다리지 않고 빈칸으로 보인다</summary>
        public bool CanUseItem => HeldItem != "" && Time.time - _usedAt > 0.8f && LocalBody != null && LocalBody.StunTime <= 0f;

        void ApplyRaceState(Dictionary<string, object> st)
        {
            Dictionary<string, object> me = MyState;
            bool playing = Auth.MiniJson.Str(st, "phase") == "playing" && Auth.MiniJson.Str(me, "status") == "playing";
            HasItemSlot = playing && me.ContainsKey("item");
            string held = HasItemSlot ? Auth.MiniJson.Str(me, "item") : "";
            if (held != HeldItem)
            {
                _usedAt = -10f;
                if (held != "" && BotMode == "") Sound.GameAudio.Play(Sound.Sfx.Item);
            }
            HeldItem = held;
            Drafting = playing && Auth.MiniJson.Long(me, "draft") == 1;
            LastLap = playing && Auth.MiniJson.Str(st, "mode") == "racing" && Auth.MiniJson.Long(me, "lap") >= RacingMode.Laps - 1;
            if (BotMode != "" || GameMap.Headless) return;
            if (RaceProps == null)
            {
                if (!HasItemSlot) return;
                RaceProps = new GameObject("RaceProps").AddComponent<RaceProps>();
                RaceProps.transform.SetParent(_root, false);
                RaceProps.Client = this;
            }
            RaceProps.Apply(st);
        }

        /// <summary>돌풍 예고·진행 (경기 중, 돌풍 이벤트일 때만): 바람 방향(Unity)과 시작까지 남은 초 (불고 있으면 0 이하)</summary>
        public bool GustInfo(out Vector3 dir, out float secsToStart)
        {
            dir = Vector3.zero;
            secsToStart = 0f;
            if (_map == null || !_map.Gusts || ModeState == null || Auth.MiniJson.Str(ModeState, "phase") != "playing") return false;
            int tick = Mathf.RoundToInt(_serverTickEst);
            int start = _map.NextEventGustTick(tick);
            if (start < 0) return false;
            secsToStart = (start - tick) / 60f;
            if (secsToStart > GameMap.GustWarnSec) return false;
            dir = _map.EventGustDir(tick);
            return true;
        }

        /// <summary>
        /// 화면 위쪽 안내 한 줄 (경기 중에만): 맵이 정하는 것(부른 색, 팀 점수) 또는 리본 뺏기의 내 할 일. null = 없음
        /// </summary>
        public string HudLine(out Color color)
        {
            color = new Color(1f, 0.92f, 0.5f);
            if (_map == null || ModeState == null || Auth.MiniJson.Str(ModeState, "phase") != "playing") return null;
            int tick = Mathf.RoundToInt(_serverTickEst);
            long buildEnd = Auth.MiniJson.Long(Auth.MiniJson.Obj(ModeState, "extra"), "build_end");
            if (buildEnd > 0)
            {
                int secs = Mathf.Max(0, Mathf.CeilToInt((buildEnd - LatestTick) / 60f));
                long traps = Auth.MiniJson.Long(MyState, "traps_left");
                return traps > 0 ? $"함정 놓기!  {secs}초  ·  {(TouchControls.IsTouchActive ? "아이템 버튼" : "Q")}로 발밑에  ·  {traps}개 남음" : $"곧 달려요!  {secs}초";
            }
            string line = _map.HudLine(tick);
            if (line != null)
            {
                color = _map.HudColor(tick);
                return line;
            }
            Dictionary<string, object> extra = Auth.MiniJson.Obj(ModeState, "extra");
            if (extra == null || !(extra.TryGetValue("ribbons", out object ro) && ro is List<object> ribbons)) return null;
            if (ribbons.Exists(o => Convert.ToInt32(o) == MyId))
            {
                color = new Color(1f, 0.55f, 0.75f);
                return "리본을 지켜요! 끝날 때 가지고 있으면 승리";
            }
            return TouchControls.IsTouchActive ? "리본 단 사람을 밀쳐서 뺏어요!" : "리본 단 사람을 밀쳐서(E) 뺏어요!";
        }

        public JellyProps Jellies { get; private set; }

        void ApplyJellies(Dictionary<string, object> st)
        {
            if (BotMode != "" || GameMap.Headless) return;
            Dictionary<string, object> extra = Auth.MiniJson.Obj(st, "extra");
            if (Jellies == null)
            {
                if (extra == null || !extra.ContainsKey("jellies")) return;
                Jellies = new GameObject("Jellies").AddComponent<JellyProps>();
                Jellies.transform.SetParent(_root, false);
                Jellies.Client = this;
            }
            Jellies.Apply(extra);
        }

        void OnUseItem() => _usedAt = Time.time;

        void UpdateWind()
        {
            if (!Drafting || LocalBody == null || Time.time < _windAt) return;
            _windAt = Time.time + 0.04f;
            var v = new Vector3(LocalBody.Velocity.x, 0f, LocalBody.Velocity.z);
            if (v.magnitude > 2f) Fx.Wind(LocalBody.transform.position, v.normalized);
        }

        // ------------------------------------------------------------------ 폭탄·왕관 표시

        /// <summary>폭탄을 든 사람 (0 = 없음)과 터질 때까지 남은 초</summary>
        public int BombHolder { get; private set; }
        public float BombLeft { get; private set; } = -1f;
        int _bombTick;

        void UpdateHeadProps()
        {
            string phase = ModeState != null ? Auth.MiniJson.Str(ModeState, "phase") : "";
            Dictionary<string, object> extra = phase == "playing" || phase == "lobby" ? Auth.MiniJson.Obj(ModeState, "extra") : null; // 광장의 왕관 = 별 모으기 1등
            BombHolder = extra != null ? (int)Auth.MiniJson.Long(extra, "bomb") : 0;
            int leader = extra != null ? (int)Auth.MiniJson.Long(extra, "leader") : 0;
            BombLeft = BombHolder != 0 ? Mathf.Max(0f, (Auth.MiniJson.Long(extra, "bomb_end") - LatestTick) / 60f) : -1f;
            List<object> ribbons = extra != null && extra.TryGetValue("ribbons", out object ro) ? ro as List<object> : null;
            bool teams = extra != null && extra.ContainsKey("ball");
            Dictionary<string, object> players = teams ? Auth.MiniJson.Obj(ModeState, "players") : null;
            int Mark(int id)
            {
                if (ribbons != null && ribbons.Exists(o => Convert.ToInt32(o) == id)) return HeadProp.MarkRibbon;
                if (players == null) return HeadProp.MarkNone;
                Dictionary<string, object> p = Auth.MiniJson.Obj(players, id.ToString());
                return p == null ? HeadProp.MarkNone : Auth.MiniJson.Long(p, "team") == 0 ? HeadProp.MarkRed : HeadProp.MarkBlue;
            }
            if (_localVisual != null) _localVisual.SetHeadProp(BombHolder == MyId ? BombLeft : -1f, leader == MyId, Mark(MyId));
            foreach (RemotePlayer r in _remotes.Values)
                if (r.Visual != null) r.Visual.SetHeadProp(BombHolder == r.PeerId ? BombLeft : -1f, leader == r.PeerId, Mark(r.PeerId));
            // 내가 들고 있으면 1초마다, 3초 남으면 누구 것이든 빠르게 째깍
            int beat = BombHolder == 0 ? 0 : Mathf.CeilToInt(BombLeft * (BombLeft <= 3f ? 3f : 1f));
            if (beat != _bombTick && beat > 0 && (BombHolder == MyId || BombLeft <= 3f)) Sound.GameAudio.Play(Sound.Sfx.Tick, BombHolder == MyId ? 0.9f : 0.35f);
            _bombTick = beat;
        }

        public void RequestEmote(int i)
        {
            if (LocalBody == null || i < 0 || i >= NetConfig.Emotes.Length) return;
            if (_localVisual != null) _localVisual.PlayEmote(i);
            if (!Offline && _ws != null) _ws.SendText(new ControlMessage { t = "emote", emote = i }.ToJson());
        }

        /// <summary>메뉴로 돌아가기 등 스스로 나갈 때</summary>
        public void Leave()
        {
            _left = true;
            _connectAt = -1f;
            if (_ws != null && _ws.IsOpen) _ws.SendText(new ControlMessage { t = "leave" }.ToJson());
            _ws?.Close();
        }

        // ------------------------------------------------------------------ 월드 구성

        static bool IsKnownMap(string mapId)
        {
            foreach (var kv in ModeRegistry.Modes) if (kv.Value.MapId == mapId) return true;
            return false;
        }

        void LoadMap(string mapId)
        {
            if (ShareServerMap)
            {
                foreach (GameMap m in FindObjectsByType<GameMap>(FindObjectsSortMode.None))
                {
                    if (m.MapId == mapId)
                    {
                        _map = m;
                        return;
                    }
                }
            }
            _map = ModeRegistry.CreateMap(mapId, _root);
            if (BotMode == "" && !GameMap.Headless)
            {
                if (FindAnyObjectByType<Light>() == null)
                {
                    var sun = new GameObject("Sun").AddComponent<Light>();
                    sun.transform.SetParent(_root, false);
                    sun.type = LightType.Directional;
                    sun.shadows = LightShadows.Soft;
                    sun.transform.rotation = Quaternion.Euler(48f, 30f, 0f);
                }
            }
        }

        void SpawnLocal(Vector3 pos)
        {
            var bodyGo = new GameObject("LocalPlayer");
            bodyGo.transform.SetParent(_root, false);
            bodyGo.transform.position = pos;
            bodyGo.AddComponent<CharacterController>();
            LocalBody = bodyGo.AddComponent<PlayerBody>();
            LocalBody.PeerId = MyId;
            LocalBody.Teleport(pos);

            Controller = bodyGo.AddComponent<LocalPlayerController>();
            Controller.Body = LocalBody;
            Controller.SpawnPoint = _map.GetSpawnPoint(0);
            Controller.KillHeight = _map.KillHeight;
            Controller.BotMode = BotMode;
            Controller.Map = _map;
            LocalBody.World = _map;
            Controller.BotTarget = p => _map.GetBotTarget(p, ModeState, MyId);
            Controller.BotShoveTarget = p => _map.GetBotShoveTarget(p, ModeState, LatestTick);
            if (!Offline) Controller.SendPacket = data => _ws.SendBinary(data);

            if (BotMode != "") return; // 봇은 모습·카메라가 필요 없다

            _localVisual = PlayerVisual.Create(LocalBody, Auth.Appearance.BodyColors[Auth.Appearance.SanitizeColor(ColorIndex)], Nickname, Auth.Appearance.SanitizeHat(HatIndex));
            _localVisual.transform.SetParent(_root, true);
            Controller.Visual = _localVisual;

            foreach (Camera cam in FindObjectsByType<Camera>(FindObjectsSortMode.None)) Destroy(cam.gameObject);
            var camGo = new GameObject("PlayerCamera");
            camGo.transform.SetParent(_root, false);
            camGo.tag = "MainCamera";
            if (FindAnyObjectByType<AudioListener>() == null) camGo.AddComponent<AudioListener>(); // 보통은 GameAudio에 있다
            _camera = camGo.AddComponent<ThirdPersonCamera>();
            _camera.Target = LocalBody;
            _camera.TargetVisual = _localVisual;
            // 분수(가운데)를 바라보며 시작
            Vector3 toCenter = -new Vector3(pos.x, 0f, pos.z);
            if (toCenter.sqrMagnitude > 0.01f) _camera.YawDegrees = Quaternion.LookRotation(toCenter).eulerAngles.y;
            FaceStart();
            var cam3 = camGo.GetComponent<Camera>();
            cam3.clearFlags = CameraClearFlags.SolidColor;
            cam3.backgroundColor = _map.SkyColor;
            GraphicsTuning.ApplyWorld(_map, cam3, FindAnyObjectByType<Light>());
            Controller.Camera = _camera;
            Controller.Interacted += OnInteract;
            Controller.ItemUsed += OnUseItem;
            Controller.CanUse = () => CanUseItem;
            Controller.CanInteract = () => CanShove && Time.time >= _nextShove && Player.PlayerBody.CanShoveNow(LocalBody);

            _touch = new GameObject("TouchControls").AddComponent<TouchControls>();
            _touch.transform.SetParent(_root, false);
            _touch.Controller = Controller;
            _touch.Camera = _camera;
            _touch.Client = this;
        }

        /// <summary>출발 방향이 있는 맵(레이스·협동)이면 캐릭터와 카메라가 코스를 바라보게 한다</summary>
        void FaceStart()
        {
            if (_map == null || _map.StartYaw == null || LocalBody == null) return;
            LocalBody.FacingYaw = _map.StartYaw.Value;
            if (_camera != null) _camera.YawDegrees = _map.StartYaw.Value;
        }

        void SpawnRemote(PlayerInfo info)
        {
            if (info.peer_id == MyId || _remotes.ContainsKey(info.peer_id)) return;
            var go = new GameObject("Remote " + info.peer_id);
            go.transform.SetParent(_root, false);
            var r = go.AddComponent<RemotePlayer>();
            r.PeerId = info.peer_id;
            r.Nickname = info.nickname;
            r.Level = info.level;
            r.Title = info.title;
            r.Color = Auth.Appearance.SanitizeColor(info.color);
            r.Client = this;
            if (BotMode == "")
            {
                r.Visual = PlayerVisual.Create(null, Auth.Appearance.BodyColors[Auth.Appearance.SanitizeColor(info.color)], TagOf(info.nickname, info.level, info.title), Auth.Appearance.SanitizeHat(info.hat));
                r.Visual.transform.SetParent(_root, true);
                r.Visual.TargetPosition = info.pos;
            }
            _remotes[info.peer_id] = r;
        }
    }
}
