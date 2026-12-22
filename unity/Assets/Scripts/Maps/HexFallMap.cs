using System.Collections.Generic;
using System.Text;
using PartyWorld.Auth;
using UnityEngine;

namespace PartyWorld.Maps
{
    /// <summary>
    /// 육각 타일 3층. 타일마다 사라질 틱(0 = 아직 안 밟음)만 있으면 서버와 화면이 같은 바닥을 계산한다.
    /// 상태는 작게 보낸다: 사라졌거나 사라질 타일은 비트(16진 글자), 최근 것만 틱을 함께.
    /// </summary>
    public class HexFallMap : GameMap
    {
        public const int WarnTicks = 36;
        const int Layers = 3, Rings = 4, RecentTicks = 120;
        const float R = 1.45f, LayerGap = 5f, Thick = 0.5f;
        static readonly Color[] LayerColors = { new Color(1f, 0.62f, 0.76f), new Color(1f, 0.84f, 0.4f), new Color(0.5f, 0.78f, 1f) };
        static readonly Color Hot = new Color(1f, 0.97f, 0.9f);

        class Tile
        {
            public Vector3 Top; // Unity 좌표, 윗면 가운데
            public int Layer, Vanish;
            public bool Solid = true, Warned;
            public Collider Col;
            public Transform Node;
            public Renderer Rend;
        }

        readonly List<Tile> _tiles = new List<Tile>();

        public int Count => _tiles.Count;
        public int VanishAt(int i) => _tiles[i].Vanish;
        public Vector3 Top(int i) => _tiles[i].Top;

        public override void Build()
        {
            MapId = "hex_tower";
            DisplayName = "육각 타워";
            KillHeight = -Layers * LayerGap - 3f;
            SkyColor = new Color(0.62f, 0.6f, 1f);

            float w = Mathf.Sqrt(3f) * R;
            Mesh solid = CylinderMesh(R, R, Thick, 6), shown = CylinderMesh(R * 0.95f, R * 0.95f, Thick, 6);
            // 꼭짓점이 앞뒤(z)를 보게 놓는다
            Vector3 v0 = solid.vertices[0];
            float turn = Mathf.Abs(v0.x) > 0.01f && Mathf.Abs(v0.z) < 0.01f ? 30f : 0f;
            for (int layer = 0; layer < Layers; layer++)
            for (int q = -Rings; q <= Rings; q++)
            for (int r = Mathf.Max(-Rings, -q - Rings); r <= Mathf.Min(Rings, -q + Rings); r++)
            {
                var top = new Vector3(w * (q + r * 0.5f), -layer * LayerGap, 1.5f * R * r);
                var go = new GameObject("Hex");
                go.transform.SetParent(transform, false);
                go.transform.localPosition = top + Vector3.down * (Thick * 0.5f);
                go.transform.localRotation = Quaternion.Euler(0f, turn, 0f);
                var mc = go.AddComponent<MeshCollider>();
                mc.sharedMesh = solid;
                mc.convex = true;
                var t = new Tile { Top = top, Layer = layer, Col = mc };
                if (!Headless)
                {
                    t.Node = new GameObject("Look").transform;
                    t.Node.SetParent(go.transform, false);
                    t.Node.gameObject.AddComponent<MeshFilter>().sharedMesh = shown;
                    t.Rend = t.Node.gameObject.AddComponent<MeshRenderer>();
                    t.Rend.sharedMaterial = LayerMat(t);
                }
                _tiles.Add(t);
            }
            for (int i = 0; i < 8; i++)
            {
                float a = Mathf.PI * 2f * i / 8f + 0.2f;
                SpawnPoints.Add(G(Mathf.Sin(a) * 6.5f, 0.5f, Mathf.Cos(a) * 6.5f));
            }
            AddSpectatorStand(19f, 4f);
            if (Headless) return;
            for (int i = 0; i < 6; i++)
            {
                float a = Mathf.PI * 2f * i / 6f;
                AddCone(new Vector3(Mathf.Sin(a) * 17f, -7f, Mathf.Cos(a) * 17f), 0.5f, 0.8f, 24f, new Color(0.86f, 0.84f, 1f), 12);
                AddSphere(new Vector3(Mathf.Sin(a) * 17f, 5.6f, Mathf.Cos(a) * 17f), 1f, LayerColors[i % 3]);
            }
            AddCone(new Vector3(0, KillHeight - 3f, 0), 30f, 30f, 0.4f, new Color(0.45f, 0.4f, 0.85f), 48);
        }

        Material LayerMat(Tile t)
        {
            int check = Mathf.RoundToInt(t.Top.z / (1.5f * R)) & 1;
            return Mat(check == 0 ? LayerColors[t.Layer] : Color.Lerp(LayerColors[t.Layer], Color.white, 0.22f));
        }

        public void Clear()
        {
            foreach (Tile t in _tiles) t.Vanish = 0;
        }

        public void Touch(int i, int vanishTick) => _tiles[i].Vanish = vanishTick;

