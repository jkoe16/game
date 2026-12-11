using PartyWorld.CameraRig;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PartyWorld.Player
{
    /// <summary>
    /// 로컬 플레이어 제어 (Godot LocalPlayerController의 오프라인 부분 이식): 입력 수집 → 물리 틱마다 이동.
    /// 서버 예측·보정은 3단계(광장 + 온라인)에서 붙인다.
    /// 키보드: WASD/방향키 이동, Space 점프, Shift 천천히 걷기, E 상호작용. 터치는 TouchControls가 ExternalMove/ExternalJump로 넣는다.
    /// </summary>
    public class LocalPlayerController : MonoBehaviour
    {
        public PlayerBody Body;
        public ThirdPersonCamera Camera;
        /// <summary>이 높이 아래로 떨어지면 스폰 지점으로 되돌린다</summary>
        public float KillHeight = -20f;
        public Vector3 SpawnPoint;

        /// <summary>모바일 가상 조이스틱 입력 (x = 오른쪽, y = 앞). 키보드 입력과 합산.</summary>
        public Vector2 ExternalMove;
        public bool ExternalJump;

        public int Seq { get; private set; }
        public float DistanceMoved { get; private set; }

        int _jumpHold;
        bool _jumpPressed;
        bool _interactPressed;

        void Update()
        {
            // 눌린 순간은 렌더 프레임에서만 알 수 있으니 모아 두었다가 다음 물리 틱에서 쓴다
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.spaceKey.wasPressedThisFrame) _jumpPressed = true;
                if (kb.eKey.wasPressedThisFrame) _interactPressed = true;
            }
        }

        void FixedUpdate()
        {
            if (Body == null) return;
            PlayerInputFrame input = GatherInput();
            Seq++;
            input.Seq = Seq;
            Vector3 before = Body.transform.position;
            Body.Simulate(input, Time.fixedDeltaTime);
            Vector3 after = Body.transform.position;
            DistanceMoved += new Vector2(after.x - before.x, after.z - before.z).magnitude;

            if (after.y < KillHeight) Body.Teleport(SpawnPoint);
        }

        PlayerInputFrame GatherInput()
        {
            var inp = new PlayerInputFrame();
            Vector2 v = ReadKeyboardMove();
            v = Vector2.ClampMagnitude(v + ExternalMove, 1f);
            var kb = Keyboard.current;
            if (kb != null && (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed)) v *= 0.5f;

            // 카메라가 보는 방향 기준으로 돌린다 (앞 = 카메라 앞)
            float yaw = Camera != null ? Camera.YawDegrees : 0f;
            Vector3 world = Quaternion.Euler(0f, yaw, 0f) * new Vector3(v.x, 0f, v.y);
            inp.SetMove(new Vector2(world.x, world.z));

            if (_jumpPressed || ExternalJump) _jumpHold = MovementMath.JumpHoldTicks;
            inp.Jump = _jumpHold > 0;
            _jumpHold = Mathf.Max(_jumpHold - 1, 0);
            if (inp.Jump && Body.Velocity.y > 2f) _jumpHold = 0; // 이미 뛰어올랐으면 남은 유지 입력은 버린다
            inp.Interact = _interactPressed;
            _jumpPressed = false;
            _interactPressed = false;
            ExternalJump = false;
            return inp;
        }

        static Vector2 ReadKeyboardMove()
        {
            var kb = Keyboard.current;
            if (kb == null) return Vector2.zero;
            float x = 0f, y = 0f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) x -= 1f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) x += 1f;
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) y += 1f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) y -= 1f;
            return Vector2.ClampMagnitude(new Vector2(x, y), 1f);
        }
    }
}
