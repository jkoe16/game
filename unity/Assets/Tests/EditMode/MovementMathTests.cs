using NUnit.Framework;
using PartyWorld.Player;
using UnityEngine;

namespace PartyWorld.Tests
{
    /// <summary>Godot 판과 같은 이동 느낌인지 숫자로 확인 (60Hz 틱).</summary>
    public class MovementMathTests
    {
        const float Dt = 1f / 60f;

        static Vector2 Run(Vector2 horiz, Vector2 move, int ticks, bool onFloor = true)
        {
            for (int i = 0; i < ticks; i++)
            {
                horiz = MovementMath.StepHorizontal(horiz, move, onFloor, false, false, Dt);
            }
            return horiz;
        }

        [Test]
        public void ReachesWalkSpeedQuicklyAndNeverExceedsIt()
        {
            Vector2 v = Vector2.zero;
            int ticks = 0;
            while (v.magnitude < MovementMath.WalkSpeed - 0.001f && ticks < 60)
            {
                v = MovementMath.StepHorizontal(v, Vector2.right, true, false, false, Dt);
                ticks++;
            }
            Assert.LessOrEqual(ticks, 7, "6.5 m/s까지 약 0.11초");
            v = Run(v, Vector2.right, 120);
            Assert.AreEqual(MovementMath.WalkSpeed, v.magnitude, 0.0001f);
        }

        [Test]
        public void StopsAlmostInstantlyWhenKeyReleased()
        {
            Vector2 v = new Vector2(MovementMath.WalkSpeed, 0f);
            float dist = 0f;
            int ticks = 0;
            while (v.magnitude > 0f && ticks < 60)
            {
                v = MovementMath.StepHorizontal(v, Vector2.zero, true, false, false, Dt);
                dist += v.magnitude * Dt;
                ticks++;
            }
            Assert.LessOrEqual(ticks, 2, "약 0.025초 만에 멈춤");
            Assert.Less(dist, 0.1f, "멈출 때 미끄러지는 거리 약 0.08m 이하");
        }

        [Test]
        public void DiagonalReleaseDoesNotSlideForever()
        {
            // Godot에서 있었던 버그: 대각선 6.5000001 같은 오차로 키를 떼도 계속 미끄러짐
            Vector2 diag = new Vector2(1f, 1f).normalized;
            Vector2 v = Run(Vector2.zero, diag, 60);
            v = Run(v, Vector2.zero, 3);
            Assert.AreEqual(0f, v.magnitude, 0.0001f);
        }

        [Test]
        public void SharpTurnKeepsMostSpeed()
        {
            Vector2 v = new Vector2(MovementMath.WalkSpeed, 0f);
            v = Run(v, Vector2.up, 6);
            Assert.Greater(v.y, 5.5f, "90° 꺾어도 속도가 푹 꺼지지 않음");
            Assert.Less(Mathf.Abs(v.x), 0.01f, "옆으로 흐르는 속도는 빠르게 없어짐");
        }

        [Test]
        public void BoostEndSlowsBackToWalkSpeed()
        {
            Vector2 v = new Vector2(MovementMath.WalkSpeed * MovementMath.BoostMult, 0f);
            v = Run(v, Vector2.right, 30);
            Assert.AreEqual(MovementMath.WalkSpeed, v.magnitude, 0.06f);
        }

        [Test]
        public void JumpApexIsAboutOnePointNineMeters()
        {
            float air = 0f;
            float vy = MovementMath.StepVertical(0f, true, true, false, ref air, Dt);
            float y = vy * Dt;
            float apex = y;
            for (int i = 0; i < 120 && vy > -1f; i++)
            {
                vy = MovementMath.StepVertical(vy, false, false, false, ref air, Dt);
                y += vy * Dt;
                apex = Mathf.Max(apex, y);
            }
            Assert.AreEqual(1.92f, apex, 0.1f);
        }

        static float JumpApex(float gravityScale)
        {
            float air = 0f;
            float vy = MovementMath.StepVertical(0f, true, true, false, ref air, Dt, gravityScale);
            float y = vy * Dt, apex = y;
            for (int i = 0; i < 400 && vy > -1f; i++)
            {
                vy = MovementMath.StepVertical(vy, false, false, false, ref air, Dt, gravityScale);
                y += vy * Dt;
                apex = Mathf.Max(apex, y);
            }
            return apex;
        }

        [Test]
        public void LowGravityJumpsHigher()
        {
            Assert.Greater(JumpApex(0.45f) / JumpApex(1f), 1.8f, "저중력: 같은 점프로 훨씬 높이");
            Assert.AreEqual(1.92f, JumpApex(1f), 0.1f, "기본 배율은 그대로");
        }

        [Test]
        public void SlipperyFloorKeepsSliding()
        {
            float Slide(float grip)
            {
                var v = new Vector2(MovementMath.WalkSpeed, 0f);
                float d = 0f;
                for (int i = 0; i < 30; i++)
                {
                    v = MovementMath.StepHorizontal(v, Vector2.zero, true, false, false, Dt, grip);
                    d += v.magnitude * Dt;
                }
                return d;
            }
            Assert.Greater(Slide(0.12f), 1f, "미끄러운 바닥: 키를 떼도 0.5초에 1m 넘게 미끄러진다");
            Assert.Less(Slide(1f), 0.1f, "기본 바닥은 바로 선다");
        }

        [Test]
        public void CoyoteJumpOnlyJustAfterLeavingGround()
        {
            float air = 0.05f;
            float vy = MovementMath.StepVertical(0f, false, true, false, ref air, Dt);
            Assert.AreEqual(MovementMath.JumpVelocity, vy, 0.0001f, "땅에서 떨어진 직후에는 점프 가능");

            air = 0.2f;
            vy = MovementMath.StepVertical(0f, false, true, false, ref air, Dt);
            Assert.Less(vy, 0f, "0.1초가 지나면 점프 불가");
        }

        [Test]
        public void NoDoubleJump()
        {
            float air = 0f;
            float vy = MovementMath.StepVertical(0f, true, true, false, ref air, Dt);
            vy = MovementMath.StepVertical(vy, false, true, false, ref air, Dt);
            Assert.Less(vy, MovementMath.JumpVelocity, "공중에서 다시 점프하지 않음");
        }

        [Test]
        public void InputIsQuantizedAndClamped()
        {
            var f = new PlayerInputFrame();
            f.SetMove(new Vector2(1f, 1f));
            Assert.LessOrEqual(f.GetMove().magnitude, 1.0001f);
            f.MoveX = 127;
            f.MoveZ = 127; // 위조된 값
            Assert.LessOrEqual(f.GetMove().magnitude, 1.0001f);
        }
    }
}
