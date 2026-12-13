using System.Collections.Generic;
using PartyWorld.Player;
using UnityEngine;

namespace PartyWorld.Maps
{
    /// <summary>
    /// 최후의 생존자 "무너지는 섬" (Godot survival_arena.gd 이식, 충돌 배치 동일).
    /// 가운데 원판(끝까지 남음) + 바깥 두 줄 타일. 라운드 30초부터 바깥 타일, 75초부터 안쪽 절반이 흔들리다(2.5초 경고) 떨어진다.
    /// 회전 막대 2개(낮은 빨강 = 점프, 높은 파랑 = 점프 금지). 40초부터 18초마다 3초 돌풍.
    /// 타일·바람은 CrumbleStart(라운드 시작 틱) + 틱으로 정해짐 → 서버·클라이언트가 같은 계산.
    /// </summary>
    public class SurvivalArenaMap : GameMap
    {
        const float ArenaRadius = 11f;
        const float CoreRadius = 5f;
        const float WarnSec = 2.5f;
        static readonly Color TileA = new Color(1.0f, 0.78f, 0.88f);
        static readonly Color TileB = new Color(0.86f, 0.78f, 1.0f);

        const float GustFirst = 22f, GustEvery = 13f, GustLen = 3f, GustSpeed = 2.6f;

        /// <summary>무너짐이 시작된 라운드 시작 틱 (0 = 무너지지 않음). 모드가 정하고 상태로 공유</summary>
        public int CrumbleStart;

        class Tile
        {
            public GameObject Go;
            public Collider Col;
            public Renderer Rend;
            public Vector3 Base; // Godot
            public float FallAt;
            public bool Fallen;
            public int Index;
            public int Look = -1;
        }

        readonly List<Tile> _tiles = new List<Tile>();
        ParticleSystem _wind;

        public override void Build()
        {
            MapId = "survival_arena";
            DisplayName = "무너지는 섬";
            KillHeight = -12f;
            SkyColor = new Color(0.55f, 0.45f, 0.9f);
            AddCylinder(new Vector3(0, -1, 0), CoreRadius, 2f, new Color(1.0f, 0.86f, 0.92f), true, 48);
            BuildRing(CoreRadius, 8f, 12, 52f, 3.5f, true);
            BuildRing(8f, ArenaRadius, 16, 14f, 2.3f, false);
            AddCylinder(new Vector3(0, 1.5f, 0), 0.9f, 3f, new Color(0.95f, 0.85f, 0.3f)); // 가운데 기둥
            AddSweeper(Vector3.zero, ArenaRadius + 0.5f, 0.5f, 55f, 0f, 5f, 2, 0.45f, new Color(1.0f, 0.4f, 0.4f));
            AddSweeper(Vector3.zero, ArenaRadius + 0.5f, 2.4f, -35f, 90f, -3f, 1, 0.45f, new Color(0.4f, 0.6f, 1.0f));

            // 관전석
            AddBox(new Vector3(0, 8, -20), new Vector3(10, 1, 5), new Color(0.8f, 0.8f, 0.9f));
            AddBox(new Vector3(0, 9, -17.6f), new Vector3(10, 1.2f, 0.3f), new Color(0.8f, 0.8f, 0.9f));
            AddLabel(new Vector3(0, 11, -20), "관전석", 64, Color.white);

            for (int i = 0; i < 8; i++)
            {
                float a = Mathf.PI * 2f * i / 8f + 0.2f;
                SpawnPoints.Add(G(Mathf.Sin(a) * 6.5f, 0.5f, Mathf.Cos(a) * 6.5f));
            }
            for (int i = 0; i < 4; i++)
            {
                float a = Mathf.PI * 2f * (i + 0.5f) / 4f;
                ItemSpawns.Add(G(Mathf.Sin(a) * 3.2f, 1.2f, Mathf.Cos(a) * 3.2f));
            }
            Decorate();
            BuildWindFx();
        }

