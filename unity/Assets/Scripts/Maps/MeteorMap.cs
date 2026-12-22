using System.Collections.Generic;
using PartyWorld.Auth;
using UnityEngine;

namespace PartyWorld.Maps
{
    /// <summary>
    /// 별똥별 피하기: 난간 없는 둥근 섬. 언제 어디에 떨어지는지는 씨앗(Seed)과 시작 틱(Start)만으로 정해져 서버와 화면이 같다.
    /// </summary>
    public class MeteorMap : GameMap
    {
        public const float Radius = 10.5f, HitRadius = 2.1f;
        /// <summary>떨어지기 전 그림자가 보이는 시간 (틱)</summary>
        public const int WarnTicks = 72;
        const int BoomTicks = 14, PoolSize = 18, FirstTicks = 120, LastTicks = 76 * 60;
        static readonly Color Ground = new Color(0.52f, 0.55f, 0.85f), Shade = new Color(0.95f, 0.35f, 0.4f), Star = new Color(1f, 0.85f, 0.35f);

        struct Meteor
        {
            public int At;
            public Vector3 Pos;
        }

        readonly List<Meteor> _list = new List<Meteor>();
        readonly List<(Transform shade, Transform star)> _pool = new List<(Transform, Transform)>();
        int _tick;

        public int Seed { get; private set; }
        public int Start { get; private set; }
        public int Count => _list.Count;
        public int Land(int i) => Start + _list[i].At;
        public Vector3 Spot(int i) => _list[i].Pos;

        /// <summary>판 시작: 떨어질 목록을 만든다 (씨앗 0 = 없음). 간격은 0.7초에서 0.13초로 줄어든다</summary>
        public void Begin(int seed, int start)
        {
            if (seed == Seed && start == Start) return;
            Seed = seed;
            Start = start;
            _list.Clear();
            if (seed == 0) return;
            var rng = new System.Random(seed);
            for (float t = FirstTicks; t < LastTicks; t += Mathf.Lerp(40f, 8f, t / (55f * 60f)))
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2f, r = Mathf.Sqrt((float)rng.NextDouble()) * (Radius - 0.5f);
                _list.Add(new Meteor { At = (int)t, Pos = new Vector3(Mathf.Sin(a) * r, 0f, Mathf.Cos(a) * r) });
            }
        }

        public override void Build()
        {
            MapId = "meteor_isle";
            DisplayName = "별똥별 섬";
            KillHeight = -12f;
            SkyColor = new Color(0.3f, 0.32f, 0.62f);

            AddCylinder(new Vector3(0, -0.5f, 0), Radius, 1f, Ground, true, 64);
            for (int i = 0; i < 8; i++)
            {
                float a = Mathf.PI * 2f * i / 8f + 0.4f;
                SpawnPoints.Add(G(Mathf.Sin(a) * 5f, 0.5f, Mathf.Cos(a) * 5f));
            }
            AddSpectatorStand(17f, 4f);
            if (Headless) return;
            AddCone(new Vector3(0, -2.6f, 0), Radius, Radius * 0.5f, 3.2f, new Color(0.4f, 0.38f, 0.66f), 48);
            AddCone(new Vector3(0, 0.012f, 0), Radius - 1.2f, Radius - 1.2f, 0.02f, new Color(0.6f, 0.63f, 0.92f), 48);
            for (int i = 0; i < 24; i++)
            {
                float a = i * 2.4f, d = 20f + i % 5 * 3f;
                AddSphere(new Vector3(Mathf.Sin(a) * d, 2f + i % 7 * 2.2f, Mathf.Cos(a) * d), 0.18f + i % 3 * 0.1f, Star);
            }
            for (int i = 0; i < PoolSize; i++)
            {
                Transform shade = AddCone(Vector3.zero, HitRadius, HitRadius, 0.03f, Shade, 32).transform;
                Transform star = AddSphere(Vector3.zero, 1.1f, Star).transform;
                shade.gameObject.SetActive(false);
                star.gameObject.SetActive(false);
                _pool.Add((shade, star));
            }
        }

        protected override void OnUpdateWorld(int tick)
        {
            _tick = tick;
            if (_pool.Count == 0) return;
            for (int i = 0; i < _pool.Count; i++)
            {
                _pool[i].shade.gameObject.SetActive(false);
                _pool[i].star.gameObject.SetActive(false);
            }
            for (int i = 0; i < _list.Count; i++)
            {
                int left = Land(i) - tick;
                if (left > WarnTicks) break;
                if (left < -BoomTicks) continue;
                (Transform shade, Transform star) = _pool[i % PoolSize];
                if (left > 0)
                {
                    float k = 1f - left / (float)WarnTicks; // 그림자가 다 커지는 순간 떨어진다
                    shade.gameObject.SetActive(true);
                    shade.localPosition = _list[i].Pos + Vector3.up * 0.04f;
                    shade.localScale = new Vector3(0.25f + 0.75f * k, 1f, 0.25f + 0.75f * k);
                }
                star.gameObject.SetActive(true);
                star.localPosition = _list[i].Pos + Vector3.up * (0.6f + Mathf.Max(0, left) * 0.32f);
            }
        }

        public override void ApplyModeState(Dictionary<string, object> state)
        {
            Dictionary<string, object> extra = MiniJson.Obj(state, "extra");
            if (extra != null && extra.TryGetValue("meteor", out object o) && o is List<object> m && m.Count >= 2)
                Begin(System.Convert.ToInt32(m[0]), System.Convert.ToInt32(m[1]));
        }

        /// <summary>봇: 곧 떨어질 자리 안이면 가까운 바깥(섬 안쪽)으로, 아니면 가운데 근처</summary>
        public override Vector3? GetBotTarget(Vector3 pos, Dictionary<string, object> state, int myId)
        {
            for (int i = 0; i < _list.Count; i++)
            {
                int left = Land(i) - _tick;
                if (left > 50) break;
                if (left < 0) continue;
                Vector3 d = pos - _list[i].Pos;
                d.y = 0f;
                if (d.magnitude > HitRadius + 0.5f) continue;
                Vector3 to = _list[i].Pos + (d.magnitude > 0.1f ? d.normalized : Vector3.forward) * (HitRadius + 1.6f);
                if (new Vector2(to.x, to.z).magnitude > Radius - 1.2f) to = _list[i].Pos - _list[i].Pos.normalized * (HitRadius + 1.6f);
                return to;
            }
            float a = (((myId % 8) + 8) % 8) / 8f * Mathf.PI * 2f;
            return new Vector3(Mathf.Sin(a) * 4f, 0f, Mathf.Cos(a) * 4f);
        }
    }
}
