using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PartyWorld.Auth;
using PartyWorld.Game;
using PartyWorld.Modes;
using UnityEngine;
using UnityEngine.TestTools;

namespace PartyWorld.Tests
{
    /// <summary>
    /// 5단계 미니게임: 장애물 레이스 서버 + 목표를 따라가는 봇 2명으로 라운드 흐름 확인
    /// (대기 → 카운트다운 → 경기 → 결과 → 로비로 이동), 움직이는 장애물 속 예측 보정이 적은지.
    /// </summary>
    public class ModePlayTests
    {
        GameServer _server;
        readonly List<GameClient> _clients = new List<GameClient>();

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            _clients.Clear();
            foreach (var go in Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
            {
                if (go.transform.parent == null) Object.Destroy(go);
            }
            yield return null;
        }

        GameServer StartMode(string mode, ModeConfig cfg)
        {
            var s = new GameObject("GameServer " + mode).AddComponent<GameServer>();
            s.Port = 0;
            s.ModeId = mode;
            s.ModeCfg = cfg;
            Assert.IsTrue(s.StartServer(), mode + " 서버 시작");
            return s;
        }

        GameClient AddBot(GameServer server, string nickname, string bot = "objective")
        {
            var c = new GameObject("Client " + nickname).AddComponent<GameClient>();
            c.Url = $"ws://127.0.0.1:{server.ListeningPort}/";
            c.Nickname = nickname;
            c.BotMode = bot;
            c.ShareServerMap = true;
            _clients.Add(c);
            return c;
        }

        static IEnumerator WaitUntil(System.Func<bool> cond, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!cond() && Time.realtimeSinceStartup < end) yield return null;
        }

        static string Phase(GameClient c) => c.ModeState != null && c.ModeState.TryGetValue("phase", out object p) ? p as string : "";

        /// <summary>위치만 정해 주는 가짜 서버 (밀치기 규칙 확인용)</summary>
        class FakeHost : IModeHost
        {
            public readonly Dictionary<int, Vector3> Pos = new Dictionary<int, Vector3>();
            public readonly List<int> Knocked = new List<int>();
            public int Shielded = -1;
            public Vector3 GetPlayerPos(int id) => Pos[id];
            public void TeleportPlayer(int id, Vector3 pos) => Pos[id] = pos;
            public readonly List<(int, string)> Given = new List<(int, string)>();
            public void GiveItem(int id, string kind, float secs) => Given.Add((id, kind));
            public bool KnockPlayer(int id, Vector3 impulse, float stun)
            {
                if (id == Shielded) return false;
                Knocked.Add(id);
                return true;
            }
            public readonly List<string> Hits = new List<string>();
            public void ShowHit(string kind, int from, List<int> targets) => Hits.Add(kind);
            public readonly List<(int id, string text)> Notices = new List<(int, string)>();
            public void NotifyPlayer(int id, string text) => Notices.Add((id, text));
            public readonly List<(int id, string route, string target)> Transfers = new List<(int, string, string)>();
            public void TransferPlayer(int id, string route, string target) => Transfers.Add((id, route, target));
            public void TransferAll(string route, string target) { }
            public readonly List<(List<int> ids, string route, string target)> Groups = new List<(List<int>, string, string)>();
            public void TransferGroup(List<int> ids, string route, string target) => Groups.Add((new List<int>(ids), route, target));
        }

        static Maps.GameMap MakeMap(string id) => ModeRegistry.CreateMap(id, new GameObject("root").transform);

        static GameMode ShoveMode(GameMode m, FakeHost host, string phase = "playing", Maps.GameMap map = null)
        {
            m.Setup(host, map, null);
            m.Phase = phase;
            m.Tick = 1000;
            for (int i = 1; i <= 4; i++) m.Entries[i] = new Entry { PeerId = i, Nickname = "P" + i, Status = phase, Score = i == 2 ? 5 : 0 };
            host.Pos[1] = Vector3.zero;
            host.Pos[2] = new Vector3(0, 0, 1.5f);  // 앞
            host.Pos[3] = new Vector3(0, 0, -1.5f); // 뒤
            host.Pos[4] = new Vector3(0, 0, 5f);    // 멀리
            return m;
        }

