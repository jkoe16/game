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
            Assert.AreEqual(2, coop.Required, "두 명이면 발판 2개");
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
