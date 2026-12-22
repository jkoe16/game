using System.Collections.Generic;
using PartyWorld.Auth;
using UnityEngine;

namespace PartyWorld.Maps
{
    /// <summary>
    /// 팀 공놀이 "푹신 경기장": 20×30 잔디 + 낮은 쿠션 벽 + 양 끝 골대. 공은 모드(TeamBallMode)가 움직이고,
    /// 화면에서는 서버가 보낸 구간 [x, z, vx, vz, 틱, 다시 굴러가는 틱]을 같은 마찰 공식으로 이어 그린다. 좌표는 Unity 좌표 (z = 골대 방향).
    /// </summary>
    public class BallFieldMap : GameMap
    {
        public const float HalfWidth = 10f, HalfLength = 15f, GoalHalf = 3.2f;
        /// <summary>틱마다 공 속도에 곱하는 값 (초당 약 0.55배)</summary>
        public static readonly float FrictionPerTick = Mathf.Exp(-0.6f / 60f);
        public static readonly string[] TeamNames = { "빨강", "파랑" };
        public static readonly Color[] TeamColors = { new Color(1f, 0.42f, 0.45f), new Color(0.4f, 0.62f, 1f) };
        static readonly Color Grass = new Color(0.5f, 0.85f, 0.5f), Cushion = new Color(1f, 0.95f, 0.88f);

        Transform _ball;
        TextMesh _board;
        float[] _seg = new float[6];
        int _score0, _score1;
        int _lastTick;

        public override void Build()
        {
            MapId = "ball_field";
            DisplayName = "푹신 경기장";
            KillHeight = -12f;
            SkyColor = new Color(0.5f, 0.78f, 1f);

            // 바닥 (골대 안쪽까지) — Godot 좌표로 만들지만 경기장이 앞뒤로 대칭이라 z 부호는 상관없다
            AddBox(new Vector3(0, -0.5f, 0), new Vector3(HalfWidth * 2f + 1f, 1f, HalfLength * 2f + 6f), Grass);
            // 옆 벽
            foreach (float s in new[] { -1f, 1f })
            {
                AddBox(new Vector3(s * (HalfWidth + 0.4f), 0.6f, 0), new Vector3(0.8f, 1.2f, HalfLength * 2f + 0.8f), Cushion);
                AddBox(new Vector3(s * (HalfWidth + 0.4f), 2.2f, 0), new Vector3(0.8f, 2f, HalfLength * 2f + 0.8f), Color.white, default, true, false);
                // 끝 벽 (골대 입구만 비움)
                float sideLen = HalfWidth - GoalHalf;
                foreach (float e in new[] { -1f, 1f })
                {
                    var p = new Vector3(e * (GoalHalf + sideLen * 0.5f), 0.6f, s * (HalfLength + 0.4f));
                    AddBox(p, new Vector3(sideLen, 1.2f, 0.8f), Cushion);
                    AddBox(p + new Vector3(0, 1.6f, 0), new Vector3(sideLen, 2f, 0.8f), Color.white, default, true, false);
                }
                // 골대: 옆·뒤 그물과 기둥·가로대
                AddBox(new Vector3(0, 1.2f, s * (HalfLength + 3f)), new Vector3(GoalHalf * 2f + 0.8f, 2.4f, 0.4f), new Color(1f, 1f, 1f, 0.35f));
                foreach (float e in new[] { -1f, 1f })
                {
                    AddBox(new Vector3(e * (GoalHalf + 0.2f), 1.2f, s * (HalfLength + 1.5f)), new Vector3(0.4f, 2.4f, 3f), new Color(1f, 1f, 1f, 0.35f));
                }
                Color team = TeamColors[s < 0 ? 1 : 0]; // Godot -z = Unity +z = 파랑 골대 (빨강이 공격)
                if (!Headless)
                {
                    foreach (float e in new[] { -1f, 1f }) AddCone(new Vector3(e * GoalHalf, 1.3f, s * HalfLength), 0.18f, 0.18f, 2.6f, team, 12);
                    AddBox(new Vector3(0, 2.6f, s * HalfLength), new Vector3(GoalHalf * 2f + 0.4f, 0.3f, 0.3f), team, default, false);
                }
            }
            for (int i = 0; i < 8; i++) SpawnPoints.Add(StartSpot(i));
            Decorate();
            if (!Headless) BuildBall();
        }