        [Test]
        public void RacingStartsBehindTheLineFacingTheTrack()
        {
            var map = (Maps.RaceTrackMap)ModeRegistry.CreateMap("race_track", new GameObject("root").transform);
            Vector3 line = map.CheckpointPoint(0);
            Vector3 forward = Quaternion.Euler(0f, map.StartYaw.Value, 0f) * Vector3.forward;
            Assert.Greater(Vector3.Dot(map.CheckpointPoint(1) - line, forward), 0f, "첫 체크포인트 쪽을 본다");
            for (int i = 0; i < 8; i++)
            {
                float ahead = Vector3.Dot(map.GetStartPoint(i) - line, forward);
                Assert.Less(ahead, -1f, $"{i}번 자리는 출발선 뒤");
                Assert.Greater(ahead, -6f, $"{i}번 자리는 출발선 가까이");
            }
        }

        [Test]
        public void ShoveHitsOnlyPeopleInFrontAndSpillsTreasure()
        {
            var host = new FakeHost();
            var m = (PartyCoinsMode)ShoveMode(new PartyCoinsMode(), host, "playing", MakeMap("coin_arena"));
            m.Entries[2].Score = 12;
            m.Entries[3].Score = 20; // 왕관은 3번
            CollectionAssert.AreEqual(new[] { 2 }, m.Shove(1, 0f), "앞의 가까운 사람만");
            Assert.AreEqual(8, m.Entries[2].Score, "3분의 1을 쏟음");
            Assert.AreEqual(0, m.Entries[1].Score, "민 사람이 바로 갖지는 않음");
            Assert.AreEqual(4f, m.Coins.Where(c => c[3] > 0.5f).Sum(c => c[4]), "쏟은 만큼 바닥에 있음");
            Assert.AreEqual(3, m.Leader, "1등이 왕관");
            Assert.IsNull(m.Shove(1, 0f), "쿨다운 중");
            m.Tick += GameMode.ShoveCooldownTicks;
            CollectionAssert.IsEmpty(m.Shove(1, 0f), "방금 밀린 사람은 2초 동안 안 밀림");
            m.Tick += 200;
            host.Shielded = 2;
            CollectionAssert.IsEmpty(m.Shove(1, 0f), "보호막이 막음");
            Assert.AreEqual(8, m.Entries[2].Score, "보호막이면 안 쏟음");
            m.Tick += 200;
            CollectionAssert.AreEqual(new[] { 3 }, m.Shove(1, 180f), "뒤로 돌아 왕관을 밀침");
            Assert.AreEqual(10, m.Entries[3].Score, "왕관을 쓰면 절반을 쏟음");
        }

        [Test]
        public void SpilledTreasureCanBePickedUpByAnyone()
        {
            var host = new FakeHost();
            var m = (PartyCoinsMode)ShoveMode(new PartyCoinsMode(), host, "playing", MakeMap("coin_arena"));
            m.PhaseEndTick = 100000;
            m.RoundStartTick = 1000;
            m.Entries[2].Score = 12;
            m.Shove(1, 0f);
            float[] coin = m.Coins.First(c => c[3] > 0.5f);
            foreach (int id in new[] { 1, 2, 3 }) host.Pos[id] = new Vector3(0, 50, id * 5);
            host.Pos[4] = new Vector3(coin[0], coin[1], coin[2]);
            m.ServerTick(1001);
            Assert.AreEqual(0, m.Entries[4].Score, "쏟아진 직후에는 못 줍는다");
            m.ServerTick(1030);
            Assert.Greater(m.Entries[4].Score, 0, "조금 뒤에는 누구나 줍는다");
        }

