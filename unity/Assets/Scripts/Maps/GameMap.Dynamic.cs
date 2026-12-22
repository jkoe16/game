using System.Collections.Generic;
using PartyWorld.Player;
using UnityEngine;

namespace PartyWorld.Maps
{
    /// <summary>발판 충돌체 표시 (몸체가 어느 이동 발판 위에 서 있는지 찾는 데 씀)</summary>
    public class MoverTag : MonoBehaviour
    {
        public int Index;
    }

    /// <summary>
    /// 움직이는 월드 (Godot game_map.gd "동적 월드 API" 이식): 회전 막대, 이동 발판, 패드, 문, 밀어내는 벽, 굴러오는 공,
    /// 사라지는 발판, 아이템 상자 표시. 모두 틱 번호만으로 결정되므로 서버와 클라이언트 예측이 같은 결과를 낸다.
    /// 계산은 Godot 좌표로 그대로 하고(공식을 바꾸지 않기 위해) 경계에서만 G()로 바꾼다.
    /// 공개 함수가 받고 돌려주는 위치·넉백은 Unity 좌표.
    /// </summary>
    public abstract partial class GameMap
    {
        public const float PlayerRadius = 0.45f;
        public const float PlayerHeight = 1.6f;
        /// <summary>가속하는 회전 막대의 최고 각속도 (rad/s)</summary>
        public const float MaxSweepOmega = 2.8f;

        public static readonly Color[] ItemColors =
        {
            new Color(1.0f, 0.75f, 0.25f), new Color(0.45f, 0.95f, 0.6f), new Color(0.55f, 0.75f, 1.0f),
            new Color(1.0f, 0.95f, 0.3f), new Color(1.0f, 0.4f, 0.55f), new Color(0.85f, 0.6f, 1.0f),
        };

        /// <summary>라운드 시작 틱 (가속 장애물·시간 제한 장애물 기준). 서버 모드 상태로 맞춘다. 바뀌면 이번 판 코스 변형도 정해진다</summary>
        public int RoundStartTick
        {
            get => _roundStartTick;
            set
            {
                _roundStartTick = value;
                int v = VariantFor(value, VariantCount);
                if (v == Variant) return;
                Variant = v;
                ApplyVariant(v);
            }
        }
        int _roundStartTick;

        /// <summary>이번 판 코스 변형 (0 = 기본). 판 시작 틱으로 정해서 서버와 화면이 같다</summary>
        public int Variant { get; private set; }

        /// <summary>이 맵의 변형 수 (1 = 변형 없음)</summary>
        public virtual int VariantCount => 1;

        /// <summary>판 시작 틱 → 변형 번호 (0 ~ count-1). 판이 아니면(0 이하) 0</summary>
        public static int VariantFor(int roundStartTick, int count)
        {
            if (roundStartTick <= 0 || count <= 1) return 0;
            uint h = (uint)roundStartTick * 2654435761u; // 이웃한 틱도 고르게 흩어지게
            return (int)((h >> 16) % (uint)count);
        }

        /// <summary>변형 v 로 장애물을 바꾼다 (기본 코스 = 0). 맵이 다시 기본으로 돌아올 수 있어야 한다</summary>
        protected virtual void ApplyVariant(int v) { }

        /// <summary>회전 막대 모두 반대로 돌리기 (true) / 원래대로 (false)</summary>
        protected void SetSweepersReversed(bool reversed)
        {
            foreach (Sweeper s in _sweepers) s.Dir = reversed ? -1f : 1f;
        }

        /// <summary>사라지는 발판의 타이밍을 한 주기의 shift 만큼 민다</summary>
        protected void ShiftBlinkers(float shift)
        {
            foreach (Blinker b in _blinkers) b.Shift = shift;
        }
        /// <summary>아이템 상자 자리 (Unity 좌표)</summary>
        public readonly List<Vector3> ItemSpawns = new List<Vector3>();

