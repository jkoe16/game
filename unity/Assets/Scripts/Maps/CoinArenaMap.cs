using System.Collections.Generic;
using PartyWorld.Auth;
using UnityEngine;

namespace PartyWorld.Maps
{
    /// <summary>
    /// 보물섬 (Godot coin_arena.gd 이식, 충돌 배치 동일): 30×30 모래사장 + 울타리 + 높이가 다른 발판 2개(경사로로 연결).
    /// 보물은 서버(모드)가 배치하고 mode_state로 알려 준다. 보물 좌표는 Unity 좌표.
    /// </summary>
    public class CoinArenaMap : GameMap
    {
        const float Half = 15f;
        // 바위 (x, 높이, z) Godot
        static readonly Vector3[] Rocks = { new Vector3(-12.6f, 3.2f, -12.6f), new Vector3(-12.6f, 2.4f, -9.4f), new Vector3(-9.4f, 2.4f, -12.6f), new Vector3(12.6f, 2.0f, -12.6f) };
        static readonly Vector3[] Palms = { new Vector3(12.5f, 0, 12.5f), new Vector3(-12.5f, 0, 12.5f), new Vector3(12.8f, 0, -9.0f) };
        /// <summary>발판 (Godot 중심, 윗면 높이)</summary>
        public static readonly (Vector3 c, float top)[] Platforms = { (new Vector3(-7, 0, -7), 1.6f), (new Vector3(7, 0, 7), 3.0f) };
        /// <summary>발판으로 오르는 비탈 (Godot 좌표): 가운데·크기·기울기, 오르는 발판, 비탈 밑 앞자리, 비탈 꼭대기</summary>
        static readonly (Vector3 c, Vector3 size, float tilt, int platform, Vector3 foot, Vector3 top)[] Ramps =
        {
            (new Vector3(-7, 0.8f, -1.9f), new Vector3(3, 0.3f, 4.5f), 20f, 0, new Vector3(-7, 0, 0.8f), new Vector3(-7, 1.6f, -3.6f)),
            (new Vector3(7, 1.5f, 0.0f), new Vector3(3, 0.3f, 8.5f), -20f, 1, new Vector3(7, 0, -5f), new Vector3(7, 3.0f, 3.6f)),
        };
        /// <summary>봇이 점프로 오를 수 있는 높이 (점프 최고 약 1.9 에서 여유를 뺀 값)</summary>
        const float BotJumpReach = 1.7f;
        /// <summary>전설 보물상자가 나타날 수 있는 곳 (Godot)</summary>
        static readonly Vector3[] HiddenSpotsG =
        {
            new Vector3(-11.0f, 1.0f, -11.0f), new Vector3(13.2f, 1.0f, 13.2f), new Vector3(9.6f, 4.0f, 9.6f), new Vector3(13.2f, 1.0f, -12.0f), new Vector3(-13.2f, 1.0f, 13.2f),
        };

        readonly List<Transform> _coinNodes = new List<Transform>();
        readonly List<int> _coinValues = new List<int>();

        public int HiddenSpotCount => HiddenSpotsG.Length;
        public Vector3 HiddenSpot(int i) => G(HiddenSpotsG[i]);
        public Vector3 PlatformGem(int i) => G(Platforms[i].c.x, Platforms[i].top + 1f, Platforms[i].c.z);