        /// <summary>링 하나를 count개 타일로. 정해진 순서로 firstSec부터 gap초 간격으로 떨어짐. half면 절반만</summary>
        void BuildRing(float rIn, float rOut, int count, float firstSec, float gap, bool half)
        {
            float mid = (rIn + rOut) * 0.5f;
            float width = Mathf.PI * 2f * rOut / count * 1.04f;
            int order = 0;
            for (int k = 0; k < count; k++)
            {
                int i = (k * 7) % count; // 고정된 섞인 순서 (매 판 같음 → 익히면 유리)
                float a = Mathf.PI * 2f * (i + 0.5f) / count;
                var pos = new Vector3(Mathf.Sin(a) * mid, -1f, Mathf.Cos(a) * mid);
                bool falls = !half || k % 2 == 0;
                GameObject go = AddBox(pos, new Vector3(width, 2f, rOut - rIn), i % 2 == 0 ? TileA : TileB, new Vector3(0, a * Mathf.Rad2Deg, 0));
                _tiles.Add(new Tile
                {
                    Go = go, Col = go.GetComponent<Collider>(), Rend = go.GetComponent<Renderer>(), Base = pos,
                    FallAt = falls ? firstSec + gap * order : float.PositiveInfinity, Index = _tiles.Count,
                });
                if (falls) order++;
            }
        }

        protected override void OnUpdateWorld(int tick)
        {
            Vector3 w = GustAt(tick);
            if (_wind != null)
            {
                var em = _wind.emission;
                em.enabled = w != Vector3.zero;
                if (w != Vector3.zero) _wind.transform.rotation = Quaternion.LookRotation(G(w).normalized);
            }
            float t = CrumbleStart > 0 ? (tick - CrumbleStart) / 60f : float.NegativeInfinity;
            foreach (Tile tl in _tiles)
            {
                bool fallen = t >= tl.FallAt;
                if (fallen != tl.Fallen)
                {
                    tl.Fallen = fallen;
                    tl.Col.enabled = !fallen;
                }
                if (Headless || tl.Rend == null) continue;
                if (fallen)
                {
                    float ft = t - tl.FallAt;
                    tl.Go.transform.localPosition = G(tl.Base + new Vector3(0, -6f * ft * ft, 0));
                    tl.Rend.enabled = ft < 3f;
                }
                else if (t >= tl.FallAt - WarnSec)
                {
                    // 경고: 흔들리며 빨갛게 (모습만 흔들림, 충돌체는 제자리)
                    float u = (t - (tl.FallAt - WarnSec)) / WarnSec;
                    tl.Go.transform.localPosition = G(tl.Base + new Vector3(Mathf.Sin(t * 40f) * 0.06f * u, 0, Mathf.Cos(t * 33f) * 0.06f * u));
                    tl.Rend.enabled = true;
                    int look = (int)(t * 6f) % 2;
                    if (look != tl.Look)
                    {
                        tl.Look = look;
                        tl.Rend.sharedMaterial = Mat(look == 0 ? new Color(1.0f, 0.45f, 0.45f) : new Color(1.0f, 0.8f, 0.5f));
                    }
                }
                else if (tl.Look != 2)
                {
                    tl.Look = 2;
                    tl.Go.transform.localPosition = G(tl.Base);
                    tl.Rend.enabled = true;
                    tl.Rend.sharedMaterial = Mat(tl.Index % 2 == 0 ? TileA : TileB);
                }
            }
        }

        /// <summary>해당 틱의 바람 (Godot 공간 초속 벡터, 없으면 zero)</summary>
        public Vector3 GustAt(int tick)
        {
            if (CrumbleStart <= 0) return Vector3.zero;
            float t = (tick - CrumbleStart) / 60f - GustFirst;
            if (t < 0f) return Vector3.zero;
            int k = (int)(t / GustEvery);
            if (t - k * GustEvery >= GustLen) return Vector3.zero;
            float a = k * 2.4f + 0.6f;
            return new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * GustSpeed;
        }

        /// <summary>다음 돌풍이 시작하는 틱 (안내용)</summary>
        public int NextGustTick(int tick)
        {
            if (CrumbleStart <= 0) return -1;
            float t = (tick - CrumbleStart) / 60f - GustFirst;
            int k = t < 0f ? 0 : (int)(t / GustEvery) + 1;
            return CrumbleStart + (int)((GustFirst + k * GustEvery) * 60f);
        }

        protected override Vector3 ExtraDisplace(PlayerBody body, int tick)
        {
            Vector3 w = GustAt(tick);
            return w != Vector3.zero && !body.Frozen ? G(w / 60f) : Vector3.zero;
        }

