using System.Collections.Generic;
using UnityEngine;

namespace PartyWorld.Maps
{
    /// <summary>
    /// 장애물 레이스 코스 (Godot race_course.gd 이식, 충돌 배치 동일). Godot에서 +Z로 진행 → Unity에서는 -Z로 진행.
    ///  A 구멍 점프 + 굴러오는 공 → B 회전 망치 2개 → C 이동 발판(빠른 길) 또는 밀어내는 벽이 있는 좁은 다리
    ///  → D 사라지는 발판 + 점프 패드로 윗층 → E 막대 + 결승
    /// 대관람차·회전목마 같은 큰 장식은 아직 단순하게 둔다.
    /// </summary>
    public class RaceCourseMap : GameMap
    {
        static readonly Color Ground = new Color(0.98f, 0.78f, 0.55f);
        static readonly Color PathC = new Color(0.55f, 0.8f, 1.0f);
        static readonly Color Upper = new Color(0.75f, 0.6f, 1.0f);

        public const float FinishZ = 114f;

        // 체크포인트 (Godot 좌표): z를 넘으면 도달 (윗층은 y 조건 포함)
        static readonly (float z, float minY, Vector3 point)[] Checkpoints =
        {
            (-100f, -99f, new Vector3(0, 0.5f, -2)),
            (16.5f, -1f, new Vector3(0, 0.5f, 17.4f)),
            (34.5f, -1f, new Vector3(0, 0.5f, 34.9f)),
            (54f, -1f, new Vector3(0, 0.5f, 55)),
            (76f, -1f, new Vector3(0, 0.5f, 80)),
            (98f, 2.5f, new Vector3(0, 4.0f, 100)),
        };
        static readonly Vector3[] Waypoints =
        {
            new Vector3(0, 0, 8), new Vector3(0, 0, 15.2f), new Vector3(0, 0, 20), new Vector3(0, 0, 25.2f), new Vector3(0, 0, 31),
            new Vector3(0, 0, 36), new Vector3(0, 0, 44), new Vector3(0, 0, 53), new Vector3(6.5f, 0, 57), new Vector3(6.5f, 0, 75),
            new Vector3(0, 0, 80), new Vector3(0, 0, 93), new Vector3(0, 3.5f, 102), new Vector3(0, 3.5f, 110), new Vector3(0, 3.5f, 118),
        };

        public int CheckpointCount => Checkpoints.Length;

        readonly List<GameObject> _gate = new List<GameObject>();

        /// <summary>0 기본 · 1 거꾸로 (막대가 반대로 돌고 발판 타이밍이 반 박자 밀림) · 2 좁은 문</summary>
        public override int VariantCount => 3;

        protected override void ApplyVariant(int v)
        {
            SetSweepersReversed(v == 1);
            ShiftBlinkers(v == 1 ? 0.5f : 0f);
            foreach (GameObject g in _gate) g.SetActive(v == 2);
        }

        /// <summary>코스가 Godot +z 로 나아간다 = Unity -z</summary>
        public override float? StartYaw => 180f;

