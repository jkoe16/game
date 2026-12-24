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

        static float Signed(float deg) => Mathf.DeltaAngle(0f, deg);

        [UnityTest]
        public IEnumerator HatsStayOnTheHeadWhileMoving()
        {
            for (int hat = 0; hat < CharacterRig.Hats.Length; hat++)
            {
                CharacterRig rig = Build(hat);
                Transform head = FindDeep(_root.transform, "Head");
                Transform pivot = FindDeep(_root.transform, "HatPivot");
                Assert.IsNotNull(pivot, CharacterRig.Hats[hat] + ": HatPivot 없음");
                float maxTilt = 0f;
                for (float t = 0f; t < 1.6f; t += Time.deltaTime)
                {
                    if (t > 1.2f) rig.SetHeadScale(2f);
                    float speed = t < 0.3f ? 20f * t : t < 0.8f ? 6f : 0f;
                    rig.UpdateMotion(new Vector3(0f, 0f, speed), true, Time.deltaTime);
                    yield return null;
                    Vector3 top = head.TransformPoint(new Vector3(0f, 0.38f, 0f));
                    Assert.Less(Vector3.Distance(pivot.position, top), 0.15f * head.lossyScale.y, CharacterRig.Hats[hat] + ": 모자가 머리에서 떨어짐");
                    float tilt = Quaternion.Angle(pivot.localRotation, Quaternion.identity);
                    Assert.LessOrEqual(tilt, 25f, CharacterRig.Hats[hat] + ": 너무 기울어짐");
                    maxTilt = Mathf.Max(maxTilt, tilt);
                }
                Assert.Greater(maxTilt, 3f, CharacterRig.Hats[hat] + ": 모자가 출렁이지 않음");
                Object.Destroy(_root);
                _root = null;
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator BodyLeansIntoAccelerationAndBackOnStops()
        {
            CharacterRig rig = Build();
            Transform body = FindDeep(_root.transform, "Body");
            // 일정 속도로 달릴 때의 몸 각도
            float steady = 0f;
            int n = 0;
            for (float t = 0f; t < 1.5f; t += Time.deltaTime)
            {
                rig.UpdateMotion(new Vector3(0f, 0f, 6f), true, Time.deltaTime);
                yield return null;
                if (t > 1f) { steady += Signed(body.localEulerAngles.x); n++; }
            }
            steady /= Mathf.Max(1, n);
            // 갑자기 멈추면 뒤로 젖혀진다
            float minPitch = 99f;
            for (float t = 0f; t < 0.4f; t += Time.deltaTime)
            {
                rig.UpdateMotion(Vector3.zero, true, Time.deltaTime);
                yield return null;
                minPitch = Mathf.Min(minPitch, Signed(body.localEulerAngles.x));
            }
            Assert.Less(minPitch, -2f, "멈출 때 뒤로");
            // 다시 출발하면 달리던 때보다 더 앞으로
            for (float t = 0f; t < 1f; t += Time.deltaTime) { rig.UpdateMotion(Vector3.zero, true, Time.deltaTime); yield return null; }
            float maxPitch = -99f;
            for (float t = 0f; t < 0.4f; t += Time.deltaTime)
            {
                rig.UpdateMotion(new Vector3(0f, 0f, Mathf.Min(6f, 20f * t)), true, Time.deltaTime);
                yield return null;
                maxPitch = Mathf.Max(maxPitch, Signed(body.localEulerAngles.x));
            }
            Assert.Greater(maxPitch, steady + 3f, "출발할 때 앞으로");
        }

        static float HeadYaw(Transform head) => Mathf.Abs(Signed(head.localEulerAngles.y));

        [UnityTest]
        public IEnumerator IdleFidgetAfterStandingStill()
        {
            CharacterRig rig = Build();
            Transform head = FindDeep(_root.transform, "Head");
            float early = 0f, late = 0f;
            for (float t = 0f; t < 6.5f; t += Time.deltaTime)
            {
                rig.UpdateMotion(Vector3.zero, true, Time.deltaTime);
                yield return null;
                if (t < 3.5f) early = Mathf.Max(early, HeadYaw(head));
                else if (t > 4f) late = Mathf.Max(late, HeadYaw(head));
            }
            Assert.Less(early, 3f, "가만히 선 직후엔 두리번거리지 않는다");
            Assert.Greater(late, 10f, "몇 초 서 있으면 두리번");
        }

        [UnityTest]
        public IEnumerator EmoteStopsFidget()
        {
            CharacterRig rig = Build();
            Transform head = FindDeep(_root.transform, "Head");
            Transform hand = FindDeep(_root.transform, "HandL");
            float yaw = 0f;
            for (float t = 0f; yaw < 10f && t < 7f; t += Time.deltaTime)
            {
                rig.UpdateMotion(Vector3.zero, true, Time.deltaTime);
                yield return null;
                yaw = HeadYaw(head);
            }
            Assert.Greater(yaw, 10f, "두리번 시작");
            float rest = hand.localPosition.y, maxHand = rest;
            rig.PlayEmote("wave");
            for (float t = 0f; t < 1.4f; t += Time.deltaTime)
            {
                rig.UpdateMotion(Vector3.zero, true, Time.deltaTime);
                yield return null;
                maxHand = Mathf.Max(maxHand, hand.localPosition.y);
                if (t > 0.5f) Assert.Less(HeadYaw(head), 3f, "인사하면 두리번은 멈춘다");
            }
            Assert.Greater(maxHand, rest + 0.3f, "손을 흔든다");
        }

        [UnityTest]
        public IEnumerator FlailWhenFallingFast()
        {
            CharacterRig rig = Build();
            Transform head = FindDeep(_root.transform, "Head");
            Transform l = FindDeep(_root.transform, "HandL"), r = FindDeep(_root.transform, "HandR");
            bool slowUp = false, fastUp = false;
            for (float t = 0f; t < 0.6f; t += Time.deltaTime)
            {
                rig.UpdateMotion(new Vector3(0f, -2f, 0f), false, Time.deltaTime);
                yield return null;
                if (t > 0.25f) slowUp |= l.localPosition.y > head.localPosition.y || r.localPosition.y > head.localPosition.y;
            }
            for (float t = 0f; t < 0.6f; t += Time.deltaTime)
            {
                rig.UpdateMotion(new Vector3(0f, -10f, 0f), false, Time.deltaTime);
                yield return null;
                fastUp |= l.localPosition.y > head.localPosition.y && r.localPosition.y > head.localPosition.y;
            }
            Assert.IsFalse(slowUp, "천천히 떨어질 땐 팔이 머리 아래");
            Assert.IsTrue(fastUp, "빨리 떨어지면 두 팔을 머리 위로 허우적");
        }

        [UnityTest]
        public IEnumerator WinnerCheersAndShowsWinFace()
        {
            CharacterRig rig = Build();
            Transform head = FindDeep(_root.transform, "Head");
            Transform l = FindDeep(_root.transform, "HandL"), r = FindDeep(_root.transform, "HandR");
            rig.SetWinning(true);
            bool up = false;
            for (float t = 0f; t < 0.5f; t += Time.deltaTime)
            {
                rig.UpdateMotion(Vector3.zero, true, Time.deltaTime);
                yield return null;
                up |= l.localPosition.y > head.localPosition.y && r.localPosition.y > head.localPosition.y;
            }
            Assert.AreEqual(FaceState.Win, rig.Face);
            Assert.IsTrue(up, "두 손을 머리 위로");
            yield return Wait(2.5f);
            Assert.Greater(l.localPosition.y, head.localPosition.y, "계속 응원한다 (반복)");
            rig.SetWinning(false);
            yield return Wait(0.6f);
            Assert.AreEqual(FaceState.Normal, rig.Face);
            Assert.Less(l.localPosition.y, head.localPosition.y, "응원을 멈춘다");

            rig.OnKnocked();
            rig.SetStunned(true);
            rig.SetWinning(true);
            yield return null;
            Assert.AreEqual(FaceState.Win, rig.Face, "넘어져 있어도 이긴 얼굴");
        }

        // 표정 묶음(눈 깜빡임·찡그림으로 크기가 바뀐다)은 빼고, 얼굴에 붙은 소품만 본다
        static bool UnderFace(Transform t, Transform head)
        {
            for (; t != null && t != head; t = t.parent) if (t.name.StartsWith("Face")) return true;
            return false;
        }

        [UnityTest]
        public IEnumerator FaceMountedPiecesStayOnTheFace()
        {
            // 선글라스처럼 얼굴 앞에 붙는 모자는 모자 출렁임에 휩쓸리지 않는다
            CharacterRig rig = Build(System.Array.IndexOf(CharacterRig.Hats, "shades"));
            Transform head = FindDeep(_root.transform, "Head");
            yield return null;
            var front = new System.Collections.Generic.List<(Transform t, Vector3 p)>();
            foreach (MeshRenderer mr in head.GetComponentsInChildren<MeshRenderer>())
            {
                Vector3 p = head.InverseTransformPoint(mr.transform.position);
                if (p.z > 0.35f && !UnderFace(mr.transform, head)) front.Add((mr.transform, p));
            }
            Assert.Greater(front.Count, 0, "얼굴 앞 부품 (한 메시로 합쳐져 있다)");
            float worst = 0f;
            for (float t = 0f; t < 2f; t += Time.deltaTime)
            {
                bool air = t > 0.6f && t < 1f;
                float speed = t < 0.3f ? 20f * t : t < 0.6f ? 6f : 0f;
                rig.UpdateMotion(new Vector3(0f, air ? -8f : 0f, speed), !air, Time.deltaTime);
                yield return null;
                foreach (var (tr, p) in front)
                    worst = Mathf.Max(worst, Vector3.Distance(head.InverseTransformPoint(tr.position), p));
            }
            Assert.Less(worst, 0.03f, "얼굴 부품이 제자리에서 벗어남");
        }

        [UnityTest]
        public IEnumerator EmoteShowsOverTheCheer()
        {
            CharacterRig rig = Build();
            Transform head = FindDeep(_root.transform, "Head");
            Transform r = FindDeep(_root.transform, "HandR");
            rig.SetWinning(true);
            yield return Wait(0.5f);
            Assert.Greater(r.localPosition.y, head.localPosition.y, "응원 중");
            rig.PlayEmote("wave");
            bool down = false;
            for (float t = 0f; t < 1.2f; t += Time.deltaTime)
            {
                yield return null;
                if (t > 0.3f) down |= r.localPosition.y < head.localPosition.y;
            }
            Assert.IsTrue(down, "이긴 사람의 감정표현도 보인다 (인사는 한 손만)");
            yield return Wait(1f);
            Assert.Greater(r.localPosition.y, head.localPosition.y, "인사가 끝나면 다시 응원");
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