        [Test]
        public void ShovedPlayerBowlsOthersOver()
        {
            var host = new FakeHost();
            GameMode m = ShoveMode(new RacingMode(), host, "playing", MakeMap("race_track"));
            m.PhaseEndTick = 100000;
            host.Pos[3] = new Vector3(0, 0, 4.4f);
            host.Pos[4] = new Vector3(20, 0, 0);
            m.Shove(1, 0f);
            for (int i = 1; i <= 12; i++)
            {
                host.Pos[2] += new Vector3(0, 0, 0.2f); // 12 m/s로 날아가는 중
                m.ServerTick(1000 + i);
            }
            CollectionAssert.AreEqual(new[] { 2, 3 }, host.Knocked, "날아간 2번이 3번을 넘어뜨림");
            CollectionAssert.Contains(host.Hits, "bowl");
        }

        static GameMode Race(FakeHost host)
        {
            GameMode m = ShoveMode(new RacingMode(), host, "playing", MakeMap("race_track"));
            m.PhaseEndTick = 100000;
            m.RoundStartTick = 1000;
            foreach (Entry e in m.Entries.Values)
            {
                e.Data["next_cp"] = 1;
                m.Hold(e, "");
            }
            for (int i = 1; i <= 4; i++) host.Pos[i] = ((Maps.RaceTrackMap)m.Map).CheckpointPoint(0) + new Vector3(0, -0.5f, -6f * i);
            Physics.SyncTransforms();
            return m;
        }

        [Test]
        public void RaceBoxGivesAHeldItemThatIsUsedLater()
        {
            var host = new FakeHost();
            GameMode m = Race(host);
            Vector3 p = host.Pos[1];
            m.Items.Add(new[] { p.x, p.y + 0.8f, p.z, 1f, (float)(GameMode.ItemKinds.Length - 1) });
            m.ServerTick(1001);
            string got = m.HeldItem(1);
            CollectionAssert.Contains(GameMode.RaceKinds, got, "상자에서 하나를 들게 됨");
            m.Items[0][3] = 1f;
            m.ServerTick(1002);
            Assert.AreEqual(got, m.HeldItem(1), "들고 있으면 그대로");
            Assert.AreEqual(1f, m.Items[0][3], "상자도 그대로 남음");
            Assert.IsTrue(m.UseItem(1, 0f), "쓰기");
            Assert.AreEqual("", m.HeldItem(1), "쓰면 빈손");
            Assert.IsFalse(m.UseItem(1, 0f), "빈손이면 못 씀");
        }

        [Test]
        public void BananaTripsTheNextRunnerButNotWhoJumps()
        {
            var host = new FakeHost();
            GameMode m = Race(host);
            m.Hold(m.Entries[1], "banana");
            Assert.IsTrue(m.UseItem(1, 0f));
            Assert.AreEqual(1, m.Traps.Count);
            Vector3 at = m.Traps[0].Pos;
            host.Pos[1] = at;
            host.Pos[2] = at + Vector3.up * 1.2f;
            m.ServerTick(1001);
            Assert.AreEqual(1, m.Traps.Count, "놓은 사람은 잠깐 안전하고, 점프하면 넘는다");
            host.Pos[2] = at;
            m.ServerTick(1002);
            CollectionAssert.AreEqual(new[] { 2 }, host.Knocked, "밟으면 넘어진다");
            Assert.AreEqual(0, m.Traps.Count, "밟힌 바나나는 사라진다");
        }