        public override void Build()
        {
            MapId = "race_course";
            DisplayName = "하늘 놀이공원 코스";
            KillHeight = -15f;
            SkyColor = new Color(0.4f, 0.65f, 0.98f);

            // 출발 + A: 구멍 점프 → 긴 비탈길에서 공 3개가 굴러온다
            AddBox(new Vector3(0, -0.5f, 0), new Vector3(14, 1, 12), Ground);
            AddBox(new Vector3(0, -0.5f, 10), new Vector3(10, 1, 8), PathC);
            AddBox(new Vector3(0, -0.5f, 25.25f), new Vector3(10, 1, 17.5f), Ground);
            for (int i = 0; i < 3; i++)
            {
                float x = -3f + i * 3f;
                AddRoller(new Vector3(x, 0.7f, 33.5f), new Vector3(x, 0.7f, 19.2f), 0.7f, 2.8f, i * 0.37f);
            }
            AddLabel(new Vector3(0, 3.2f, 17.5f), "공을 점프로 넘어요!", 48, new Color(1, 0.7f, 0.8f));
            AddLabel(new Vector3(0, 5.6f, 5), "출발!", 96, new Color(1, 0.9f, 0.4f));

            // B: 넓은 무대 + 낮은 회전 막대 2개
            AddBox(new Vector3(0, -0.5f, 44), new Vector3(14, 1, 20), PathC);
            AddSweeper(new Vector3(-3.5f, 0, 40), 4.5f, 0.5f, 100f, 0f, 0f, 1, 0.4f, new Color(1.0f, 0.45f, 0.4f), true);
            // 후반 패턴: 점점 느려지다 30초쯤 멈춘 뒤 반대 방향으로 빨라진다
            AddSweeper(new Vector3(3.5f, 0, 48), 4.5f, 0.5f, -120f, 90f, 4f, 1, 0.4f, new Color(1.0f, 0.6f, 0.3f), true);
            AddPad("boost", new Vector3(-5.0f, 0, 52.0f), new Vector3(1.6f, 0.3f, 1.4f));
            // 변형 2 "좁은 문": B 입구에 가운데 3m 만 열린 벽 → 모두 한곳으로 몰려 밀고 밀린다
            Color gate = new Color(0.95f, 0.5f, 0.75f);
            _gate.Add(AddBox(new Vector3(-4.25f, 1f, 35f), new Vector3(5.5f, 2f, 1f), gate));
            _gate.Add(AddBox(new Vector3(4.25f, 1f, 35f), new Vector3(5.5f, 2f, 1f), gate));
            TextMesh sign = AddLabel(new Vector3(0, 3.4f, 35f), "좁은 문!", 64, new Color(1f, 0.85f, 0.95f));
            if (sign != null) _gate.Add(sign.gameObject);
            foreach (GameObject g in _gate) g.SetActive(false);

            // C: 빠른 길(이동 발판 3개) / 쉬운 길(오른쪽 좁은 다리 + 밀어내는 벽)
            AddBox(new Vector3(0, -0.5f, 55), new Vector3(14, 1, 2), Ground);
            for (int i = 0; i < 3; i++)
            {
                float z = 60f + i * 6f;
                AddMover(new Vector3(-5, -0.3f, z), new Vector3(2, -0.3f, z), new Vector3(4, 0.6f, 4), 4f, i * 0.33f);
            }
            AddBox(new Vector3(6.5f, -0.5f, 66), new Vector3(1.6f, 1, 20), new Color(0.85f, 0.7f, 0.5f));
            AddBox(new Vector3(8.4f, 0.6f, 66), new Vector3(0.8f, 2.2f, 20), new Color(0.68f, 0.56f, 0.4f));
            AddPusher(new Vector3(8.6f, 0.6f, 62.0f), new Vector3(1.2f, 1.2f, 2.2f), new Vector3(-1, 0, 0), 2.2f, 2.6f, 0f);
            AddPusher(new Vector3(8.6f, 0.6f, 70.0f), new Vector3(1.2f, 1.2f, 2.2f), new Vector3(-1, 0, 0), 2.2f, 2.6f, 0.5f);
            AddLabel(new Vector3(6.5f, 2.5f, 58), "쉬운 길", 56, Color.white);
            AddLabel(new Vector3(-1.5f, 2.5f, 57), "빠른 길", 56, Color.white);

            // D: 착지 무대 → 깜빡이다 사라지는 발판 3줄 → 점프 패드로 윗층
            AddBox(new Vector3(0, -0.5f, 79), new Vector3(14, 1, 6), Ground);
            for (int row = 0; row < 3; row++)
            {
                for (int col = 0; col < 3; col++)
                {
                    float ph = -row * 0.22f + col * 0.4f;
                    ph -= Mathf.Floor(ph); // 앞줄일수록 늦게 사라짐 → 타이밍 맞춰 달리면 건널 수 있다
                    AddBlinker(new Vector3(-4.6f + col * 4.6f, -0.5f, 83.6f + row * 3.25f), new Vector3(4.4f, 1, 3.05f), 3.4f, ph, 0.64f);
                }
            }
            AddLabel(new Vector3(0, 3.0f, 82.5f), "빨갛게 깜빡이면 사라져요!", 48, new Color(0.7f, 0.9f, 1));
            AddBox(new Vector3(0, -0.5f, 93.75f), new Vector3(14, 1, 4.5f), Ground);
            AddPad("jump", new Vector3(0, 0, 93.5f), new Vector3(2.0f, 0.3f, 1.2f), 15f);
            AddPad("boost", new Vector3(4.5f, 0, 81.0f), new Vector3(1.6f, 0.3f, 1.4f));
            AddBox(new Vector3(0, 1.75f, 105), new Vector3(14, 3.5f, 14), Shade(Upper, 0.75f));
            AddBox(new Vector3(0, 3.25f, 105), new Vector3(14, 0.5f, 14), Upper);

            // E: 윗층 막대(양쪽 팔, 점점 빨라짐) + 결승
            AddSweeper(new Vector3(0, 3.5f, 105), 6f, 4f, 75f, 0f, 1.5f, 2);
            AddBox(new Vector3(0, 3.0f, 117), new Vector3(14, 1, 10), new Color(1.0f, 0.9f, 0.5f));
            AddChecker(new Vector3(0, 3.5f, FinishZ), 14, 1.4f);
            AddLabel(new Vector3(0, 9.0f, FinishZ), "결승선", 110, new Color(1, 0.95f, 0.5f));

            for (int i = 0; i < 8; i++) SpawnPoints.Add(G(-5.25f + i * 1.5f, 0.5f, -3f));
            foreach (Vector3 p in new[]
            {
                new Vector3(-3, 1.2f, 10), new Vector3(3, 1.2f, 10), new Vector3(3, 1.2f, 36), new Vector3(-3, 1.2f, 36),
                new Vector3(0, 1.2f, 55), new Vector3(-4, 1.2f, 80), new Vector3(2, 1.2f, 80), new Vector3(4, 4.7f, 111),
            })
            {
                ItemSpawns.Add(G(p));
            }
            Decorate();
        }

