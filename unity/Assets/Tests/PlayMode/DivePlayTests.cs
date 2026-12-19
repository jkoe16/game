using System.Collections;
using NUnit.Framework;
using PartyWorld.Player;
using UnityEngine;
using UnityEngine.TestTools;

namespace PartyWorld.Tests
{
    /// <summary>다이브(앞으로 몸 던지기): 점프 끝에 조금 더 멀리, 대신 배로 엎어져 잠깐 못 움직인다</summary>
    public class DivePlayTests
    {
        const float Dt = 1f / 60f;
        GameObject _floor;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            foreach (var go in Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include)) if (go.transform.parent == null) Object.Destroy(go);
            yield return null;
        }

        PlayerBody MakeBody()
        {
            _floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _floor.transform.position = new Vector3(0f, -0.5f, 0f);
            _floor.transform.localScale = new Vector3(400f, 1f, 400f);
            Physics.SyncTransforms();
            var body = new GameObject("Body").AddComponent<PlayerBody>();
            body.Teleport(new Vector3(0f, 0.2f, 0f));
            Run(body, Input(0f), 20);
            Assert.IsTrue(body.OnFloor, "바닥에 섰다");
            return body;
        }

        static PlayerInputFrame Input(float forward, float side = 0f, bool dive = false, bool jump = false)
        {
            var inp = new PlayerInputFrame { Dive = dive, Jump = jump };
            inp.SetMove(new Vector2(side, forward));
            return inp;
        }

        static void Run(PlayerBody b, PlayerInputFrame inp, int ticks)
        {
            for (int i = 0; i < ticks; i++) b.Simulate(inp, Dt);
        }

        /// <summary>달리다 점프 → (다이브하면 꼭대기에서) → 착지한 곳의 z</summary>
        float JumpLanding(bool diveAtTop)
        {
            PlayerBody b = MakeBody();
            Run(b, Input(1f), 40);
            float start = b.transform.position.z;
            Run(b, Input(1f, jump: true), MovementMath.JumpHoldTicks);
            bool dived = false;
            for (int t = 0; t < 240; t++)
            {
                bool dive = diveAtTop && !dived && b.Velocity.y <= 0f;
                if (dive) dived = true;
                b.Simulate(Input(1f, dive: dive), Dt);
                if (b.OnFloor) break;
            }
            Assert.IsTrue(b.OnFloor, "착지했다");
            Assert.AreEqual(diveAtTop, dived);
            float z = b.transform.position.z - start;
            Object.Destroy(b.gameObject);
            Object.Destroy(_floor);
            return z;
        }

        [Test]
        public void DivingAtTheTopOfAJumpLandsFarther()
        {
            float plain = JumpLanding(false), dive = JumpLanding(true);
            Assert.Greater(dive, plain + 1f, $"점프만 {plain:F2}m, 다이브 {dive:F2}m");
        }

        [Test]
        public void DivingOverAndOverIsSlowerThanRunning()
        {
            PlayerBody run = MakeBody();
            float r0 = run.transform.position.z;
            Run(run, Input(1f), 300);
            float running = run.transform.position.z - r0;
            Object.Destroy(run.gameObject);

            PlayerBody b = new GameObject("Body2").AddComponent<PlayerBody>();
            b.Teleport(new Vector3(5f, 0.2f, 0f));
            Run(b, Input(0f), 20);
            float d0 = b.transform.position.z;
            int dives = 0;
            for (int t = 0; t < 300; t++)
            {
                bool wasDiving = b.DiveTime > 0f;
                b.Simulate(Input(1f, dive: true), Dt);
                if (!wasDiving && b.DiveTime > 0f) dives++;
            }
            float diving = b.transform.position.z - d0;
            Assert.GreaterOrEqual(dives, 3, "계속 누르면 여러 번 던진다");
            Assert.Less(diving, running * 0.85f, $"다이브만 {diving:F1}m, 달리기 {running:F1}m: 다이브 연타가 달리기보다 빠르면 안 된다");
        }

        [Test]
        public void BellyFlopIgnoresSteeringThenRecovers()
        {
            PlayerBody b = MakeBody();
            b.Simulate(Input(1f, dive: true), Dt);
            Assert.Greater(b.DiveTime, 0f, "몸을 던졌다");
            Assert.Greater(new Vector2(b.Velocity.x, b.Velocity.z).magnitude, MovementMath.WalkSpeed, "달리기보다 빠르게 튀어 나간다");
            for (int t = 0; t < 120 && !(b.OnFloor && b.DiveTime < 0f); t++) b.Simulate(Input(1f), Dt);
            Assert.IsTrue(b.OnFloor && b.DiveTime < 0f, "배로 착지해 엎어져 있다");

            Run(b, Input(0f, side: 1f, jump: true), 10);
            Assert.Less(Mathf.Abs(b.Velocity.x), 0.5f, "엎어진 동안은 옆으로 못 간다");
            Assert.IsTrue(b.OnFloor, "엎어진 동안은 점프도 못 한다");

            for (int t = 0; t < 120 && b.DiveTime != 0f; t++) b.Simulate(Input(0f), Dt);
            Assert.AreEqual(0f, b.DiveTime, "곧 일어난다");
            Run(b, Input(0f, side: 1f), 20);
            Assert.Greater(b.Velocity.x, 3f, "일어나면 다시 움직인다");
        }

        [Test]
        public void OnlyOneDivePerFlight()
        {
            PlayerBody b = MakeBody();
            Run(b, Input(0f, jump: true), 3);
            b.Simulate(Input(1f, dive: true), Dt);
            float first = b.DiveTime;
            Vector3 vel = b.Velocity;
            Assert.Greater(first, 0f);
            b.Simulate(Input(1f, dive: true), Dt);
            Assert.Less(b.DiveTime, first, "날아가는 중에 또 눌러도 다시 던지지 않는다");
            Assert.Less(b.Velocity.y, vel.y, "다시 위로 튀지 않는다");
        }

        [Test]
        public void NoShoveLungeWhileLyingFlat()
        {
            PlayerBody b = MakeBody();
            b.Simulate(Input(1f, dive: true), Dt);
            for (int t = 0; t < 120 && !(b.OnFloor && b.DiveTime < 0f); t++) b.Simulate(Input(1f), Dt);
            Assert.IsTrue(b.OnFloor && b.DiveTime < 0f);
            var shove = Input(1f);
            shove.Interact = true;
            b.Simulate(shove, Dt);
            Assert.Less(new Vector2(b.Velocity.x, b.Velocity.z).magnitude, MovementMath.LungeSpeed * 0.5f, "엎어진 채로 밀치기 돌진은 없다");
            Assert.IsFalse(PlayerBody.CanShoveNow(b), "서버도 엎어진 사람의 밀치기를 막는다");
        }

        [Test]
        public void NoDiveWhileStunnedOrFrozen()
        {
            PlayerBody b = MakeBody();
            b.StunTime = 1f;
            b.Simulate(Input(1f, dive: true), Dt);
            Assert.AreEqual(0f, b.DiveTime, "넘어진 동안은 못 던진다");
            b.StunTime = 0f;
            b.Frozen = true;
            b.Simulate(Input(1f, dive: true), Dt);
            Assert.AreEqual(0f, b.DiveTime, "멈춘 동안은 못 던진다");
        }

        [Test]
        public void ServerCorrectionRestoresTheDive()
        {
            PlayerBody b = MakeBody();
            b.SetState(b.transform.position, Vector3.forward * 9f, 0.2f, 0f, 0f, 0f, 0f, false, -1, 0.5f);
            Assert.AreEqual(0.5f, b.DiveTime);
            b.Teleport(Vector3.up);
            Assert.AreEqual(0f, b.DiveTime, "순간이동하면 다이브도 끝");
        }
    }
}