        /// <summary>i 번째 출발 자리 (Unity): 짝수 = 빨강(-z 쪽), 홀수 = 파랑(+z 쪽)</summary>
        static Vector3 StartSpot(int i)
        {
            int team = i % 2, slot = i / 2;
            float[] xs = { 0f, -4f, 4f, -7f };
            float[] zs = { 6f, 4f, 4f, 8f };
            return new Vector3(xs[slot % 4], 0.5f, (team == 0 ? -1f : 1f) * zs[slot % 4]);
        }

        public override Vector3 GetStartPoint(int index) => StartSpot(((index % 8) + 8) % 8);

        /// <summary>한 구간을 이만큼 넘게 따라가지 않는다 (가장 센 공도 그 전에 멈춘다)</summary>
        const int MaxSimTicks = 1500;

        /// <summary>
        /// 구간 [x, z, vx, vz, t0, resume] 으로 틱 tick 의 공 위치 (Unity, 바닥 높이). tick 은 소수도 된다 (틱 사이 보간).
        /// 서버와 같은 한 틱 함수(TeamBallMode.StepBall)를 되풀이하므로 벽·그물 튕김도 서버와 같다. 골이면 골대 안에서 멈춘다.
        /// </summary>
        public static Vector2 BallAt(float[] seg, float tick)
        {
            var p = new Vector2(seg[0], seg[1]);
            var v = new Vector2(seg[2], seg[3]);
            // 서버는 t0 다음 틱부터, 다시 굴러가는 틱(resume)이 있으면 그 틱부터 한 걸음씩 간다
            float n = tick - Mathf.Max(seg[4], seg[5] - 1f);
            if (n <= 0f || v == Vector2.zero) return p;
            int whole = Mathf.Min((int)n, MaxSimTicks);
            for (int i = 0; i < whole; i++)
            {
                if (Modes.TeamBallMode.StepBall(ref p, ref v) == Modes.TeamBallMode.StepGoal || v == Vector2.zero) return p;
            }
            float frac = whole < MaxSimTicks ? n - whole : 0f;
            if (frac > 0f)
            {
                Vector2 q = p, w = v;
                if (Modes.TeamBallMode.StepBall(ref q, ref w) != Modes.TeamBallMode.StepGoal) p = Vector2.Lerp(p, q, frac);
            }
            return p;
        }

        /// <summary>구간 seg 가 틱 tick 에 있는 공 위치와 속도 (정수 틱)</summary>
        static void BallStateAt(float[] seg, int tick, out Vector2 p, out Vector2 v)
        {
            p = new Vector2(seg[0], seg[1]);
            v = new Vector2(seg[2], seg[3]);
            int n = Mathf.Min(tick - (int)Mathf.Max(seg[4], seg[5] - 1f), MaxSimTicks);
            for (int i = 0; i < n && v != Vector2.zero; i++)
            {
                if (Modes.TeamBallMode.StepBall(ref p, ref v) == Modes.TeamBallMode.StepGoal) return;
            }
        }

        /// <summary>
        /// 내 몸 예측: 틱 tick 에 내 몸(p, 지난 틱 last)이 구간 seg 의 공을 밀면 seg 를 서버가 보낼 것과 같은 새 구간으로 바꾸고 true.
        /// 서버의 TeamBallMode.Touches 와 같은 함수·같은 순서(공이 한 걸음 간 뒤 몸 검사)를 쓴다.
        /// </summary>
        public static bool PredictBodyTouch(ref float[] seg, int tick, Vector3 p, Vector3 last)
        {
            if (tick < seg[5]) return false;
            BallStateAt(seg, tick, out Vector2 bp, out Vector2 bv);
            if (!Modes.TeamBallMode.BodyTouch(bp, bv, p, last, out Vector2 np, out Vector2 nv)) return false;
            seg = new[] { np.x, np.y, nv.x, nv.y, tick, seg[5] };
            return true;
        }

        /// <summary>내 몸이 민 공 (서버 답이 오기 전까지 이걸 그린다). null = 서버 구간을 그린다</summary>
        float[] _local;
        /// <summary>그리는 구간이 바뀐 횟수 (바뀌면 그 자리 차이를 부드럽게 줄인다)</summary>
        int _segVersion, _shownVersion = -1;
        Vector3 _offset;
        /// <summary>서버 답이 이만큼 늦으면 내 예측을 버린다 (서버가 다르게 본 것)</summary>
        const int LocalTimeoutTicks = 40;
        /// <summary>입력이 몰려 도착하면 서버는 내 예측보다 몇 틱 이르게 민다. 이만큼 이른 소식도 내 밀기의 답으로 본다</summary>
        const int LocalMatchTicks = 6;