        public override void Build()
        {
            MapId = "coin_arena";
            DisplayName = "보물섬";
            KillHeight = -10f;
            SkyColor = new Color(0.4f, 0.62f, 0.95f);
            AddBox(new Vector3(0, -0.5f, 0), new Vector3(Half * 2, 1, Half * 2), new Color(0.98f, 0.87f, 0.6f));
            foreach (Vector3 r in Rocks) AddCylinder(new Vector3(r.x, r.y * 0.5f, r.z), r.y * 0.5f, r.y, new Color(0.66f, 0.58f, 0.55f), true, 14);
            foreach (Vector3 p in Palms) AddBox(p + new Vector3(0, 2.5f, 0), new Vector3(0.6f, 5.0f, 0.6f), Color.white, default, true, false);
            foreach (float side in new[] { -1f, 1f })
            {
                AddBox(new Vector3(Half * side, 0.5f, 0), new Vector3(0.6f, 1, Half * 2), new Color(1, 0.95f, 0.85f));
                AddBox(new Vector3(0, 0.5f, Half * side), new Vector3(Half * 2, 1, 0.6f), new Color(1, 0.95f, 0.85f));
            }
            foreach (var p in Platforms) AddBox(new Vector3(p.c.x, p.top * 0.5f, p.c.z), new Vector3(6, p.top, 6), new Color(0.95f, 0.7f, 0.5f));
            foreach (var r in Ramps) AddBox(r.c, r.size, new Color(0.9f, 0.8f, 0.6f), new Vector3(r.tilt, 0, 0));
            for (int i = 0; i < 8; i++)
            {
                float a = Mathf.PI * 2f * i / 8f;
                SpawnPoints.Add(G(Mathf.Sin(a) * 4f, 0.5f, Mathf.Cos(a) * 4f));
            }
            // 가운데 황금 별 자리를 지키는 회전 막대
            AddSweeper(Vector3.zero, 3.4f, 0.5f, 80f, 0f, 0f, 1, 0.4f, new Color(1.0f, 0.45f, 0.5f), true);
            foreach (Vector3 p in new[] { new Vector3(0, 1.2f, -12), new Vector3(12, 1.2f, 0), new Vector3(0, 1.2f, 12), new Vector3(-12, 1.2f, 4) }) ItemSpawns.Add(G(p));
            Decorate();
        }

        void Decorate()
        {
            if (Headless) return;
            AddCone(new Vector3(0, -2.3f, 0), 23f, 24f, 0.6f, new Color(0.98f, 0.9f, 0.68f), 48);
            AddCone(new Vector3(0, -2.6f, 0), 40f, 40f, 0.2f, new Color(0.35f, 0.75f, 0.95f), 48);
            for (int i = 0; i < 5; i++) AddBox(new Vector3(-12f + i * 6f, 0.01f, 0), new Vector3(2f, 0.02f, Half * 2 - 1f), new Color(0.99f, 0.92f, 0.72f), default, false);
            foreach (Vector3 p in Palms)
            {
                for (int k = 0; k < 5; k++) AddCone(p + new Vector3(k * 0.12f, 0.5f + k * 0.9f, 0), 0.22f, 0.28f, 0.95f, new Color(0.72f, 0.52f, 0.36f), 10);
                Vector3 top = p + new Vector3(0.6f, 4.9f, 0);
                for (int k = 0; k < 6; k++)
                {
                    float a = Mathf.PI * 2f * k / 6f;
                    AddSphere(top + new Vector3(Mathf.Cos(a), -0.25f, Mathf.Sin(a)) * 1.2f, 0.6f, new Color(0.35f, 0.75f, 0.4f), new Vector3(1.6f, 0.3f, 1.6f));
                }
            }
            foreach (Vector3 r in Rocks) AddSphere(new Vector3(r.x, r.y, r.z), r.y * 0.45f, new Color(0.72f, 0.64f, 0.6f), new Vector3(1, 0.6f, 1));
            Color[] cols = { new Color(1.0f, 0.6f, 0.7f), new Color(0.55f, 0.75f, 1.0f), new Color(1.0f, 0.82f, 0.35f), new Color(0.6f, 0.88f, 0.55f) };
            int n = 0;
            for (int t = -15; t <= 15; t += 5)
            {
                foreach (float side in new[] { -1f, 1f })
                {
                    AddBox(new Vector3(t, 0.75f, Half * side), new Vector3(0.8f, 1.5f, 0.8f), cols[n % 4], default, false);
                    AddBox(new Vector3(Half * side, 0.75f, t), new Vector3(0.8f, 1.5f, 0.8f), cols[(n + 2) % 4], default, false);
                    n++;
                }
            }
            foreach (var p in Platforms) AddEdgeTrim(new Vector3(p.c.x, p.top * 0.5f, p.c.z), new Vector3(6, p.top, 6), Color.white);
            AddCone(new Vector3(0, 0.02f, 0), 2.2f, 2.2f, 0.03f, new Color(1.0f, 0.86f, 0.35f), 32);
            AddCone(new Vector3(0, 0.03f, 0), 1.6f, 1.6f, 0.035f, new Color(1.0f, 0.95f, 0.7f), 32);
            // 보물 상자 장식 (동굴 앞, 높은 발판)
            AddBox(new Vector3(-11.6f, 0.35f, -11.6f), new Vector3(1.2f, 0.7f, 0.8f), new Color(0.72f, 0.45f, 0.3f), new Vector3(0, 45, 0), false);
            AddBox(new Vector3(9.5f, 3.35f, 9.5f), new Vector3(1.2f, 0.7f, 0.8f), new Color(0.72f, 0.45f, 0.3f), new Vector3(0, -135, 0), false);
        }