        class Sweeper { public Vector3 Center; public float Radius, Y, Omega, Phase, Accel, Half; public float Dir = 1f; public int Arms; public Transform Pivot; }
        class Mover { public Transform Node; public Vector3 A, B; public float Period, Phase; }
        class Pad { public bool Boost; public Vector3 Center, Half; public float Power; }
        class Pusher { public Transform Node; public Vector3 Rest, Size, Dir; public float Travel, Period, Phase, From; }
        class Roller { public Transform Node; public Vector3 A, B; public float R, Period, Phase, From; }
        class Blinker { public GameObject Body; public Collider Col; public Renderer Rend; public Color Color; public Vector3 Pos, Size; public float Period, Phase, On, Shift; public bool Solid = true; }

        readonly List<Sweeper> _sweepers = new List<Sweeper>();
        readonly List<Mover> _movers = new List<Mover>();
        readonly List<Pad> _pads = new List<Pad>();
        readonly List<GameObject> _gates = new List<GameObject>();
        readonly List<Pusher> _pushers = new List<Pusher>();
        readonly List<Roller> _rollers = new List<Roller>();
        readonly List<Blinker> _blinkers = new List<Blinker>();
        readonly List<Transform> _itemNodes = new List<Transform>();

        public bool HasDynamicWorld => _sweepers.Count + _movers.Count + _pads.Count + _pushers.Count + _rollers.Count + _blinkers.Count > 0;

        /// <summary>
        /// 바닥·장애물이 전혀 움직이지 않는 맵 (광장). 이런 맵에서는 가만히 서 있는 사람의 이동 계산을 건너뛴다 (PlayerBody.Simulate)
        /// → 사람이 많이 모여 서 있어도 서버 CPU가 거의 들지 않는다. 서버·클라이언트 모두 같은 규칙이라 예측이 어긋나지 않는다
        /// </summary>
        public virtual bool StaticFloor => false;

        public bool CanSkipIdle => StaticFloor && _sweepers.Count + _movers.Count + _pushers.Count + _rollers.Count + _blinkers.Count == 0;

        /// <summary>패드 위인지 (Unity 좌표). 패드는 움직이지 않으므로, 그 위에 있지 않으면 가만히 선 사람의 계산은 건너뛰어도 된다</summary>
        public bool OnPad(Vector3 pos)
        {
            Vector3 p = G(pos);
            foreach (Pad pad in _pads)
            {
                Vector3 d = p - pad.Center;
                if (Mathf.Abs(d.x) <= pad.Half.x && Mathf.Abs(d.z) <= pad.Half.z && Mathf.Abs(d.y) <= pad.Half.y + 0.3f) return true;
            }
            return false;
        }

        static float PosMod(float a, float b) => a - b * Mathf.Floor(a / b);

        // ================================================================ 만들기 (Godot 좌표)

        /// <summary>회전 막대. arms=2면 양쪽 팔. omega/accel: 도/초, 도/초²</summary>
        public void AddSweeper(Vector3 center, float radius, float barY, float omegaDeg, float phaseDeg = 0f, float accelDeg = 0f,
            int arms = 1, float thickness = 0.4f, Color? color = null, bool hammer = false)
        {
            Color c = color ?? new Color(1.0f, 0.45f, 0.4f);
            var pivot = new GameObject("Sweeper").transform;
            pivot.SetParent(transform, false);
            pivot.localPosition = G(center.x, barY, center.z);
            if (!Headless)
            {
                float length = radius * (arms == 2 ? 2f : 1f);
                float z0 = arms == 2 ? 0f : radius * 0.5f;
                float r = thickness * 0.55f;
                AddPart(pivot, CylinderMesh(r, r, length, 14), c, G(0, 0, z0), GRot(new Vector3(90, 0, 0)));
                int n = Mathf.Max(1, (int)(length / 0.9f));
                Mesh stripe = CylinderMesh(r * 1.06f, r * 1.06f, 0.28f, 14);
                for (int i = 0; i < n; i++)
                {
                    AddPart(pivot, stripe, Color.white, G(0, 0, z0 - length * 0.5f + (i + 0.5f) * length / n), GRot(new Vector3(90, 0, 0)));
                }
                float[] ends = arms == 2 ? new[] { -radius, radius } : new[] { radius };
                foreach (float endZ in ends)
                {
                    if (hammer) AddPart(pivot, CylinderMesh(0.42f, 0.42f, 1.1f, 16), Shade(c, 0.9f), G(0, 0, endZ), Quaternion.identity);
                    else AddSphere(G(0, 0, endZ), r * 1.7f, Color.Lerp(c, Color.white, 0.25f), default, pivot);
                }
                float hubH = barY - center.y + 0.4f;
                AddPart(pivot, CylinderMesh(0.5f, 0.65f, hubH, 18), new Color(0.95f, 0.85f, 0.3f), new Vector3(0, -(barY - center.y) * 0.5f + 0.2f, 0), Quaternion.identity);
                AddSphere(new Vector3(0, 0.35f, 0), 0.62f, new Color(1.0f, 0.6f, 0.7f), default, pivot);
            }
            _sweepers.Add(new Sweeper
            {
                Center = center, Radius = radius, Y = barY, Omega = omegaDeg * Mathf.Deg2Rad, Phase = phaseDeg * Mathf.Deg2Rad,
                Accel = accelDeg * Mathf.Deg2Rad, Arms = arms, Half = thickness * 0.5f, Pivot = pivot,
            });
        }

