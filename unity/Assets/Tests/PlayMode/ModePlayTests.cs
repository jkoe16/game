using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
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