        /// <summary>최근 서버 구간들 (오래된 것부터). 다른 사람을 그리는 과거 시점의 공을 찾을 때</summary>
        readonly List<float[]> _past = new List<float[]>();
        /// <summary>0 = 공을 내 몸과 같은 시점(지금)으로, 1 = 다른 사람과 같은 시점(조금 과거)으로 그린다</summary>
        float _lag;
        const float NearBall = 4f;

        /// <summary>구간 목록에서 틱 tick 에 굴러가던 구간 (모두 나중이면 가장 오래된 것)</summary>
        public static float[] SegAt(List<float[]> segs, float tick)
        {
            for (int i = segs.Count - 1; i > 0; i--)
            {
                if (segs[i][4] <= tick) return segs[i];
            }
            return segs[0];
        }

        /// <summary>
        /// 공을 어느 시점으로 그릴지: 내가 더 가까우면 지금(0), 다른 사람이 더 가까우면 그 사람을 그리는 시점(1).
        /// 그래야 공이 발에 닿는 순간에 튄다. 아무도 가깝지 않으면 now 그대로.
        /// </summary>
        public static float LagGoal(Vector2 ball, Vector3 me, List<Vector3> others, float now)
        {
            float mine = Vector2.Distance(ball, new Vector2(me.x, me.z)), near = float.MaxValue;
            foreach (Vector3 o in others) near = Mathf.Min(near, Vector2.Distance(ball, new Vector2(o.x, o.z)));
            if (Mathf.Min(mine, near) > NearBall) return now;
            return mine <= near ? 0f : 1f;
        }

        Vector3 _me;

        public override void OnLocalShove(Vector3 from, Vector3 fwd)
        {
            if (_ball == null || _lastTick < ActiveSeg[5]) return;
            BallStateAt(ActiveSeg, _lastTick, out Vector2 p, out _);
            if (!Modes.TeamBallMode.Kick(p, from, fwd, out Vector2 v)) return;
            _local = new[] { p.x, p.y, v.x, v.y, _lastTick, ActiveSeg[5] };
            _segVersion++;
        }

        float[] ActiveSeg => _local ?? _seg;

        protected override void OnUpdateWorld(int tick) => _lastTick = tick;

        public override void OnLocalPlayerStep(int tick, Vector3 pos, Vector3 last)
        {
            if (_ball == null) return;
            _me = pos;
            float[] seg = ActiveSeg;
            if (!PredictBodyTouch(ref seg, tick, pos, last)) return;
            _local = seg;
            _segVersion++;
        }

        void LateUpdate()
        {
            if (_ball == null) return;
            if (_local != null && _lastTick - _local[4] > LocalTimeoutTicks)
            {
                _local = null;
                _segVersion++;
            }
            // 내 몸과 같은 때를 그린다: 직전 틱과 이번 틱 사이 (PlayerBody.InterpolatedPosition)
            float alpha = Mathf.Clamp01((Time.time - Time.fixedTime) / Time.fixedDeltaTime);
            float now = _lastTick - 1 + alpha;
            Vector2 p = BallAt(ActiveSeg, now);
            float goal = _local != null || RemoteTick < 0f ? 0f : LagGoal(p, _me, RemoteBodies, _lag);
            _lag = Mathf.MoveTowards(_lag, goal, (_local != null ? 12f : 4f) * Time.deltaTime);
            if (_lag > 0f && RemoteTick >= 0f && RemoteTick < now)
            {
                float tick = Mathf.Lerp(now, RemoteTick, _lag);
                float[] seg = _local != null && tick >= _local[4] ? _local : _past.Count > 0 ? SegAt(_past, tick) : _seg;
                p = BallAt(seg, tick);
            }
            Vector3 target = new Vector3(p.x, Modes.TeamBallMode.BallRadius, p.y);
            Vector3 old = _ball.position;
            if (_shownVersion != _segVersion)
            {
                // 구간이 바뀐 순간의 차이만 짧게 줄인다 (굴러가는 동안은 지연 없이 그대로 따라간다)
                _offset = _shownVersion < 0 ? Vector3.zero : old - target;
                if (_offset.magnitude > 3f) _offset = Vector3.zero; // 골 뒤 가운데로 등: 바로
                _shownVersion = _segVersion;
            }
            _offset *= Mathf.Exp(-12f * Time.deltaTime);
            _ball.position = target + _offset;
            Vector3 moved = _ball.position - old;
            moved.y = 0f;
            if (moved.sqrMagnitude > 0.000001f)
            {
                Vector3 axis = Vector3.Cross(Vector3.up, moved.normalized);
                _ball.Rotate(axis, moved.magnitude / Modes.TeamBallMode.BallRadius * Mathf.Rad2Deg, Space.World);
            }
        }