        /// <summary>보물 배치 (Unity 좌표). pattern: 0 = 흩뿌리기, 1 = 원형, 2 = 십자</summary>
        public List<Vector3> RandomCoinPoints(System.Random rng, int n, int pattern)
        {
            var o = new List<Vector3>();
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            for (int i = 0; i < n; i++)
            {
                var p = new Vector3(R(-Half + 2, Half - 2), 1f, R(-Half + 2, Half - 2));
                if (pattern == 1)
                {
                    float a = Mathf.PI * 2f * i / n;
                    p = new Vector3(Mathf.Sin(a) * 9f, 1f, Mathf.Cos(a) * 9f);
                }
                else if (pattern == 2)
                {
                    int arm = i % 4;
                    float d = 3f + (i / 4) * 2.6f;
                    p = new Vector3(new[] { d, -d, 0f, 0f }[arm], 1f, new[] { 0f, 0f, d, -d }[arm]);
                }
                o.Add(Settle(p));
            }
            return o;
        }

        /// <summary>쏟아진 보물이 놓일 자리 (Unity 좌표): 섬 안쪽, 발판 위나 바닥, 바위를 피해서</summary>
        public Vector3 DropPoint(Vector3 p)
        {
            Vector3 g = G(p);
            return Settle(new Vector3(Mathf.Clamp(g.x, -Half + 2, Half - 2), 1f, Mathf.Clamp(g.z, -Half + 2, Half - 2)));
        }

        /// <summary>Godot 좌표의 자리를 발판 높이에 맞추고 막힌 곳에서 밀어내 Unity 좌표로</summary>
        static Vector3 Settle(Vector3 p)
        {
            foreach (var pl in Platforms)
            {
                if (Mathf.Abs(p.x - pl.c.x) <= 3f && Mathf.Abs(p.z - pl.c.z) <= 3f)
                {
                    p.y = pl.top + 1f;
                    // 발판 가운데는 보석 자리 → 금화는 가장자리 쪽으로
                    var off = new Vector2(p.x - pl.c.x, p.z - pl.c.z);
                    if (off.magnitude < 1.8f)
                    {
                        off = (off.magnitude > 0.01f ? off.normalized : new Vector2(1, 1).normalized) * 2.2f;
                        p.x = pl.c.x + off.x;
                        p.z = pl.c.z + off.y;
                    }
                }
            }
            if (new Vector2(p.x, p.z).magnitude < 1.8f)
            {
                p.x = 2.2f;
                p.z = 0f;
            }
            // 바위·야자수 안에 생기지 않게 바깥으로 밀어낸다
            foreach (Vector3 r in Concat(Rocks, Palms))
            {
                var flat = new Vector2(p.x - r.x, p.z - r.z);
                float keep = (r.y > 0f ? r.y * 0.5f : 0.4f) + 1.2f;
                if (flat.magnitude < keep)
                {
                    Vector2 dir = flat.magnitude > 0.01f ? flat.normalized : new Vector2(1, 1).normalized;
                    Vector2 q = new Vector2(r.x, r.z) + dir * keep;
                    p.x = Mathf.Clamp(q.x, -Half + 2, Half - 2);
                    p.z = Mathf.Clamp(q.y, -Half + 2, Half - 2);
                }
            }
            return G(new Vector3(Mathf.Round(p.x * 100f) / 100f, Mathf.Round(p.y * 100f) / 100f, Mathf.Round(p.z * 100f) / 100f));
        }

        static IEnumerable<Vector3> Concat(Vector3[] a, Vector3[] b)
        {
            foreach (Vector3 v in a) yield return v;
            foreach (Vector3 v in b) yield return v;
        }

        static List<float[]> Coins(Dictionary<string, object> state)
        {
            var list = new List<float[]>();
            Dictionary<string, object> extra = MiniJson.Obj(state, "extra");
            if (extra == null || !extra.TryGetValue("coins", out object co) || !(co is List<object> arr)) return list;
            foreach (object c in arr)
            {
                if (!(c is List<object> a) || a.Count < 5) continue;
                list.Add(new[] { System.Convert.ToSingle(a[0]), System.Convert.ToSingle(a[1]), System.Convert.ToSingle(a[2]), System.Convert.ToSingle(a[3]), System.Convert.ToSingle(a[4]) });
            }
            return list;
        }