        void AddPart(Transform parent, Mesh mesh, Color color, Vector3 localPos, Quaternion localRot)
        {
            var go = new GameObject("Part");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            AddVisualMesh(go, mesh, color);
        }

        /// <summary>왕복 이동 발판 (a ↔ b, 코사인 감속). 반환: 발판 번호</summary>
        public int AddMover(Vector3 a, Vector3 b, Vector3 size, float periodSec, float phase = 0f, Color? color = null)
        {
            GameObject go = AddBox(a, size, color ?? new Color(0.55f, 0.75f, 1.0f));
            go.name = "Mover";
            go.AddComponent<MoverTag>().Index = _movers.Count;
            _movers.Add(new Mover { Node = go.transform, A = a, B = b, Period = periodSec * 60f, Phase = phase });
            return _movers.Count - 1;
        }

        /// <summary>부스트(가속) 또는 점프 패드. half: 영역 반크기</summary>
        public void AddPad(string kind, Vector3 center, Vector3 half, float power = 15f)
        {
            bool boost = kind == "boost";
            _pads.Add(new Pad { Boost = boost, Center = center, Half = half, Power = power });
            if (Headless) return;
            Color c = boost ? new Color(1.0f, 0.82f, 0.25f) : new Color(0.35f, 0.95f, 0.6f);
            AddBox(center + new Vector3(0, 0.03f, 0), new Vector3(half.x * 2f + 0.3f, 0.08f, half.z * 2f + 0.3f), new Color(0.98f, 0.96f, 1.0f), default, false);
            AddBox(center + new Vector3(0, 0.05f, 0), new Vector3(half.x * 2f, 0.1f, half.z * 2f), c, default, false);
            AddLabel(center + new Vector3(0, 1.3f, 0), boost ? "부스트" : "점프!", 44, Color.Lerp(c, Color.white, 0.3f));
        }

        public int AddGate(Vector3 pos, Vector3 size, Color? color = null)
        {
            _gates.Add(AddBox(pos, size, color ?? new Color(0.75f, 0.55f, 0.95f)));
            return _gates.Count - 1;
        }

        public int GateCount => _gates.Count;

        public void SetGateOpen(int i, bool open)
        {
            if (i < 0 || i >= _gates.Count) return;
            GameObject g = _gates[i];
            var col = g.GetComponent<Collider>();
            if (col != null) col.enabled = !open;
            var rend = g.GetComponent<Renderer>();
            if (rend != null) rend.enabled = !open;
        }

        /// <summary>시간 제한 장애물: fromSec > 0 이면 라운드 시작 후 fromSec초부터 나타난다</summary>
        public bool HazardActive(float fromSec, int tick)
        {
            if (fromSec <= 0f) return true;
            return RoundStartTick > 0 && tick - RoundStartTick >= (int)(fromSec * 60f);
        }

