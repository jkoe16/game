using PartyWorld.Player;
using PartyWorld.UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PartyWorld.CameraRig
{
    /// <summary>
    /// 3인칭 카메라 (Godot ThirdPersonCamera 이식): 추적, 마우스/터치 회전, 휠 줌, 벽 충돌 방지,
    /// 점프할 때 세로만 느리게 따라감, 이동 중 조작이 없으면 캐릭터 뒤로 천천히 복귀.
    /// 각도는 Godot과 같은 라디안 값을 쓰고 화면에 놓을 때만 Unity 각도로 바꾼다.
    /// </summary>
    public class ThirdPersonCamera : MonoBehaviour
    {
        const float PivotHeight = 1.3f;
        const float MinDistance = 2.5f;
        const float MaxDistance = 10f;
        /// <summary>Godot 기준 pitch (음수 = 카메라가 위에서 내려다봄)</summary>
        const float PitchMin = -1.25f;
        const float PitchMax = 0.45f;
        const float ProbeRadius = 0.25f;
        const float ProbeMargin = 0.25f;

        public float MouseSensitivity = 0.0028f;
        public float TouchSensitivity = 0.006f;
        public float AutoRecenterDelay = 1.6f;

        public PlayerBody Target;
        public PlayerVisual TargetVisual;
        /// <summary>관전: 내 캐릭터 대신 따라갈 사람 (null = 나)</summary>
        public Transform Watch;
        /// <summary>Unity 각도(도). 0 = +Z를 바라봄. 이동 입력은 이 방향 기준으로 돌린다.</summary>
        public float YawDegrees;
        public float Pitch = -0.32f;
        public float Distance = 6f;
        /// <summary>카메라 충돌 검사에서 뺄 레이어 (플레이어)</summary>
        public LayerMask CollisionMask = ~(1 << 2);

        Camera _camera;
        float _targetDistance = 6f;
        Vector3 _follow;
        float _idleInputTime;
        bool _snapped;

        void Awake()
        {
            _camera = GetComponent<Camera>();
            if (_camera == null) _camera = gameObject.AddComponent<Camera>();
            _camera.fieldOfView = BaseFov;
            _camera.farClipPlane = 400f;
            _camera.nearClipPlane = 0.1f;
            _targetDistance = Distance;
        }

        void Update()
        {
            var mouse = Mouse.current;
            var keyboard = Keyboard.current;
            if (mouse != null && !TouchControls.IsTouchActive)
            {
                if (Cursor.lockState == CursorLockMode.Locked)
                {
                    Vector2 d = mouse.delta.ReadValue();
                    // Godot 마우스 이동량은 아래가 +, Input System은 위가 + 라서 y를 뒤집는다
                    RotateBy(new Vector2(d.x, -d.y), MouseSensitivity);
                }
                float scroll = mouse.scroll.ReadValue().y;
                if (scroll > 0f) Zoom(-0.6f);
                else if (scroll < 0f) Zoom(0.6f);
                // 클릭으로 마우스를 잠그는 것은 Bootstrap.DrawInGame이 한다 (화면 버튼을 누른 클릭은 빼야 하므로)
            }
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        const float BaseFov = 68f;
        float _shake;
        float _lastStun;

        /// <summary>화면 흔들림 (0.1 약함 ~ 0.4 셈). 금방 잦아든다.</summary>
        public void Shake(float amount)
        {
            if (Game.Options.CameraShake) _shake = Mathf.Max(_shake, amount);
        }

        /// <summary>맞으면 흔들리고, 속도 UP 동안은 시야가 넓어져 빠르게 느껴진다</summary>
        void UpdateFeel(float delta)
        {
            if (Target.StunTime > 0.3f && _lastStun <= 0f) Shake(0.5f);
            _lastStun = Target.StunTime;
            _camera.fieldOfView = Mathf.Lerp(_camera.fieldOfView, Target.BoostTime > 0f ? BaseFov + 10f : BaseFov, 1f - Mathf.Exp(-6f * delta));
            if (_shake < 0.005f) return;
            transform.position += transform.rotation * new Vector3(Random.Range(-1f, 1f), Random.Range(-1f, 1f), 0f) * _shake;
            _shake *= Mathf.Exp(-9f * delta);
        }

        void LateUpdate()
        {
            if (Target == null) return;
            float delta = Time.deltaTime;
            Vector3 body = Watch != null ? Watch.position : TargetVisual != null ? TargetVisual.transform.position : Target.InterpolatedPosition();
            Vector3 tp = body + new Vector3(0f, PivotHeight, 0f);
            if (!_snapped || Vector3.Distance(_follow, tp) > 15f)
            {
                _follow = tp;
                _snapped = true;
            }
            // 수평은 캐릭터를 그대로 따라가고 수직만 느리게 따라가 점프할 때 화면이 덜 흔들리게 한다.
            float ky = 1f - Mathf.Exp(-7f * delta);
            _follow.x = tp.x;
            _follow.z = tp.z;
            _follow.y = Mathf.Lerp(_follow.y, tp.y, ky);

            _idleInputTime += delta;
            bool moving = Watch == null && new Vector2(Target.Velocity.x, Target.Velocity.z).magnitude > 1f;
            if (moving && _idleInputTime > AutoRecenterDelay)
            {
                YawDegrees = Mathf.LerpAngle(YawDegrees, Target.FacingYaw, 1f - Mathf.Exp(-1.2f * delta));
            }

            Distance = Mathf.Lerp(Distance, _targetDistance, 1f - Mathf.Exp(-10f * delta));

            Quaternion rot = Quaternion.Euler(-Pitch * Mathf.Rad2Deg, YawDegrees, 0f);
            Vector3 back = rot * Vector3.back;
            float dist = Distance;
            if (Physics.SphereCast(_follow, ProbeRadius, back, out RaycastHit hit, Distance, CollisionMask, QueryTriggerInteraction.Ignore))
            {
                dist = Mathf.Max(hit.distance - ProbeMargin, 0f);
            }
            transform.SetPositionAndRotation(_follow + back * dist, rot);
            UpdateFeel(delta);
        }

        /// <summary>회전. deltaPx는 Godot 방식(오른쪽 +x, 아래 +y) 화면 이동량.</summary>
        public void RotateBy(Vector2 deltaPx, float sensitivity)
        {
            sensitivity *= Game.Options.LookFactor(Game.Options.LookSpeed);
            YawDegrees += deltaPx.x * sensitivity * Mathf.Rad2Deg;
            Pitch = Mathf.Clamp(Pitch - deltaPx.y * sensitivity, PitchMin, PitchMax);
            _idleInputTime = 0f;
        }

        public void Zoom(float step)
        {
            _targetDistance = Mathf.Clamp(_targetDistance + step, MinDistance, MaxDistance);
        }
    }
}