        public override void ApplyModeState(Dictionary<string, object> state)
        {
            if (Headless) return;
            List<float[]> coins = Coins(state);
            while (_coinNodes.Count < coins.Count)
            {
                var root = new GameObject("Coin").transform;
                root.SetParent(transform, false);
                var disc = new GameObject("Disc");
                disc.transform.SetParent(root, false);
                disc.transform.localRotation = Quaternion.Euler(90, 0, 0);
                disc.AddComponent<MeshFilter>().sharedMesh = CylinderMesh(0.45f, 0.45f, 0.12f, 20);
                disc.AddComponent<MeshRenderer>();
                _coinNodes.Add(root);
                _coinValues.Add(0);
            }
            for (int i = 0; i < _coinNodes.Count; i++)
            {
                Transform node = _coinNodes[i];
                if (i >= coins.Count)
                {
                    node.gameObject.SetActive(false);
                    continue;
                }
                float[] c = coins[i];
                node.localPosition = new Vector3(c[0], c[1], c[2]);
                if (c[3] < 0.5f && node.gameObject.activeSelf && _coinValues[i] > 0)
                    Game.Fx.Burst(node.position, CoinColor(_coinValues[i]), _coinValues[i] >= 3 ? 14 : 7);
                node.gameObject.SetActive(c[3] > 0.5f);
                int v = (int)c[4];
                if (_coinValues[i] == v) continue;
                _coinValues[i] = v;
                // 금화 1 · 보석 3(하늘색, 크게) · 황금 별 5 · 전설 보물상자 10
                float scale = v >= 10 ? 2.6f : v >= 5 ? 2.2f : v >= 3 ? 1.5f : 1f;
                node.localScale = Vector3.one * scale;
                node.GetComponentInChildren<MeshRenderer>(true).sharedMaterial = Mat(CoinColor(v));
            }
        }

        static Color CoinColor(int v) => v >= 10 ? new Color(0.85f, 0.5f, 1.0f) : v >= 5 ? new Color(1.0f, 0.95f, 0.4f) : v >= 3 ? new Color(0.45f, 0.85f, 1.0f) : new Color(1.0f, 0.8f, 0.25f);

        void Update()
        {
            foreach (Transform n in _coinNodes) n.Rotate(0, Time.deltaTime * 170f, 0, Space.World);
        }

        public override Vector3? GetBotTarget(Vector3 pos, Dictionary<string, object> state, int myId)
        {
            Vector3? best = null;
            float bestD = float.PositiveInfinity;
            foreach (float[] c in Coins(state))
            {
                if (c[3] < 0.5f) continue;
                var p = new Vector3(c[0], c[1] - 1f, c[2]);
                float d = Vector3.Distance(pos, p);
                if (d < bestD)
                {
                    bestD = d;
                    best = p;
                }
            }
            return best == null ? (Vector3?)null : RouteUp(pos, best.Value);
        }

        /// <summary>점프로 못 오르는 발판 위 보물이면 비탈로 돌아간다: 땅에서는 비탈 밑, 비탈에 올라섰으면 꼭대기</summary>
        static Vector3 RouteUp(Vector3 pos, Vector3 target)
        {
            if (target.y - pos.y <= BotJumpReach) return target;
            foreach (var r in Ramps)
            {
                Vector3 pc = G(Platforms[r.platform].c);
                if (Mathf.Abs(target.x - pc.x) > 3.2f || Mathf.Abs(target.z - pc.z) > 3.2f) continue;
                Vector3 foot = G(r.foot), top = G(r.top);
                bool inLane = Mathf.Abs(pos.x - foot.x) < 1.4f
                    && pos.z >= Mathf.Min(foot.z, top.z) - 0.3f && pos.z <= Mathf.Max(foot.z, top.z) + 0.3f;
                bool atFoot = new Vector2(pos.x - foot.x, pos.z - foot.z).magnitude < 1.2f;
                return inLane && (pos.y > 0.3f || atFoot) ? top : foot;
            }
            return target;
        }
    }
}