        [Test]
        public void WaterBalloonFliesToTheRunnerAhead()
        {
            var host = new FakeHost();
            GameMode m = Race(host);
            m.Hold(m.Entries[1], "water");
            Assert.IsTrue(m.UseItem(1, 180f), "코스 앞쪽(-z)으로 던짐");
            Assert.AreEqual(1, m.Shots.Count);
            GameMode.Shot s = m.Shots[0];
            Assert.Less(Vector3.Distance(s.To, host.Pos[2]), 1f, "바로 앞사람을 노림");
            m.ServerTick(s.End - 1);
            CollectionAssert.IsEmpty(host.Knocked, "날아가는 동안에는 안 맞음");
            m.ServerTick(s.End);
            CollectionAssert.AreEqual(new[] { 2 }, host.Knocked, "떨어진 자리의 사람만 맞음");
        }

        [Test]
        public void RunningRightBehindGivesASlipstreamBoost()
        {
            var host = new FakeHost();
            GameMode m = Race(host);
            host.Pos[2] = host.Pos[1] + new Vector3(0, 0, -3f);
            for (int t = 1; t <= 120; t++)
            {
                for (int i = 1; i <= 2; i++) host.Pos[i] += new Vector3(0, 0, -6.5f / 60f);
                host.Pos[3] = new Vector3(50, 0, 0);
                host.Pos[4] = new Vector3(60, 0, 0);
                m.ServerTick(1000 + t);
            }
            Assert.AreEqual(1, host.Given.Count, "한 번만 (쉬는 시간이 있다)");
            Assert.AreEqual((1, "speed"), host.Given[0], "뒤에서 따라간 사람이 빨라진다");
        }

        [Test]
        public void BombPassesOnShoveAndExplodes()
        {
            var host = new FakeHost();
            var m = (SurvivalMode)ShoveMode(new SurvivalMode(), host, "playing", MakeMap("survival_arena"));
            m.PhaseEndTick = 100000;
            foreach (Entry e in m.Entries.Values) e.Data["lives"] = 2;
            host.Pos[4] = new Vector3(0, 0, 8f);
            m.BombHolder = 1;
            m.BombEnd = 1100;
            m.Shove(1, 0f);
            Assert.AreEqual(2, m.BombHolder, "밀치면 넘어간다");
            Assert.GreaterOrEqual(m.BombEnd, 1180, "받자마자 터지지 않는다");
            host.Knocked.Clear();
            m.ServerTick(m.BombEnd);
            CollectionAssert.Contains(host.Knocked, 2, "든 사람이 날아간다");
            CollectionAssert.DoesNotContain(host.Knocked, 4, "멀리 있으면 괜찮다");
            CollectionAssert.Contains(host.Hits, "boom");
            Assert.AreEqual(0, m.BombHolder, "터지면 사라진다");
        }

        [Test]
        public void ShoveIsOffInLobbyAndForSpectators()
        {
            Assert.IsNull(ShoveMode(new LobbyMode(), new FakeHost()).Shove(1, 0f), "광장");
            Assert.IsNull(ShoveMode(new SurvivalMode(), new FakeHost(), "countdown").Shove(1, 0f), "카운트다운");
            GameMode m = ShoveMode(new SurvivalMode(), new FakeHost());
            m.Entries[1].Status = "out";
            Assert.IsNull(m.Shove(1, 0f), "탈락한 사람");
        }

        /// <summary>1번 방에 네 명. 젤리는 시험이 직접 놓는다</summary>
        static CoopMode Coop(FakeHost host)
        {
            var m = (CoopMode)ShoveMode(new CoopMode(), host, "playing", MakeMap("coop_rooms"));
            m.PhaseEndTick = 100000;
            m.RoundStartTick = 1000;
            foreach (Entry e in m.Entries.Values) e.Data["jelly"] = 0;
            for (int i = 1; i <= 4; i++) host.Pos[i] = new Vector3(-6f + i * 0.5f, 0f, 6f);
            return m;
        }

