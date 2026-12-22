using System;
using System.Collections.Generic;
using System.Linq;
using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>게임 모드가 서버에 부탁하는 일 (GameServer가 구현). 위치는 Unity 좌표.</summary>
    public interface IModeHost
    {
        Vector3 GetPlayerPos(int peerId);
        void TeleportPlayer(int peerId, Vector3 pos);
        void GiveItem(int peerId, string kind, float secs);
        /// <summary>넘어뜨렸으면 true (보호막이 막으면 false)</summary>
        bool KnockPlayer(int peerId, Vector3 impulse, float stun);
        void NotifyPlayer(int peerId, string text);
        /// <summary>부딪힘·폭발을 모두의 화면에 보여 준다. kind: "bowl" 볼링, "shock" 충격파, "boom" 폭탄, "slip" 바나나</summary>
        void ShowHit(string kind, int from, List<int> targets);
        void TransferPlayer(int peerId, string route, string target);
        void TransferAll(string route, string target);
        /// <summary>여러 명을 한 일행으로 보낸다: 첫 사람이 방장, 일행 인원 = peerIds 중 사람 수 (도착한 서버가 다 모이면 바로 시작)</summary>
        void TransferGroup(List<int> peerIds, string route, string target);
    }

    /// <summary>참가자 한 명의 라운드 상태. 모드별 값은 Data에 (공개 상태에 그대로 실린다).</summary>
    public class Entry
    {
        public int PeerId;
        public string Nickname;
        /// <summary>waiting | playing | finished | out | late | lobby</summary>
        public string Status;
        public int Score;
        public readonly Dictionary<string, object> Data = new Dictionary<string, object>();

        public float F(string k) => Data.TryGetValue(k, out object v) ? Convert.ToSingle(v) : 0f;
        public int I(string k) => Data.TryGetValue(k, out object v) ? Convert.ToInt32(v) : 0;
    }

    /// <summary>
    /// 모든 게임 모드의 공통 기반 (Godot game_mode.gd 이식, 서버 전용 규칙). 클라이언트는 PublicState()를 받아 표시만 한다.
    /// 라운드 흐름: waiting(인원 모으기) → countdown(출발선 정렬, 이동 금지) → playing → results → (로비 복귀 | 다시 waiting)
    /// 새 모드 = 이 클래스를 상속해 "모드별 재정의"만 구현 + 맵 + ModeRegistry 등록.
    /// </summary>
    public abstract partial class GameMode
    {
        public IModeHost Server;
        public GameMap Map;
        public string Phase = "waiting";
        public int PhaseEndTick;
        public int RoundStartTick;
        public int Tick;
        public bool Dirty = true;
        public readonly Dictionary<int, Entry> Entries = new Dictionary<int, Entry>();
        public List<Dictionary<string, object>> LastResults = new List<Dictionary<string, object>>();
        public event Action<List<Dictionary<string, object>>> RoundFinished;

        // 시간 설정 (틱). 실행 인자로 조정 (테스트용 단축)
        public int MinPlayers = 2;
        public int WaitingTicks = 10 * 60;
        public int CountdownTicks = 3 * 60;
        public int RoundTicks = 90 * 60;
        public int ResultsTicks = 8 * 60;
        /// <summary>결과 후 돌려보낼 로비 주소 ("" 이면 이 서버에서 다음 라운드 대기)</summary>
        public string LobbyRoute = "";

        // ---- 방장 (친구 방·내 PC 서버). 광장: 방장이 포털에 들어가면 모두 함께 이동. 미니게임: 일행이 다 오면 바로 시작, 방장은 "지금 시작"
        /// <summary>방장 기능이 켜진 서버인지 (공개 서버는 꺼짐: 모르는 사람이 다른 사람을 끌고 가지 않게)</summary>
        public bool Party;
        /// <summary>방장 번호 (-1 = 없음). 서버가 정한다</summary>
        public int HostId = -1;
        /// <summary>방장과 함께 옮겨 온 인원 (방장 포함, 0 = 모름)</summary>
        public int PartySize;
        /// <summary>일행이 다 모이면 이 시간 뒤에 시작 (틱)</summary>
        public int AllHereTicks = 2 * 60;
        bool _allHereAnnounced;

        // ---- 공통 재미 요소: 아이템 상자 + 판마다 랜덤 이벤트
        public static readonly string[] ItemKinds = { "speed", "jump", "shield", "bolt", "shock", "mystery" };
        static readonly Dictionary<string, string> ItemNames = new Dictionary<string, string>
        {
            { "speed", "속도 UP" }, { "jump", "점프 강화" }, { "shield", "보호막" }, { "bolt", "번개" }, { "shock", "충격파" },
            { "banana", "바나나" }, { "water", "물풍선" }, { "spring", "용수철" },
        };
        const float BoltStun = 1.3f;
        const float ShockRadius = 6f;
        const float ItemPickRadius = 1.4f;
        /// <summary>[x, y, z, alive(0/1), kind] (Unity 좌표)</summary>
        public readonly List<float[]> Items = new List<float[]>();
        readonly Dictionary<int, int> _itemBack = new Dictionary<int, int>();
        public int ItemRespawnTicks = 8 * 60;
        /// <summary>레이스 모드: 상자는 물음표, 줍는 순간 순위로 아이템이 정해지고, 들고 있다가 쓴다 (GameMode.RaceItems.cs)</summary>
        public bool MysteryItems;
        public string Event = "";
        protected System.Random Rng = new System.Random();

        // ---- 쇼 (ShowPlan): 판이 끝나면 상위 몇 명만 다음 단계로, 나머지는 광장으로
        /// <summary>쇼의 한 단계로 도는 서버면 그 단계 (아니면 null)</summary>
        public ShowPlan.Stage Show;
        /// <summary>통과한 사람이 갈 다음 단계 경로 틀 ("{code}" = 새 쇼 방 코드, "{next}"/"{port}" = 고른 단계). 결승이면 ""</summary>
        public string ShowNext = "";
        /// <summary>이번 판 통과 인원 (판이 시작될 때 정한다)</summary>
        public int ShowQualify { get; private set; }
        readonly HashSet<int> _qualified = new HashSet<int>();
        /// <summary>이번 판 통과자가 갈 다음 라운드 단계 (판이 끝날 때 무작위로 고른다)</summary>
        public ShowPlan.Stage ShowNextStage { get; private set; }

        public void Setup(IModeHost server, GameMap map, ModeConfig cfg)
        {
            Server = server;
            Map = map;
            if (cfg == null) return;
            if (cfg.MinPlayers > 0) MinPlayers = cfg.MinPlayers;
            if (cfg.WaitSec >= 0) WaitingTicks = Mathf.RoundToInt(cfg.WaitSec * 60);
            if (cfg.CountdownSec >= 0) CountdownTicks = Mathf.RoundToInt(cfg.CountdownSec * 60);
            if (cfg.RoundSec >= 0) RoundTicks = Mathf.RoundToInt(cfg.RoundSec * 60);
            if (cfg.ResultsSec >= 0) ResultsTicks = Mathf.RoundToInt(cfg.ResultsSec * 60);
            LobbyRoute = cfg.Lobby ?? "";
        }

        // ================================================================ 모드별 재정의

        public abstract string ModeId { get; }
        public abstract string Title { get; }
        public virtual string RulesText => "";
        public virtual bool IsLobby => false;
        protected virtual void OnRoundStart() { }
        protected virtual void ModeTick() { }
        protected virtual bool IsOver() => false;
        /// <summary>순위순(1등 먼저)</summary>
        protected virtual List<Entry> Ranked() => Entries.Values.ToList();
        protected virtual string ScoreText(Entry e) => "";
        protected virtual bool IsWin(Entry e, int rank) => rank == 1;
        /// <summary>모드 고유 공개 상태 (문, 코인 등)</summary>
        protected virtual Dictionary<string, object> ExtraState() => new Dictionary<string, object>();
        public virtual string[] EventPool => new[] { "아이템 폭풍", "부스트 출발", "보호막 출발", BrawlEvent, ChaosRules.LowGravity, ChaosRules.Slippery, ChaosRules.Gust, ChaosRules.BigHead };
        protected virtual void InitEntry(Entry e) { }
        protected virtual void OnReset() { }

        protected virtual void ApplyEvent(string ev)
        {
            switch (ev)
            {
                case "아이템 폭풍": ItemRespawnTicks = 3 * 60; break;
                case "부스트 출발": foreach (Entry e in PlayingEntries()) Server.GiveItem(e.PeerId, "speed", 3f); break;
                case "보호막 출발": foreach (Entry e in PlayingEntries()) Server.GiveItem(e.PeerId, "shield", 6f); break;
            }
        }

        protected static readonly Dictionary<string, string> EventText = new Dictionary<string, string>
        {
            { "아이템 폭풍", "아이템 상자가 3초마다 다시 생겨요" },
            { "부스트 출발", "모두 속도 UP으로 출발!" },
            { "보호막 출발", "모두 6초 보호막으로 출발!" },
            { "황금 러시", "황금 별이 10초마다 나타나요!" },
            { BrawlEvent, "밀치기가 더 세고 두 배 자주 나가요!" },
            { ChaosRules.LowGravity, "중력이 약해져요! 붕붕 높이 뛰어요" },
            { ChaosRules.Slippery, "바닥이 빙판처럼 미끄러워요!" },
            { ChaosRules.Gust, "예고 뒤 센 바람이 불어요!" },
            { ChaosRules.BigHead, "모두 머리가 두 배!" },
        };

        /// <summary>쇼: 통과자가 다 정해져서 판을 일찍 끝내도 되는지 (레이스 = 통과 인원만큼 완주, 생존 = 남은 사람이 통과 인원 이하)</summary>
        protected virtual bool ShowDecided() => false;

        /// <summary>쇼: 순위 안에 들어도 통과할 자격이 있는지 (레이스는 완주해야 통과)</summary>
        protected virtual bool CanQualify(Entry e) => true;

        /// <summary>기다리는 동안 봇을 채울 총 인원 (사람 humans 명일 때). 기본은 서버 설정 fillTo 그대로</summary>
        public virtual int BotFillTo(int fillTo, int humans) => fillTo;

        /// <summary>떨어졌을 때 돌아갈 곳 (Unity 좌표). null = 탈락(관전석으로)</summary>
        public virtual Vector3? OnFell(int peerId) => Map.GetSpawnPoint(0);

        // ================================================================ 밀치기 (E 키 / 터치 버튼)

        public const string BrawlEvent = "밀치기 대소동";
        public const int ShoveCooldownTicks = 72;
        const int ShoveSafeTicks = 120; // 밀린 사람은 2초 동안 또 밀리지 않는다 (계속 넘어져 있지 않게)
        protected const float ShoveRange = 3f; // 앞으로 돌진하면서 미는 거리까지
        const int ShoveGrace = 6; // 입력이 몰려 와 서버에서 조금 이르게 처리돼도 받아 준다
        readonly Dictionary<int, int> _shoveReady = new Dictionary<int, int>();
        readonly Dictionary<int, int> _shoveSafe = new Dictionary<int, int>();

        /// <summary>밀치기가 되는 모드인지 (광장은 안 됨)</summary>
        public virtual bool AllowShove => true;

        /// <summary>사람도 밀리는지 (협동은 몬스터만)</summary>
        protected virtual bool ShovePlayers => true;

        /// <summary>밀치기를 휘둘렀을 때: 사람 말고 다른 것도 밀리는 모드용</summary>
        protected virtual void OnShoveSwing(Entry me, Vector3 from, Vector3 fwd) { }

        /// <summary>미는 힘 (수평 m/s)</summary>
        protected virtual float ShovePower => 13f;

        string ShoveStatus => Phase == "playing" ? "playing" : "waiting"; // 기다리는 동안에도 장난칠 수 있다

        public bool CanShove(int peerId) =>
            AllowShove && (Phase == "playing" || Phase == "waiting")
            && Entries.TryGetValue(peerId, out Entry me) && me.Status == ShoveStatus
            && (!_shoveReady.TryGetValue(peerId, out int ready) || Tick >= ready - ShoveGrace)
            && Map.ShoveOpen(Tick);

        protected bool IsShoveSafe(int peerId) => _shoveSafe.TryGetValue(peerId, out int safe) && Tick < safe;

        protected void MakeShoveSafe(int peerId, int ticks) => _shoveSafe[peerId] = Tick + ticks;

        /// <summary>앞에 있는 사람들을 민다. 맞은 사람 번호 목록 (빈 목록 = 헛손질, null = 지금은 못 함)</summary>
        public List<int> Shove(int peerId, float yawDeg)
        {
            if (!CanShove(peerId)) return null;
            Entry me = Entries[peerId];
            bool brawl = Event == BrawlEvent;
            _shoveReady[peerId] = Tick + (brawl ? ShoveCooldownTicks / 2 : ShoveCooldownTicks);
            Vector3 from = Server.GetPlayerPos(peerId);
            Vector3 fwd = Quaternion.Euler(0f, yawDeg, 0f) * Vector3.forward;
            var hit = new List<int>();
            OnShoveSwing(me, from, fwd);
            if (!ShovePlayers) return hit;
            foreach (Entry o in Entries.Values)
            {
                if (o == me || o.Status != ShoveStatus || IsShoveSafe(o.PeerId)) continue;
                Vector3 d = Server.GetPlayerPos(o.PeerId) - from;
                if (Mathf.Abs(d.y) > 1.6f) continue;
                d.y = 0f;
                float dist = d.magnitude;
                if (dist > ShoveRange) continue;
                Vector3 dir = dist > 0.05f ? d / dist : fwd;
                if (dist > 0.8f && Vector3.Dot(dir, fwd) < 0.45f) continue;
                bool counter = IsDiving(o.PeerId); // 다이브해 오는 사람을 받아치면 더 멀리
                Vector3 push = (dir + fwd).normalized * (ShovePower * (brawl ? 1.3f : 1f) * (counter ? CounterPower : 1f));
                if (!Server.KnockPlayer(o.PeerId, push + Vector3.up * 6f, 0.8f)) continue;
                _shoveSafe[o.PeerId] = Tick + ShoveSafeTicks;
                _flying[o.PeerId] = new Flight { By = peerId, Until = Tick + FlyTicks, Last = Server.GetPlayerPos(o.PeerId) };
                hit.Add(o.PeerId);
                Server.NotifyPlayer(o.PeerId, $"!{me.Nickname}에게 밀렸다!");
                if (counter) Server.NotifyPlayer(peerId, "!카운터! 다이브를 받아쳤다");
                if (Phase == "playing") OnShoved(me, o);
            }
            return hit;
        }

        // ---- 볼링: 밀려 날아가는 사람이 다른 사람에게 부딪히면 그 사람도 넘어진다 (연쇄 가능)

        const int FlyTicks = 45;
        const float BowlRadius = 1.2f;

        struct Flight
        {
            public int By, Until;
            public Vector3 Last;
        }

        readonly Dictionary<int, Flight> _flying = new Dictionary<int, Flight>();

        void BowlingTick()
        {
            if (_flying.Count == 0) return;
            foreach (int id in _flying.Keys.ToList())
            {
                Flight f = _flying[id];
                if (Tick >= f.Until || !Entries.TryGetValue(id, out Entry ball) || ball.Status != "playing")
                {
                    _flying.Remove(id);
                    continue;
                }
                Vector3 pos = Server.GetPlayerPos(id);
                Vector3 v = (pos - f.Last) * 60f;
                f.Last = pos;
                _flying[id] = f;
                v.y = 0f;
                if (v.magnitude < 4f || v.magnitude > 40f) continue; // 거의 멈췄거나 순간이동
                foreach (Entry o in Entries.Values.ToList())
                {
                    if (o == ball || o.PeerId == f.By || o.Status != "playing" || IsShoveSafe(o.PeerId)) continue;
                    Vector3 d = Server.GetPlayerPos(o.PeerId) - pos;
                    if (Mathf.Abs(d.y) > 1.6f || new Vector2(d.x, d.z).magnitude > BowlRadius) continue;
                    if (!Server.KnockPlayer(o.PeerId, v.normalized * (ShovePower * 0.75f) + Vector3.up * 5f, 0.7f)) continue;
                    _shoveSafe[o.PeerId] = Tick + ShoveSafeTicks;
                    _flying[o.PeerId] = new Flight { By = f.By, Until = Tick + FlyTicks, Last = Server.GetPlayerPos(o.PeerId) };
                    Server.ShowHit("bowl", id, new List<int> { o.PeerId });
                    Server.NotifyPlayer(o.PeerId, $"!{ball.Nickname}에게 부딪혔다!");
                    if (!Entries.TryGetValue(f.By, out Entry by)) continue;
                    Server.NotifyPlayer(f.By, "!스트라이크! 한 명 더 넘어졌다");
                    OnBowled(by, o);
                }
            }
        }

        /// <summary>from이 밀친 사람에게 to가 부딪혀 넘어졌을 때</summary>
        protected virtual void OnBowled(Entry from, Entry to) { }

        /// <summary>라운드 중 from이 to를 밀쳤을 때 (모드별 덤)</summary>
        protected virtual void OnShoved(Entry from, Entry to) { }

        // ================================================================ 공통 흐름

        /// <summary>모든 참가자 화면 가운데 위 큰 알림 ("!"로 시작하는 알림)</summary>
        public void Announce(string text)
        {
            foreach (Entry e in Entries.Values) Server.NotifyPlayer(e.PeerId, "!" + text);
        }

        /// <summary>첫 완주자가 나오면 남은 시간을 secs초로 줄인다</summary>
        protected void StartFinishTimer(int secs)
        {
            int end = Tick + secs * 60;
            if (end < PhaseEndTick)
            {
                PhaseEndTick = end;
                Dirty = true;
                Announce($"첫 완주! {secs}초 안에 들어오세요");
            }
        }

        /// <summary>입장: 시작 위치 반환 (Unity 좌표)</summary>
        public virtual Vector3 OnPlayerJoined(int peerId, string nickname)
        {
            bool late = Phase == "playing" || Phase == "results" || Phase == "countdown";
            var e = new Entry { PeerId = peerId, Nickname = nickname, Status = late ? "late" : "waiting" };
            Entries[peerId] = e;
            InitEntry(e);
            Dirty = true;
            return late ? SpectatorPoint() : Map.GetSpawnPoint(Entries.Count - 1);
        }

        public virtual void OnPlayerLeft(int peerId)
        {
            Entries.Remove(peerId);
            _shoveReady.Remove(peerId);
            _shoveSafe.Remove(peerId);
            _flying.Remove(peerId);
            _runners.Remove(peerId);
            _again.Remove(peerId);
            _divingNow.Remove(peerId);
            Dirty = true;
        }

        public virtual bool IsFrozen(int peerId)
        {
            if (Phase == "countdown") return true;
            return Entries.TryGetValue(peerId, out Entry e) && e.Status == "finished";
        }

        public virtual bool IsOut(int peerId) =>
            Entries.TryGetValue(peerId, out Entry e) && (e.Status == "out" || e.Status == "late");

        public virtual Vector3 SpectatorPoint() => Map.GetSpawnPoint(0);

        /// <summary>봇이 지금 가장 앞선 사람보다 앞에 있는지 (레이스에서 봇 속도 조절용)</summary>
        public bool IsAheadOfHumans(int botId)
        {
            foreach (Entry e in Ranked())
            {
                if (e.PeerId == botId) return true;
                if (!Game.BotBrain.IsBot(e.PeerId)) return false;
            }
            return false;
        }

        /// <summary>앞에서 달리고 있는 사람이 있는지 (번개를 쓸 때인지)</summary>
        public bool IsBehindSomeone(int peerId)
        {
            foreach (Entry e in Ranked())
            {
                if (e.PeerId == peerId) return false;
                if (e.Status == "playing") return true;
            }
            return false;
        }

        public List<Entry> PlayingEntries() =>
            Entries.Values.Where(e => e.Status == "playing" || e.Status == "finished" || e.Status == "out").ToList();

        public virtual void ServerTick(int t)
        {
            Tick = t;
            switch (Phase)
            {
                case "waiting":
                    if (Entries.Count >= MinPlayers)
                    {
                        if (PhaseEndTick == 0)
                        {
                            PhaseEndTick = t + (_rematch ? Mathf.Min(AllHereTicks, WaitingTicks) : WaitingTicks);
                            if (_rematch) Announce("한 판 더! 곧 시작해요");
                            _rematch = false;
                            Dirty = true;
                        }
                        else if (t >= PhaseEndTick) BeginCountdown();
                        // 방장을 따라 옮겨 온 일행이 모두 도착 → 기다리지 않고 곧바로 시작
                        if (Phase == "waiting" && PartyArrived())
                        {
                            int soon = t + Mathf.Min(AllHereTicks, WaitingTicks);
                            if (PhaseEndTick > soon)
                            {
                                PhaseEndTick = soon;
                                Dirty = true;
                            }
                            if (!_allHereAnnounced)
                            {
                                _allHereAnnounced = true;
                                Announce("모두 모였어요! 곧 시작해요");
                            }
                        }
                    }
                    else if (PhaseEndTick != 0)
                    {
                        PhaseEndTick = 0;
                        Dirty = true;
                    }
                    break;
                case "countdown":
                    if (t >= PhaseEndTick)
                    {
                        Phase = "playing";
                        RoundStartTick = t;
                        PhaseEndTick = t + RoundTicks;
                        ShowQualify = Show != null ? ShowPlan.QualifyCount(Show, PlayingEntries().Count) : 0;
                        OnRoundStart();
                        StartExtras();
                        Dirty = true;
                    }
                    break;
                case "playing":
                    ItemsTick();
                    BowlingTick();
                    RaceTick();
                    ModeTick();
                    if (IsOver() || t >= PhaseEndTick || (Show != null && ShowDecided())) EndRound();
                    break;
                case "results":
                    if (t >= PhaseEndTick) AfterResults();
                    break;
            }
        }

        /// <summary>라운드 시작: 아이템 상자 배치 + 랜덤 이벤트 하나</summary>
        void StartExtras()
        {
            Rng = new System.Random(Environment.TickCount ^ ModeId.GetHashCode());
            ItemRespawnTicks = 8 * 60;
            Items.Clear();
            _itemBack.Clear();
            ClearRaceProps();
            foreach (Vector3 p in Map.ItemSpawns) Items.Add(new[] { p.x, p.y, p.z, 1f, BoxKind() });
            Event = PickEvent();
            ChaosRules.Apply(Map, Event);
            if (Event != "")
            {
                ApplyEvent(Event);
                Announce($"이번 판 이벤트: {Event}! {(EventText.TryGetValue(Event, out string tx) ? tx : "")}");
            }
        }

        /// <summary>지금 아이템 상자를 주울 수 있는지</summary>
        protected virtual bool ItemsOpen => true;

        void ItemsTick()
        {
            if (!ItemsOpen) return;
            for (int i = 0; i < Items.Count; i++)
            {
                float[] it = Items[i];
                if (it[3] < 0.5f)
                {
                    if (Tick >= (_itemBack.TryGetValue(i, out int back) ? back : 0))
                    {
                        it[3] = 1f;
                        it[4] = BoxKind();
                        Dirty = true;
                    }
                    continue;
                }
                var ip = new Vector3(it[0], it[1], it[2]);
                // 목록 복사 없이 (상자마다 매 틱 복사하면 초당 수백 개의 목록이 생겼다). 줍는 동안 참가자는 바뀌지 않는다
                foreach (Entry e in Entries.Values)
                {
                    if (e.Status != "playing") continue;
                    Vector3 pos = Server.GetPlayerPos(e.PeerId) + new Vector3(0, 0.8f, 0);
                    if (Vector3.Distance(pos, ip) > ItemPickRadius) continue;
                    if (HeldItem(e.PeerId) != "") continue; // 손에 든 것을 먼저 써야 새로 줍는다
                    it[3] = 0f;
                    _itemBack[i] = Tick + ItemRespawnTicks;
                    List<Entry> ranked = Ranked();
                    string kind = ItemKinds[(int)it[4]];
                    if (kind == "mystery")
                    {
                        kind = MysteryKind(ranked, e);
                        Hold(e, kind);
                    }
                    else
                    {
                        // 역전 기회: 뒤처진 절반은 효과가 1.5배 길다
                        bool behind = ranked.Count >= 2 && ranked.IndexOf(e) >= ranked.Count / 2;
                        float secs = (kind == "speed" ? 3f : 6f) * (behind ? 1.5f : 1f);
                        Server.GiveItem(e.PeerId, kind, secs);
                        Server.NotifyPlayer(e.PeerId, "!" + ItemNames[kind] + (behind ? " (역전 찬스 1.5배!)" : ""));
                    }
                    Dirty = true;
                    break;
                }
            }
        }

        float BoxKind() => MysteryItems ? ItemKinds.Length - 1 : Rng.Next(3);

        /// <summary>번개: 나보다 앞선 사람 모두 잠깐 넘어진다 (보호막이면 막힘)</summary>
        void UseBolt(List<Entry> ranked, Entry e)
        {
            int mine = ranked.IndexOf(e);
            int hit = 0;
            for (int i = 0; i < mine; i++)
            {
                Entry o = ranked[i];
                if (o.Status != "playing") continue;
                hit++;
                Server.KnockPlayer(o.PeerId, new Vector3(0, 5f, 0), BoltStun);
                Server.NotifyPlayer(o.PeerId, $"!{e.Nickname}의 번개에 맞았다!");
            }
            Server.NotifyPlayer(e.PeerId, hit > 0 ? $"!번개! 앞사람 {hit}명 감전" : "!번개! (앞에 아무도 없어요)");
        }

        /// <summary>충격파: 내 주변 6m 안의 사람을 멀리 날려 보낸다</summary>
        void UseShock(Entry e)
        {
            Vector3 me = Server.GetPlayerPos(e.PeerId);
            var hit = new List<int>();
            foreach (Entry o in Entries.Values)
            {
                if (o == e || o.Status != "playing") continue;
                Vector3 op = Server.GetPlayerPos(o.PeerId);
                var d = new Vector2(op.x - me.x, op.z - me.z);
                if (d.magnitude > ShockRadius || Mathf.Abs(op.y - me.y) > 3f) continue;
                Vector2 away = d.magnitude > 0.05f ? d.normalized : new Vector2(1, 0);
                if (!Server.KnockPlayer(o.PeerId, new Vector3(away.x * 12f, 7f, away.y * 12f), 0.9f)) continue;
                Server.NotifyPlayer(o.PeerId, $"!{e.Nickname}의 충격파!");
                hit.Add(o.PeerId);
            }
            Server.ShowHit("shock", e.PeerId, hit);
            Server.NotifyPlayer(e.PeerId, hit.Count > 0 ? $"!충격파! {hit.Count}명 날려버림" : "!충격파! (주변에 아무도 없어요)");
        }

        /// <summary>방장이 있고, 방장과 함께 출발한 인원(사람)이 모두 들어왔는지</summary>
        bool PartyArrived()
        {
            if (!Party || PartySize <= 0 || !Entries.ContainsKey(HostId)) return false;
            int humans = 0;
            foreach (Entry e in Entries.Values)
            {
                if (!Game.BotBrain.IsBot(e.PeerId)) humans++;
            }
            return humans >= PartySize;
        }

        /// <summary>방장이 "지금 시작"을 눌렀을 때. 못 하면 그 까닭(알림 문구), 되면 ""</summary>
        public string HostStart(int peerId)
        {
            if (!Party || IsLobby) return "방장 기능이 없는 방이에요";
            // 쇼 2라운드부터는 통과한 사람이 모두 도착하면 저절로 시작한다 (먼저 시작하면 늦게 온 사람이 구경만 하게 된다)
            if (Show != null && Show.Index > 0) return "쇼는 모두 도착하면 저절로 시작해요";
            if (peerId != HostId) return "방장만 시작할 수 있어요";
            if (Phase != "waiting") return "";
            if (Entries.Count < MinPlayers) return $"인원이 모자라요 (최소 {MinPlayers}명)";
            BeginCountdown();
            Announce("방장이 게임을 시작했어요!");
            return "";
        }

        void BeginCountdown()
        {
            Phase = "countdown";
            // 카운트다운을 0~0.2초 무작위로 늘린다: 혼자 연습은 틱이 늘 0부터라 판 시작 틱(→ 코스 변형)이 매번 같아지므로
            PhaseEndTick = Tick + CountdownTicks + (CountdownTicks > 0 ? Rng.Next(0, 12) : 0);
            // 라운드 시작 틱을 미리 공개 → 클라이언트가 가속 장애물을 처음부터 정확히 예측
            RoundStartTick = PhaseEndTick;
            _highlights.Reset();
            _cheerReady.Clear();
            int i = 0;
            foreach (Entry e in Entries.Values)
            {
                e.Status = "playing";
                e.Score = 0;
                InitEntry(e);
                Server.TeleportPlayer(e.PeerId, Map.GetStartPoint(i));
                i++;
            }
            Dirty = true;
        }

        /// <summary>결과 화면 하이라이트용: 서버가 매 틱 플레이어 몸 상태를 알려 준다 (판 진행 중에만 센다)</summary>
        public void TrackPlayer(int peerId, Vector3 pos, bool stunned, bool onFloor, float dive)
        {
            TrackDive(peerId, dive);
            if (Phase == "playing" && Entries.ContainsKey(peerId)) _highlights.Track(peerId, pos, stunned, onFloor, dive);
        }

        readonly RoundHighlights _highlights = new RoundHighlights();

        /// <summary>오늘의 미션용: 이번 판 결과 줄과 하이라이트 집계로 한 사람이 한 일</summary>
        public Auth.RoundCounters CountersFor(int peerId, Dictionary<string, object> row)
        {
            _highlights.Get(peerId, out int knocks, out int dives, out float flight);
            long rank = Auth.MiniJson.Long(row, "rank", 99);
            return new Auth.RoundCounters
            {
                Mode = ModeId,
                Win = row.TryGetValue("win", out object w) && w is bool wb && wb,
                Top3 = rank >= 1 && rank <= 3,
                ShowFinal = Show != null && Show.Final,
                Knocks = knocks,
                Dives = dives,
                Flight = flight,
            };
        }
        List<string> _lastHighlights = new List<string>();

        void EndRound()
        {
            List<Entry> ranked = Ranked().Where(e => e.Status != "late").ToList();
            var results = new List<Dictionary<string, object>>();
            int n = ranked.Count;
            PickQualified(ranked);
            for (int i = 0; i < n; i++)
            {
                Entry e = ranked[i];
                int rank = i + 1;
                bool win = IsWin(e, rank);
                var r = new Dictionary<string, object>
                {
                    { "peer_id", e.PeerId }, { "nickname", e.Nickname }, { "rank", rank },
                    { "score", ScoreText(e) }, { "win", win }, { "xp", XpForRank(rank, n, win) },
                };
                if (Show != null)
                {
                    bool q = _qualified.Contains(e.PeerId);
                    r["qualified"] = q;
                    // 통과 보너스, 결승 우승은 크게
                    if (q) r["xp"] = (int)r["xp"] + (Show.Final ? 60 : 15);
                    Server.NotifyPlayer(e.PeerId, !q ? "!탈락… 결과 발표 뒤 광장으로 돌아가요"
                        : Show.Final ? "!우승! 쇼의 최종 우승자예요" : $"!통과! 다음은 {ShowNextStage.Name}");
                }
                results.Add(r);
            }
            LastResults = results;
            _again.Clear();
            _lastHighlights = _highlights.Build(id => Entries.TryGetValue(id, out Entry he) ? he.Nickname : "?");
            Phase = "results";
            PhaseEndTick = Tick + ResultsTicks;
            Dirty = true;
            RoundFinished?.Invoke(results);
        }

        /// <summary>참여만 해도 20, 순위 보너스, 승리 보너스</summary>
        public static int XpFor(int rank, int n, bool win) => 20 + (n - rank) * 5 + (win ? 30 : 0);

        protected virtual int XpForRank(int rank, int n, bool win) => XpFor(rank, n, win);

        /// <summary>쇼: 순위 위에서부터 자격이 있는 사람을 통과 인원만큼</summary>
        void PickQualified(List<Entry> ranked)
        {
            _qualified.Clear();
            if (Show == null) return;
            ShowNextStage = ShowPlan.PickNext(Show, Rng);
            foreach (Entry e in ranked)
            {
                if (_qualified.Count >= ShowQualify) break;
                if (CanQualify(e)) _qualified.Add(e.PeerId);
            }
        }

        public bool IsQualified(int peerId) => _qualified.Contains(peerId);

        /// <summary>쇼: 통과한 사람은 한 일행으로 다음 단계에, 나머지(결승은 모두)는 광장으로</summary>
        void SendShowOnward()
        {
            var onward = new List<int>();
            foreach (Entry e in Entries.Values)
            {
                if (Game.BotBrain.IsBot(e.PeerId)) continue;
                if (!Show.Final && ShowNext != "" && _qualified.Contains(e.PeerId)) onward.Add(e.PeerId);
                else if (LobbyRoute != "") Server.TransferPlayer(e.PeerId, LobbyRoute, "show_over");
            }
            if (onward.Count > 0) Server.TransferGroup(onward, ShowPlan.ResolveNext(ShowNext, ShowNextStage, Rng), ShowNextStage.Id);
        }

        void AfterResults()
        {
            List<int> stay = CanVoteAgain ? Rematchers() : new List<int>();
            if (Show != null) SendShowOnward();
            else if (stay.Count > 0)
            {
                // 한 판 더: 원한 사람은 남고 나머지는 광장으로
                foreach (int id in Entries.Keys.ToList())
                    if (!Game.BotBrain.IsBot(id) && !stay.Contains(id)) Server.TransferPlayer(id, LobbyRoute, "round_over");
            }
            else if (LobbyRoute != "") Server.TransferAll(LobbyRoute, "round_over");
            _again.Clear();
            _rematch = stay.Count > 0;
            _qualified.Clear();
            Phase = "waiting";
            PhaseEndTick = 0;
            _allHereAnnounced = false;
            PartySize = 0; // 다음 판은 이 서버에 남은 사람끼리 (방장 "지금 시작" 또는 보통 대기)
            Items.Clear();
            ClearRaceProps();
            Event = "";
            ChaosRules.Apply(Map, Event);
            foreach (Entry e in Entries.Values)
            {
                e.Status = "waiting";
                e.Score = 0;
            }
            OnReset();
            Dirty = true;
        }

        public virtual Dictionary<string, object> PublicState()
        {
            var plist = new Dictionary<string, object>();
            foreach (Entry e in Entries.Values)
            {
                var pub = new Dictionary<string, object>
                {
                    { "peer_id", e.PeerId }, { "nickname", e.Nickname }, { "status", e.Status }, { "score", e.Score },
                };
                foreach (var kv in e.Data) pub[kv.Key] = kv.Value;
                plist[e.PeerId.ToString()] = pub;
            }
            Dictionary<string, object> extra = ExtraState();
            extra["items"] = Items.Select(it => (object)it.Select(v => (object)(double)v).ToList()).ToList();
            extra["event"] = Event;
            if (Phase == "results" && _lastHighlights.Count > 0) extra["highlights"] = _lastHighlights.Cast<object>().ToList();
            AddRaceState(extra);
            AddSocialState(extra);
            string title = Title, rules = RulesText;
            if (Show != null)
            {
                // 판이 시작되기 전에는 지금 인원으로 예상한 통과 인원
                int q = Phase == "playing" || Phase == "results" ? ShowQualify : ShowPlan.QualifyCount(Show, Entries.Count);
                title = "쇼 " + Show.Name;
                rules = (Show.Final ? "결승! 마지막까지 살아남은 한 명이 우승해요." : $"상위 {q}명만 다음 라운드로 가요!") + " " + rules;
                extra["show"] = new Dictionary<string, object>
                {
                    { "stage", Show.Index + 1 }, { "stages", Show.Count }, { "qualify", q }, { "final", Show.Final },
                };
            }
            return new Dictionary<string, object>
            {
                { "mode", ModeId }, { "title", title }, { "rules", rules }, { "phase", Phase },
                { "phase_end_tick", PhaseEndTick }, { "round_start_tick", RoundStartTick }, { "tick", Tick },
                { "min_players", MinPlayers }, { "board", BoardLines() }, { "players", plist },
                { "party", Party }, { "host", HostId },
                { "results", Phase == "results" ? LastResults.Cast<object>().ToList() : new List<object>() },
                { "extra", extra },
            };
        }

        List<object> BoardLines()
        {
            var lines = new List<object>();
            int i = 1;
            foreach (Entry e in Ranked())
            {
                if (e.Status == "late") continue;
                lines.Add($"{i}. {e.Nickname}  {ScoreText(e)}");
                i++;
            }
            return lines;
        }
    }

    /// <summary>모드 시간·인원 설정 (실행 인자). 음수 = 모드 기본값</summary>
    public class ModeConfig
    {
        public int MinPlayers = -1;
        public float WaitSec = -1, CountdownSec = -1, RoundSec = -1, ResultsSec = -1;
        public string Lobby = "";
        /// <summary>친구 방 코드 ("" = 공개). 친구 목록에서 어느 방에 있는지 보여 주는 데 쓴다</summary>
        public string RoomCode = "";
        /// <summary>미니게임에서 봇을 넣어 맞출 전체 인원 (0 = 봇 없음)</summary>
        public int FillTo;
        /// <summary>방장 기능 (친구 방·내 PC 서버). 공개 광장에서는 꺼 둔다</summary>
        public bool Party;
        /// <summary>로비용: 모드 → 서버 주소 (예: ":7781")</summary>
        public Dictionary<string, string> Routes = new Dictionary<string, string>();
        /// <summary>쇼 단계: 통과한 사람이 갈 다음 단계 경로 틀 (예: ":{port}", "/s/{code}/{next}", ShowPlan.ResolveNext)</summary>
        public string ShowNext = "";
    }
}
