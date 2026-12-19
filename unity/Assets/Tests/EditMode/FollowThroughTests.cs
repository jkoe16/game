using NUnit.Framework;
using PartyWorld.Player;
using UnityEngine;

namespace PartyWorld.Tests
{
    /// <summary>모자 출렁임·몸 기울기에 쓰는 스프링과 기울기 계산</summary>
    public class FollowThroughTests
    {
        [Test]
        public void SpringSettlesOnTarget()
        {
            var s = new Spring();
            for (int i = 0; i < 120; i++) s.Step(1f, 120f, 14f, 1f / 60f);
            Assert.AreEqual(1f, s.Value, 0.01f);
        }

        [Test]
        public void SpringOvershootsOnceWhenUnderdamped()
        {
            var s = new Spring();
            float max = 0f;
            for (int i = 0; i < 120; i++)
            {
                s.Step(1f, 120f, 8f, 1f / 60f);
                max = Mathf.Max(max, s.Value);
            }
            Assert.Greater(max, 1.02f, "살짝 넘쳤다가");
            Assert.Less(max, 1.6f, "너무 튀지는 않는다");
        }

        [Test]
        public void SpringStaysStableAtTenFps()
        {
            // 느린 휴대폰(0.1초 프레임)에서도 터지지 않는다
            var s = new Spring();
            for (int i = 0; i < 50; i++) s.Step(1f, 300f, 20f, 0.1f);
            Assert.AreEqual(1f, s.Value, 0.05f);
        }

        [Test]
        public void LeansForwardWhenSpeedingUpAndClamps()
        {
            Vector2 l = FollowThrough.Lean(new Vector3(0f, 0f, 10f), 1.5f, 12f);
            Assert.AreEqual(12f, l.x, 1e-4f, "앞으로 기울되 최대치까지만");
            Assert.AreEqual(0f, l.y, 1e-4f);
            Assert.Less(FollowThrough.Lean(new Vector3(0f, 0f, -2f), 1.5f, 12f).x, 0f, "멈출 땐 뒤로");
        }

        [Test]
        public void RollsAgainstSidewaysAcceleration()
        {
            Assert.Less(FollowThrough.Lean(new Vector3(2f, 0f, 0f), 1.5f, 12f).y, 0f);
        }
    }
}