        static bool SolidAt(Tile t, int tick) => t.Vanish == 0 || tick < t.Vanish;

        /// <summary>서 있는 타일 (-1 = 공중). 가장자리에 걸쳐 버티지 못하게, 아직 있는 타일 중 가장 가까운 것을 고른다</summary>
        public int StoodOn(Vector3 p, int tick)
        {
            int best = -1;
            float bestD = (R + 0.4f) * (R + 0.4f);
            for (int i = 0; i < _tiles.Count; i++)
            {
                Tile t = _tiles[i];
                float dy = p.y - t.Top.y;
                if (dy < -0.15f || dy > 0.2f || !SolidAt(t, tick)) continue;
                float d = new Vector2(p.x - t.Top.x, p.z - t.Top.z).sqrMagnitude;
                if (d >= bestD) continue;
                bestD = d;
                best = i;
            }
            return best;
        }

        public Dictionary<string, object> Pack(int tick)
        {
            var bits = new StringBuilder();
            var soon = new List<object>();
            for (int i = 0; i < _tiles.Count; i += 4)
            {
                int n = 0;
                for (int k = 0; k < 4 && i + k < _tiles.Count; k++) if (_tiles[i + k].Vanish != 0) n |= 1 << k;
                bits.Append("0123456789abcdef"[n]);
            }
            for (int i = 0; i < _tiles.Count; i++)
            {
                if (_tiles[i].Vanish <= tick - RecentTicks || _tiles[i].Vanish == 0) continue;
                soon.Add(i);
                soon.Add(_tiles[i].Vanish);
            }
            return new Dictionary<string, object> { { "gone", bits.ToString() }, { "soon", soon } };
        }

        public override void ApplyModeState(Dictionary<string, object> state)
        {
            Dictionary<string, object> hex = MiniJson.Obj(MiniJson.Obj(state, "extra"), "hex");
            if (hex == null) return;
            string bits = MiniJson.Str(hex, "gone");
            for (int i = 0; i < _tiles.Count && i / 4 < bits.Length; i++)
            {
                bool gone = (System.Convert.ToInt32(bits.Substring(i / 4, 1), 16) & (1 << (i % 4))) != 0;
                if (!gone) _tiles[i].Vanish = 0;
                else if (_tiles[i].Vanish == 0) _tiles[i].Vanish = 1; // 오래전에 사라진 타일 (늦게 들어온 사람)
            }
            if (!(hex.TryGetValue("soon", out object o) && o is List<object> soon)) return;
            for (int k = 0; k + 1 < soon.Count; k += 2)
            {
                int i = System.Convert.ToInt32(soon[k]);
                if (i >= 0 && i < _tiles.Count) _tiles[i].Vanish = System.Convert.ToInt32(soon[k + 1]);
            }
        }

        protected override void OnUpdateWorld(int tick)
        {
            for (int i = 0; i < _tiles.Count; i++)
            {
                Tile t = _tiles[i];
                bool solid = SolidAt(t, tick);
                if (solid != t.Solid)
                {
                    t.Solid = solid;
                    t.Col.enabled = solid;
                    if (t.Rend != null) t.Rend.enabled = solid;
                }
                if (t.Rend == null) continue;
                bool warn = solid && t.Vanish != 0;
                if (warn != t.Warned)
                {
                    t.Warned = warn;
                    t.Rend.sharedMaterial = warn ? Mat(Hot) : LayerMat(t);
                    if (!warn) t.Node.localScale = Vector3.one;
                }
                if (warn)
                {
                    float k = Mathf.Clamp01((t.Vanish - tick) / (float)WarnTicks);
                    t.Node.localScale = new Vector3(0.55f + 0.45f * k, 1f, 0.55f + 0.45f * k);
                }
            }
        }

        /// <summary>봇: 같은 층에서 아직 있는 이웃 타일 중 둘레가 넉넉한 쪽으로 계속 옮겨 다닌다</summary>
        public override Vector3? GetBotTarget(Vector3 pos, Dictionary<string, object> state, int myId)
        {
            Vector3? best = null;
            float bestScore = float.NegativeInfinity;
            for (int i = 0; i < _tiles.Count; i++)
            {
                Tile t = _tiles[i];
                if (t.Vanish != 0 || Mathf.Abs(pos.y - t.Top.y) > 1.5f) continue;
                float d = new Vector2(pos.x - t.Top.x, pos.z - t.Top.z).magnitude;
                if (d < R * 0.9f || d > R * 4.2f) continue;
                int around = 0;
                foreach (Tile n in _tiles)
                    if (n.Layer == t.Layer && n.Vanish == 0 && (n.Top - t.Top).sqrMagnitude < 3.5f * R * R) around++;
                float score = around * 0.8f - d * 1.2f + (i * 31 + myId * 17) % 7 * 0.25f;
                if (score <= bestScore) continue;
                bestScore = score;
                best = t.Top;
            }
            return best;
        }
    }
}
