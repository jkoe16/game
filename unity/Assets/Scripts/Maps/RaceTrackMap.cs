using System.Collections.Generic;
using UnityEngine;

namespace PartyWorld.Maps
{
    /// <summary>
    /// 레이싱 트랙 "구름 서킷" (Godot race_track.gd 이식, 충돌 배치 동일): 꺾이는 순환 코스 (폭 8m, 한 바퀴 약 176m).
    /// 북동쪽 난간 없는 대각선 다리 = 지름길. 30초부터 굴러오는 공, 60초부터 밀어내는 벽, 남쪽 망치는 점점 빨라짐.
    /// 체크포인트 4개를 순서대로 통과 (0 = 출발/결승선).
    /// </summary>
    public class RaceTrackMap : GameMap
    {
        static readonly Color Track = new Color(0.45f, 0.47f, 0.55f);
        static readonly Color Bridge = new Color(0.95f, 0.75f, 0.45f);
        public const float Stage2Sec = 20f;
        public const float Stage3Sec = 42f;

        static readonly (Vector3 c, Vector3 s)[] Pieces =
        {
            (new Vector3(-20, -0.5f, 0), new Vector3(8, 1, 56)),
            (new Vector3(-4, -0.5f, 24), new Vector3(24, 1, 8)),
            (new Vector3(4, -0.5f, 12), new Vector3(8, 1, 16)),
            (new Vector3(12, -0.5f, 8), new Vector3(8, 1, 8)),
            (new Vector3(20, -0.5f, -8), new Vector3(8, 1, 40)),
            (new Vector3(0, -0.5f, -24), new Vector3(32, 1, 8)),
        };

        // 체크포인트 (Godot 좌표): 중심, 반 크기
        static readonly (Vector3 c, Vector3 h)[] Checkpoints =
        {
            (new Vector3(-20, 1, -12), new Vector3(4, 2.5f, 1.0f)),
            (new Vector3(-8, 1, 24), new Vector3(1.0f, 2.5f, 4)),
            (new Vector3(20, 1, 0), new Vector3(4, 2.5f, 1.0f)),
            (new Vector3(0, 1, -24), new Vector3(1.0f, 2.5f, 4)),
        };
        /// <summary>봇 경로 (트랙 중심선 모서리, 지름길은 안 씀)</summary>
        static readonly Vector3[] Route =
        {
            new Vector3(-20, 0, -12), new Vector3(-20, 0, 22), new Vector3(-6, 0, 24), new Vector3(4, 0, 23), new Vector3(4, 0, 9),
            new Vector3(19, 0, 8), new Vector3(20, 0, -22), new Vector3(5, 0, -24), new Vector3(-19, 0, -24),
        };
        readonly Dictionary<int, int> _botIdx = new Dictionary<int, int>();
        readonly Dictionary<int, Vector2> _botLast = new Dictionary<int, Vector2>();

        public int CheckpointCount => Checkpoints.Length;

        /// <summary>코스가 Godot +z 로 나아간다 = Unity -z</summary>
        public override float? StartYaw => 180f;

        public override void Build()
        {
            MapId = "race_track";
            DisplayName = "구름 서킷";
            KillHeight = -10f;
            SkyColor = new Color(0.35f, 0.6f, 0.95f);
            foreach (var pc in Pieces) AddBox(pc.c, pc.s, Track);
            AddBox(new Vector3(0, -2, 0), new Vector3(32, 1, 40), new Color(0.5f, 0.85f, 0.5f), default, false); // 안쪽 잔디(장식)
            AddChecker(new Vector3(-20, 0, -12), 8, 1.2f, 0.8f);
            AddLabel(new Vector3(-20, 6.2f, -12), "출발 / 결승", 80, new Color(1, 0.95f, 0.5f));

            AddPad("boost", new Vector3(-20, 0, 8), new Vector3(2.5f, 0.3f, 2));
            AddPad("jump", new Vector3(-3, 0, 24), new Vector3(1.2f, 0.3f, 3.5f), 11f);
            AddBox(new Vector3(1, 0.6f, 24), new Vector3(0.8f, 1.2f, 8), new Color(1.0f, 0.55f, 0.45f));
            // 지름길 다리
            var a = new Vector3(7.6f, 0, 23.0f);
            var b = new Vector3(19.0f, 0, 11.6f);
            Vector3 mid = (a + b) * 0.5f;
            AddBox(new Vector3(mid.x, -0.3f, mid.z), new Vector3(1.4f, 0.6f, Vector3.Distance(a, b) + 1f), Bridge,
                new Vector3(0, Mathf.Atan2(b.x - a.x, b.z - a.z) * Mathf.Rad2Deg, 0));
            AddLabel(new Vector3(mid.x, 2.6f, mid.z), "지름길!", 56, new Color(1, 0.85f, 0.4f));
            // 골목: 30초부터 공
            AddRoller(new Vector3(2.2f, 0.7f, 5.0f), new Vector3(2.2f, 0.7f, 19.5f), 0.7f, 2.6f, 0f, Stage2Sec);
            AddRoller(new Vector3(5.8f, 0.7f, 5.0f), new Vector3(5.8f, 0.7f, 19.5f), 0.7f, 2.6f, 0.5f, Stage2Sec);
            AddPad("boost", new Vector3(12, 0, 8), new Vector3(2.0f, 0.3f, 2.0f));
            // 동쪽 직선: 60초부터 밀어내는 벽
            AddPusher(new Vector3(24.8f, 0.6f, -8), new Vector3(1.6f, 1.2f, 2.4f), new Vector3(-1, 0, 0), 4.6f, 2.4f, 0f, Stage3Sec);
            AddPusher(new Vector3(15.2f, 0.6f, -14), new Vector3(1.6f, 1.2f, 2.4f), new Vector3(1, 0, 0), 4.6f, 2.4f, 0.5f, Stage3Sec);
            AddPad("boost", new Vector3(20, 0, -20), new Vector3(2.5f, 0.3f, 2));
            // 남쪽 직선: 회전 망치
            AddSweeper(new Vector3(6, 0, -24), 3.6f, 0.5f, 95f, 0f, 1.2f, 1, 0.4f, new Color(0.45f, 0.6f, 1.0f), true);
            AddSweeper(new Vector3(-7, 0, -24), 3.6f, 0.5f, -80f, 90f, 0f, 1, 0.4f, new Color(1.0f, 0.6f, 0.3f), true);
            AddPad("boost", new Vector3(-13, 0, -24), new Vector3(1.6f, 0.3f, 2.5f));
            // 출발선(z = -12) 바로 뒤에 네 명씩 두 줄
            for (int i = 0; i < 8; i++) SpawnPoints.Add(G(-22.5f + (i % 4) * 1.7f, 0.5f, -14f - (i / 4) * 1.8f));
            foreach (Vector3 p in new[]
            {
                new Vector3(-20, 1.2f, 18), new Vector3(-12, 1.2f, 22), new Vector3(-12, 1.2f, 26), new Vector3(mid.x, 1.2f, mid.z),
                new Vector3(20, 1.2f, 4), new Vector3(20, 1.2f, -25), new Vector3(0, 1.2f, -21),
            })
            {
                ItemSpawns.Add(G(p));
            }
            Decorate();
        }

