using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using PartyWorld.Maps;
using PartyWorld.Modes;
using PartyWorld.Auth;
using PartyWorld.Net;
using PartyWorld.Player;
using UnityEngine;

namespace PartyWorld.Game
{
    /// <summary>
    /// 전용 게임 서버 (Godot GameServer 이식, 3단계 범위: 광장). 프로세스 하나 = 방 하나.
    ///
    /// 서버 권한 원칙:
    ///  - 클라이언트는 입력만 보낸다. 위치·점수·승패는 받지 않는다.
    ///  - 매 틱 입력 시간 예산(credit) 안에서만 소비 → 입력을 많이 보내도 빨라지지 않는다 (스피드핵 방지).
    ///  - 모든 수신 데이터는 형식·범위·빈도를 검사하고 위반이 쌓이면 추방한다.
    ///  - 인증: AuthMode "firebase"면 Firebase ID 토큰 서명 확인, 계정당 1명. 서비스 계정이 있으면 프로필을 읽고 기록을 남긴다.
    /// 아직 없는 것: 미니게임 이동(5단계), 끊긴 자리 유지·재접속(6단계).
    /// AuthMode "dev"(기본값, 테스트용)는 토큰 모양만 확인한다.
    /// </summary>
    public partial class GameServer : MonoBehaviour, IModeHost
    {
        class ServerPlayer
        {
            public int PeerId;
            public string Nickname;
            public string Uid = "";
            public int Color;
            public int Hat;
            public int Level;
            public int JoinedMs;
            public string Platform;
            public int SpawnIndex;
            public PlayerBody Body;
            // 오늘의 미션: 들어올 때 stats 에서 읽은 진행. Known=false 면 (읽기 실패) 세지도 쓰지도 않는다
            public DailyState Daily = new DailyState();
            public bool DailyKnown;
            /// <summary>마지막 판 기록 저장 (다른 서버로 옮기기 전에 끝나기를 기다린다)</summary>
            public Task PendingSave;
            public readonly List<PlayerInputFrame> InputQueue = new List<PlayerInputFrame>();
            public PlayerInputFrame LastMove;
            public int LastSeq;
            public int Ack;
            public int AckTick;
            public int RateWindowMs;
            public int RateCount;
            public int DroppedInputs;
            public int StarvedTicks;
            public int Violations;
            public int NextEmoteMs;
            public int Title;
            public int NextSayMs, NextSocialMs, NextPresenceMs;
            public List<Friend> Friends = new List<Friend>();
            public readonly HashSet<string> Reported = new HashSet<string>();
            public float MaxSpeed;
            public int Respawns;
            public bool Kicked;
            public float Credit;
            public int LastInputMs;
            public int LostInputs;
            public int ExtrapolatedRun;
            /// <summary>컴퓨터 상대면 그 두뇌 (연결·계정 없음)</summary>
            public BotBrain Bot;
            /// <summary>지금 연결 번호 (재접속하면 바뀜). PeerId는 처음 연결 번호로 고정된 게임 속 번호</summary>
            public int Conn;
            public string SessionToken = "";
            /// <summary>연결이 끊겨 자리만 남은 시각 (0 = 접속 중)</summary>
            public int AwaySinceMs;
            public bool Leaving;
            public int Resumes;
        }

        static readonly Regex NickRe = new Regex(@"^[0-9A-Za-z_가-힣]+$");

        public int Port = NetConfig.DefaultPort;
        public int MaxPlayers = NetConfig.DefaultMaxPlayers;
        /// <summary>"dev": 토큰 모양만 확인 (테스트·내 PC 전용) / "firebase": Firebase ID 토큰 서명 확인</summary>
        public string AuthMode = "dev";
        /// <summary>이 서버가 돌리는 게임 모드 (ModeRegistry). 프로세스 하나 = 방 하나.</summary>
        public string ModeId = "lobby";
        /// <summary>모드 시간 설정·로비 주소·포털 경로</summary>
        public ModeConfig ModeCfg = new ModeConfig();
        public GameMode Mode { get; private set; }
        public int RoundsCompleted { get; private set; }
        /// <summary>서비스 계정 키 파일 (있으면 프로필 읽기·기록 저장). 비우면 Firestore를 쓰지 않음.</summary>
        public string ServiceAccountPath = "";
        public int Tick { get; private set; }
        public int PlayerCount => _players.Count;
        public int BotCount { get; private set; }
        /// <summary>정원 계산은 사람만 센다 (봇은 자리를 비켜 준다)</summary>
        int HumanCount => _players.Count - BotCount;
        readonly System.Random _botRng = new System.Random();
        Dictionary<string, object> _botState;
        public int ListeningPort => _net != null ? _net.Port : 0;
        public GameMap Map { get; private set; }

        readonly Dictionary<int, ServerPlayer> _players = new Dictionary<int, ServerPlayer>();
        readonly Dictionary<int, int> _pending = new Dictionary<int, int>(); // peer → 접속 시각(ms), hello 전
        readonly Dictionary<int, int> _connToPlayer = new Dictionary<int, int>(); // 연결 번호 → 플레이어 번호
        /// <summary>끊긴 플레이어 자리 유지 시간 (ms). 0이면 재접속 기능 끔</summary>
        public int ReconnectGraceMs = NetConfig.ReconnectGraceMs;
        readonly List<SnapshotEntry> _entries = new List<SnapshotEntry>();
        readonly SnapshotPacker _packer = new SnapshotPacker();
        readonly List<(int peer, int atMs)> _closeLater = new List<(int, int)>();
        WsServer _net;
        TokenVerifier _verifier;
        FirestoreClient _dataFs;
        readonly HashSet<int> _verifying = new HashSet<int>();
        Transform _playersRoot;

        public readonly Dictionary<string, int> Stats = new Dictionary<string, int>();

        /// <summary>마지막으로 mode_state를 보낸 틱 (자주 바뀌어도 초당 20번까지만 보낸다)</summary>
        int _lastStateTick = -1000;
        /// <summary>방장이 방장 표시(transfer의 host)를 들고 들어왔는지. 아니면 먼저 온 사람이 임시 방장</summary>
        bool _hostClaimed;

        static int NowMs => (int)(Time.realtimeSinceStartupAsDouble * 1000.0);

        /// <summary>사람이 많으면 스냅샷을 30Hz → 20Hz로 (보내는 양이 인원² 으로 늘기 때문)</summary>
        int SnapshotInterval => _players.Count > NetConfig.BusyRoomPlayers ? NetConfig.SnapshotEveryNTicksBusy : NetConfig.SnapshotEveryNTicks;

        // ---- 성능 측정: 10초마다 [PERF] 한 줄 (서버 CPU가 모자란지 로그로 바로 알 수 있게)
        readonly System.Diagnostics.Stopwatch _tickWatch = new System.Diagnostics.Stopwatch();
        double _perfSumMs, _perfMaxMs, _perfMaxGapMs;
        int _perfTicks, _perfOverBudget, _perfStartGc;
        double _lastTickAt = -1;
        /// <summary>[PERF] 로그 간격 (틱). 0이면 끔</summary>
        public int PerfLogEveryTicks = 600;
        public double LastTickAvgMs { get; private set; }
        public double LastTickMaxMs { get; private set; }
        /// <summary>점검·부하 테스트용: 누적 틱 시간(ms)·틱 수, 마지막 ResetPeakTick 이후 가장 긴 틱</summary>
        public double TotalTickMs { get; private set; }
        public long TotalTicks { get; private set; }
        public double PeakTickMs { get; private set; }
        public void ResetPeakTick() => PeakTickMs = 0;
        /// <summary>틱 안 구간별 누적 시간(ms): 네트워크 받기 / 맵·물리 / 플레이어 이동 / 게임 규칙 / 보내기</summary>
        public static readonly string[] SectionNames = { "net", "world", "move", "mode", "send" };
        public readonly double[] SectionMs = new double[5];
        readonly double[] _perfSection = new double[5];
        /// <summary>점검·부하 테스트용: 보낸 바이트 누적 (스냅샷 / 모드 상태 JSON / 그 밖의 알림). 받는 사람 수만큼 곱한 값</summary>
        public long SentSnapshotBytes { get; private set; }
        public long SentStateBytes { get; private set; }
        public long SentOtherBytes { get; private set; }
        long _perfSnapBytes, _perfStateBytes, _perfOtherBytes;

