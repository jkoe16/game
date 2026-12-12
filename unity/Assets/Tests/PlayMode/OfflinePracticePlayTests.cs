using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using PartyWorld.Game;
using PartyWorld.Maps;
using PartyWorld.Player;
using UnityEngine;
using UnityEngine.TestTools;

namespace PartyWorld.Tests
{
    /// <summary>
    /// 오프라인 연습 (Godot OfflineHost 이식): 서버 없이 미니게임 규칙이 돌고,
    /// 혼자 광장의 미니게임 문이 열려 있고, 옮겨 가기 요청이 나오는지. 캐릭터 모델이 만들어지는지.
    /// </summary>
    public class OfflinePracticePlayTests
    {
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            foreach (var go in Object.FindObjectsByType<GameObject>())
            {
                if (go.transform.parent == null) Object.Destroy(go);
            }
            yield return null;
        }

        static GameClient Offline(string mode)
        {
            var c = new GameObject("Offline " + mode).AddComponent<GameClient>();
            c.Offline = true;
            c.Nickname = "연습";
            c.OfflineModeId = mode;
            return c;
        }

        static IEnumerator WaitUntil(System.Func<bool> cond, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!cond() && Time.realtimeSinceStartup < end) yield return null;
        }

        static string Phase(GameClient c) => c.ModeState != null && c.ModeState.TryGetValue("phase", out object p) ? p as string : "";

        [UnityTest]
        public IEnumerator RacePracticeRunsRoundAlone()
        {
            GameClient c = Offline("obstacle_race");
            yield return WaitUntil(() => Phase(c) == "playing", 10f);
            Assert.AreEqual("playing", Phase(c), "혼자서도 대기 → 카운트다운 → 경기로 넘어간다");
            Assert.AreEqual("obstacle_race", c.ModeState["mode"]);
            Assert.AreEqual(1, c.MyId);
            if (!GameMap.Headless) Assert.IsNotNull(Object.FindAnyObjectByType<CharacterRig>(), "캐릭터 모델");
        }

        [UnityTest]
        public IEnumerator PlazaOpensMinigameDoorsAndTransfers()
        {
            GameClient c = Offline("lobby");
            yield return WaitUntil(() => c.ModeState != null, 3f);
            Assert.IsNotNull(c.ModeState, "광장 모드 상태");
            var extra = (Dictionary<string, object>)c.ModeState["extra"];
            var open = (List<object>)extra["open_modes"];
            CollectionAssert.Contains(open, "survival", "미니게임 문이 열려 있다");

            string requested = "";
            c.OfflineTransferRequested += m => requested = m;
            c.GetComponent<OfflineHost>().TransferPlayer(c.MyId, "offline:survival", "survival");
            yield return null;
            yield return null;
            Assert.AreEqual("survival", requested);
        }
    }
}