        /// <summary>밀어내는 벽. rest = 쉬는 위치, dir = 튀어나오는 방향, travel = 거리.
        /// 한 주기: 쉼 → 경고 떨림 → 빠르게 튀어나옴 → 잠깐 멈춤 → 천천히 들어감</summary>
        public void AddPusher(Vector3 rest, Vector3 size, Vector3 dir, float travel, float periodSec, float phase = 0f, float fromSec = 0f, Color? color = null)
        {
            Color c = color ?? new Color(1.0f, 0.5f, 0.35f);
            var node = new GameObject("Pusher").transform;
            node.SetParent(transform, false);
            node.localPosition = G(rest);
            if (!Headless)
            {
                var face = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(face.GetComponent<Collider>());
                face.transform.SetParent(node, false);
                face.transform.localScale = size;
                face.GetComponent<Renderer>().sharedMaterial = Mat(c);
                float depth = Mathf.Abs(dir.x) > 0.5f ? size.x : size.z;
                AddBox(rest - dir * (depth * 0.6f), size + new Vector3(0.3f, 0.3f, 0.3f), Shade(c, 0.55f), default, false);
            }
            _pushers.Add(new Pusher
            {
                Node = node, Rest = rest, Size = size, Dir = dir.normalized, Travel = travel, Period = periodSec * 60f, Phase = phase, From = fromSec,
            });
        }

        /// <summary>0(들어감) ~ 1(다 튀어나옴)</summary>
        static float PusherOut(Pusher s, int tick)
        {
            float u = PosMod(tick / s.Period + s.Phase, 1f);
            if (u < 0.55f) return 0f;
            if (u < 0.62f) return (u - 0.55f) / 0.07f;
            if (u < 0.78f) return 1f;
            return 1f - (u - 0.78f) / 0.22f;
        }

        Vector3 PusherHitG(Pusher s, Vector3 p, int tick)
        {
            if (!HazardActive(s.From, tick)) return Vector3.zero;
            float u = PosMod(tick / s.Period + s.Phase, 1f);
            float o = PusherOut(s, tick);
            if (o <= 0.05f || u >= 0.8f) return Vector3.zero;
            Vector3 c = s.Rest + s.Dir * s.Travel * o;
            Vector3 h = s.Size * 0.5f;
            if (Mathf.Abs(p.x - c.x) > h.x + PlayerRadius || Mathf.Abs(p.z - c.z) > h.z + PlayerRadius) return Vector3.zero;
            if (p.y > c.y + h.y || p.y + PlayerHeight < c.y - h.y) return Vector3.zero;
            return new Vector3(s.Dir.x * 11f, 6.5f, s.Dir.z * 11f);
        }

        /// <summary>굴러오는 공: a → b 로 periodSec 동안 굴러가고 끝나면 a에서 다시 나온다</summary>
        public void AddRoller(Vector3 a, Vector3 b, float radius, float periodSec, float phase = 0f, float fromSec = 0f, Color? color = null)
        {
            var node = new GameObject("Roller").transform;
            node.SetParent(transform, false);
            node.localPosition = G(a);
            if (!Headless)
            {
                AddSphere(Vector3.zero, radius, color ?? new Color(0.95f, 0.35f, 0.55f), default, node);
                AddPart(node, CylinderMesh(radius * 1.02f, radius * 1.02f, radius * 0.45f, 18), Color.white, Vector3.zero, Quaternion.Euler(0, 0, 90));
            }
            _rollers.Add(new Roller { Node = node, A = a, B = b, R = radius, Period = periodSec * 60f, Phase = phase, From = fromSec });
        }

        static Vector3 RollerPosG(Roller s, int tick) => Vector3.Lerp(s.A, s.B, PosMod(tick / s.Period + s.Phase, 1f));

        Vector3 RollerHitG(Roller s, Vector3 p, int tick)
        {
            if (!HazardActive(s.From, tick)) return Vector3.zero;
            Vector3 c = RollerPosG(s, tick);
            if (p.y > c.y + s.R || p.y + PlayerHeight < c.y - s.R) return Vector3.zero;
            var rel = new Vector2(p.x - c.x, p.z - c.z);
            if (rel.magnitude > s.R + PlayerRadius) return Vector3.zero;
            Vector2 roll = new Vector2(s.B.x - s.A.x, s.B.z - s.A.z).normalized;
            Vector2 side = rel - roll * Vector2.Dot(rel, roll);
            Vector2 away = side.magnitude > 0.01f ? (roll + side.normalized * 0.5f).normalized : roll;
            return new Vector3(away.x * 9f, 7.5f, away.y * 9f);
        }