        [Test]
        public void ShoveInCoopFlingsJelliesButNotFriends()
        {
            var host = new FakeHost();
            CoopMode m = Coop(host);
            host.Pos[1] = new Vector3(0, 0, 4f);
            host.Pos[2] = new Vector3(0.6f, 0, 2.6f);
            CoopMode.Jelly near = m.AddJelly(new Vector3(0, 0, 2.2f), false, 1);
            CoopMode.Jelly behind = m.AddJelly(new Vector3(0, 0, -1f), false, 1);
            m.Shove(1, 180f);
            CollectionAssert.IsEmpty(host.Knocked, "친구는 안 밀린다");
            Assert.AreEqual(1, near.FlungBy, "앞의 젤리가 날아간다");
            Assert.AreEqual(0, behind.FlungBy);
            for (int t = 1001; t <= 1080 && m.Jellies.Contains(near); t++) m.ServerTick(t);
            CollectionAssert.DoesNotContain(m.Jellies, near, "날아간 젤리는 터진다");
            Assert.AreEqual(2, m.Entries[1].I("jelly"), "뒤의 젤리까지 함께 날린다");
        }

        [Test]
        public void JellyPushesWhoItTouchesUnlessTheyJump()
        {
            var host = new FakeHost();
            CoopMode m = Coop(host);
            m.AddJelly(new Vector3(3f, 0, 0), false, 1);
            host.Pos[1] = new Vector3(3.2f, 1.3f, 0);
            host.Pos[2] = new Vector3(3.2f, 0, 0);
            m.ServerTick(1001);
            CollectionAssert.IsEmpty(host.Knocked, "솟아나는 동안은 괜찮다");
            m.ServerTick(1046);
            CollectionAssert.AreEqual(new[] { 2 }, host.Knocked, "닿은 사람만 밀려난다");
        }

        [Test]
        public void KingJellyNeedsThreeShovesAndSplits()
        {
            var host = new FakeHost();
            CoopMode m = Coop(host);
            CoopMode.Jelly king = m.AddJelly(new Vector3(0, 0, 0), true, 3);
            int t = 1000;
            for (int i = 0; i < 3; i++)
            {
                Assert.Contains(king, m.Jellies, "아직 버틴다");
                host.Pos[1] = king.At(t) + new Vector3(0, 0, 2f);
                m.Shove(1, 180f);
                for (int end = t + 75; t < end;) m.ServerTick(++t);
            }
            CollectionAssert.DoesNotContain(m.Jellies, king, "세 번이면 터진다");
            Assert.GreaterOrEqual(m.Jellies.Count, 2, "작은 젤리로 나뉜다");
        }

        [UnityTest]
        public IEnumerator ShoveReachesServerAndKnocksOther()
        {
            _server = StartMode("party", new ModeConfig { MinPlayers = 5 }); // 시작 지점 둘레에 막대가 없는 맵
            GameClient a = AddBot(_server, "토끼", "walker");
            GameClient b = AddBot(_server, "여우", "walker");
            yield return WaitUntil(() => a.Welcomed && b.Welcomed && a.LocalBody != null && Phase(a) == "waiting", 5f);
            yield return new WaitForSeconds(0.5f);
            _server.TeleportPlayer(b.MyId, _server.GetPlayerPos(a.MyId) + new Vector3(0.6f, 0.2f, 0f));
            a.Controller.ExternalInteract = true;
            yield return WaitUntil(() => b.LocalBody.StunTime > 0.1f, 3f);
            Assert.Greater(b.LocalBody.StunTime, 0.1f, "밀린 사람 화면에도 넘어짐이 반영됨");
            yield return WaitUntil(() => b.Notices.Any(n => n.Contains("밀렸다")), 1f);
            Assert.IsTrue(b.Notices.Any(n => n.Contains("밀렸다")), "밀린 사람에게 알림");
            Assert.LessOrEqual(a.LocalBody.StunTime, 0f, "민 사람은 멀쩡함");
        }

