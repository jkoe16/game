using UnityEngine;

namespace PartyWorld.Player
{
    /// <summary>
    /// 이동 규칙의 순수 계산 부분 (Godot PlayerBody.simulate 이식). 충돌과 상관없는 속도 계산만 담아서
    /// 서버·클라이언트 예측·테스트가 같은 함수를 쓴다. 숫자는 Godot 판과 같다.
    /// </summary>
    public static class MovementMath
    {
        public const float WalkSpeed = 6.5f;
        public const float AccelGround = 60f;
        /// <summary>멈출 때·반대로 돌 때 감속 (높을수록 미끄러지지 않고 딱 선다)</summary>
        public const float DecelGround = 120f;
        /// <summary>키를 뗐을 때 감속 (260이면 걷던 속도에서 약 0.08m, 0.025초 만에 선다)</summary>
        public const float DecelStop = 260f;
        public const float AccelAir = 18f;
        public const float StunFriction = 4f;
        public const float Gravity = 26f;
        public const float MaxFallSpeed = 40f;
        public const float JumpVelocity = 10f;
        public const float CoyoteTime = 0.1f;
        /// <summary>점프 입력 여유: 점프를 누른 뒤 이 틱 수(약 0.12초) 동안 점프 입력을 유지</summary>
        public const int JumpHoldTicks = 7;
        public const float StepHeight = 0.35f;
        public const float BoostMult = 1.6f;
        public const float JumpBoostMult = 1.3f;
        /// <summary>밀치기 돌진: 앞으로 낮게 폴짝 (약 0.2초, 1.6m)</summary>
        public const float LungeSpeed = 9f, LungeHop = 2.8f;
        /// <summary>다이브: 바라보는 쪽으로 튀어 나가는 속도, 땅에서 던질 때 뜨는 속도, 공중에서 던질 때 최소 위 속도</summary>
        public const float DiveSpeed = 10.5f, DiveHop = 4f, DiveAirHop = 3f;
        /// <summary>다이브 최대 비행 시간 (떨어지는 중 끝), 배로 착지한 뒤 못 움직이는 시간, 착지할 때 남는 수평 속도 비율</summary>
        public const float DiveMaxTime = 1.5f, DiveRecover = 0.6f, DiveLandKeep = 0.3f;
        public const float FloorSnapLength = 0.3f;
        public const float FloorMaxAngle = 46f;

        /// <summary>수평 속도 한 틱 계산. horiz/move의 x = 월드 X, y = 월드 Z.</summary>
        public static Vector2 StepHorizontal(Vector2 horiz, Vector2 move, bool onFloor, bool stunned, bool boosted, float delta, float grip = 1f)
        {
            bool moving = move.sqrMagnitude > 0.0001f;
            // 미끄러운 바닥: 가속은 grip 배, 브레이크는 그 절반 (빙판처럼 서기가 더 어렵다)
            float brake = grip < 1f ? grip * 0.5f : 1f;
            float topSpeed = WalkSpeed * (boosted ? BoostMult : 1f);
            // 최고 속도를 넘은 경우(부스트 끝 등)에만 최고 속도까지 감속. 0.05 여유가 없으면 부동소수 오차로
            // 이 분기에 걸려 키를 떼도 계속 미끄러진다. 키를 뗐으면 아래 정지 감속을 쓴다.
            if (horiz.magnitude > topSpeed + 0.05f && !stunned && onFloor && moving)
            {
                return Vector2.ClampMagnitude(horiz, Mathf.Max(topSpeed, horiz.magnitude - DecelGround * brake * delta));
            }
            if (stunned)
            {
                return Vector2.MoveTowards(horiz, move * topSpeed, StunFriction * delta);
            }
            if (onFloor && moving)
            {
                // 입력 방향 성분과 옆 성분을 따로 처리: 옆으로 흐르는 속도는 브레이크처럼 빠르게 없애고
                // 입력 방향으로는 가속 → 90° 꺾을 때도 비스듬히 미끄러지거나 속도가 푹 꺼지지 않는다.
                Vector2 dir = move.normalized;
                float along = Vector2.Dot(horiz, dir);
                Vector2 side = Vector2.MoveTowards(horiz - dir * along, Vector2.zero, DecelGround * brake * delta);
                along = Mathf.MoveTowards(along, move.magnitude * topSpeed, (along >= 0f ? AccelGround * grip : DecelGround * brake) * delta);
                return dir * along + side;
            }
            return Vector2.MoveTowards(horiz, move * topSpeed, (onFloor ? DecelStop * brake : AccelAir) * delta);
        }

        /// <summary>세로 속도와 공중 시간 한 틱 계산 (중력, 코요테 점프).</summary>
        public static float StepVertical(float vy, bool onFloor, bool wantJump, bool jumpBoosted, ref float airTime, float delta, float gravityScale = 1f)
        {
            if (onFloor)
            {
                airTime = 0f;
                if (vy < 0f) vy = 0f;
            }
            else
            {
                airTime += delta;
                vy = Mathf.Max(vy - Gravity * gravityScale * delta, -MaxFallSpeed * gravityScale);
            }
            if (wantJump && airTime <= CoyoteTime)
            {
                vy = JumpVelocity * (jumpBoosted ? JumpBoostMult : 1f);
                airTime = CoyoteTime + 0.001f; // 코요테 구간 소진 → 공중 2단 점프 불가
            }
            return vy;
        }

        /// <summary>바라보는 방향(도). 입력이 거의 없으면 이전 값을 유지.</summary>
        public static float FacingYaw(Vector2 move, float current)
        {
            return move.sqrMagnitude > 0.0004f ? Mathf.Atan2(move.x, move.y) * Mathf.Rad2Deg : current;
        }
    }
}