        void Decorate()
        {
            if (Headless) return;
            AddArch(new Vector3(-20, 0, -12), 9.2f, 4.6f, new Color(1.0f, 0.55f, 0.7f));
            foreach (var pc in Pieces) AddEdgeTrim(pc.c, pc.s, new Color(1.0f, 0.5f, 0.55f));
            const float g = -1.5f;
            foreach (Vector3 p in new[] { new Vector3(-10, g, -14), new Vector3(6, g, -12), new Vector3(-9, g, 4), new Vector3(-4, g, 14), new Vector3(-11, g, 16), new Vector3(10, g, -4) })
            {
                AddTree(p, (int)Mathf.Abs(p.z) % 3, 1f, false);
            }
            foreach (Vector3 p in new[] { new Vector3(0, g, -12), new Vector3(-6, g, 8), new Vector3(-6, g, -4), new Vector3(8, g, -16), new Vector3(12, g, 20) })
            {
                AddSphere(p + new Vector3(2.5f, 0.4f, 1.5f), 0.9f, new Color(0.45f, 0.78f, 0.45f), new Vector3(1, 0.75f, 1));
                AddSphere(p + new Vector3(0, 0.15f, 0), 0.3f, new Color(1.0f, 0.6f, 0.75f));
            }
            Color[] flagCols = { new Color(1.0f, 0.5f, 0.6f), new Color(1.0f, 0.8f, 0.3f), new Color(0.45f, 0.75f, 1.0f), new Color(0.6f, 0.9f, 0.5f) };
            int k = 0;
            foreach (Vector3 c in new[] { new Vector3(-24.5f, 0, -28.5f), new Vector3(24.5f, 0, -28.5f), new Vector3(-24.5f, 0, 28.5f), new Vector3(8.5f, 0, 28.5f), new Vector3(24.5f, 0, 12.5f) })
            {
                AddFlag(c, flagCols[k++ % 4]);
            }
        }

        /// <summary>체크포인트 i 안에 있는지 (Unity 좌표)</summary>
        public bool InCheckpoint(Vector3 pos, int i)
        {
            Vector3 d = G(pos) - Checkpoints[i].c;
            Vector3 h = Checkpoints[i].h;
            return Mathf.Abs(d.x) <= h.x && Mathf.Abs(d.y) <= h.y && Mathf.Abs(d.z) <= h.z;
        }

        public Vector3 CheckpointPoint(int i) => G(Checkpoints[i].c + new Vector3(0, -0.5f, 0));

        public override Vector3? GetBotTarget(Vector3 pos, Dictionary<string, object> state, int myId)
        {
            Vector3 g = G(pos);
            var p = new Vector2(g.x, g.z);
            int idx = _botIdx.TryGetValue(myId, out int v) ? v : 1;
            if (Vector2.Distance(p, new Vector2(Route[idx].x, Route[idx].z)) < 2.5f) idx = (idx + 1) % Route.Length;
            // 떨어져서 체크포인트로 옮겨졌거나(한 번에 3m 넘게 이동) 경로에서 크게 벗어나면 가장 가까운 지점 다음으로 재설정.
            // 그대로 두면 트랙 밖을 가로질러 예전 목표로 가다가 계속 떨어진다
            bool moved = _botLast.TryGetValue(myId, out Vector2 last) && Vector2.Distance(p, last) > 3f;
            _botLast[myId] = p;
            if (moved || Vector2.Distance(p, new Vector2(Route[idx].x, Route[idx].z)) > 45f)
            {
                int best = 0;
                for (int i = 0; i < Route.Length; i++)
                {
                    if (Vector2.Distance(p, new Vector2(Route[i].x, Route[i].z)) < Vector2.Distance(p, new Vector2(Route[best].x, Route[best].z))) best = i;
                }
                idx = (best + 1) % Route.Length;
            }
            _botIdx[myId] = idx;
            return G(Route[idx]);
        }
    }
}