        [UnityTest]
        public IEnumerator ObstacleRaceRoundFlow()
        {
            _server = StartMode("obstacle_race", new ModeConfig
            {
                MinPlayers = 2, WaitSec = 0.5f, CountdownSec = 1f, RoundSec = 20f, ResultsSec = 1.5f, Lobby = ":7777",
            });
            GameClient a = AddBot(_server, "토끼");
            GameClient b = AddBot(_server, "여우");
            yield return WaitUntil(() => a.Welcomed && b.Welcomed, 5f);
            Assert.AreEqual("race_course", a.MapId, "레이스 코스 맵");
            Assert.AreEqual("obstacle_race", a.ModeId);

            yield return WaitUntil(() => Phase(a) == "countdown", 5f);
            Assert.AreEqual("countdown", Phase(a), "두 명이 모이면 카운트다운");
            yield return new WaitForSeconds(0.3f);
            Assert.IsTrue(a.LocalBody.Frozen, "카운트다운 중에는 못 움직임");
            Vector3 start = a.LocalBody.transform.position;

            yield return WaitUntil(() => Phase(a) == "playing", 3f);
            Assert.AreEqual("playing", Phase(a));
            yield return new WaitForSeconds(12f);
            Assert.IsFalse(a.LocalBody.Frozen, "경기 중에는 움직임");
            var course = (Maps.RaceCourseMap)_server.Map;
            float pa = course.ProgressAt(a.LocalBody.transform.position), pb = course.ProgressAt(b.LocalBody.transform.position);
            Debug.Log($"[TEST] progress a={pa:0.00} b={pb:0.00} moved={Vector3.Distance(start, a.LocalBody.transform.position):0.0} " +
                      $"corrections a={a.Controller.Corrections}(small {a.Controller.SmallCorrections}, max {a.Controller.MaxSmallCorrection:0.00}) b={b.Controller.Corrections} tickOffset={a.Controller.TickOffset}");
            Assert.Greater(Mathf.Max(pa, pb), 0.15f, "봇이 코스를 따라 앞으로 감");
            // 장애물이 있어도 예측이 대부분 맞아야 한다 (12초 = 720틱 중 보정은 소수)
            Assert.Less(a.Controller.Corrections, 120, "예측 보정이 적음");

            yield return WaitUntil(() => Phase(a) == "results", 12f);
            Assert.AreEqual("results", Phase(a), "시간이 끝나면 결과");
            Assert.GreaterOrEqual(_server.RoundsCompleted, 1);
            var results = a.ModeState["results"] as List<object>;
            Assert.AreEqual(2, results.Count, "두 명 모두 결과에 있음");

            yield return WaitUntil(() => a.TransferUrl != "" && b.TransferUrl != "", 4f);
            Assert.AreEqual("ws://127.0.0.1:7777/", a.TransferUrl, "결과 뒤 로비로 이동 요청");
        }

        /// <summary>짧은 라운드 하나를 봇 2명으로 끝까지 돌리고, 경기 중간에 check로 모드별 확인</summary>
        IEnumerator PlayShortRound(string mode, float roundSec, System.Action<GameMode, GameClient, GameClient> check)
        {
            _server = StartMode(mode, new ModeConfig { MinPlayers = 2, WaitSec = 0.5f, CountdownSec = 1f, RoundSec = roundSec, ResultsSec = 1.5f, Lobby = "" });
            GameClient a = AddBot(_server, "토끼");
            GameClient b = AddBot(_server, "여우");
            yield return WaitUntil(() => a.Welcomed && b.Welcomed, 5f);
            Assert.AreEqual(ModeRegistry.Modes[mode].MapId, a.MapId);
            yield return WaitUntil(() => Phase(a) == "playing", 6f);
            Assert.AreEqual("playing", Phase(a), mode + ": 경기 시작");
            yield return WaitUntil(() => Phase(a) != "playing" || _server.Tick - _server.Mode.RoundStartTick > (roundSec - 1.5f) * 60, roundSec + 2f);
            Debug.Log($"[TEST] {mode} corrections a={a.Controller.Corrections} b={b.Controller.Corrections} board={string.Join(" | ", (a.ModeState["board"] as List<object>) ?? new List<object>())}");
            check(_server.Mode, a, b);
            Assert.Less(a.Controller.Corrections, 150, mode + ": 예측 보정이 적음");
            yield return WaitUntil(() => Phase(a) == "results", roundSec + 3f);
            Assert.AreEqual("results", Phase(a), mode + ": 결과");
            Assert.AreEqual(1, _server.RoundsCompleted);
            Assert.AreEqual(2, (a.ModeState["results"] as List<object>).Count);
            yield return WaitUntil(() => Phase(a) == "waiting", 4f);
            Assert.AreEqual("waiting", Phase(a), mode + ": 로비 주소가 없으면 다시 대기");
            Assert.AreEqual("", a.TransferUrl);
        }

