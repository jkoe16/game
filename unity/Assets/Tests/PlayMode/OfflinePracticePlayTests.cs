using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using PartyWorld.Auth;
using PartyWorld.Game;
using PartyWorld.Maps;
using PartyWorld.Player;
using PartyWorld.UI;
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

        /// <summary>휴대폰: 다이브 버튼을 누르면 몸을 던진다 ("다이브 10번 하기" 미션을 휴대폰에서도 깰 수 있게)</summary>
        [UnityTest]
        public IEnumerator TouchDiveButtonDives()
        {
            GameClient c = Offline("lobby");
            yield return WaitUntil(() => c.LocalBody != null && c.LocalBody.OnFloor, 5f);
            var touch = new GameObject("Touch").AddComponent<TouchControls>();
            touch.Controller = c.Controller;
            touch.Client = c;
            touch.Press(1, touch.CenterOf(TouchControls.DiveSpot));
            yield return WaitUntil(() => c.LocalBody.DiveTime > 0f, 1f);
            Assert.Greater(c.LocalBody.DiveTime, 0f, "다이브했다");
        }

        [UnityTest]
        public IEnumerator PracticeBotsDoNotLookLikeMe()
        {
            GameClient c = Offline("ribbon_tag");
            yield return WaitUntil(() => c.Remotes.Count == 3, 5f);
            Assert.AreEqual(3, c.Remotes.Count);
            foreach (RemotePlayer r in c.Remotes.Values) Assert.IsFalse(Appearance.LooksAlike(r.Color, c.ColorIndex), r.Nickname);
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
        public IEnumerator HeadScaleScalesHatToo()
        {
            // 대왕 머리: 머리와 그 위 모자가 함께 두 배, 몸은 그대로
            var root = new GameObject("HeadTest");
            CharacterRig rig = CharacterRig.Build(root.transform, Color.cyan, 3); // crown
            yield return null;
            Transform head = FindDeep(root.transform, "Head"), body = FindDeep(root.transform, "Body");
            float head0 = head.lossyScale.x, body0 = body.lossyScale.x;
            Transform hat = head.GetChild(head.childCount - 1);
            float hat0 = hat.lossyScale.x;
            rig.SetHeadScale(2f);
            float end = Time.realtimeSinceStartup + 1.5f;
            while (Time.realtimeSinceStartup < end) yield return null;
            Assert.AreEqual(2f, head.lossyScale.x / head0, 0.05f, "머리 두 배");
            Assert.AreEqual(2f, hat.lossyScale.x / hat0, 0.05f, "모자도 같이");
            Assert.AreEqual(1f, body.lossyScale.x / body0, 0.05f, "몸은 그대로");
            Object.Destroy(root);
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t)
            {
                Transform f = FindDeep(c, name);
                if (f != null) return f;
            }
            return null;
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