        void Section(int i, long ticks)
        {
            double ms = ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            SectionMs[i] += ms;
            _perfSection[i] += ms;
        }

        /// <summary>"net=0.010 world=0.020 ..." (틱 하나 평균 ms)</summary>
        public static string SectionSummary(double[] sums, long ticks)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < sums.Length; i++) sb.Append(i == 0 ? "" : " ").Append(SectionNames[i]).Append('=').Append((sums[i] / System.Math.Max(1, ticks)).ToString("0.000"));
            return sb.ToString();
        }

        public bool StartServer()
        {
            if (!ModeRegistry.Has(ModeId))
            {
                Debug.LogError("[SERVER] unknown mode: " + ModeId);
                return false;
            }
            Map = ModeRegistry.CreateMap(ModeRegistry.Modes[ModeId].MapId, transform);
            Mode = ModeRegistry.CreateMode(ModeId);
            Mode.Setup(this, Map, ModeCfg);
            Mode.Party = ModeCfg.Party;
            Mode.ShowNext = ModeCfg.ShowNext ?? "";
            if (Mode is LobbyMode lobby) lobby.Routes = new Dictionary<string, string>(ModeCfg.Routes);
            Mode.RoundFinished += OnRoundFinished;
            _playersRoot = new GameObject("Players (server)").transform;
            _playersRoot.SetParent(transform, false);

            _net = new WsServer { MaxConnections = MaxPlayers + NetConfig.ExtraConnectionSlots };
            try
            {
                _net.Start(Port);
            }
            catch (System.Net.Sockets.SocketException ex)
            {
                Debug.LogError($"[SERVER] failed to listen on {Port}: {ex.Message}");
                return false;
            }
            if (AuthMode == "firebase")
            {
                FirebaseConfig cfg = FirebaseConfig.Default;
                if (!cfg.IsReady)
                {
                    Debug.LogError("[SERVER] --auth=firebase but Resources/firebase.json is missing → refusing to start");
                    _net.Dispose();
                    return false;
                }
                _verifier = new TokenVerifier(cfg.projectId, cfg.JwksUrl);
                _ = _verifier.FetchKeys();
                SetupData(cfg);
                Debug.Log($"[SERVER] auth=firebase (project {cfg.projectId})");
            }
            else
            {
                Debug.LogWarning("[SERVER] DEV AUTH MODE — tokens are NOT verified. Never use in production.");
            }
            Debug.Log($"[SERVER] listening on port {_net.Port} (ws) | mode={ModeId} map={Map.MapId} | max_players={MaxPlayers} | party={(Mode.Party ? "on" : "off")}");
            return true;
        }

        void OnDestroy()
        {
            _net?.Dispose();
        }

        void FixedUpdate()
        {
            if (_net == null) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (_lastTickAt >= 0) _perfMaxGapMs = System.Math.Max(_perfMaxGapMs, (now - _lastTickAt) * 1000.0);
            _lastTickAt = now;
            _tickWatch.Restart();
            ServerTickBody();
            _tickWatch.Stop();
            RecordPerf(_tickWatch.Elapsed.TotalMilliseconds);
        }

        /// <summary>
        /// 틱 하나에 걸린 시간을 모아 10초마다 로그로 남긴다.
        /// tick_avg/max: 틱 계산 시간 (16.7ms를 넘으면 CPU가 모자람) / gap_max: 틱 사이 실제 간격 최대 (CPU를 빼앗기면 커짐)
        /// </summary>
        void RecordPerf(double ms)
        {
            _perfSumMs += ms;
            TotalTickMs += ms;
            TotalTicks++;
            if (ms > PeakTickMs) PeakTickMs = ms;
            _perfMaxMs = System.Math.Max(_perfMaxMs, ms);
            _perfTicks++;
            if (ms > 1000.0 / NetConfig.TickRate) _perfOverBudget++;
            if (PerfLogEveryTicks <= 0 || _perfTicks < PerfLogEveryTicks) return;
            LastTickAvgMs = _perfSumMs / _perfTicks;
            LastTickMaxMs = _perfMaxMs;
            int gc = System.GC.CollectionCount(0);
            long memMb = System.GC.GetTotalMemory(false) / (1024 * 1024);
            Debug.Log($"[PERF] mode={ModeId} players={HumanCount}+{BotCount}bots tick_avg={LastTickAvgMs:0.00}ms tick_max={_perfMaxMs:0.0}ms " +
                      $"over_budget={_perfOverBudget}/{_perfTicks} gap_max={_perfMaxGapMs:0}ms gc={gc - _perfStartGc} heap={memMb}MB " +
                      $"skipped_snapshots={_net.SkippedFrames} slow_disconnects={_net.SlowDisconnects} | " +
                      SectionSummary(_perfSection, _perfTicks) +
                      $" | out_kbps snap={KBps(_perfSnapBytes)} state={KBps(_perfStateBytes)} other={KBps(_perfOtherBytes)}");
            _perfSnapBytes = _perfStateBytes = _perfOtherBytes = 0;
            System.Array.Clear(_perfSection, 0, _perfSection.Length);
            _perfSumMs = _perfMaxMs = _perfMaxGapMs = 0;
            _perfTicks = _perfOverBudget = 0;
            _perfStartGc = gc;
        }

        /// <summary>이번 [PERF] 구간에 보낸 바이트 → 초당 KB</summary>
        string KBps(long bytes) => (bytes / 1024.0 / System.Math.Max(1.0, _perfTicks / (double)NetConfig.TickRate)).ToString("0.0");

        void ServerTickBody()
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            PumpNetwork();
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            Tick++;
            if (Tick % 30 == 0)
            {
                CheckTimeouts();
                FillWithBots();
                PresenceTick();
                GoalTick();
            }
            if (BotCount > 0 && (_botState == null || Tick % 6 == 0)) _botState = Mode.PublicState();
            float dt = Time.fixedDeltaTime;
            Map.RoundStartTick = Mode.RoundStartTick;
            Map.UpdateWorld(Tick);
            // 전용 서버는 물리 자동 시뮬레이션을 끈다(Bootstrap) → 순간이동한 몸체 위치를 직접 반영 (바뀐 것만 처리하므로 가볍다)
            if (Physics.simulationMode == SimulationMode.Script) Physics.SyncTransforms();
            long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
            foreach (ServerPlayer sp in _players.Values)
            {
                sp.Body.Frozen = sp.AwaySinceMs > 0 || Mode.IsFrozen(sp.PeerId);
                if (sp.Bot != null) SimulateOne(sp, sp.Bot.Think(sp.Body, Map, Mode, _botState, Tick), dt);
                else StepPlayer(sp, dt);
            }
            long t3 = System.Diagnostics.Stopwatch.GetTimestamp();
            Mode.ServerTick(Tick);
            long t4 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (BotCount > 0 && Mode.Phase == "results") BotEmotes();
            if (Tick % SnapshotInterval == 0) SendSnapshot();
            int sinceState = Tick - _lastStateTick;
            if ((Mode.Dirty && sinceState >= NetConfig.StateMinIntervalTicks) || sinceState >= 30) BroadcastModeState();
            long t5 = System.Diagnostics.Stopwatch.GetTimestamp();
            Section(0, t1 - t0); Section(1, t2 - t1); Section(2, t3 - t2); Section(3, t4 - t3); Section(4, t5 - t4);
        }

        // ------------------------------------------------------------------ 네트워크 이벤트

        void PumpNetwork()
        {
            int now = NowMs;
            for (int i = _closeLater.Count - 1; i >= 0; i--)
            {
                if (now >= _closeLater[i].atMs)
                {
                    _net.Disconnect(_closeLater[i].peer);
                    _closeLater.RemoveAt(i);
                }
            }
            while (_net.Poll(out WsServer.Event e))
            {
                switch (e.Kind)
                {
                    case WsServer.EventKind.Connected:
                        _pending[e.PeerId] = NowMs;
                        Debug.Log($"[SERVER] peer {e.PeerId} connected (awaiting hello)");
                        break;
                    case WsServer.EventKind.Disconnected:
                        OnDisconnected(e.PeerId);
                        break;
                    case WsServer.EventKind.Text:
                        OnText(e.PeerId, e.Text);
                        break;
                    case WsServer.EventKind.Binary:
                        if (e.Data.Length > 0 && e.Data[0] == NetConfig.MsgInput) OnInput(PlayerOf(e.PeerId), e.Data);
                        else Violation(PlayerOf(e.PeerId), "binary_type");
                        break;
                }
            }
        }

        /// <summary>연결 번호 → 플레이어 번호 (입장 전·버려진 연결은 -1)</summary>
        int PlayerOf(int conn) => _connToPlayer.TryGetValue(conn, out int pid) ? pid : -1;

        void OnText(int conn, string text)
        {
            int pid = PlayerOf(conn);
            ControlMessage m = ControlMessage.FromJson(text);
            if (m == null)
            {
                Violation(pid, "bad_json");
                return;
            }
            switch (m.t)
            {
                case "hello": OnHello(conn, m); break;
                case "emote": OnEmote(pid, m.emote); break;
                case "leave":
                    // 스스로 나감 → 자리를 남기지 않는다
                    if (_players.TryGetValue(pid, out ServerPlayer lp) && lp.Conn == conn) lp.Leaving = true;
                    break;
                case "start":
                    // 방장이 "지금 시작"을 누름 → 모두 함께 카운트다운
                    if (!_players.ContainsKey(pid)) break;
                    string err = Mode.HostStart(pid);
                    if (err != "") NotifyPlayer(pid, err);
                    else Count("host_starts");
                    break;
                default:
                    if (!OnSocialText(pid, m)) Violation(pid, "unknown_message");
                    break;
            }
        }

        void OnDisconnected(int conn)
        {
            _pending.Remove(conn);
            if (!_connToPlayer.TryGetValue(conn, out int pid)) return;
            _connToPlayer.Remove(conn);
            if (!_players.TryGetValue(pid, out ServerPlayer sp) || sp.Conn != conn) return; // 이미 새 연결로 넘어감
            if (sp.Kicked || sp.Leaving || ReconnectGraceMs <= 0) RemovePlayer(sp);
            else GoAway(sp);
        }

        /// <summary>연결만 끊김: 자리(위치·점수)를 ReconnectGraceMs 동안 남겨 두고 멈춰 둔다</summary>
        void GoAway(ServerPlayer sp)
        {
            if (sp.AwaySinceMs > 0) return;
            sp.AwaySinceMs = NowMs;
            sp.InputQueue.Clear();
            sp.LastMove = default;
            Count("away");
            Debug.Log($"[SERVER] player {sp.PeerId} ({sp.Nickname}) disconnected — holding seat for {ReconnectGraceMs / 1000}s");
        }

        void RemovePlayer(ServerPlayer sp)
        {
            if (!_players.Remove(sp.PeerId)) return;
            if (sp.Bot != null) BotCount--;
            _connToPlayer.Remove(sp.Conn);
            _ = RecordSession(sp);
            Mode.OnPlayerLeft(sp.PeerId);
            if (sp.Body != null) Destroy(sp.Body.gameObject);
            Count("left");
            Debug.Log($"[SERVER] player {sp.PeerId} ({sp.Nickname}) left");
            BroadcastText(new ControlMessage { t = "left", peer_id = sp.PeerId }.ToJson());
            if (sp.PeerId == Mode.HostId) PickNewHost();
        }

        // ------------------------------------------------------------------ 방장 (친구 방·내 PC 서버에서만)

        /// <summary>
        /// 들어온 사람이 방장인지 정한다. transfer로 방장 표시를 받아 온 사람(claim)이 임시 방장보다 우선.
        /// partySize = 방장과 함께 옮겨 온 인원 (모두 도착하면 미니게임이 바로 시작한다)
        /// </summary>
        void ConsiderHost(ServerPlayer sp, bool claim, int partySize)
        {
            if (!Mode.Party || sp.Bot != null) return;
            bool hostHere = Mode.HostId >= 0 && _players.ContainsKey(Mode.HostId);
            if (claim && !_hostClaimed)
            {
                SetHost(sp, true);
                Mode.PartySize = Mathf.Clamp(partySize, 0, MaxPlayers);
            }
            else if (!hostHere) SetHost(sp, false);
        }

        void SetHost(ServerPlayer sp, bool claimed)
        {
            if (Mode.HostId == sp.PeerId && _hostClaimed == claimed) return;
            Mode.HostId = sp.PeerId;
            _hostClaimed = claimed;
            Mode.Dirty = true;
            Debug.Log($"[SERVER] host = {sp.PeerId} ({sp.Nickname}){(claimed ? " [party host]" : "")}");
        }

        /// <summary>방장이 나가면 가장 먼저 들어온 사람이 이어받는다</summary>
        void PickNewHost()
        {
            ServerPlayer next = null;
            foreach (ServerPlayer o in _players.Values)
            {
                if (o.Bot != null || o.Kicked || o.Leaving) continue;
                if (next == null || (o.AwaySinceMs == 0 && next.AwaySinceMs > 0) || (o.AwaySinceMs > 0 == next.AwaySinceMs > 0 && o.JoinedMs < next.JoinedMs)) next = o;
            }
            Mode.HostId = -1;
            _hostClaimed = false;
            Mode.PartySize = 0;
            Mode.Dirty = true;
            if (next == null) return;
            SetHost(next, false);
            NotifyPlayer(next.PeerId, "!이제 내가 방장이에요");
        }

        void CheckTimeouts()
        {
            int now = NowMs;
            var expired = new List<int>();
            foreach (var kv in _pending)
            {
                if (now - kv.Value > NetConfig.HelloTimeoutMs) expired.Add(kv.Key);
            }
            foreach (int id in expired) Reject(id, "hello_timeout");

            foreach (ServerPlayer sp in new List<ServerPlayer>(_players.Values))
            {
                if (sp.Bot != null) continue;
                if (sp.AwaySinceMs > 0)
                {
                    if (now - sp.AwaySinceMs > ReconnectGraceMs)
                    {
                        Count("away_expired");
                        Debug.Log($"[SERVER] player {sp.PeerId} ({sp.Nickname}) did not come back in {ReconnectGraceMs / 1000}s — removing");
                        RemovePlayer(sp);
                    }
                    continue;
                }
                if (sp.Kicked || now - sp.LastInputMs <= NetConfig.InputSilenceMs) continue;
                // 연결은 열려 있다고 나오지만 입력이 끊김 (회선이 조용히 끊긴 경우) → 연결을 끊고 자리만 남김
                Count("silent_dropped");
                Debug.Log($"[SERVER] player {sp.PeerId} ({sp.Nickname}) silent — disconnecting");
                _connToPlayer.Remove(sp.Conn);
                _net.Disconnect(sp.Conn);
                if (ReconnectGraceMs > 0 && !sp.Leaving) GoAway(sp);
                else RemovePlayer(sp);
            }
        }

        // ------------------------------------------------------------------ 입장

        async void OnHello(int peerId, ControlMessage d)
        {
            if (!_pending.ContainsKey(peerId))
            {
                Violation(peerId, "unexpected_hello");
                return;
            }
            if (_verifying.Contains(peerId))
            {
                Reject(peerId, "duplicate_hello");
                return;
            }
            if (d.protocol != NetConfig.ProtocolVersion)
            {
                Reject(peerId, "version_mismatch");
                return;
            }
            ServerPlayer resumeSp = FindResumable(d.resume);
            if (HumanCount >= MaxPlayers && resumeSp == null)
            {
                Reject(peerId, "room_full");
                return;
            }
            string nickname = SanitizeNickname(d.nickname);
            if (nickname == "")
            {
                Reject(peerId, "bad_nickname");
                return;
            }
            // 토큰 확인 (Firebase 모드는 공개키를 받느라 기다릴 수 있음 → 그동안 연결이 끊겼는지 다시 본다)
            _verifying.Add(peerId);
            VerifyResult auth;
            try
            {
                auth = await VerifyToken(d.token, peerId);
            }
            finally
            {
                _verifying.Remove(peerId);
            }
            if (this == null || !_pending.ContainsKey(peerId)) return; // 확인 중 서버가 꺼졌거나 연결이 끊김·시간 초과
            if (!auth.Ok)
            {
                Debug.Log($"[SERVER] auth failed for peer {peerId}: {auth.Reason}");
                Reject(peerId, "auth_failed");
                return;
            }
            // 같은 세션 토큰 + 같은 계정 → 남겨 둔 자리를 이어받는다
            resumeSp = FindResumable(d.resume);
            if (resumeSp != null && (AuthMode == "dev" || resumeSp.Uid == auth.Uid))
            {
                Resume(peerId, resumeSp);
                return;
            }

            // 저장된 프로필이 있으면 클라이언트가 보낸 값 대신 그것을 쓴다 (서버가 기준)
            int color = Appearance.SanitizeColor(d.color);
            int hat = Appearance.SanitizeHat(d.hat);
            int level = 0; // 0 = 모름 (이름표에 안 보임)
            bool xpFailed = false;
            var daily = new DailyState();
            bool dailyKnown = false;
            int title = 0;
            var friends = new List<Friend>();
            if (Records != null && !auth.Uid.StartsWith("dev:"))
            {
                Task<DocResult> profTask = _dataFs != null ? _dataFs.GetDoc("profiles/" + auth.Uid)
                        : Task.FromResult(new DocResult { Ok = false, Status = 404, Data = new Dictionary<string, object>() }),
                    statsTask = Records.Read(auth.Uid);
                DocResult prof = await profTask, stats = await statsTask;
                if (this == null || !_pending.ContainsKey(peerId)) return;
                if (stats.Ok || stats.Status == 404)
                {
                    level = Progression.LevelForXp(stats.Ok ? MiniJson.Long(stats.Data, "xp") : 0);
                    daily = stats.Ok ? DailyState.FromMap(MiniJson.Obj(stats.Data, "daily")) : new DailyState();
                    dailyKnown = true;
                    if (stats.Ok)
                    {
                        title = Titles.Allowed(d.title, stats.Data);
                        if (stats.Data.TryGetValue("friends", out object fl)) friends = Friend.FromList(fl);
                    }
                }
                else
                {
                    xpFailed = true;
                    Count("data_errors");
                }
                if (prof.Ok)
                {
                    string stored = SanitizeNickname(MiniJson.Str(prof.Data, "nickname"));
                    if (stored != "") nickname = stored;
                    var app = MiniJson.Obj(prof.Data, "appearance");
                    if (app != null)
                    {
                        color = Appearance.SanitizeColor(MiniJson.Long(app, "color"));
                        hat = Appearance.SanitizeHat(MiniJson.Long(app, "hat"));
                    }
                }
                else if (prof.Status != 404)
                {
                    Count("data_errors");
                }
            }
            // 레벨 보상은 서버가 확인한다. 기록을 잠깐 못 읽은 것이면 빼앗지 않는다
            if (!xpFailed)
            {
                color = Appearance.AllowedColor(color, Mathf.Max(level, 1));
                hat = Appearance.AllowedHat(hat, Mathf.Max(level, 1));
            }
            if (HumanCount >= MaxPlayers)
            {
                Reject(peerId, "room_full");
                return;
            }
            // 같은 계정으로 또 접속 → 먼저 있던 쪽을 내보냄 (계정당 1명)
            foreach (ServerPlayer other in new List<ServerPlayer>(_players.Values))
            {
                if (other.Uid == auth.Uid && !other.Kicked) Kick(other.PeerId, "logged_in_elsewhere");
            }

            _pending.Remove(peerId);
            var sp = new ServerPlayer
            {
                PeerId = peerId,
                Conn = peerId,
                SessionToken = NewSessionToken(),
                Uid = auth.Uid,
                Color = color,
                Hat = hat,
                Level = level,
                JoinedMs = NowMs,
                Nickname = nickname,
                Platform = d.platform == "mobile" ? "mobile" : "pc",
                SpawnIndex = FreeSpawnIndex(),
                RateWindowMs = NowMs,
                LastInputMs = NowMs,
                Daily = daily,
                DailyKnown = dailyKnown,
                Title = title,
                Friends = friends,
            };
            sp.Body = NewBody(peerId);
            _players[peerId] = sp;
            _connToPlayer[peerId] = peerId;
            sp.Body.Teleport(Mode.OnPlayerJoined(peerId, nickname));
            ReplaceLookalikeBots(color);
            ConsiderHost(sp, d.host, d.party_size);
            if (Mode.HostId == peerId && !string.IsNullOrEmpty(d.rule)) Mode.SetHostRule(d.rule);
            Count("joined");

            var roster = new List<PlayerInfo>();
            foreach (ServerPlayer other in _players.Values) roster.Add(Info(other));
            _net.SendText(peerId, new ControlMessage
            {
                t = "welcome",
                peer_id = peerId,
                map_id = Map.MapId,
                mode_id = Mode.ModeId,
                tick = Tick,
                players = roster.ToArray(),
                session = sp.SessionToken, server_version = BuildInfo.Version,
            }.ToJson());
            _net.SendText(peerId, ModeStateJson());
            BroadcastText(new ControlMessage { t = "joined", player = Info(sp) }.ToJson(), peerId);
            Debug.Log($"[SERVER] player {peerId} joined as '{nickname}' ({sp.Platform}) [{_players.Count}/{MaxPlayers}]");
        }

        // ------------------------------------------------------------------ 봇 (빈자리 채우기)

        /// <summary>
        /// 기다리는 동안 사람이 모자라면 봇을 0.5초에 하나씩 넣어 ModeCfg.FillTo 명을 맞춘다.
        /// 사람이 더 들어오면 봇이 빠지고, 사람이 모두 나가면 봇도 모두 나간다.
        /// </summary>
        void FillWithBots()
        {
            if (Mode.IsLobby || ModeCfg.FillTo <= 0) return;
            if (HumanCount == 0)
            {
                foreach (ServerPlayer sp in new List<ServerPlayer>(_players.Values)) RemovePlayer(sp);
                _botState = null;
                return;
            }
            if (Mode.Phase != "waiting") return;
            int want = Mathf.Max(0, Mathf.Min(Mode.BotFillTo(ModeCfg.FillTo, HumanCount), MaxPlayers) - HumanCount);
            if (BotCount < want) AddBot();
            while (BotCount > want)
            {
                ServerPlayer last = null;
                foreach (ServerPlayer sp in _players.Values)
                {
                    if (sp.Bot != null && (last == null || sp.PeerId > last.PeerId)) last = sp;
                }
                RemovePlayer(last);
            }
        }

        /// <summary>새로 온 사람과 색이 비슷한 봇은 내보낸다. FillWithBots 가 곧 다른 색으로 다시 채운다 (시작 전에만)</summary>
        void ReplaceLookalikeBots(int color)
        {
            if (Mode.Phase != "waiting") return;
            foreach (ServerPlayer p in new List<ServerPlayer>(_players.Values))
                if (p.Bot != null && Appearance.LooksAlike(p.Color, color)) RemovePlayer(p);
        }

        void AddBot()
        {
            int i = 0;
            while (_players.ContainsKey(BotBrain.FirstId + i)) i++;
            List<int> people = new List<int>(), bots = new List<int>();
            foreach (ServerPlayer p in _players.Values) (p.Bot != null ? bots : people).Add(p.Color);
            var brain = new BotBrain(i, _botRng, BotBrain.PickColor(i, people, bots));
            var sp = new ServerPlayer
            {
                PeerId = brain.Id, Bot = brain, Nickname = brain.Nickname, Color = brain.Color, Hat = brain.Hat,
                Platform = "bot", JoinedMs = NowMs, SpawnIndex = FreeSpawnIndex(),
            };
            sp.Body = NewBody(brain.Id);
            _players[brain.Id] = sp;
            BotCount++;
            sp.Body.Teleport(Mode.OnPlayerJoined(brain.Id, brain.Nickname));
            Count("bots");
            BroadcastText(new ControlMessage { t = "joined", player = Info(sp) }.ToJson());
        }

        void BotEmotes()
        {
            List<(int peer, int emote)> emotes = null;
            foreach (ServerPlayer sp in _players.Values)
            {
                int emote = sp.Bot != null ? sp.Bot.TakeEmote(Mode, Tick) : -1;
                if (emote < 0) continue;
                (emotes ??= new List<(int, int)>()).Add((sp.PeerId, emote));
            }
            if (emotes == null) return;
            foreach (var (peer, emote) in emotes) BroadcastText(new ControlMessage { t = "emote", peer_id = peer, emote = emote }.ToJson());
        }

        PlayerBody NewBody(int peerId)
        {
            var go = new GameObject("P" + peerId);
            go.transform.SetParent(_playersRoot, false);
            go.AddComponent<CharacterController>();
            var body = go.AddComponent<PlayerBody>();
            body.PeerId = peerId;
            body.World = Map;
            return body;
        }

        static string NewSessionToken()
        {
            var b = new byte[16];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(b);
            return System.BitConverter.ToString(b).Replace("-", "").ToLowerInvariant();
        }

        ServerPlayer FindResumable(string token)
        {
            if (string.IsNullOrEmpty(token) || ReconnectGraceMs <= 0) return null;
            foreach (ServerPlayer sp in _players.Values)
            {
                if (sp.SessionToken == token && !sp.Kicked && !sp.Leaving) return sp;
            }
            return null;
        }

        /// <summary>새 연결(conn)이 끊겼던 자리를 이어받는다. 위치·점수·모드 상태 그대로</summary>
        void Resume(int conn, ServerPlayer sp)
        {
            _pending.Remove(conn);
            if (sp.Conn != conn && _connToPlayer.Remove(sp.Conn)) _net.Disconnect(sp.Conn); // 서버가 아직 끊김을 몰랐던 옛 연결
            sp.Conn = conn;
            _connToPlayer[conn] = sp.PeerId;
            sp.AwaySinceMs = 0;
            sp.LastInputMs = NowMs;
            sp.RateWindowMs = NowMs;
            sp.RateCount = 0;
            sp.InputQueue.Clear();
            sp.LastSeq = 0; // 새 클라이언트 화면은 입력 번호를 처음부터 센다
            sp.Ack = 0;
            sp.Credit = 0f;
            sp.Resumes++;
            Count("resumed");
            var roster = new List<PlayerInfo>();
            foreach (ServerPlayer other in _players.Values) roster.Add(Info(other));
            _net.SendText(conn, new ControlMessage
            {
                t = "welcome", peer_id = sp.PeerId, map_id = Map.MapId, mode_id = Mode.ModeId, tick = Tick,
                players = roster.ToArray(), session = sp.SessionToken, server_version = BuildInfo.Version, resumed = true,
            }.ToJson());
            _net.SendText(conn, ModeStateJson());
            Debug.Log($"[SERVER] player {sp.PeerId} ({sp.Nickname}) resumed on connection {conn}");
        }

        public static string SanitizeNickname(string v)
        {
            if (v == null) return "";
            string s = v.Trim();
            if (s.Length < NetConfig.NicknameMin || s.Length > NetConfig.NicknameMax) return "";
            return NickRe.IsMatch(s) ? s : "";
        }

        static PlayerInfo Info(ServerPlayer sp) => new PlayerInfo
        {
            peer_id = sp.PeerId,
            nickname = sp.Nickname,
            platform = sp.Platform,
            color = sp.Color,
            hat = sp.Hat,
            level = sp.Level,
            title = sp.Title,
            pos = sp.Body.transform.position,
        };

        int FreeSpawnIndex()
        {
            var used = new HashSet<int>();
            foreach (ServerPlayer sp in _players.Values) used.Add(sp.SpawnIndex);
            int i = 0;
            while (used.Contains(i)) i++;
            return i;
        }

        void Reject(int peerId, string reason)
        {
            _pending.Remove(peerId);
            Count("rejected:" + reason);
            Debug.Log($"[SERVER] rejecting peer {peerId}: {reason}");
            _net.SendText(peerId, new ControlMessage { t = "reject", reason = reason }.ToJson());
            _closeLater.Add((peerId, NowMs + 300)); // 거절 메시지가 전달될 시간을 준 뒤 연결 종료
        }

        void Kick(int peerId, string reason)
        {
            if (!_players.TryGetValue(peerId, out ServerPlayer sp)) return;
            Count("kicked:" + reason);
            Debug.Log($"[SERVER] kicking player {peerId}: {reason}");
            sp.InputQueue.Clear();
            sp.Kicked = true;
            if (sp.AwaySinceMs > 0)
            {
                RemovePlayer(sp); // 연결이 없는 남겨 둔 자리 → 바로 정리
                return;
            }
            _net.SendText(sp.Conn, new ControlMessage { t = "reject", reason = reason }.ToJson());
            _closeLater.Add((sp.Conn, NowMs + 300));
        }

        void Violation(int peerId, string what)
        {
            Count("invalid_packets");
            if (!_players.TryGetValue(peerId, out ServerPlayer sp) || sp.Kicked) return;
            sp.Violations++;
            if (sp.Violations >= NetConfig.MaxViolations) Kick(peerId, "too_many_violations");
        }

        // ------------------------------------------------------------------ 입력 & 시뮬레이션

        void OnInput(int peerId, byte[] packet)
        {
            if (!_players.TryGetValue(peerId, out ServerPlayer sp) || sp.Kicked) return;
            int now = NowMs;
            sp.LastInputMs = now;
            if (now - sp.RateWindowMs >= 1000)
            {
                sp.RateWindowMs = now;
                sp.RateCount = 0;
            }
            sp.RateCount++;
            if (sp.RateCount > NetConfig.FloodKickPacketsPerSec)
            {
                Kick(peerId, "input_flood");
                return;
            }
            if (sp.RateCount > NetConfig.MaxInputPacketsPerSec)
            {
                sp.DroppedInputs++;
                return;
            }
            List<PlayerInputFrame> inputs = InputCodec.Decode(packet);
            if (inputs == null)
            {
                Violation(peerId, "input_format");
                return;
            }
            foreach (PlayerInputFrame inp in inputs)
            {
                if (inp.Seq <= sp.LastSeq) continue; // 중복 전송분 (정상)
                if (inp.Seq > sp.LastSeq + NetConfig.MaxSeqJump)
                {
                    Violation(peerId, "seq_jump");
                    continue;
                }
                if (sp.LastSeq > 0 && inp.Seq > sp.LastSeq + 1) sp.LostInputs += inp.Seq - sp.LastSeq - 1;
                sp.InputQueue.Add(inp);
                sp.LastSeq = inp.Seq;
            }
            // 대기열이 길면 오래된 입력을 버려 지연을 제한 (점프 입력은 다음 입력으로 넘긴다)
            while (sp.InputQueue.Count > NetConfig.MaxInputQueue)
            {
                PlayerInputFrame dropped = sp.InputQueue[0];
                sp.InputQueue.RemoveAt(0);
                sp.Ack = dropped.Seq;
                sp.DroppedInputs++;
                if (dropped.Jump)
                {
                    PlayerInputFrame next = sp.InputQueue[0];
                    next.Jump = true;
                    sp.InputQueue[0] = next;
                }
            }
        }

        /// <summary>
        /// 시간 예산 방식 입력 소비: 매 틱 credit +1 (최대 InputCreditMax), 입력 1개에 1 소모.
        /// 늦게 온 입력은 다음 틱에 몰아서 처리 → 클라이언트 예측과 정확히 일치. 평균 처리량은 틱레이트를 넘지 못한다.
        /// credit이 가득 찰 때까지(약 0.33초) 입력이 없으면 직전 이동으로 최대 0.5초 외삽, 그 뒤로는 제자리.
        /// </summary>
        void StepPlayer(ServerPlayer sp, float dt)
        {
            if (sp.Kicked) return;
            sp.Credit = Mathf.Min(sp.Credit + 1f, NetConfig.InputCreditMax);
            int processed = 0;
            while (sp.InputQueue.Count > 0 && sp.Credit >= 1f && processed < NetConfig.MaxInputsPerTick)
            {
                PlayerInputFrame input = sp.InputQueue[0];
                sp.InputQueue.RemoveAt(0);
                sp.Ack = input.Seq;
                sp.AckTick = Tick;
                sp.LastMove = input;
                sp.Credit -= 1f;
                processed++;
                SimulateOne(sp, input, dt);
            }
            if (processed > 0)
            {
                sp.ExtrapolatedRun = 0;
            }
            else if (sp.Credit >= NetConfig.InputCreditMax)
            {
                PlayerInputFrame ex = sp.ExtrapolatedRun < NetConfig.MaxExtrapolateTicks ? sp.LastMove : new PlayerInputFrame();
                ex.Jump = false;
                ex.Interact = false;
                ex.Use = false;
                sp.Credit -= 1f;
                sp.StarvedTicks++;
                sp.ExtrapolatedRun++;
                SimulateOne(sp, ex, dt);
            }
        }

        void SimulateOne(ServerPlayer sp, PlayerInputFrame input, float dt)
        {
            Vector3 before = sp.Body.transform.position;
            bool wasOnFloor = sp.Body.OnFloor;
            if (input.Interact && (!Mode.CanShove(sp.PeerId) || !PlayerBody.CanShoveNow(sp.Body))) input.Interact = false; // 쿨다운 중에는 돌진도 없다
            sp.Body.Simulate(input, dt, Tick);
            Vector3 after = sp.Body.transform.position;
            Mode.TrackPlayer(sp.PeerId, after, sp.Body.StunTime > 0f, sp.Body.OnFloor, sp.Body.DiveTime);
            PlayerBody b = sp.Body;
            // 속도 기록은 깨끗한 걸음만 (넉백·부스트·발판·보호막 중에는 6.5m/s를 넘을 수 있다)
            if (wasOnFloor && b.OnFloor && b.StunTime <= 0f && b.BoostTime <= 0f && b.FloorMover < 0 && b.ShieldTime <= 0f)
            {
                sp.MaxSpeed = Mathf.Max(sp.MaxSpeed, new Vector2(after.x - before.x, after.z - before.z).magnitude / dt);
            }
            if (after.y < Map.KillHeight)
            {
                Vector3? p = Mode.OnFell(sp.PeerId);
                sp.Body.Teleport(p ?? Mode.SpectatorPoint());
                sp.Respawns++;
            }
            else if (b.StunTime <= 0f && !b.Frozen)
            {
                if (input.Interact) Shove(sp);
                if (input.Use) Mode.UseItem(sp.PeerId, b.FacingYaw);
            }
        }

        /// <summary>밀치기: 규칙(사거리·쿨다운·결과)은 모드가 정하고, 여기서는 모두에게 모습만 알린다</summary>
        void Shove(ServerPlayer sp)
        {
            List<int> hit = Mode.Shove(sp.PeerId, sp.Body.FacingYaw);
            if (hit == null) return;
            BroadcastText(new ControlMessage { t = "shove", peer_id = sp.PeerId, target = string.Join(",", hit) }.ToJson());
        }

        void SendSnapshot()
        {
            if (_players.Count == 0) return;
            _entries.Clear();
            foreach (ServerPlayer sp in _players.Values)
            {
                PlayerBody b = sp.Body;
                _entries.Add(new SnapshotEntry
                {
                    Id = sp.PeerId,
                    Pos = b.transform.position,
                    Vel = b.Velocity,
                    Yaw = b.FacingYaw,
                    Air = b.AirTime,
                    Stun = b.StunTime,
                    Boost = b.BoostTime,
                    JumpBoost = b.JumpBoostTime,
                    Shield = b.ShieldTime,
                    Dive = b.DiveTime,
                    Mover = (sbyte)b.FloorMover,
                    Flags = (byte)((b.OnFloor ? SnapshotEntry.FlagGrounded : 0) | (b.Frozen ? SnapshotEntry.FlagFrozen : 0) | (Mode.IsOut(sp.PeerId) ? SnapshotEntry.FlagOut : 0)),
                    Ack = sp.Ack,
                    AckTick = sp.AckTick,
                });
            }
            // 받는 사람마다 다르다: ack 는 본인 것만, 붐비는 방에서 먼 사람은 두 번에 한 번 (SnapshotPacker).
            // 탈락해서 구경하는 사람은 자기 몸에서 먼 곳을 볼 수 있으므로 모두 그대로 보낸다.
            // 밀린 연결에서는 건너뛰어도 되는 메시지(droppable)
            _packer.Begin(Tick, _entries);
            bool busy = _players.Count > NetConfig.BusyRoomPlayers;
            foreach (ServerPlayer sp in _players.Values)
            {
                if (!Reachable(sp)) continue;
                byte[] frame = WsServer.BinaryFrame(_packer.For(sp.PeerId, busy && !Mode.IsOut(sp.PeerId)));
                LastSnapshotBytes = frame.Length;
                _net.SendFrame(sp.Conn, frame, true);
                SentSnapshotBytes += frame.Length;
                _perfSnapBytes += frame.Length;
            }
        }

        /// <summary>점검용: 마지막으로 보낸 스냅샷 한 개의 크기 (바이트, 받는 사람마다 다름)</summary>
        public int LastSnapshotBytes { get; private set; }

        void OnEmote(int peerId, int emoteId)
        {
            if (!_players.TryGetValue(peerId, out ServerPlayer sp)) return;
            if (emoteId < 0 || emoteId >= NetConfig.Emotes.Length)
            {
                Violation(peerId, "emote_id");
                return;
            }
            int now = NowMs;
            if (now < sp.NextEmoteMs) return; // 쿨다운 중 (스팸 방지, 위반으로 치지는 않음)
            sp.NextEmoteMs = now + NetConfig.EmoteCooldownMs;
            BroadcastText(new ControlMessage { t = "emote", peer_id = peerId, emote = emoteId }.ToJson());
        }

        /// <summary>메시지를 받을 수 있는 사람 (봇·추방 중·끊겨서 자리만 남은 사람 제외)</summary>
        static bool Reachable(ServerPlayer sp) => sp.Bot == null && !sp.Kicked && sp.AwaySinceMs == 0;

        /// <summary>접속 중인 모두에게 같은 메시지: 인코딩·프레임은 한 번만 만든다 (예전에는 사람마다 새로 만들었다)</summary>
        void BroadcastText(string json, int exceptConn = -1, bool modeState = false)
        {
            byte[] frame = null;
            foreach (ServerPlayer sp in _players.Values)
            {
                if (!Reachable(sp) || sp.Conn == exceptConn) continue;
                frame ??= WsServer.TextFrame(json);
                _net.SendFrame(sp.Conn, frame, false);
                if (modeState)
                {
                    SentStateBytes += frame.Length;
                    _perfStateBytes += frame.Length;
                }
                else
                {
                    SentOtherBytes += frame.Length;
                    _perfOtherBytes += frame.Length;
                }
            }
        }

        // ------------------------------------------------------------------ 게임 모드가 부르는 일 (IModeHost)

        public Vector3 GetPlayerPos(int peerId) =>
            _players.TryGetValue(peerId, out ServerPlayer sp) ? sp.Body.transform.position : Vector3.zero;

        public void TeleportPlayer(int peerId, Vector3 pos)
        {
            if (!_players.TryGetValue(peerId, out ServerPlayer sp)) return;
            sp.Body.Teleport(pos);
            if (Map.StartYaw != null) sp.Body.FacingYaw = Map.StartYaw.Value; // 출발선에서 모두 코스를 바라보게
        }

        /// <summary>아이템 효과 (모드가 획득을 판정한 뒤). kind: speed / jump / shield</summary>
        public void GiveItem(int peerId, string kind, float secs)
        {
            if (!_players.TryGetValue(peerId, out ServerPlayer sp)) return;
            PlayerBody b = sp.Body;
            switch (kind)
            {
                case "speed": b.BoostTime = Mathf.Max(b.BoostTime, secs); break;
                case "jump": b.JumpBoostTime = Mathf.Max(b.JumpBoostTime, secs); break;
                case "shield": b.ShieldTime = Mathf.Max(b.ShieldTime, secs); break;
            }
        }

        /// <summary>모드가 넘어뜨림 (번개·충격파). 보호막이면 막힌다. 클라이언트는 스냅샷 보정으로 따라온다.</summary>
        public bool KnockPlayer(int peerId, Vector3 impulse, float stun) =>
            _players.TryGetValue(peerId, out ServerPlayer sp) && sp.Body.Knock(impulse, stun);

        public void ShowHit(string kind, int from, List<int> targets)
        {
            BroadcastText(new ControlMessage { t = "hit", text = kind, peer_id = from, target = string.Join(",", targets) }.ToJson());
        }

        public void NotifyPlayer(int peerId, string text)
        {
            if (_players.TryGetValue(peerId, out ServerPlayer sp) && sp.Bot == null && !sp.Kicked && sp.AwaySinceMs == 0)
            {
                _net.SendText(sp.Conn, new ControlMessage { t = "notice", text = text }.ToJson());
            }
        }

        /// <summary>다른 서버(로비/미니게임)로 보낸다. 클라이언트가 스스로 끊고 새 주소로 접속.</summary>
        public void TransferPlayer(int peerId, string route, string target) => TransferPlayer(peerId, route, target, 0);

        /// <summary>partySize > 0 이면 방장에게 "함께 옮겨 가는 인원"을 실어 보낸다 (도착한 서버가 방장·인원을 안다)</summary>
        void TransferPlayer(int peerId, string route, string target, int partySize)
        {
            if (!_players.TryGetValue(peerId, out ServerPlayer sp)) return;
            WaitForSaves(new List<ServerPlayer> { sp }, () => SendTransfer(peerId, route, target, partySize));
        }

        /// <summary>다음 서버가 옛 기록을 읽지 않도록: 판 기록 저장이 끝날 때까지 (최대 SaveWaitSeconds) 기다렸다가 한다</summary>
        void WaitForSaves(List<ServerPlayer> players, System.Action then)
        {
            bool busy = false;
            foreach (ServerPlayer p in players) busy |= p.PendingSave != null && !p.PendingSave.IsCompleted;
            if (!busy)
            {
                then();
                return;
            }
            Count("transfer_waited");
            StartCoroutine(WaitForSavesRoutine(players, then));
        }

        System.Collections.IEnumerator WaitForSavesRoutine(List<ServerPlayer> players, System.Action then)
        {
            float end = Time.realtimeSinceStartup + SaveWaitSeconds;
            while (Time.realtimeSinceStartup < end)
            {
                bool busy = false;
                foreach (ServerPlayer p in players) busy |= p.PendingSave != null && !p.PendingSave.IsCompleted;
                if (!busy) break;
                yield return null;
            }
            if (Time.realtimeSinceStartup >= end) Count("transfer_wait_timeout");
            then();
        }

        const float SaveWaitSeconds = 3f;

        void SendTransfer(int peerId, string route, string target, int partySize)
        {
            if (!_players.TryGetValue(peerId, out ServerPlayer sp) || !Reachable(sp)) return;
            bool host = Mode.Party && peerId == Mode.HostId;
            Count("transfers");
            Debug.Log($"[SERVER] transfer {peerId} ({sp.Nickname}) -> {route} [{target}]{(host ? " (host)" : "")}");
            _net.SendText(sp.Conn, new ControlMessage
            {
                t = "transfer", route = route, target = target, host = host, party_size = host ? partySize : 0,
            }.ToJson());
        }

        public void TransferGroup(List<int> peerIds, string route, string target)
        {
            var members = new List<ServerPlayer>();
            foreach (int id in peerIds)
                if (_players.TryGetValue(id, out ServerPlayer m)) members.Add(m);
            var ids = new List<int>(peerIds);
            WaitForSaves(members, () => SendGroup(ids, route, target));
        }

        void SendGroup(List<int> peerIds, string route, string target)
        {
            var reachable = new List<int>();
            foreach (int id in peerIds)
            {
                if (_players.TryGetValue(id, out ServerPlayer sp) && Reachable(sp)) reachable.Add(id);
            }
            if (reachable.Count == 0) return;
            // 첫 사람이 다음 서버의 방장 (일행 인원을 실어 감) → 다 모이면 바로 시작
            for (int i = 0; i < reachable.Count; i++)
            {
                ServerPlayer sp = _players[reachable[i]];
                Count("transfers");
                Debug.Log($"[SERVER] transfer {sp.PeerId} ({sp.Nickname}) -> {route} [{target}]{(i == 0 ? $" (group lead, {reachable.Count})" : "")}");
                _net.SendText(sp.Conn, new ControlMessage
                {
                    t = "transfer", route = route, target = target, host = i == 0, party_size = i == 0 ? reachable.Count : 0,
                }.ToJson());
            }
        }

        public void TransferAll(string route, string target)
        {
            int humans = 0;
            foreach (ServerPlayer sp in _players.Values)
            {
                if (Reachable(sp)) humans++;
            }
            foreach (int id in new List<int>(_players.Keys)) TransferPlayer(id, route, target, humans);
        }

        string ModeStateJson() => MiniJson.Serialize(new Dictionary<string, object> { { "t", "mode_state" }, { "state", Mode.PublicState() } });

        void BroadcastModeState()
        {
            Mode.Dirty = false;
            _lastStateTick = Tick;
            BroadcastText(ModeStateJson(), -1, true);
        }

        /// <summary>stats 읽기·저장 (SetupData 가 Firestore 로 채운다. 시험은 가짜를 넣는다)</summary>
        public IStatsStore Records;
        /// <summary>시험용: dev 인증에서 dev: 대신 쓸 uid (네트워크로는 바꿀 수 없다)</summary>
        public System.Func<int, string> TestUid;
        /// <summary>오늘의 미션 날짜 (시험에서 바꿔 끼운다)</summary>
        public System.Func<string> DailyToday = () => DailyMissions.DayKey(System.DateTime.UtcNow);

        /// <summary>
        /// 라운드 끝: 결과 로그 + 기록 (경기 수, 승리, 경험치, 모드별 플레이 수) + 오늘의 미션.
        /// 미션 진행은 결과 방송 전에 계산해 내 결과 줄에 싣고, 진행과 경험치는 한 번의 쓰기로 저장한다.
        /// </summary>
        async void OnRoundFinished(List<Dictionary<string, object>> results)
        {
            RoundsCompleted++;
            Debug.Log("[SERVER] ROUND_RESULTS " + MiniJson.Serialize(results));
            var saves = new List<(ServerPlayer sp, Dictionary<string, object> fields, Dictionary<string, long> inc, DailyState before, DailyState after)>();
            var community = new List<(ServerPlayer sp, long xp)>();
            if (Records != null)
            {
                ApplyXpBonus(results);
                string today = DailyToday();
                foreach (Dictionary<string, object> r in results)
                {
                    int peer = (int)MiniJson.Long(r, "peer_id");
                    if (BotBrain.IsBot(peer) || !_players.TryGetValue(peer, out ServerPlayer sp) || sp.Uid == "" || sp.Uid.StartsWith("dev:")) continue;
                    var inc = new Dictionary<string, long> { { "matches", 1 }, { "xp", MiniJson.Long(r, "xp") }, { "plays_" + ModeId, 1 } };
                    if (r["win"] is bool w && w)
                    {
                        inc["wins"] = 1;
                        if (Mode.Show != null && Mode.Show.Final) inc["wins_show"] = 1;
                    }
                    var fields = new Dictionary<string, object>();
                    DailyState before = sp.Daily, after = null;
                    if (sp.DailyKnown && ModeId != "lobby")
                    {
                        DailyUpdate u = DailyMissions.Apply(sp.Daily, today, Mode.CountersFor(peer, r));
                        sp.Daily = after = u.State;
                        r["daily"] = u.ToRowMap();
                        inc["xp"] += u.BonusXp;
                        fields["daily"] = u.State.ToMap();
                        if (u.JustCleared.Count > 0) Count("daily_cleared");
                    }
                    saves.Add((sp, fields, inc, before, after));
                    community.Add((sp, inc["xp"]));
                }
            }
            _ = RecordCommunity(community);
            BroadcastModeState();
            var pending = new List<Task<DocResult>>();
            foreach (var s in saves)
            {
                Task<DocResult> t = Records.SaveRound(s.sp.Uid, s.fields, s.inc);
                s.sp.PendingSave = t;
                pending.Add(t);
            }
            for (int i = 0; i < pending.Count; i++)
            {
                DocResult res = await pending[i];
                if (this == null) return;
                Count(res.Ok ? "stats_written" : "data_errors");
                // 저장 실패: 경험치도 진행도 남지 않았으니 기억도 되돌린다 (다음 판에 같은 보너스를 다시 받는다)
                var s = saves[i];
                if (!res.Ok && s.after != null && s.sp.Daily == s.after) s.sp.Daily = s.before;
            }
        }

        // ------------------------------------------------------------------ 인증·기록

        /// <summary>dev 모드: 모양만 확인하고 피어마다 다른 가짜 uid (중복 접속 판정 안 함)</summary>
        async System.Threading.Tasks.Task<VerifyResult> VerifyToken(string token, int peerId)
        {
            if (string.IsNullOrEmpty(token) || token.Length > NetConfig.TokenMax) return new VerifyResult { Ok = false, Reason = "token_shape" };
            if (_verifier == null) return new VerifyResult { Ok = true, Uid = TestUid != null ? TestUid(peerId) : "dev:" + peerId, Provider = "dev" };
            return await _verifier.Verify(token);
        }

        void SetupData(FirebaseConfig cfg)
        {
            if (string.IsNullOrEmpty(ServiceAccountPath))
            {
                Debug.LogWarning("[SERVER] no service account (--service-account / GOOGLE_APPLICATION_CREDENTIALS) → Firestore disabled (profiles not loaded, stats not saved)");
                return;
            }
            var sa = new ServiceAccount();
            string err = sa.LoadKeyFile(ServiceAccountPath);
            if (err != "")
            {
                Debug.LogError("[SERVER] " + err + " → Firestore disabled");
                return;
            }
            if (sa.ProjectId != "" && sa.ProjectId != cfg.projectId)
            {
                Debug.LogError($"[SERVER] service account project ({sa.ProjectId}) != firebase project ({cfg.projectId}) → Firestore disabled");
                return;
            }
            _dataFs = new FirestoreClient(cfg.projectId, sa.GetAccessToken, cfg.FirestoreBaseUrl);
            if (Records == null) Records = new FirestoreStatsStore(_dataFs);
            if (Social == null) Social = new FirestoreSocialStore(_dataFs);
            Debug.Log("[SERVER] Firestore enabled (service account " + sa.ClientEmail + ")");
        }

        /// <summary>나갈 때 플레이 기록 누적 (원자적 증가). 실패해도 게임에는 영향 없음.</summary>
        async System.Threading.Tasks.Task RecordSession(ServerPlayer sp)
        {
            if (_dataFs == null || sp.Uid == "" || sp.Uid.StartsWith("dev:")) return;
            long secs = System.Math.Max(0, (NowMs - sp.JoinedMs) / 1000);
            DocResult r = await _dataFs.Increment("stats/" + sp.Uid,
                new Dictionary<string, long> { { "sessions", 1 }, { "playSeconds", secs } }, new[] { "lastSeen" });
            if (this == null) return;
            if (r.Ok) Count("stats_written");
            else
            {
                Count("data_errors");
                Debug.LogWarning($"[SERVER] stats write failed for {sp.Uid}: {r.Error}");
            }
        }

        void Count(string key)
        {
            Stats.TryGetValue(key, out int n);
            Stats[key] = n + 1;
        }

        /// <summary>테스트·점검용: 플레이어별 최고 속도와 놓친 입력 등</summary>
        public string Report()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"tick={Tick} players={_players.Count} host={Mode.HostId} skipped_snapshots={_net?.SkippedFrames ?? 0} slow_disconnects={_net?.SlowDisconnects ?? 0}");
            foreach (ServerPlayer sp in _players.Values)
            {
                sb.Append($" | {sp.Nickname}: max_speed={sp.MaxSpeed:0.000} lost={sp.LostInputs} starved={sp.StarvedTicks} dropped={sp.DroppedInputs} violations={sp.Violations}");
            }
            return sb.ToString();
        }

        public float MaxSpeedOf(string nickname)
        {
            foreach (ServerPlayer sp in _players.Values)
            {
                if (sp.Nickname == nickname) return sp.MaxSpeed;
            }
            return -1f;
        }
    }
}