        [UnityTest]
        public IEnumerator SurvivalRound() => PlayShortRound("survival", 12f, (m, a, b) =>
        {
            Assert.AreNotEqual(0, ((Maps.SurvivalArenaMap)_server.Map).CrumbleStart, "무너짐 시계 시작");
            Assert.IsTrue(m.Entries.Values.All(e => e.I("lives") >= 1), "목숨 기록");
        });

        [UnityTest]
        public IEnumerator RacingRound() => PlayShortRound("racing", 12f, (m, a, b) =>
        {
            Assert.IsTrue(m.Entries.Values.Any(e => e.I("next_cp") >= 2 || e.I("lap") > 0), "봇이 북쪽 체크포인트 통과");
        });

        [UnityTest]
        public IEnumerator CoopRound() => PlayShortRound("coop", 12f, (m, a, b) =>
        {
            var coop = (CoopMode)m;
            Assert.AreEqual(1, coop.Required, "두 명이면 한 명은 밟고 한 명은 막는다");
            Assert.GreaterOrEqual(coop.Stage, 1, "둘이 함께 발판을 밟아 첫 문을 엶");
        });

        [UnityTest]
        public IEnumerator PartyRound() => PlayShortRound("party", 12f, (m, a, b) =>
        {
            Assert.Greater(m.Entries.Values.Sum(e => e.Score), 0, "봇이 보물을 주움");
        });

        /// <summary>실제 길이(180초)의 판을 봇 2명이 시간 안에 끝까지 깨는지. 오래 걸려서 이름으로 골라 돌린다.</summary>
        IEnumerator PlayToFinish(string mode, int players = 2)
        {
            _server = StartMode(mode, new ModeConfig { MinPlayers = players, WaitSec = 0.5f, CountdownSec = 1f, ResultsSec = 1.5f, Lobby = "" });
            GameClient a = AddBot(_server, "토끼");
            GameClient b = players > 1 ? AddBot(_server, "여우") : a;
            for (int i = 2; i < players; i++) AddBot(_server, "친구" + i);
            yield return WaitUntil(() => Phase(a) == "playing" && Phase(b) == "playing", 10f);
            Assert.AreEqual("playing", Phase(a), mode + ": 경기 시작");
            float next = 0f;
            float end = Time.realtimeSinceStartup + 200f;
            while (Phase(a) != "results" && Time.realtimeSinceStartup < end)
            {
                if (Time.realtimeSinceStartup >= next)
                {
                    next = Time.realtimeSinceStartup + 5f;
                    Debug.Log($"[FINISH] {mode} {(_server.Tick - _server.Mode.RoundStartTick) / 60}s a={a.LocalBody.transform.position:0.0} b={b.LocalBody.transform.position:0.0} " +
                              string.Join(" | ", (a.ModeState["board"] as List<object>) ?? new List<object>()));
                }
                yield return null;
            }
            Assert.AreEqual("results", Phase(a), mode + ": 결과");
            var results = a.ModeState["results"] as List<object>;
            Debug.Log($"[FINISH] {mode} {MiniJson.Serialize(results)}");
            // 레이싱은 1등이 들어오면 25초 뒤 판이 끝나므로 1등만 본다 (협동은 팀 전원이 같은 결과)
            Assert.AreEqual(true, ((Dictionary<string, object>)results[0])["win"], mode + ": 시간 안에 완주");
        }

