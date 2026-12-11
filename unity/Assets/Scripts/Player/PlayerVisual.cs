using UnityEngine;

namespace PartyWorld.Player
{
    /// <summary>
    /// 캐릭터 모습 (Godot CharacterVisual 대신 쓰는 임시 도형 캐릭터). 몸체와 따로 두고 매 렌더 프레임
    /// 직전 틱과 이번 틱 사이 위치로 그려서 60Hz 물리에서도 부드럽게 보인다. 도는 것은 여기서 한 번만 부드럽게 한다.
    /// </summary>
    public class PlayerVisual : MonoBehaviour
    {
        const float TurnRate = 18f;

        public PlayerBody Body;
        /// <summary>서버 보정 직후 모습에만 남겨 두는 오프셋 (빠르게 0으로 줄어든다)</summary>
        public Vector3 SmoothOffset;

        float _yaw;

        public static PlayerVisual Create(PlayerBody body, Color color)
        {
            var root = new GameObject("PlayerVisual");
            var v = root.AddComponent<PlayerVisual>();
            v.Body = body;

            var capsule = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Object.Destroy(capsule.GetComponent<Collider>());
            capsule.transform.SetParent(root.transform, false);
            capsule.transform.localPosition = new Vector3(0f, PlayerBody.CapsuleHeight * 0.5f, 0f);
            capsule.transform.localScale = new Vector3(PlayerBody.CapsuleRadius * 2f, PlayerBody.CapsuleHeight * 0.5f, PlayerBody.CapsuleRadius * 2f);
            capsule.GetComponent<Renderer>().material.color = color;

            // 앞쪽 표시 (눈 대신): 어느 쪽을 보는지 알 수 있게
            var nose = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(nose.GetComponent<Collider>());
            nose.transform.SetParent(root.transform, false);
            nose.transform.localPosition = new Vector3(0f, 1.25f, PlayerBody.CapsuleRadius);
            nose.transform.localScale = new Vector3(0.35f, 0.15f, 0.2f);
            nose.GetComponent<Renderer>().material.color = Color.white;

            v._yaw = body.FacingYaw;
            return v;
        }

        void LateUpdate()
        {
            if (Body == null) return;
            SmoothOffset = Vector3.Lerp(SmoothOffset, Vector3.zero, 1f - Mathf.Exp(-28f * Time.deltaTime));
            if (SmoothOffset.sqrMagnitude < 0.000025f) SmoothOffset = Vector3.zero;
            transform.position = Body.InterpolatedPosition() + SmoothOffset;
            _yaw = Mathf.LerpAngle(_yaw, Body.FacingYaw, 1f - Mathf.Exp(-TurnRate * Time.deltaTime));
            transform.rotation = Quaternion.Euler(0f, _yaw, 0f);
        }
    }
}