        public override void ApplyModeState(Dictionary<string, object> state)
        {
            Dictionary<string, object> extra = MiniJson.Obj(state, "extra");
            if (extra == null) return;
            if (extra.TryGetValue("ball", out object b) && b is List<object> a && a.Count >= 6)
            {
                bool changed = false;
                for (int i = 0; i < 6; i++)
                {
                    float x = System.Convert.ToSingle(a[i]);
                    if (_seg[i] != x) changed = true;
                    _seg[i] = x;
                }
                // 서버가 내 예측 틱 이후의 공을 알려 주면 (내 밀기도 들어 있다) 서버 쪽을 그린다
                if (changed)
                {
                    if (_past.Count > 0 && _seg[4] < _past[_past.Count - 1][4]) _past.Clear(); // 새 판
                    _past.Add((float[])_seg.Clone());
                    if (_past.Count > 24) _past.RemoveAt(0);
                }
                if (_local != null && changed && _seg[4] >= _local[4] - LocalMatchTicks)
                {
                    _local = null;
                    changed = true;
                }
                if (changed && _local == null) _segVersion++;
            }
            if (extra.TryGetValue("score", out object s) && s is List<object> sc && sc.Count >= 2)
            {
                _score0 = System.Convert.ToInt32(sc[0]);
                _score1 = System.Convert.ToInt32(sc[1]);
                if (_board != null) _board.text = $"빨강 {_score0} : {_score1} 파랑";
            }
        }

        public override string HudLine(int tick) => $"빨강 {_score0} : {_score1} 파랑";

        public override Vector3? GetBotTarget(Vector3 pos, Dictionary<string, object> state, int myId) => Vector3.zero;

        void BuildBall()
        {
            _ball = new GameObject("Ball").transform;
            _ball.SetParent(transform, false);
            _ball.position = new Vector3(0, Modes.TeamBallMode.BallRadius, 0);
            float r = Modes.TeamBallMode.BallRadius;
            AddSphere(Vector3.zero, r, new Color(1f, 0.97f, 0.9f), default, _ball);
            AddSphere(Vector3.zero, r * 1.01f, new Color(1f, 0.55f, 0.7f), new Vector3(1f, 0.28f, 1f), _ball);
            AddSphere(Vector3.zero, r * 1.01f, new Color(0.5f, 0.7f, 1f), new Vector3(0.28f, 1f, 1f), _ball);
        }

        void Decorate()
        {
            if (Headless) return;
            AddBox(new Vector3(0, 0.01f, 0), new Vector3(HalfWidth * 2f, 0.02f, 0.25f), Color.white, default, false);
            AddCone(new Vector3(0, 0.015f, 0), 3f, 3f, 0.02f, Color.white, 40);
            AddCone(new Vector3(0, 0.02f, 0), 2.75f, 2.75f, 0.02f, Grass, 40);
            for (int k = -2; k <= 2; k++) AddBox(new Vector3(0, 0.005f, k * 6f), new Vector3(HalfWidth * 2f, 0.01f, 3f), new Color(0.56f, 0.89f, 0.55f), default, false);
            foreach (float s in new[] { -1f, 1f })
            {
                Color team = TeamColors[s < 0 ? 1 : 0]; // Godot -z = Unity +z = 파랑 골대 (빨강이 공격)
                AddBox(new Vector3(0, 0.012f, s * (HalfLength - 2.5f)), new Vector3(GoalHalf * 2f + 4f, 0.02f, 0.2f), team, default, false);
                // 관중석: 동글동글 관중
                for (int i = 0; i < 9; i++)
                {
                    var p = new Vector3(s * (HalfWidth + 4f), 1f + (i % 2) * 0.6f, -12f + i * 3f);
                    AddSphere(p, 0.6f, Color.HSVToRGB((i * 0.13f + (s > 0 ? 0.5f : 0f)) % 1f, 0.45f, 1f), new Vector3(1f, 1.3f, 1f));
                }
                AddBox(new Vector3(s * (HalfWidth + 4f), 0.2f, 0), new Vector3(3f, 0.6f, 30f), new Color(0.85f, 0.8f, 0.95f), default, false);
            }
            var board = new GameObject("ScoreBoard");
            board.transform.SetParent(transform, false);
            board.transform.localPosition = new Vector3(0, 7f, 0);
            _board = MakeText(board, "빨강 0 : 0 파랑", 1.6f, Color.white);
            board.AddComponent<Billboard>();
        }
    }
}