        void Decorate()
        {
            if (Headless) return;
            AddArch(new Vector3(0, 0, 5), 11f, 4.4f, new Color(1.0f, 0.55f, 0.7f));
            AddArch(new Vector3(0, 3.5f, FinishZ), 14.6f, 4.6f, new Color(1.0f, 0.78f, 0.3f));
            var trims = new (Vector3 p, Vector3 s)[]
            {
                (new Vector3(0, -0.5f, 0), new Vector3(14, 1, 12)), (new Vector3(0, -0.5f, 44), new Vector3(14, 1, 20)),
                (new Vector3(0, -0.5f, 79), new Vector3(14, 1, 6)), (new Vector3(0, -0.5f, 93.75f), new Vector3(14, 1, 4.5f)),
                (new Vector3(0, 3.25f, 105), new Vector3(14, 0.5f, 14)), (new Vector3(0, 3.0f, 117), new Vector3(14, 1, 10)),
                (new Vector3(0, -0.5f, 25.25f), new Vector3(10, 1, 17.5f)),
            };
            foreach (var t in trims) AddEdgeTrim(t.p, t.s, Color.white);
            Color[] flagCols = { new Color(1.0f, 0.5f, 0.6f), new Color(1.0f, 0.8f, 0.3f), new Color(0.45f, 0.75f, 1.0f), new Color(0.6f, 0.9f, 0.5f) };
            int fi = 0;
            foreach (float z in new[] { -4f, 36f, 52f, 78f, 94f })
            {
                foreach (float sx in new[] { -1f, 1f }) AddFlag(new Vector3(6.6f * sx, 0, z), flagCols[fi++ % 4]);
            }
            foreach (float sx in new[] { -1f, 1f }) AddFlag(new Vector3(6.6f * sx, 3.5f, 120.5f), flagCols[fi++ % 4]);
            // 코스 옆 떠 있는 작은 섬 (시각 전용)
            for (int i = 0; i < 4; i++)
            {
                Vector3 p = new Vector3(i % 2 == 0 ? -17f : 17f, -2.5f, 12f + i * 26f);
                AddCone(p, 3.2f, 3.2f, 1.0f, new Color(0.55f, 0.85f, 0.5f), 24);
                AddCone(p + new Vector3(0, -2.5f, 0), 3.1f, 0.6f, 4f, new Color(0.66f, 0.55f, 0.52f), 16);
            }
        }

        // ---------------------------------------------------------------- 모드 연동 (입출력은 Unity 좌표)

        public int CheckpointIndexAt(Vector3 pos)
        {
            Vector3 g = G(pos);
            int best = 0;
            for (int i = 0; i < Checkpoints.Length; i++)
            {
                if (g.z >= Checkpoints[i].z && g.y >= Checkpoints[i].minY) best = i;
            }
            return best;
        }

        public Vector3 CheckpointPoint(int i, int peerId = 0)
        {
            Vector3 p = Checkpoints[Mathf.Clamp(i, 0, Checkpoints.Length - 1)].point;
            int m = ((peerId % 5) + 5) % 5;
            return G(p + new Vector3((m - 2) * 1.2f, 0, 0));
        }

        /// <summary>함정을 놓을 수 있는 구간 (Godot z). 움직이는 발판·사라지는 발판·좁은 다리·출발선·결승선에는 못 놓는다</summary>
        static readonly (float from, float to, float minY)[] TrapZones =
        {
            (7f, 13f, -0.5f), (19.4f, 33f, -0.5f), (36.8f, 53f, -0.5f), (102f, 111f, 3f),
        };

        /// <summary>함정을 놓아도 되는 자리인지 (발이 닿는 바닥 위, 다시 출발하는 자리에서 떨어진 곳)</summary>
        public bool CanPlaceTrap(Vector3 ground)
        {
            Vector3 g = G(ground);
            foreach (var z in TrapZones)
                if (g.z >= z.from && g.z <= z.to && g.y >= z.minY && g.y < z.minY + 1f) return true;
            return false;
        }

        /// <summary>코스 진행률 0~1</summary>
        public float ProgressAt(Vector3 pos) => Mathf.Clamp01(G(pos).z / FinishZ);

        public bool IsFinished(Vector3 pos)
        {
            Vector3 g = G(pos);
            return g.z >= FinishZ && g.y > 2.5f;
        }

        public override Vector3? GetBotTarget(Vector3 pos, Dictionary<string, object> state, int myId)
        {
            Vector3 g = G(pos);
            if (g.z > 52.5f && g.z < 56.2f && g.x < 5.8f && g.y > -0.5f) return G(6.5f, 0, 55.0f); // 쉬운 길 다리 입구로 옆걸음
            foreach (Vector3 w in Waypoints)
            {
                if (w.z > g.z + 1f)
                {
                    if (w.y - g.y > 2f) return G(0, 0, 93.5f); // 윗층은 점프 패드로
                    return G(w);
                }
            }
            return G(Waypoints[Waypoints.Length - 1]);
        }
    }
}