        /// <summary>사라졌다 나타나는 발판: 주기 중 앞쪽 onFrac 동안 단단하고, 사라지기 0.9초 전부터 깜빡인다</summary>
        public void AddBlinker(Vector3 pos, Vector3 size, float periodSec, float phase = 0f, float onFrac = 0.62f, Color? color = null)
        {
            Color c = color ?? new Color(0.6f, 0.9f, 1.0f);
            GameObject body = AddBox(pos, size, c);
            body.name = "Blinker";
            _blinkers.Add(new Blinker
            {
                Body = body, Col = body.GetComponent<Collider>(), Rend = body.GetComponent<Renderer>(), Color = c,
                Pos = pos, Size = size, Period = periodSec * 60f, Phase = phase, On = onFrac,
            });
        }

        static bool BlinkerSolid(Blinker s, int tick) => PosMod(tick / s.Period + s.Phase + s.Shift, 1f) < s.On;

        float SweeperAngle(Sweeper s, int tick)
        {
            if (s.Accel != 0f)
            {
                // 가속하다가 최고 속도에서 멈춘다 → 끝없이 빨라져 피할 수 없게 되는 일 방지
                float t = Mathf.Max(0f, tick - RoundStartTick) / 60f;
                float w0 = s.Omega * s.Dir, acc = s.Accel * s.Dir;
                float cap = MaxSweepOmega * Mathf.Sign(acc);
                float tCap = Mathf.Max(0f, (cap - w0) / acc);
                if (t <= tCap) return s.Phase + w0 * t + 0.5f * acc * t * t;
                return s.Phase + w0 * tCap + 0.5f * acc * tCap * tCap + cap * (t - tCap);
            }
            return s.Phase + s.Omega * s.Dir * tick / 60f;
        }

        Vector3 SweeperHitG(Sweeper s, Vector3 p, int tick)
        {
            if (p.y > s.Y + s.Half || p.y + PlayerHeight < s.Y - s.Half) return Vector3.zero;
            var r = new Vector2(p.x - s.Center.x, p.z - s.Center.z);
            if (r.magnitude > s.Radius + PlayerRadius) return Vector3.zero;
            float bas = SweeperAngle(s, tick);
            for (int k = 0; k < s.Arms; k++)
            {
                float a = bas + Mathf.PI * 2f * k / s.Arms;
                var d = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
                float along = Vector2.Dot(r, d);
                float perp = Mathf.Abs(r.x * d.y - r.y * d.x);
                if (along >= -PlayerRadius && along <= s.Radius && perp <= s.Half + PlayerRadius)
                {
                    Vector2 tangent = new Vector2(Mathf.Cos(a), -Mathf.Sin(a)) * Mathf.Sign(s.Omega != 0f ? s.Omega * s.Dir : 1f);
                    Vector2 away = (d * 0.4f + tangent).normalized;
                    return new Vector3(away.x * 9f, 7f, away.y * 9f);
                }
            }
            return Vector3.zero;
        }

        Vector3 MoverPosG(int i, int tick)
        {
            Mover m = _movers[i];
            float u = 0.5f - 0.5f * Mathf.Cos(Mathf.PI * 2f * (tick / m.Period + m.Phase));
            return Vector3.Lerp(m.A, m.B, u);
        }

        // ================================================================ 틱마다 (서버·클라이언트 공통)

