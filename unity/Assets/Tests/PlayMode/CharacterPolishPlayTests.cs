using System.Collections;
using NUnit.Framework;
using PartyWorld.Player;
using UnityEngine;
using UnityEngine.TestTools;

namespace PartyWorld.Tests
{
    /// <summary>캐릭터 다듬기: 표정, 툰 재질, 모자·몸 출렁임, 새 동작, 우승 포즈</summary>
    public class CharacterPolishPlayTests
    {
        GameObject _root;

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.Destroy(_root);
        }

        CharacterRig Build(int hat = 0)
        {
            _root = new GameObject("PolishTest");
            return CharacterRig.Build(_root.transform, Color.cyan, hat);
        }

        static IEnumerator Wait(float seconds)
        {
            float end = Time.time + seconds;
            while (Time.time < end) yield return null;
        }

        internal static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t)
            {
                Transform f = FindDeep(c, name);
                if (f != null) return f;
            }
            return null;
        }

        bool Shown(string name)
        {
            Transform t = FindDeep(_root.transform, name);
            Assert.IsNotNull(t, name + " 없음");
            return t.gameObject.activeInHierarchy;
        }

        [UnityTest]
        public IEnumerator FaceShowsHitThenStunnedThenNormal()
        {
            CharacterRig rig = Build();
            yield return null;
            Assert.AreEqual(FaceState.Normal, rig.Face);
            Assert.IsTrue(Shown("FaceNormal"));
            Assert.IsFalse(Shown("FaceHit"));
            Assert.IsFalse(Shown("FaceStunned"));

            rig.OnKnocked();
            rig.SetStunned(true);
            yield return null;
            Assert.AreEqual(FaceState.Hit, rig.Face, "맞은 직후: 놀란 눈");
            Assert.IsTrue(Shown("FaceHit"));
            Assert.IsFalse(Shown("FaceNormal"));

            yield return Wait(0.5f);
            Assert.AreEqual(FaceState.Stunned, rig.Face, "그다음: X 눈");
            Assert.IsTrue(Shown("FaceStunned"));
            Assert.IsFalse(Shown("FaceHit"));

            rig.SetStunned(false);
            yield return null;
            Assert.AreEqual(FaceState.Normal, rig.Face);
            Assert.IsTrue(Shown("FaceNormal"));
            Assert.IsFalse(Shown("FaceStunned"));

            rig.SetWinning(true);
            yield return null;
            Assert.AreEqual(FaceState.Win, rig.Face);
            Assert.IsTrue(Shown("FaceWin"));
            Assert.IsFalse(Shown("FaceNormal"));
        }

        [UnityTest]
        public IEnumerator CharacterUsesToonMapDoesNot()
        {
            Build();
            yield return null;
            Material body = FindDeep(_root.transform, "Body").GetComponentInChildren<MeshRenderer>().sharedMaterial;
            Assert.AreEqual(1f, body.GetFloat("_Toon"), "몸: 툰 명암");
            Assert.Greater(body.GetFloat("_Edge"), 0f, "몸: 가장자리 어둡게");
            Material eye = FindDeep(_root.transform, "FaceNormal").GetComponentInChildren<MeshRenderer>().sharedMaterial;
            Assert.AreEqual(1f, eye.GetFloat("_Toon"));
            Assert.AreEqual(0f, eye.GetFloat("_Edge"), "눈·입은 깨끗하게");
            Material map = PartyWorld.Maps.GameMap.NewLit(Color.gray);
            Assert.AreEqual(0f, map.GetFloat("_Toon"), "맵은 그대로");
            Assert.AreEqual(0f, map.GetFloat("_Edge"));
            Assert.AreSame(body.shader, map.shader, "같은 셰이더 (SRP 배처가 함께 묶는다)");
        }

        [UnityTest]
        public IEnumerator RunningSquintsOnlyOnTheGround()
        {
            CharacterRig rig = Build();
            for (int i = 0; i < 5; i++)
            {
                rig.UpdateMotion(new Vector3(0f, 0f, MovementMath.WalkSpeed * 1.5f), true, Time.deltaTime);
                yield return null;
            }
            Assert.AreEqual(FaceState.Running, rig.Face);
            Assert.IsTrue(Shown("FaceRun"));
        }
    }
}
