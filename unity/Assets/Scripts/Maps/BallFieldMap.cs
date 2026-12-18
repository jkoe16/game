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

        /// <summary>구간 [x, z, vx, vz, t0, resume] 으로 틱 tick 의 공 위치 (Unity, 바닥 높이)</summary>
        public static Vector2 BallAt(float[] seg, float tick)
        {
            var p = new Vector2(seg[0], seg[1]);
            var v = new Vector2(seg[2], seg[3]);
            float from = Mathf.Max(seg[4], seg[5]);
            float n = Mathf.Max(0f, tick - from);
            if (n <= 0f || v == Vector2.zero) return p;
            // 틱마다 "위치 += v/60, v *= f" 를 n 번 한 결과
            float f = FrictionPerTick;
            p += v / 60f * (1f - Mathf.Pow(f, n)) / (1f - f);
            p.x = Mathf.Clamp(p.x, -HalfWidth + 0.85f, HalfWidth - 0.85f);
            p.y = Mathf.Clamp(p.y, -HalfLength - 2.5f, HalfLength + 2.5f);
            return p;
        }

        protected override void OnUpdateWorld(int tick) => _lastTick = tick;

        void LateUpdate()
        {
            if (_ball == null) return;
            Vector2 p = BallAt(_seg, _lastTick);
            Vector3 target = new Vector3(p.x, Modes.TeamBallMode.BallRadius, p.y);
            Vector3 old = _ball.position;
            _ball.position = Vector3.Distance(old, target) > 3f ? target : Vector3.Lerp(old, target, 1f - Mathf.Exp(-25f * Time.deltaTime));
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
                for (int i = 0; i < 6; i++) _seg[i] = System.Convert.ToSingle(a[i]);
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