        /// <summary>틱 번호에 맞춰 발판·막대·장애물 위치를 놓는다 (시뮬레이션 직전에 호출)</summary>
        public void UpdateWorld(int tick)
        {
            OnUpdateWorld(tick);
            if (!HasDynamicWorld && _itemNodes.Count == 0) return;
            for (int i = 0; i < _movers.Count; i++) _movers[i].Node.localPosition = G(MoverPosG(i, tick));
            foreach (Sweeper s in _sweepers) s.Pivot.localRotation = GRot(new Vector3(0, SweeperAngle(s, tick) * Mathf.Rad2Deg, 0));
            foreach (Pusher s in _pushers)
            {
                bool act = HazardActive(s.From, tick);
                if (!Headless && s.Node.gameObject.activeSelf != act) s.Node.gameObject.SetActive(act);
                if (!act || Headless) continue;
                float u = PosMod(tick / s.Period + s.Phase, 1f);
                Vector3 shake = u > 0.42f && u < 0.55f ? new Vector3(Mathf.Sin(tick * 2.1f), 0, Mathf.Cos(tick * 1.7f)) * 0.06f : Vector3.zero;
                s.Node.localPosition = G(s.Rest + s.Dir * s.Travel * PusherOut(s, tick) + shake);
            }
            foreach (Roller s in _rollers)
            {
                bool act = HazardActive(s.From, tick);
                if (s.Node.gameObject.activeSelf != act) s.Node.gameObject.SetActive(act);
                if (!act) continue;
                Vector3 c = RollerPosG(s, tick);
                s.Node.localPosition = G(c);
                if (!Headless)
                {
                    Vector3 roll = G(s.B - s.A).normalized;
                    Vector3 axis = Mathf.Abs(roll.y) < 0.9f ? Vector3.Cross(Vector3.up, roll).normalized : Vector3.right;
                    s.Node.localRotation = Quaternion.AngleAxis(Vector3.Distance(s.A, c) / s.R * Mathf.Rad2Deg, axis);
                }
            }
            foreach (Blinker s in _blinkers)
            {
                bool solid = BlinkerSolid(s, tick);
                if (solid != s.Solid)
                {
                    s.Solid = solid;
                    s.Col.enabled = solid;
                }
                if (Headless || s.Rend == null) continue;
                s.Rend.enabled = solid;
                float u = PosMod(tick / s.Period + s.Phase, 1f);
                bool warn = solid && (s.On - u) * s.Period < 54f; // 사라지기 0.9초 전
                s.Rend.sharedMaterial = Mat(warn && (tick / 6) % 2 == 0 ? new Color(1.0f, 0.5f, 0.45f) : s.Color);
            }
            foreach (Transform n in _itemNodes)
            {
                if (n.childCount > 0) n.GetChild(0).localRotation = Quaternion.Euler(23f, tick * 2.3f, 17f);
            }
            // 충돌체를 옮겼으면 이번 이동 계산 전에 물리 세계에 반영
            if (_movers.Count + _blinkers.Count > 0) Physics.SyncTransforms();
        }

        /// <summary>이동 직전: 이동 발판 위에 서 있으면 발판이 움직인 만큼 함께 이동</summary>
        public void PreMove(PlayerBody body, int tick)
        {
            body.Displace(ExtraDisplace(body, tick));
            if (Gusts && !body.Frozen) body.Displace(EventGustAt(tick) / 60f);
            if (body.FloorMover < 0 || body.FloorMover >= _movers.Count) return;
            body.Displace(G(MoverPosG(body.FloorMover, tick) - MoverPosG(body.FloorMover, tick - 1)));
        }

        /// <summary>이동 직후: 발판 탑승 판정, 패드, 장애물 넉백</summary>
        public void PostMove(PlayerBody body, int tick)
        {
            body.FloorMover = -1;
            if (body.OnFloor && _movers.Count > 0)
            {
                Vector3 from = body.transform.position + Vector3.up * (PlayerRadius + 0.05f);
                if (Physics.SphereCast(from, PlayerRadius * 0.9f, Vector3.down, out RaycastHit hit, 0.3f, ~(1 << PlayerBody.PlayerLayer), QueryTriggerInteraction.Ignore))
                {
                    var tag = hit.collider.GetComponent<MoverTag>();
                    if (tag != null && hit.normal.y > 0.6f) body.FloorMover = tag.Index;
                }
            }
            Vector3 p = G(body.transform.position);
            foreach (Pad pad in _pads)
            {
                Vector3 d = p - pad.Center;
                if (Mathf.Abs(d.x) <= pad.Half.x && Mathf.Abs(d.z) <= pad.Half.z && Mathf.Abs(d.y) <= pad.Half.y + 0.3f)
                {
                    if (pad.Boost) body.BoostTime = 1.5f;
                    else if (body.Velocity.y <= 1f)
                    {
                        body.Velocity.y = pad.Power;
                        body.AirTime = MovementMath.CoyoteTime + 0.001f;
                        body.ForceAirborne();
                    }
                }
            }
            if (body.StunTime > 0f) return;
            foreach (Sweeper s in _sweepers)
            {
                Vector3 hit = SweeperHitG(s, p, tick);
                if (hit != Vector3.zero)
                {
                    body.Knock(G(hit), 0.7f);
                    return;
                }
            }
            foreach (Pusher s in _pushers)
            {
                Vector3 hit = PusherHitG(s, p, tick);
                if (hit != Vector3.zero)
                {
                    body.Knock(G(hit), 0.7f);
                    return;
                }
            }
            foreach (Roller s in _rollers)
            {
                Vector3 hit = RollerHitG(s, p, tick);
                if (hit != Vector3.zero)
                {
                    body.Knock(G(hit), 0.8f);
                    return;
                }
            }
        }

