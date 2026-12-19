using System.Collections;
using NUnit.Framework;
using PartyWorld.Player;
using PartyWorld.Sandbox;
using UnityEngine;
using UnityEngine.TestTools;

namespace PartyWorld.Tests
{
    /// <summary>시험장에서 실제 충돌로 이동을 확인: 착지, 계단, 0.5m 턱, 가파른 경사, 멈춤, 낙하 복귀.</summary>
    public class MovementPlayTests
    {
        MovementSandbox _sandbox;
        PlayerBody Body => _sandbox.Body;
        LocalPlayerController Ctrl => _sandbox.Controller;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _sandbox = new GameObject("MovementSandbox").AddComponent<MovementSandbox>();
            yield return null; // Start: 맵과 플레이어 생성
            Ctrl.Camera.YawDegrees = 0f; // 앞 = +Z
            yield return Ticks(30);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            foreach (var go in Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
            {
                if (go.transform.parent == null) Object.Destroy(go);
            }
            yield return null;
        }

        static IEnumerator Ticks(int n)
        {
            for (int i = 0; i < n; i++) yield return new WaitForFixedUpdate();
        }

        /// <summary>걷는 동안 가장 높이 올라간 높이 (계단·경사로 끝에서 떨어져도 기록이 남게)</summary>
        float _maxY;

        IEnumerator WalkTo(Vector3 start, Vector2 move, int ticks)
        {
            Body.Teleport(start);
            yield return Ticks(10);
            _maxY = Body.transform.position.y;
            Ctrl.ExternalMove = move;
            for (int i = 0; i < ticks; i++)
            {
                yield return new WaitForFixedUpdate();
                _maxY = Mathf.Max(_maxY, Body.transform.position.y);
            }
            Ctrl.ExternalMove = Vector2.zero;
        }

        [UnityTest]
        public IEnumerator LandsOnGround()
        {
            Assert.IsTrue(Body.OnFloor);
            Assert.AreEqual(0f, Body.transform.position.y, 0.05f);
            yield break;
        }

        [UnityTest]
        public IEnumerator WalksUpStairsWithoutJumping()
        {
            yield return WalkTo(new Vector3(8f, 0.1f, 2f), Vector2.up, 120);
            Assert.Greater(_maxY, 2.3f, "0.3m 계단 8칸을 걸어서 올라감");
        }

        [UnityTest]
        public IEnumerator DiveButtonReachesTheBody()
        {
            yield return Ticks(10);
            Ctrl.ExternalMove = Vector2.up;
            Ctrl.ExternalDive = true;
            yield return Ticks(3);
            Assert.Greater(Body.DiveTime, 0f, "다이브 입력이 몸까지 간다");
            Ctrl.ExternalMove = Vector2.zero;
            yield return Ticks(60);
            Assert.LessOrEqual(Body.DiveTime, 0f, "착지했다");
        }

        [UnityTest]
        public IEnumerator HalfMeterLedgeNeedsAJump()
        {
            yield return WalkTo(new Vector3(-8f, 0.1f, 1f), Vector2.up, 60);
            Assert.Less(Body.transform.position.y, 0.1f, "0.5m 턱은 걸어서 못 올라감");
            Ctrl.ExternalMove = Vector2.up;
            Ctrl.ExternalJump = true;
            yield return Ticks(25);
            Ctrl.ExternalMove = Vector2.zero;
            yield return Ticks(35);
            Assert.AreEqual(0.5f, Body.transform.position.y, 0.06f, "점프하면 올라감");
        }

        [UnityTest]
        public IEnumerator SteepRampCannotBeClimbed()
        {
            yield return WalkTo(new Vector3(20f, 0.1f, -6f), Vector2.up, 180);
            Assert.Less(_maxY, 1.5f, "55° 경사는 못 올라감 (한계 46°)");
        }

        [UnityTest]
        public IEnumerator GentleRampCanBeClimbed()
        {
            yield return WalkTo(new Vector3(14f, 0.1f, -6f), Vector2.up, 120);
            Assert.Greater(_maxY, 2.5f, "30° 경사는 올라감");
        }

        [UnityTest]
        public IEnumerator StopsQuicklyOnRelease()
        {
            yield return WalkTo(new Vector3(0f, 0.1f, -20f), Vector2.right, 60);
            Vector3 released = Body.transform.position;
            yield return Ticks(20);
            float slide = Vector3.Distance(released, Body.transform.position);
            Assert.Less(slide, 0.2f, "키를 떼면 바로 멈춤");
            Assert.AreEqual(0f, Body.Velocity.magnitude, 0.01f);
        }

        [UnityTest]
        public IEnumerator FallingOffReturnsToSpawn()
        {
            Body.Teleport(new Vector3(30f, 0.1f, 45f)); // 바닥(±40) 밖
            yield return Ticks(150);
            Assert.Less(Vector3.Distance(Body.transform.position, Vector3.zero), 1f, "떨어지면 스폰 지점으로");
        }
    }
}
