using System.Collections;
using NUnit.Framework;
using PartyWorld.Player;
using UnityEngine;
using UnityEngine.TestTools;

namespace PartyWorld.Tests
{
    /// <summary>Blender 캐릭터 모델 (tools/blender/make_character.py → Resources/Characters/Malangi.fbx)</summary>
    public class CharacterModelPlayTests
    {
        GameObject _root;

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.Destroy(_root);
        }

        static Bounds MeshBounds(string part)
        {
            Transform t = CharacterPolishPlayTests.FindDeep(Object.FindAnyObjectByType<CharacterRig>().transform, part + "Mesh");
            Assert.IsNotNull(t, part + "Mesh 없음 (Blender 모델을 못 읽고 예전 구 조합을 씀)");
            return t.GetComponent<MeshFilter>().sharedMesh.bounds;
        }

        [UnityTest]
        public IEnumerator ModelIsUsedAndFacesForward()
        {
            Assert.IsNotNull(Resources.Load<GameObject>(CharacterRig.ModelPath), "Malangi.fbx 없음");
            _root = new GameObject("ModelTest");
            CharacterRig.Build(_root.transform, Color.cyan, 0);
            yield return null;

            // 크기: 예전 구 조합과 거의 같아야 얼굴·모자 위치가 맞는다 (단위 m, 리그 좌표)
            Bounds head = MeshBounds("Head");
            Assert.AreEqual(0.92f, head.size.x, 0.08f, "머리 폭");
            Assert.AreEqual(0.42f, head.max.y, 0.04f, "머리 꼭대기 (모자 회전축 높이)");
            Bounds body = MeshBounds("Body");
            Assert.AreEqual(0.84f, body.size.x, 0.1f, "몸 폭");
            Assert.AreEqual(0f, body.center.x, 0.01f, "몸이 가운데");

            // 방향: 배와 엄지·앞코는 앞(+Z)에. Blender 축 변환이 틀리면 뒤나 옆으로 간다
            Bounds belly = MeshBounds("Belly");
            Assert.Greater(belly.center.z, 0.25f, "배가 앞에");
            Assert.Less(belly.size.z, 0.15f, "배는 얇은 패치");
            Assert.Greater(belly.size.y, 0.3f, "배는 세로로 선다 (눕지 않음)");
            Bounds foot = MeshBounds("Foot");
            Assert.Greater(foot.size.z, foot.size.x, "발은 앞뒤로 길다");
            Assert.Greater(foot.size.x, foot.size.y, "발은 납작하다");
            Bounds hand = MeshBounds("Hand");
            Assert.Greater(hand.center.z, 0f, "엄지가 앞으로");
        }

        /// <summary>웹에서는 조각 하나가 그리기 명령 하나라, 사람이 많은 방에서 렉이 되지 않게 조각 수를 지킨다</summary>
        [UnityTest]
        public IEnumerator EveryHatIsDrawnInFewPieces()
        {
            _root = new GameObject("PiecesTest");
            for (int hat = 0; hat < CharacterRig.Hats.Length; hat++)
            {
                CharacterRig rig = CharacterRig.Build(_root.transform, Color.cyan, hat);
                yield return null;
                int shown = 0;
                foreach (MeshRenderer r in rig.GetComponentsInChildren<MeshRenderer>())
                {
                    shown++;
                    Assert.IsNotNull(r.GetComponent<MeshFilter>().sharedMesh, r.name);
                }
                Assert.That(shown, Is.InRange(12, 17), CharacterRig.Hats[hat] + ": 보이는 조각 수");
                Object.Destroy(rig.gameObject);
                yield return null;
            }
        }

        [Test]
        public void ModelStaysInPolygonBudget()
        {
            var prefab = Resources.Load<GameObject>(CharacterRig.ModelPath);
            Assert.IsNotNull(prefab);
            int tris = 0;
            foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                int n = 0;
                for (int s = 0; s < mf.sharedMesh.subMeshCount; s++) n += (int)mf.sharedMesh.GetIndexCount(s) / 3;
                // 손·발은 두 개씩 쓴다
                tris += mf.name == "Hand" || mf.name == "Foot" ? n * 2 : n;
            }
            Assert.That(tris, Is.InRange(3000, 5000), "캐릭터 폴리곤 예산 3~5k tris (GDD §10)");
        }
    }
}