        /// <summary>봇용 장애물 힌트: 0 = 그냥 감, 1 = 지금 점프, 2 = 멈춰서 기다림. pos·dir는 Unity 좌표.</summary>
        public int BotHint(Vector3 pos, Vector3 dir, int tick)
        {
            Vector3 p = G(pos);
            Vector3 dg = G(dir);
            foreach (Sweeper s in _sweepers)
            {
                // 곧 막대가 지나갈 자리면 미리 뛴다 (점프 후 약 5틱이면 낮은 막대보다 높다)
                for (int t = 6; t <= 12; t += 2)
                {
                    if (SweeperHitG(s, p + dg * (MovementMath.WalkSpeed * t / 60f), tick + t) != Vector3.zero) return 1;
                }
            }
            foreach (Roller s in _rollers)
            {
                if (!HazardActive(s.From, tick)) continue;
                Vector3 c = RollerPosG(s, tick);
                var rel = new Vector2(c.x - p.x, c.z - p.z);
                if (Mathf.Abs(c.y - p.y) < 2f && rel.magnitude < 3.2f + s.R && Vector2.Dot(rel, new Vector2(dg.x, dg.z)) > -0.3f)
                {
                    float side = Mathf.Abs(rel.x * dg.z - rel.y * dg.x);
                    if (side < s.R + PlayerRadius + 0.3f) return 1;
                }
            }
            foreach (Pusher s in _pushers)
            {
                if (!HazardActive(s.From, tick)) continue;
                Vector3 c = s.Rest + s.Dir * s.Travel;
                Vector3 h = s.Size * 0.5f + new Vector3(PlayerRadius, 0, PlayerRadius);
                bool inside = Mathf.Abs(p.x - c.x) <= h.x && Mathf.Abs(p.z - c.z) <= h.z;
                Vector3 ahead = p + dg * 1.6f;
                bool soon = Mathf.Abs(ahead.x - c.x) <= h.x && Mathf.Abs(ahead.z - c.z) <= h.z;
                if (soon && !inside && Mathf.Abs(p.y - c.y) < 2.5f)
                {
                    float u = PosMod(tick / s.Period + s.Phase, 1f);
                    if (u > 0.3f && u < 0.8f) return 2;
                }
            }
            foreach (Blinker s in _blinkers)
            {
                Vector3 ahead = p + dg * 1.5f;
                Vector3 bs = s.Size * 0.5f;
                bool onIt = Mathf.Abs(p.x - s.Pos.x) <= bs.x && Mathf.Abs(p.z - s.Pos.z) <= bs.z;
                if (onIt || Mathf.Abs(ahead.x - s.Pos.x) > bs.x || Mathf.Abs(ahead.z - s.Pos.z) > bs.z) continue;
                if (!BlinkerSolid(s, tick + 30) || !BlinkerSolid(s, tick)) return 2;
            }
            return 0;
        }

        // ================================================================ 아이템 상자 표시 (클라이언트)

