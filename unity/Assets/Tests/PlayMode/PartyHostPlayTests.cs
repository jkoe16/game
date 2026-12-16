using System.Collections;
using NUnit.Framework;
using PartyWorld.Game;
using PartyWorld.Modes;
using UnityEngine;
using UnityEngine.TestTools;

namespace PartyWorld.Tests
{
    /// <summary>
    /// 방장 (친구 방): 방장을 따라 옮겨 온 일행이 모두 오면 바로 시작, 방장만 "지금 시작"을 누를 수 있다,
    /// 방장이 나가면 다른 사람이 이어받는다. 공개 서버(Party 꺼짐)에서는 아무도 시작을 앞당기지 못한다.
    /// </summary>
    public class PartyHostPlayTests
    {
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            foreach (var go in Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
            {
                if (go.transform.parent == null) Object.Destroy(go);
            }
            yield return null;
        }

        static GameServer StartMode(bool party)
        {
            var s = new GameObject("GameServer").AddComponent<GameServer>();
            s.Port = 0;
            s.ModeId = "obstacle_race";
            // 보통이면 30초 기다린다 → 그보다 훨씬 빨리 시작하면 방장 기능이 동작한 것
            s.ModeCfg = new ModeConfig { MinPlayers = 2, WaitSec = 30, CountdownSec = 3, Lobby = "none", FillTo = 0, Party = party };
            Assert.IsTrue(s.StartServer());
            return s;
        }

        static GameClient Join(GameServer s, string nick, bool host = false, int partySize = 0)
        {
            var c = new GameObject("Client " + nick).AddComponent<GameClient>();
            c.Url = $"ws://127.0.0.1:{s.ListeningPort}/";
            c.Nickname = nick;
            c.BotMode = "objective";
            c.ShareServerMap = true;
            c.PartyHost = host;
            c.PartySize = partySize;
            return c;
        }

        static IEnumerator WaitUntil(System.Func<bool> cond, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!cond() && Time.realtimeSinceStartup < end) yield return null;
        }

        [UnityTest]
        public IEnumerator WholePartyArrivedStartsRightAway()
        {
            GameServer s = StartMode(true);
            GameClient follower = Join(s, "따라옴");
            yield return WaitUntil(() => follower.Welcomed, 5f);
            GameClient host = Join(s, "방장", true, 2); // 먼저 온 사람보다 방장 표시가 우선
            yield return WaitUntil(() => host.Welcomed, 5f);
            Assert.AreEqual(host.MyId, s.Mode.HostId, "방장 표시를 들고 온 사람이 방장");
            yield return WaitUntil(() => s.Mode.Phase == "countdown" || s.Mode.Phase == "playing", 6f);
            Assert.AreNotEqual("waiting", s.Mode.Phase, "일행이 다 모이면 30초를 기다리지 않고 시작");
            yield return WaitUntil(() => follower.IsHost == false && host.IsHost, 2f);
            Assert.IsTrue(host.IsHost, "방장 화면은 자기가 방장인 것을 안다");
            Assert.IsFalse(follower.IsHost);
        }

        [UnityTest]
        public IEnumerator OnlyHostCanStartAndHostPassesOn()
        {
            GameServer s = StartMode(true);
            GameClient first = Join(s, "처음");
            yield return WaitUntil(() => first.Welcomed, 5f);
            GameClient second = Join(s, "둘째");
            yield return WaitUntil(() => second.Welcomed && second.ModeState != null, 5f);
            Assert.AreEqual(first.MyId, s.Mode.HostId, "방장 표시가 없으면 먼저 온 사람이 방장");

            second.RequestHostStart();
            yield return new WaitForSecondsRealtime(1f);
            Assert.AreEqual("waiting", s.Mode.Phase, "방장이 아니면 시작할 수 없다");

            first.RequestHostStart();
            yield return WaitUntil(() => s.Mode.Phase == "countdown", 3f);
            Assert.AreEqual("countdown", s.Mode.Phase, "방장이 누르면 모두 함께 카운트다운");

            s.ReconnectGraceMs = 0; // 끊기면 자리를 남기지 않고 바로 정리
            Object.Destroy(first.gameObject); // 방장이 나감
            yield return WaitUntil(() => s.Mode.HostId == second.MyId, 15f);
            Assert.AreEqual(second.MyId, s.Mode.HostId, "남은 사람이 방장을 이어받는다");
        }

        [UnityTest]
        public IEnumerator PublicServerIgnoresHostClaims()
        {
            GameServer s = StartMode(false);
            GameClient a = Join(s, "가", true, 2);
            yield return WaitUntil(() => a.Welcomed, 5f);
            GameClient b = Join(s, "나");
            yield return WaitUntil(() => b.Welcomed, 5f);
            Assert.AreEqual(-1, s.Mode.HostId, "공개 서버에는 방장이 없다");
            a.RequestHostStart();
            yield return new WaitForSecondsRealtime(2f);
            Assert.AreEqual("waiting", s.Mode.Phase, "공개 서버는 보통대로 기다린다");
        }
    }
}
