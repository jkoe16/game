using UnityEngine;

namespace PartyWorld.Player
{
    /// <summary>
    /// 감쇠 스프링 하나 (값 + 속도). 모자 출렁임, 몸 기울기, 머리 늦게 따라 돌기에 쓴다.
    /// 느린 프레임에서도 터지지 않도록 1/60초보다 긴 프레임은 잘게 나눠 계산한다.
    /// </summary>
    public struct Spring
    {
        public float Value, Velocity;

        const float MaxStep = 1f / 60f;

        public void Step(float target, float stiffness, float damping, float dt)
        {
            if (dt <= 0f) return;
            int n = Mathf.CeilToInt(dt / MaxStep);
            float h = dt / n;
            for (int i = 0; i < n; i++)
            {
                // 반암시적 오일러: 속도 먼저, 그 속도로 위치
                Velocity += ((target - Value) * stiffness - Velocity * damping) * h;
                Value += Velocity * h;
            }
        }
    }

    public static class FollowThrough
    {
        /// <summary>
        /// 가속도(캐릭터 기준, m/s²)에서 몸 기울기(도): x = 앞뒤(앞으로 빨라지면 +, 멈추면 -), y = 좌우(+x 가속이면 -).
        /// 둘 다 ±maxDeg 로 자른다.
        /// </summary>
        public static Vector2 Lean(Vector3 localAccel, float degPerMps2, float maxDeg)
        {
            float pitch = Mathf.Clamp(localAccel.z * degPerMps2, -maxDeg, maxDeg);
            float roll = Mathf.Clamp(-localAccel.x * degPerMps2, -maxDeg, maxDeg);
            return new Vector2(pitch, roll);
        }
    }
}
