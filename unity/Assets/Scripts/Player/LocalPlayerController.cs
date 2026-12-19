using System;
using System.Collections.Generic;
using PartyWorld.CameraRig;
using PartyWorld.Net;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PartyWorld.Player
{
    /// <summary>
    /// 로컬 플레이어 제어 (Godot LocalPlayerController 이식): 입력 수집 → 즉시 예측 이동 → 서버 전송 → 서버 스냅샷으로 보정.
    ///
    /// 클라이언트 예측: 매 틱 입력을 만들어 바로 Simulate()하고 (seq, 입력, 예측 위치)를 기록한다.
    /// 서버 보정: 스냅샷의 ack(서버가 마지막으로 처리한 seq)와 서버 위치를 같은 seq의 예측 위치와 비교한다.
    ///   오차가 크면 서버 상태로 되돌린 뒤 서버가 아직 처리하지 않은 입력을 다시 시뮬레이션한다.
    /// 키보드: WASD/방향키 이동, Space 점프, Shift 천천히 걷기, E 상호작용. 터치는 TouchControls가 ExternalMove/ExternalJump로 넣는다.
    /// </summary>
    public class LocalPlayerController : MonoBehaviour
    {
        const float CorrectionEpsilon = 0.05f;
        const int MaxHistory = 240;

        struct HistoryItem
        {
            public int Seq;
            public PlayerInputFrame Input;
            public Vector3 Pos;
            public int Wt;
            public float SentAt;
        }

        /// <summary>
        /// 핑 (ms, 없으면 -1): 입력을 보낸 때부터 서버가 그 입력을 처리했다고 알려 준 스냅샷을 받은 때까지.
        /// 스냅샷 간격만큼 조금 크게 나온다. 부드럽게 평균 낸다.
        /// </summary>
        public float PingMs { get; private set; } = -1f;
        float _pendingAt;

        public PlayerBody Body;
        public ThirdPersonCamera Camera;
        public PlayerVisual Visual;
        /// <summary>이 높이 아래로 떨어지면 스폰 지점으로 되돌린다 (오프라인만. 온라인은 서버가 판정)</summary>
        public float KillHeight = -20f;
        public Vector3 SpawnPoint;

        /// <summary>온라인이면 입력 패킷을 이 함수로 보낸다</summary>
        public Action<byte[]> SendPacket;
        public bool Online => SendPacket != null;

        /// <summary>모바일 가상 조이스틱 입력 (x = 오른쪽, y = 앞). 키보드 입력과 합산.</summary>
        public Vector2 ExternalMove;
        public bool ExternalJump;
        public bool ExternalInteract;
        public bool ExternalUse;
        /// <summary>테스트·화면 버튼용 다이브 입력</summary>
        public bool ExternalDive;
        /// <summary>들고 있는 아이템을 쓴 틱과, 지금 쓸 수 있는지</summary>
        public event Action ItemUsed;
        public Func<bool> CanUse;
        bool _usePressed;
        bool _divePressed;
        /// <summary>밀치기를 누른 틱 (모습·소리를 바로 보여 주기용. 결과는 서버가 정한다)</summary>
        public event Action Interacted;
        /// <summary>지금 밀칠 수 있는지 (쿨다운 등). 아니면 누른 것을 무시해 서버와 예측이 어긋나지 않게 한다</summary>
        public Func<bool> CanInteract;
        /// <summary>테스트·부하 확인용 봇: "walker"면 원을 그리며 걷고 가끔 점프</summary>
        public string BotMode = "";

        public int Seq { get; private set; }
        /// <summary>서버 처리 틱 - seq (장애물 예측용). 스냅샷의 AckTick으로 맞춘다.</summary>
        public int TickOffset { get; private set; }
        bool _offsetValid;
        /// <summary>미니게임 월드 (장애물을 예측 계산에 넣는다)</summary>
        public Maps.GameMap Map;
        /// <summary>오프라인 낙하 시 돌아갈 곳을 정하는 함수 (없으면 SpawnPoint)</summary>
        public Func<Vector3> FellHandler;
        /// <summary>"objective" 봇이 향할 목표를 알려 주는 함수 (null = 목표 없음)</summary>
        public Func<Vector3, Vector3?> BotTarget;
        /// <summary>"objective" 봇이 지금 밀쳐야 할 것의 자리 (null = 없음)</summary>
        public Func<Vector3, Vector3?> BotShoveTarget;
        int _botShoveAt;
        int _stuckTicks;
        public float DistanceMoved { get; private set; }

        // 검증/디버그 통계
        public int Corrections { get; private set; }
        public int SmallCorrections { get; private set; }
        public float MaxSmallCorrection { get; private set; }

        readonly List<HistoryItem> _history = new List<HistoryItem>();
        readonly List<PlayerInputFrame> _sendBuffer = new List<PlayerInputFrame>(NetConfig.InputRedundancy);
        bool _hasPending;
        SnapshotEntry _pending;
        int _jumpHold;
        bool _jumpPressed;
        bool _interactPressed;
        float _botTime;

        void Update()
        {
            // 눌린 순간은 렌더 프레임에서만 알 수 있으니 모아 두었다가 다음 물리 틱에서 쓴다
            var kb = Keyboard.current;
            if (kb != null && BotMode == "")
            {
                if (kb.spaceKey.wasPressedThisFrame) _jumpPressed = true;
                if (kb.eKey.wasPressedThisFrame) _interactPressed = true;
                if (kb.qKey.wasPressedThisFrame) _usePressed = true;
                if (kb.fKey.wasPressedThisFrame) _divePressed = true;
            }
        }

        void FixedUpdate()
        {
            if (Body == null) return;
            // 보정은 물리 틱 안에서 (CharacterController 이동은 틱 간격으로 계산해야 맞다)
            if (_hasPending)
            {
                _hasPending = false;
                ReconcileNow(_pending);
            }
            PlayerInputFrame input = GatherInput();
            Seq++;
            input.Seq = Seq;
            int wt = WorldTickFor(Seq);
            if (Map != null) Map.UpdateWorld(wt);
            Vector3 before = Body.transform.position;
            Body.Simulate(input, Time.fixedDeltaTime, wt);
            Vector3 after = Body.transform.position;
            DistanceMoved += new Vector2(after.x - before.x, after.z - before.z).magnitude;
            if (Map != null) Map.OnLocalPlayerStep(wt, after, before);

            if (Online)
            {
                _history.Add(new HistoryItem { Seq = Seq, Input = input, Pos = after, Wt = wt, SentAt = Time.realtimeSinceStartup });
                if (_history.Count > MaxHistory) _history.RemoveAt(0);
                SendInputs();
            }
            else if (after.y < KillHeight)
            {
                Body.Teleport(FellHandler != null ? FellHandler() : SpawnPoint);
            }
        }

        /// <summary>이 입력이 서버에서 처리될 것으로 예상되는 서버 틱 (오프라인은 로컬 틱)</summary>
        public int WorldTickFor(int seq) => Online ? seq + TickOffset : seq;

        void SendInputs()
        {
            int n = Mathf.Min(NetConfig.InputRedundancy, _history.Count);
            _sendBuffer.Clear();
            for (int i = _history.Count - n; i < _history.Count; i++) _sendBuffer.Add(_history[i].Input);
            SendPacket(InputCodec.Encode(_sendBuffer, 0, _sendBuffer.Count));
        }

        /// <summary>서버 스냅샷 중 내 항목: 다음 물리 틱에서 처리하도록 보관 (최신 것만 의미 있음)</summary>
        public void Reconcile(SnapshotEntry e)
        {
            _pending = e;
            _hasPending = true;
            _pendingAt = Time.realtimeSinceStartup;
        }

        void ReconcileNow(SnapshotEntry e)
        {
            int ack = e.Ack;
            if (ack == 0) return;
            // 서버 처리 틱과 seq의 차이로 장애물 예측 틱을 맞춘다 (±2틱 흔들림은 무시해 떨림 방지)
            int sample = e.AckTick - ack;
            if (e.AckTick > 0 && (!_offsetValid || Mathf.Abs(sample - TickOffset) > 2))
            {
                TickOffset = sample;
                _offsetValid = true;
                for (int i = 0; i < _history.Count; i++)
                {
                    HistoryItem hi = _history[i];
                    hi.Wt = WorldTickFor(hi.Seq);
                    _history[i] = hi;
                }
            }
            while (_history.Count > 0 && _history[0].Seq < ack) _history.RemoveAt(0);
            float err = float.PositiveInfinity;
            if (_history.Count > 0 && _history[0].Seq == ack)
            {
                err = Vector3.Distance(_history[0].Pos, e.Pos);
                float ms = (_pendingAt - _history[0].SentAt) * 1000f;
                if (ms >= 0f && ms < 5000f) PingMs = PingMs < 0f ? ms : Mathf.Lerp(PingMs, ms, 0.1f);
                _history.RemoveAt(0);
            }
            if (err <= CorrectionEpsilon) return;

            Corrections++;
            if (err <= 3f)
            {
                SmallCorrections++;
                MaxSmallCorrection = Mathf.Max(MaxSmallCorrection, err);
            }
            Vector3 shownBefore = Body.transform.position;
            Body.SetState(e.Pos, e.Vel, e.Air, e.Stun, e.Boost, e.JumpBoost, e.Shield, (e.Flags & SnapshotEntry.FlagGrounded) != 0, e.Mover, e.Dive);
            float dt = Time.fixedDeltaTime;
            for (int i = 0; i < _history.Count; i++)
            {
                HistoryItem h = _history[i];
                if (Map != null) Map.UpdateWorld(h.Wt);
                Body.Simulate(h.Input, dt, h.Wt);
                h.Pos = Body.transform.position;
                _history[i] = h;
            }
            if (Map != null) Map.UpdateWorld(WorldTickFor(Seq)); // 장애물을 지금 틱 위치로 되돌림
            if (Visual != null && err <= 2f)
            {
                // 작은 보정은 순간이동처럼 튀지 않게: 모습만 이전 자리에서 짧게 따라오게 한다
                Visual.SmoothOffset += shownBefore - Body.transform.position;
                if (Visual.SmoothOffset.magnitude > 1.5f) Visual.SmoothOffset = Vector3.zero;
            }
        }

        PlayerInputFrame GatherInput()
        {
            var inp = new PlayerInputFrame();
            if (BotMode == "objective") return ObjectiveInput();
            if (BotMode == "idle") return inp; // 가만히 서 있는 봇 (부하 테스트: 광장에서 구경만 하는 사람)
            if (BotMode != "")
            {
                _botTime += Time.fixedDeltaTime;
                inp.SetMove(new Vector2(Mathf.Cos(_botTime * 0.7f), Mathf.Sin(_botTime * 0.7f)));
                inp.Jump = Seq % 90 == 45;
                inp.Interact = ExternalInteract;
                ExternalInteract = false;
                inp.Use = ExternalUse;
                ExternalUse = false;
                return inp;
            }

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
            inp.Interact = (_interactPressed || ExternalInteract) && (CanInteract == null || CanInteract());
            if (inp.Interact) Interacted?.Invoke();
            inp.Dive = _divePressed || ExternalDive;
            _divePressed = ExternalDive = false;
            inp.Use = (_usePressed || ExternalUse) && (CanUse == null || CanUse());
            if (inp.Use) ItemUsed?.Invoke();
            _usePressed = ExternalUse = false;
            _jumpPressed = false;
            _interactPressed = false;
            ExternalInteract = false;
            ExternalJump = false;
            return inp;
        }

        /// <summary>테스트 봇: 맵이 알려주는 목표(체크포인트·발판·코인)로 이동. 막히면 점프, 장애물은 힌트대로 피함.</summary>
        PlayerInputFrame ObjectiveInput()
        {
            var inp = new PlayerInputFrame();
            Vector3 pos = Body.transform.position;
            Vector3? t = BotTarget?.Invoke(pos);
            if (t == null) return inp;
            Vector3 target = t.Value;
            var to = new Vector2(target.x - pos.x, target.z - pos.z);
            if (to.magnitude > 0.6f) inp.SetMove(to.normalized);
            float hs = new Vector2(Body.Velocity.x, Body.Velocity.z).magnitude;
            _stuckTicks = to.magnitude > 0.6f && hs < 1.5f && Body.StunTime <= 0f ? _stuckTicks + 1 : 0;
            bool near = to.magnitude < 1.5f;
            inp.Jump = _stuckTicks > 8 || target.y - pos.y > 0.8f || (Seq % 40 == 0 && !near);
            if (Map != null)
            {
                // 목표에 서서 기다리는 중(협동 발판)에도 장애물은 피한다
                Vector3 dir = to.magnitude > 0.6f ? new Vector3(to.x, 0f, to.y).normalized : Vector3.zero;
                int hint = Map.BotHint(pos, dir, WorldTickFor(Seq + 1));
                if (hint == 1) inp.Jump = true;
                else if (hint == 2)
                {
                    inp.SetMove(Vector2.zero);
                    inp.Jump = false;
                    _stuckTicks = 0;
                }
            }
            Vector3? foe = Seq >= _botShoveAt && Body.StunTime <= 0f ? BotShoveTarget?.Invoke(pos) : null;
            if (foe != null)
            {
                // 그쪽으로 몸을 돌리며 민다
                inp.SetMove(new Vector2(foe.Value.x - pos.x, foe.Value.z - pos.z).normalized);
                inp.Interact = true;
                _botShoveAt = Seq + Modes.GameMode.ShoveCooldownTicks + 15;
            }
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