        [UnityTest, Explicit("실제 길이의 판 (최대 3분)"), Timeout(300000)]
        public IEnumerator RacingFinishesAllLaps() => PlayToFinish("racing");

        [UnityTest, Explicit("실제 길이의 판 (최대 3분)"), Timeout(300000)]
        public IEnumerator CoopClearsAllStages() => PlayToFinish("coop");

        [UnityTest, Explicit("실제 길이의 판 (최대 3분)"), Timeout(300000)]
        public IEnumerator CoopClearsAlone() => PlayToFinish("coop", 1);

        [UnityTest, Explicit("실제 길이의 판 (최대 3분)"), Timeout(300000)]
        public IEnumerator CoopClearsWithThree() => PlayToFinish("coop", 3);

        [UnityTest, Explicit("실제 길이의 판 (최대 3분)"), Timeout(300000)]
        public IEnumerator CoopClearsWithFour() => PlayToFinish("coop", 4);

        [UnityTest, Explicit("실제 길이의 판 (최대 3분)"), Timeout(300000)]
        public IEnumerator CoopClearsWithEight() => PlayToFinish("coop", 8);

        [Test]
        public void CoopLightsOnePlatePerPlayerAndMovesThem()
        {
            for (int n = 1; n <= 4; n++)
            {
                for (int stage = 0; stage < 3; stage++)
                {
                    for (int step = 0; step < CoopMode.StepsPerRoom[stage]; step++)
                    {
                        int[] now = CoopMode.ActivePlates(stage, step, n);
                        CollectionAssert.AllItemsAreUnique(now);
                        Assert.AreEqual(n, now.Length);
                        if (step > 0 && n < 4) CollectionAssert.AreNotEquivalent(CoopMode.ActivePlates(stage, step - 1, n), now, "다른 발판으로 바뀜");
                    }
                }
            }
        }

        [UnityTest]
        public IEnumerator LobbyPortalTransfersToOpenGame()
        {
            _server = StartMode("lobby", new ModeConfig { Routes = new Dictionary<string, string> { { "obstacle_race", ":7781" } } });
            GameClient a = AddBot(_server, "곰돌이");
            yield return WaitUntil(() => a.Welcomed && a.ModeState != null, 5f);
            var plaza = (Maps.LobbyPlazaMap)_server.Map;
            Vector3 portal = plaza.Portals.Find(p => p.Mode == "obstacle_race").Center;
            a.LocalBody.Teleport(portal + Vector3.up * 0.2f);
            _server.TeleportPlayer(a.MyId, portal + Vector3.up * 0.2f);
            yield return WaitUntil(() => a.TransferUrl != "", 4f);
            Assert.AreEqual($"ws://127.0.0.1:7781/", a.TransferUrl, "포털 위 1.5초 → 레이스 서버로 이동");
            Assert.AreEqual("obstacle_race", a.TransferTarget);
        }

        [Test]
        public void RouteResolution()
        {
            Assert.AreEqual("ws://10.0.0.5:7781/", GameClient.ResolveRoute("ws://10.0.0.5:7777/", ":7781"));
            Assert.AreEqual("wss://a.b/x", GameClient.ResolveRoute("ws://10.0.0.5:7777/", "wss://a.b/x"));
            Assert.AreEqual("", GameClient.ResolveRoute("ws://10.0.0.5:7777/", ":abc"));
            Assert.AreEqual("", GameClient.ResolveRoute("ws://10.0.0.5:7777/", "http://evil"));
        }
    }
}