        /// <summary>지금 서 있을 수 있는지 (Unity 좌표)</summary>
        public bool IsSolidAt(Vector3 p)
        {
            float r = new Vector2(p.x, p.z).magnitude;
            if (r <= CoreRadius) return true;
            if (r > ArenaRadius) return false;
            Vector3 g = G(p);
            Tile best = null;
            float bestD = float.PositiveInfinity;
            foreach (Tile tl in _tiles)
            {
                float d = new Vector2(tl.Base.x - g.x, tl.Base.z - g.z).magnitude;
                if (d < bestD)
                {
                    bestD = d;
                    best = tl;
                }
            }
            return best != null && !best.Fallen;
        }

        public Vector3 SpectatorPoint() => G(0, 9, -20.5f);

        public override Vector3? GetBotTarget(Vector3 pos, Dictionary<string, object> state, int myId)
        {
            float a = (((myId % 8) + 8) % 8) / 8f * Mathf.PI * 2f;
            return G(Mathf.Sin(a) * 3.5f, 0, Mathf.Cos(a) * 3.5f);
        }

        public override void ApplyModeState(Dictionary<string, object> state)
        {
            CrumbleStart = (int)Auth.MiniJson.Long(Auth.MiniJson.Obj(state, "extra"), "crumble");
        }

        void BuildWindFx()
        {
            if (Headless) return;
            var go = new GameObject("WindFx");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0, 1.5f, 0);
            _wind = go.AddComponent<ParticleSystem>();
            _wind.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _wind.main;
            main.loop = true;
            main.duration = 1f;
            main.startLifetime = 1.2f;
            main.startSpeed = new ParticleSystem.MinMaxCurve(9f, 13f);
            main.startSize = 0.06f;
            main.startColor = new Color(1, 1, 1, 0.7f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 120;
            var em = _wind.emission;
            em.rateOverTime = 50f;
            em.enabled = false;
            var sh = _wind.shape;
            sh.shapeType = ParticleSystemShapeType.Box;
            sh.scale = new Vector3(24, 4, 2);
            sh.position = new Vector3(0, 0, -12);
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.lengthScale = 6f;
            r.sharedMaterial = Mat(Color.white);
            _wind.Play();
        }

        void Decorate()
        {
            if (Headless) return;
            // 가운데 원판 가장자리 띠, 기둥 줄무늬, 떠 있는 등불
            AddCone(new Vector3(0, 0.0f, 0), CoreRadius + 0.05f, CoreRadius + 0.05f, 0.06f, new Color(1.0f, 0.95f, 0.7f), 48);
            for (int i = 0; i < 3; i++)
            {
                AddCone(new Vector3(0, 0.6f + i * 0.95f, 0), 1.0f, 1.0f, 0.2f, i % 2 == 0 ? new Color(1.0f, 0.45f, 0.5f) : Color.white, 20);
            }
            AddSphere(new Vector3(0, 3.0f, 0), 0.95f, new Color(1.0f, 0.9f, 0.4f), new Vector3(1, 0.5f, 1));
            for (int i = 0; i < 10; i++)
            {
                float a = Mathf.PI * 2f * i / 10f;
                var p = new Vector3(Mathf.Sin(a) * 22f, 3f + (i % 2) * 1.5f, Mathf.Cos(a) * 22f); // 가장자리에 서도 카메라를 가리지 않게 멀리
                AddSphere(p, 0.42f, i % 2 == 0 ? new Color(1.0f, 0.8f, 0.55f) : new Color(0.85f, 0.7f, 1.0f));
                AddCone(p + new Vector3(0, -0.45f, 0), 0.18f, 0.28f, 0.16f, new Color(0.6f, 0.45f, 0.7f), 10);
            }
            AddEdgeTrim(new Vector3(0, 8, -20), new Vector3(10, 1, 5), new Color(1.0f, 0.6f, 0.75f));
            foreach (float x in new[] { -4f, -2f, 0f, 2f, 4f })
            {
                AddBox(new Vector3(x, 8.75f, -21.2f), new Vector3(1.4f, 0.5f, 1.2f), (int)x % 4 == 0 ? new Color(0.55f, 0.75f, 1.0f) : new Color(1.0f, 0.7f, 0.8f), default, false);
            }
            AddFlag(new Vector3(-5.2f, 8.5f, -22.2f), new Color(1.0f, 0.55f, 0.7f), 2.6f);
            AddFlag(new Vector3(5.2f, 8.5f, -22.2f), new Color(0.55f, 0.75f, 1.0f), 2.6f);
        }
    }
}
