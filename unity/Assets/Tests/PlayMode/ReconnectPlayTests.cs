using System.Collections;
using NUnit.Framework;
using PartyWorld.Game;
using PartyWorld.Net;
using UnityEngine;
using UnityEngine.TestTools;

namespace PartyWorld.Tests
{
    /// <summary>
    /// 6단계 재접속: 갑자기 끊겨도 30초 안에 다시 들어오면 같은 자리(번호·위치)를 이어받는지,
    /// 유지 시간이 지나면 새로 입장하는지, 스스로 나가면 자리가 바로 사라지는지.
    /// </summary>
    public class ReconnectPlayTests
    {
        GameServer _server;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            foreach (var go in Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
            {
                if (go.transform.parent == null) Object.Destroy(go);
            }
            yield return null;
        }

        void StartServer(int graceMs)
        {
            _server = new GameObject("GameServer").AddComponent<GameServer>();
            _server.Port = 0;
            _server.ReconnectGraceMs = graceMs;
            Assert.IsTrue(_server.StartServer());
        }

        GameClient AddBot(string nickname)
        {
            var c = new GameObject("Client " + nickname).AddComponent<GameClient>();
            c.Url = $"ws://127.0.0.1:{_server.ListeningPort}/";
            c.Nickname = nickname;
            c.BotMode = "walker";
            c.ShareServerMap = true;
            return c;
        }

        static IEnumerator WaitUntil(System.Func<bool> cond, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!cond() && Time.realtimeSinceStartup < end) yield return null;
        }

        [UnityTest]
        public IEnumerator DropAndResumeKeepsSeat()
        {
            StartServer(30000);
            GameClient a = AddBot("토끼");
            GameClient b = AddBot("여우");
            yield return WaitUntil(() => a.Welcomed && b.Welcomed && b.RemoteIdsSeen.Count == 1, 5f);
            Assert.AreNotEqual("", a.SessionToken, "입장 때 세션 토큰을 받음");
            int id = a.MyId;
            yield return new WaitForSeconds(1f);
            Vector3 before = a.LocalBody.transform.position;

            a.SimulateDrop(1.5f);
            yield return new WaitForSeconds(0.6f);
            Assert.AreEqual(2, _server.PlayerCount, "끊겨도 자리는 남아 있음");
            yield return WaitUntil(() => a.Welcomed && a.ResumedCount == 1, 8f);
            Assert.AreEqual(1, a.ResumedCount, "같은 자리를 이어받음");
            Assert.AreEqual(id, a.MyId, "번호 그대로");
            Assert.AreEqual(2, _server.PlayerCount, "사람 수 그대로");
            // 서버가 끊김 직전 입력 몇 개를 처리하지 못해 예측 위치보다 조금 뒤일 수 있다 (처음 자리로 돌아가지 않으면 됨)
            Assert.Less(Vector3.Distance(before, a.LocalBody.transform.position), 3f, "멈춘 자리 근처에서 다시 시작");
            Assert.AreEqual(1, _server.Stats.TryGetValue("resumed", out int n) ? n : 0);

            // 다시 이어받은 뒤에도 입력이 서버에 들어가 움직임
            Vector3 p0 = a.LocalBody.transform.position;
            yield return new WaitForSeconds(2f);
            Assert.Greater(Vector3.Distance(p0, a.LocalBody.transform.position), 1f, "다시 걸어 다님");
            Assert.IsTrue(b.Remotes.ContainsKey(id), "다른 사람 화면에도 그대로 보임");
        }

        [UnityTest]
        public IEnumerator SeatExpiresAfterGrace()
        {
            StartServer(500);
            GameClient a = AddBot("토끼");
            yield return WaitUntil(() => a.Welcomed, 5f);
            int id = a.MyId;
            a.SimulateDrop(2.5f);
            yield return new WaitForSeconds(1.8f);
            Assert.AreEqual(0, _server.PlayerCount, "유지 시간이 지나면 자리 정리");
            yield return WaitUntil(() => a.Welcomed, 8f);
            Assert.IsTrue(a.Welcomed, "새로 입장");
            Assert.AreEqual(0, a.ResumedCount);
            Assert.AreNotEqual(id, a.MyId, "새 번호");
        }

        [UnityTest]
        public IEnumerator LeaveRemovesSeatAtOnce()
        {
            StartServer(30000);
            GameClient a = AddBot("토끼");
            yield return WaitUntil(() => a.Welcomed, 5f);
            a.Leave();
            yield return WaitUntil(() => _server.PlayerCount == 0, 3f);
            Assert.AreEqual(0, _server.PlayerCount, "스스로 나가면 자리를 남기지 않음");
        }

        [Test]
        public void GatewayPaths()
        {
            Assert.AreEqual("https://a.onrender.com", GatewayApi.HttpBase("wss://a.onrender.com/r/K7QP"));
            Assert.AreEqual("http://10.0.0.5:8080", GatewayApi.HttpBase("ws://10.0.0.5:8080/"));
            Assert.AreEqual("wss://a.onrender.com/r/K7QP/racing", GatewayApi.WithPath("wss://a.onrender.com/r/K7QP", "/r/K7QP/racing"));
            Assert.AreEqual("K7QP", GatewayApi.RoomCodeOf("wss://a.onrender.com/r/K7QP/racing"));
            Assert.AreEqual("", GatewayApi.RoomCodeOf("wss://a.onrender.com/p/2"));
            Assert.AreEqual("wss://a.onrender.com/r/K7QP/lobby", GameClient.ResolveRoute("wss://a.onrender.com/r/K7QP/racing", "/r/K7QP/lobby"));
            Assert.AreEqual(4, GatewayApi.NewRoomCode(new System.Random(1)).Length);
        }
    }
}
