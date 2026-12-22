using UnityEngine;

namespace PartyWorld.Player
{
    /// <summary>
    /// 플레이어 물리 몸체 (Godot PlayerBody 이식). Simulate() 한 번 = 입력 하나 = 물리 틱 하나.
    /// 서버와 클라이언트 예측이 같은 코드로 이동을 계산한다. 속도 계산은 MovementMath, 충돌은 CharacterController.
    /// 계단(StepHeight 0.35)은 CharacterController.stepOffset이, 바닥 붙기(0.3)는 SnapToFloor가 맡는다.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class PlayerBody : MonoBehaviour
    {
        public const float CapsuleRadius = 0.45f;
        public const float CapsuleHeight = 1.6f;

        public int PeerId;
        public Vector3 Velocity;
        public float AirTime;
        /// <summary>바라보는 방향(도, +Z가 0)</summary>
        public float FacingYaw;
        public float StunTime;
        public float BoostTime;
        public float JumpBoostTime;
        /// <summary>다이브: 양수 = 몸을 던져 날아가는 중 (남은 최대 시간), 음수 = 배로 착지해 일어나는 중, 0 = 평소</summary>
        public float DiveTime;
        public float ShieldTime;
        /// <summary>카운트다운 등에서 이동 금지</summary>
        public bool Frozen;
        public bool OnFloor { get; private set; }
        /// <summary>서 있는 이동 발판 번호 (-1 = 없음). 스냅샷으로도 맞춘다.</summary>
        public int FloorMover = -1;
        /// <summary>미니게임 월드 (없으면 기본 이동만)</summary>
        public Maps.GameMap World;

        /// <summary>보간용: 직전 틱과 이번 틱의 위치 (모습은 그 사이를 그린다)</summary>
        public Vector3 PreviousPosition { get; private set; }
        public Vector3 CurrentPosition { get; private set; }

        /// <summary>플레이어 레이어 (Ignore Raycast). 플레이어끼리는 부딪히지 않는다 (Godot 판과 같음).</summary>
        public const int PlayerLayer = 2;
        const int WorldMask = ~(1 << PlayerLayer);

        CharacterController _cc;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void SetupLayers()
        {
            Physics.IgnoreLayerCollision(PlayerLayer, PlayerLayer, true);
        }

        void Awake()
        {
            gameObject.layer = PlayerLayer;
            _cc = GetComponent<CharacterController>();
            _cc.radius = CapsuleRadius;
            _cc.height = CapsuleHeight;
            _cc.center = new Vector3(0f, CapsuleHeight * 0.5f, 0f);
            _cc.stepOffset = MovementMath.StepHeight;
            _cc.slopeLimit = MovementMath.FloorMaxAngle;
            _cc.skinWidth = 0.02f;
            _cc.minMoveDistance = 0f;
            PreviousPosition = CurrentPosition = transform.position;
        }

        public void Simulate(PlayerInputFrame input, float delta, int worldTick = 0)
        {
            PreviousPosition = transform.position;
            Vector2 move = input.GetMove();
            // 움직이지 않는 바닥(광장)에 가만히 서 있으면 결과가 매번 같다 → 물리 계산을 건너뛴다 (사람이 많이 모여 있을 때 CPU 절약)
            if (World != null && World.CanSkipIdle && OnFloor && FloorMover < 0 && Velocity == Vector3.zero && move == Vector2.zero
                && !input.Jump && !input.Interact && !input.Dive && DiveTime == 0f && StunTime <= 0f && BoostTime <= 0f && JumpBoostTime <= 0f && ShieldTime <= 0f && !World.OnPad(transform.position))
            {
                CurrentPosition = transform.position;
                return;
            }
            if (World != null) World.PreMove(this, worldTick);

            bool wantJump = input.Jump;
            if (Frozen || StunTime > 0f)
            {
                move = Vector2.zero;
                wantJump = false;
            }
            else if (input.Interact && OnFloor && DiveTime == 0f)
            {
                // 밀치기 돌진. 쿨다운 중인 입력은 부르는 쪽(서버·내 조작)이 미리 지운다
                FacingYaw = MovementMath.FacingYaw(move, FacingYaw);
                Velocity = Quaternion.Euler(0f, FacingYaw, 0f) * Vector3.forward * MovementMath.LungeSpeed + Vector3.up * MovementMath.LungeHop;
                AirTime = MovementMath.CoyoteTime + 0.001f;
                OnFloor = false;
                wantJump = false;
            }
            else if (input.Dive && DiveTime == 0f)
            {
                // 다이브: 바라보는(누르는) 쪽으로 몸을 던진다. 한 번 날면 착지하고 일어날 때까지 다시 못 던진다
                FacingYaw = MovementMath.FacingYaw(move, FacingYaw);
                float up = OnFloor ? MovementMath.DiveHop : Mathf.Max(Velocity.y, MovementMath.DiveAirHop);
                Velocity = Quaternion.Euler(0f, FacingYaw, 0f) * Vector3.forward * MovementMath.DiveSpeed + Vector3.up * up;
                DiveTime = MovementMath.DiveMaxTime;
                AirTime = MovementMath.CoyoteTime + 0.001f;
                OnFloor = false;
            }
            if (DiveTime != 0f)
            {
                move = Vector2.zero; // 날아가는 중·엎어진 중에는 방향을 못 바꾸고 점프도 못 한다
                wantJump = false;
            }
            StunTime = Mathf.Max(StunTime - delta, 0f);
            BoostTime = Mathf.Max(BoostTime - delta, 0f);
            JumpBoostTime = Mathf.Max(JumpBoostTime - delta, 0f);
            ShieldTime = Mathf.Max(ShieldTime - delta, 0f);
            bool onFloor = OnFloor;

            Vector2 horiz = MovementMath.StepHorizontal(new Vector2(Velocity.x, Velocity.z), move, onFloor,
                StunTime > 0f || DiveTime != 0f, BoostTime > 0f, delta, World != null ? World.GroundGrip : 1f);
            float vy = MovementMath.StepVertical(Velocity.y, onFloor, wantJump, JumpBoostTime > 0f, ref AirTime, delta, World != null ? World.GravityScale : 1f);
            FacingYaw = MovementMath.FacingYaw(move, FacingYaw);

            Vector3 start = transform.position;
            // 바닥에 있을 때는 아주 살짝 아래로 눌러야 CharacterController가 바닥 접촉(isGrounded)을 계속 알려 준다.
            float down = (onFloor && vy <= 0f) ? -0.05f : vy * delta;
            CollisionFlags flags = _cc.Move(new Vector3(horiz.x * delta, down, horiz.y * delta));
            bool grounded = (flags & CollisionFlags.Below) != 0;
            if (!grounded && onFloor && vy <= 0f)
            {
                grounded = SnapToFloor();
            }
            if ((flags & CollisionFlags.Above) != 0 && vy > 0f)
            {
                vy = 0f; // 천장에 머리를 박으면 올라가던 속도는 없어진다
            }

            // 벽에 막힌 만큼 수평 속도도 줄인다 (Godot move_and_slide가 속도를 미끄러지는 방향으로 바꾸는 것과 같음).
            // 계단을 올라간 높이는 수평 속도에 넣지 않는다.
            Vector3 moved = transform.position - start;
            Vector2 actual = new Vector2(moved.x, moved.z) / delta;
            if (actual.sqrMagnitude < horiz.sqrMagnitude) horiz = actual;

            Velocity = new Vector3(horiz.x, grounded && vy < 0f ? 0f : vy, horiz.y);
            OnFloor = grounded;
            if (DiveTime > 0f)
            {
                DiveTime = Mathf.Max(DiveTime - delta, 0f);
                if (grounded)
                {
                    // 배로 철퍼덕: 대부분의 속도를 잃고 잠깐 엎어져 있다 (다이브 연타가 달리기보다 빠르지 않게)
                    DiveTime = -MovementMath.DiveRecover;
                    Velocity = new Vector3(Velocity.x * MovementMath.DiveLandKeep, Velocity.y, Velocity.z * MovementMath.DiveLandKeep);
                }
            }
            else if (DiveTime < 0f)
            {
                DiveTime = Mathf.Min(DiveTime + delta, 0f);
            }
            if (World != null) World.PostMove(this, worldTick);
            CurrentPosition = transform.position;
        }

        /// <summary>내리막이나 작은 턱에서 떨어지지 않게 바닥으로 붙인다 (Godot floor_snap_length 0.3).</summary>
        bool SnapToFloor()
        {
            Vector3 bottom = transform.position + Vector3.up * (CapsuleRadius + _cc.skinWidth);
            if (!Physics.SphereCast(bottom, CapsuleRadius, Vector3.down, out RaycastHit hit,
                    MovementMath.FloorSnapLength + _cc.skinWidth, WorldMask, QueryTriggerInteraction.Ignore))
            {
                return false;
            }
            if (Vector3.Angle(hit.normal, Vector3.up) > MovementMath.FloorMaxAngle) return false;
            CollisionFlags f = _cc.Move(Vector3.down * (hit.distance + _cc.skinWidth));
            return (f & CollisionFlags.Below) != 0;
        }

        /// <summary>지금 밀치기를 할 수 있는 몸인지 (넘어짐·멈춤·다이브 중이 아님)</summary>
        public static bool CanShoveNow(PlayerBody b) => b.StunTime <= 0f && !b.Frozen && b.DiveTime == 0f;

        /// <summary>넉백: 서버·클라이언트가 같은 조건에서 호출</summary>
        public bool Knock(Vector3 impulse, float stun)
        {
            if (ShieldTime > 0f && stun > 0f) return false; // 보호막: 넘어지지 않음 (점프 패드 같은 stun 0 은 그대로)
            Velocity = impulse;
            StunTime = Mathf.Max(StunTime, stun);
            AirTime = MovementMath.CoyoteTime + 0.001f;
            OnFloor = false;
            return true;
        }

        /// <summary>상태는 그대로 두고 위치만 옮긴다 (이동 발판에 실려 가기)</summary>
        public void Displace(Vector3 delta)
        {
            if (delta == Vector3.zero) return;
            _cc.enabled = false;
            transform.position += delta;
            _cc.enabled = true;
        }

        /// <summary>점프 패드 등으로 위로 튕겨질 때: 다음 틱을 공중으로 시작</summary>
        public void ForceAirborne() => OnFloor = false;

        public void Teleport(Vector3 pos)
        {
            _cc.enabled = false; // CharacterController는 꺼야 위치를 직접 바꿀 수 있다
            transform.position = pos;
            FloorMover = -1;
            _cc.enabled = true;
            Velocity = Vector3.zero;
            AirTime = 0f;
            StunTime = 0f;
            BoostTime = 0f;
            JumpBoostTime = 0f;
            ShieldTime = 0f;
            DiveTime = 0f;
            OnFloor = false;
            PreviousPosition = CurrentPosition = pos;
        }

        /// <summary>서버 상태로 되돌림 (클라이언트 보정). 위치·속도·타이머·바닥 여부를 한 번에 맞춘다.</summary>
        public void SetState(Vector3 pos, Vector3 vel, float air, float stun, float boost, float jumpBoost, float shield, bool onFloor, int floorMover = -1, float dive = 0f)
        {
            _cc.enabled = false;
            transform.position = pos;
            _cc.enabled = true;
            Velocity = vel;
            AirTime = air;
            StunTime = stun;
            BoostTime = boost;
            JumpBoostTime = jumpBoost;
            ShieldTime = shield;
            DiveTime = dive;
            OnFloor = onFloor;
            FloorMover = floorMover;
            CurrentPosition = pos;
        }

        /// <summary>렌더 프레임에서 그릴 위치 (직전 틱과 이번 틱 사이 보간)</summary>
        public Vector3 InterpolatedPosition()
        {
            float alpha = Mathf.Clamp01((Time.time - Time.fixedTime) / Time.fixedDeltaTime);
            return Vector3.Lerp(PreviousPosition, CurrentPosition, alpha);
        }
    }
}
