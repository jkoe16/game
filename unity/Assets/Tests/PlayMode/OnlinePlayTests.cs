using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using PartyWorld.Game;
using PartyWorld.Net;
using PartyWorld.Player;
using UnityEngine;
using UnityEngine.TestTools;

namespace PartyWorld.Tests
{
    /// <summary>
    /// 한 프로세스 안에서 서버와 봇 클라이언트를 실제 WebSocket(127.0.0.1)으로 연결해 확인:
    /// 입장, 서로 보임, 예측과 서버 결과 일치, 8명 접속, 감정표현 전달, 거절, 스피드핵 차단.
    /// </summary>
    public class OnlinePlayTests
    {
        GameServer _server;
        readonly List<GameClient> _clients = new List<GameClient>();
        string Url => $"ws://127.0.0.1:{_server.ListeningPort}/";

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _server = new GameObject("GameServer").AddComponent<GameServer>();
            _server.Port = 0; // 빈 포트 아무거나
            Assert.IsTrue(_server.StartServer());
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            foreach (GameClient c in _clients)
            {
                if (c != null) Object.Destroy(c.gameObject);
            }
            _clients.Clear();
            yield return null;
            foreach (var go in Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
            {
                if (go.transform.parent == null) Object.Destroy(go);
            }
            yield return null;
        }

        GameClient AddBot(string nickname, string bot = "walker")
        {
            var c = new GameObject("Client " + nickname).AddComponent<GameClient>();
            c.Url = Url;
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

        [UnityTest]
        public IEnumerator TwoPlayersJoinAndSeeEachOther()
        {
            GameClient a = AddBot("토끼");
            GameClient b = AddBot("여우");
            yield return WaitUntil(() => a.Welcomed && b.Welcomed && a.RemoteIdsSeen.Count == 1 && b.RemoteIdsSeen.Count == 1, 5f);
            Assert.IsTrue(a.Welcomed && b.Welcomed, "둘 다 입장");
            Assert.AreEqual(2, _server.PlayerCount);
            Assert.AreEqual(1, a.RemoteIdsSeen.Count, "A가 B를 봄");
            Assert.AreEqual(1, b.RemoteIdsSeen.Count, "B가 A를 봄");

            // 3초 걸은 뒤: B 화면 속 A 위치가 A의 실제 위치 근처 (보간 지연 100ms 만큼만 뒤처짐)
            yield return new WaitForSeconds(3f);
            RemotePlayer aOnB = b.Remotes[a.MyId];
            float gap = Vector3.Distance(aOnB.LastPosition, a.LocalBody.transform.position);
            Assert.Less(gap, 1.5f, "다른 플레이어 위치가 맞게 보임");
        }

        [UnityTest]
        public IEnumerator PredictionMatchesServer()
        {
            GameClient a = AddBot("예측확인");
            yield return WaitUntil(() => a.Welcomed, 5f);
            Assert.IsTrue(a.Welcomed);
            yield return new WaitForSeconds(4f);
            Assert.Greater(a.SnapshotsReceived, 60, "스냅샷 초당 약 30개");
            Assert.Greater(a.Controller.DistanceMoved, 10f, "봇이 걸어 다님");
            // 같은 PC 안이라 지연이 거의 없음 → 예측이 서버와 거의 항상 같아야 한다
            Assert.LessOrEqual(a.Controller.Corrections, 3, "보정 " + a.Controller.Corrections + "번, " + _server.Report());
        }

        [UnityTest]
        public IEnumerator EightPlayersCanJoin()
        {
            for (int i = 0; i < 8; i++) AddBot("봇" + i);
            yield return WaitUntil(() => _clients.TrueForAll(c => c.Welcomed && c.RemoteIdsSeen.Count == 7), 8f);
            Assert.AreEqual(8, _server.PlayerCount);
            foreach (GameClient c in _clients) Assert.AreEqual(7, c.RemoteIdsSeen.Count, c.Nickname + "가 나머지 7명을 봄");
        }

        [UnityTest]
        public IEnumerator EmoteReachesOthers()
        {
            GameClient a = AddBot("인사봇");
            GameClient b = AddBot("구경봇");
            yield return WaitUntil(() => a.Welcomed && b.Welcomed, 5f);
            a.RequestEmote(1);
            yield return WaitUntil(() => b.EmotesReceived > 0, 3f);
            Assert.AreEqual(1, b.EmotesReceived, "감정표현 전달");
            a.RequestEmote(2); // 쿨다운(1.2초) 안 → 무시
            yield return new WaitForSeconds(0.5f);
            Assert.AreEqual(1, b.EmotesReceived, "쿨다운 중에는 전달 안 함");
        }

        [UnityTest]
        public IEnumerator BadNicknameIsRejected()
        {
            GameClient a = AddBot("<bad>");
            yield return WaitUntil(() => a.RejectReason != "", 5f);
            Assert.AreEqual("bad_nickname", a.RejectReason);
            Assert.AreEqual(0, _server.PlayerCount);
        }

        [UnityTest]
        public IEnumerator FloodingInputsDoesNotMakeYouFaster()
        {
            var ws = new NativeWsClient();
            ws.Connect(Url);
            yield return WaitUntil(() => ws.IsOpen, 5f);
            ws.SendText(new ControlMessage { t = "hello", protocol = NetConfig.ProtocolVersion, nickname = "치터", token = "dev" }.ToJson());
            yield return new WaitForSeconds(0.3f);
            Assert.AreEqual(1, _server.PlayerCount);

            // 초당 60번(추방 기준 아래), 패킷마다 새 입력 16개씩 = 정상의 16배를 2초 동안
            int seq = 0;
            var batch = new List<PlayerInputFrame>();
            float end = Time.realtimeSinceStartup + 2f;
            while (Time.realtimeSinceStartup < end)
            {
                batch.Clear();
                for (int i = 0; i < 16; i++)
                {
                    var f = new PlayerInputFrame { Seq = ++seq };
                    f.SetMove(Vector2.up);
                    batch.Add(f);
                }
                ws.SendBinary(InputCodec.Encode(batch, 0, batch.Count));
                yield return new WaitForSecondsRealtime(1f / 60f);
            }
            float max = _server.MaxSpeedOf("치터");
            ws.Close();
            Assert.Greater(max, 6f, "움직이기는 함");
            Assert.LessOrEqual(max, MovementMath.WalkSpeed + 0.1f, "입력을 많이 보내도 6.5m/s를 넘지 않음 (" + _server.Report() + ")");
        }
    }
}