        /// <summary>items: [x, y, z, alive, kind] 목록 (Unity 좌표)</summary>
        public void RenderItems(List<float[]> items)
        {
            if (Headless) return;
            while (_itemNodes.Count < items.Count)
            {
                var root = new GameObject("ItemBox").transform;
                root.SetParent(transform, false);
                var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(box.GetComponent<Collider>());
                box.transform.SetParent(root, false);
                box.transform.localScale = Vector3.one * 0.8f;
                var q = new GameObject("Q");
                q.transform.SetParent(root, false);
                MakeText(q, "?", 0.7f, Color.white);
                q.AddComponent<Billboard>();
                _itemNodes.Add(root);
            }
            for (int i = 0; i < _itemNodes.Count; i++)
            {
                Transform n = _itemNodes[i];
                if (i >= items.Count)
                {
                    n.gameObject.SetActive(false);
                    continue;
                }
                float[] it = items[i];
                n.position = new Vector3(it[0], it[1], it[2]);
                if (it[3] < 0.5f && n.gameObject.activeSelf) Game.Fx.Burst(n.position, new Color(1f, 0.75f, 0.9f), 12);
                n.gameObject.SetActive(it[3] > 0.5f);
                n.GetChild(0).GetComponent<Renderer>().sharedMaterial = Mat(ItemColors[((int)it[4] % ItemColors.Length + ItemColors.Length) % ItemColors.Length]);
            }
        }

        // ================================================================ 모드 연동 (하위 맵에서 재정의)

        /// <summary>출발선 (Unity 좌표)</summary>
        /// <summary>맵 고유 틱 처리 (무너지는 타일, 문 등). 서버·클라이언트가 같은 틱으로 같은 결과</summary>
        protected virtual void OnUpdateWorld(int tick) { }

        /// <summary>클라이언트: 내 몸이 틱 tick 을 한 걸음 간 뒤 (보정 재생 중에는 부르지 않는다). 내 몸이 하는 일을 화면에서 먼저 그릴 때</summary>
        public virtual void OnLocalPlayerStep(int tick, Vector3 pos, Vector3 last) { }

        /// <summary>클라이언트: 내가 방금 밀치기를 했다 (서버 답이 오기 전에 먼저 그릴 때). fwd = 바라보는 쪽</summary>
        public virtual void OnLocalShove(Vector3 from, Vector3 fwd) { }

        /// <summary>클라이언트: 다른 사람을 그리는 시점(틱, 조금 과거)과 그 자리들. 다른 사람과 부딪히는 물체를 같은 시점으로 그릴 때. 음수 = 모름</summary>
        public float RemoteTick = -1f;
        public readonly List<Vector3> RemoteBodies = new List<Vector3>();

        /// <summary>맵 고유 밀림 (바람 등, Unity 좌표, 한 틱 이동량)</summary>
        protected virtual Vector3 ExtraDisplace(PlayerBody body, int tick) => Vector3.zero;

        public int SweeperCount => _sweepers.Count;
        /// <summary>막대 각도 (Godot 공간, 라디안)</summary>
        public float SweeperAngleAt(int i, int tick) => SweeperAngle(_sweepers[i], tick);
        public int SweeperArms(int i) => _sweepers[i].Arms;

        public virtual Vector3 GetStartPoint(int index) => GetSpawnPoint(index);
        /// <summary>출발할 때 바라볼 방향 (Unity 각도). null = 맵 가운데</summary>
        public virtual float? StartYaw => null;

        /// <summary>클라이언트: 서버가 보낸 모드 상태를 화면에 반영 (문 열림, 코인 등)</summary>
        public virtual void ApplyModeState(Dictionary<string, object> state) { }

        /// <summary>봇이 향할 목표 (Unity 좌표). null = 목표 없음</summary>
        public virtual Vector3? GetBotTarget(Vector3 pos, Dictionary<string, object> state, int myId) => null;

        /// <summary>화면 위쪽 안내 한 줄 (부른 색, 팀 점수 등). null = 없음. tick = 지금 서버 틱 추정</summary>
        public virtual string HudLine(int tick) => null;
        public virtual Color HudColor(int tick) => new Color(1f, 0.92f, 0.5f);

        /// <summary>테스트 봇이 지금 밀쳐야 할 것의 자리 (null = 없음)</summary>
        public virtual Vector3? GetBotShoveTarget(Vector3 pos, Dictionary<string, object> state, int tick) => null;
    }
}
