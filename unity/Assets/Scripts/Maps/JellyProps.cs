using System.Collections.Generic;
using PartyWorld.Game;
using PartyWorld.Sound;
using UnityEngine;

namespace PartyWorld.Maps
{
    /// <summary>
    /// 협동의 젤리 몬스터를 그린다 (클라이언트). 서버가 보낸 구간(CoopMode.JellyState)을 이어 통통 튀게 보여 주기만 하고,
    /// 닿았는지·날아갔는지는 서버가 정한다.
    /// </summary>
    public class JellyProps : MonoBehaviour
    {
        static readonly Color[] Colors = { new Color(0.4f, 0.85f, 0.5f), new Color(1f, 0.55f, 0.7f), new Color(0.4f, 0.75f, 1f), new Color(1f, 0.75f, 0.3f) };
        static readonly Color KingColor = new Color(0.66f, 0.42f, 0.95f), Gold = new Color(1f, 0.82f, 0.25f), Ink = new Color(0.15f, 0.13f, 0.25f);

        public GameClient Client;

        class Blob
        {
            public Transform Root, Body;
            public Vector3 From, To;
            public int T0, T1, Hp;
            public bool King, Flung;
            public float Born, Wobble;
            public Color Color;
        }

        readonly Dictionary<int, Blob> _blobs = new Dictionary<int, Blob>();
        readonly Dictionary<Color, Material> _mats = new Dictionary<Color, Material>();
        float _tick;

        public int Count => _blobs.Count;

        public void Apply(Dictionary<string, object> extra)
        {
            var keep = new HashSet<int>();
            if (extra != null && extra.TryGetValue("jellies", out object o) && o is List<object> rows)
            {
                foreach (object row in rows)
                {
                    if (!(row is List<object> a) || a.Count < 10) continue;
                    var f = new float[10];
                    for (int i = 0; i < 10; i++) f[i] = System.Convert.ToSingle(a[i]);
                    int id = System.Convert.ToInt32(a[0]);
                    keep.Add(id);
                    if (!_blobs.TryGetValue(id, out Blob b)) _blobs[id] = b = Make(id, f[1] > 0.5f, new Vector3(f[2], 0f, f[3]));
                    b.From = new Vector3(f[2], 0f, f[3]);
                    b.To = new Vector3(f[4], 0f, f[5]);
                    b.T0 = System.Convert.ToInt32(a[6]);
                    b.T1 = System.Convert.ToInt32(a[7]);
                    bool flung = f[8] > 0.5f;
                    if (flung && !b.Flung)
                    {
                        Fx.Burst(b.Root.position + Vector3.up * 0.6f, b.Color, b.King ? 24 : 14, 8f, 0.26f);
                        GameAudio.Play(Sfx.Bam, 0.8f * Nearness(b.Root.position));
                        b.Wobble = 1f;
                    }
                    b.Flung = flung;
                    b.Hp = (int)f[9];
                }
            }
            foreach (int id in new List<int>(_blobs.Keys))
            {
                if (keep.Contains(id)) continue;
                Blob b = _blobs[id];
                Fx.Burst(b.Root.position + Vector3.up * 0.6f, b.Color, b.King ? 40 : 20, b.King ? 10f : 7f, b.King ? 0.42f : 0.28f);
                GameAudio.Play(Sfx.Jelly, Nearness(b.Root.position));
                Destroy(b.Root.gameObject);
                _blobs.Remove(id);
            }
        }

        void Update()
        {
            if (Client == null) return;
            // 상태는 띄엄띄엄 오므로 틱을 이어서 센다
            _tick += Time.deltaTime * 60f;
            if (Mathf.Abs(_tick - Client.LatestTick) > 8f) _tick = Client.LatestTick;
            foreach (Blob b in _blobs.Values)
            {
                float u = b.T1 > b.T0 ? Mathf.Clamp01((_tick - b.T0) / (b.T1 - b.T0)) : 1f;
                float arc = 4f * u * (1f - u);
                b.Root.position = Vector3.Lerp(b.From, b.To, u) + Vector3.up * (arc * (b.Flung ? 1.8f : b.King ? 0.7f : 0.8f));
                Vector3 go = b.To - b.From;
                // 솟아날 때 커지고, 뜰 때 길쭉하고, 내려앉으면 납작하게 출렁인다
                float rise = Mathf.Clamp01((Time.time - b.Born) / 0.5f);
                b.Wobble = Mathf.MoveTowards(b.Wobble, 0f, Time.deltaTime * 1.5f);
                float idle = Mathf.Sin(Time.time * 7f + b.Born * 10f) * (0.06f + 0.2f * b.Wobble);
                float tall = 1f + (u < 1f ? 0.28f * arc : -0.12f) + idle;
                float size = (b.King ? 2.1f : 1f) * Mathf.Sin(rise * Mathf.PI * 0.5f);
                b.Body.localScale = new Vector3(size / Mathf.Sqrt(tall), size * tall, size / Mathf.Sqrt(tall));
                if (b.Flung)
                {
                    b.Body.Rotate(620f * Time.deltaTime, 0f, 0f, Space.Self);
                    continue;
                }
                b.Body.localRotation = Quaternion.identity;
                if (go.sqrMagnitude > 0.05f) b.Root.rotation = Quaternion.Slerp(b.Root.rotation, Quaternion.LookRotation(go), Time.deltaTime * 10f);
            }
        }

        float Nearness(Vector3 at) =>
            Client == null || Client.LocalBody == null ? 0f : Mathf.Clamp01(1.2f - Vector3.Distance(at, Client.LocalBody.transform.position) / 25f);

        // ------------------------------------------------------------------ 모양

        Blob Make(int id, bool king, Vector3 at)
        {
            var b = new Blob { King = king, Born = Time.time, Color = king ? KingColor : Colors[id % Colors.Length] };
            b.Root = new GameObject(king ? "KingJelly" : "Jelly").transform;
            b.Root.SetParent(transform, false);
            b.Root.position = at;
            b.Body = new GameObject("Body").transform;
            b.Body.SetParent(b.Root, false);
            b.Body.localScale = Vector3.zero;
            Color dark = Color.Lerp(b.Color, Ink, 0.25f);
            Part(b.Body, new Vector3(0f, 0.42f, 0f), new Vector3(1.1f, 0.9f, 1.1f), b.Color);
            Part(b.Body, new Vector3(0f, 0.14f, 0f), new Vector3(1.28f, 0.3f, 1.28f), dark);
            Part(b.Body, new Vector3(-0.22f, 0.72f, 0.12f), new Vector3(0.26f, 0.16f, 0.2f), Color.Lerp(b.Color, Color.white, 0.75f));
            foreach (float x in new[] { -0.2f, 0.2f })
            {
                Part(b.Body, new Vector3(x, 0.5f, 0.47f), new Vector3(0.24f, 0.28f, 0.14f), Color.white);
                Part(b.Body, new Vector3(x, 0.48f, 0.54f), new Vector3(0.12f, 0.16f, 0.08f), Ink);
            }
            Part(b.Body, new Vector3(0f, 0.29f, 0.54f), new Vector3(0.2f, 0.08f, 0.08f), Ink);
            if (king)
            {
                for (int i = 0; i < 6; i++)
                {
                    Vector3 r = Quaternion.Euler(0f, 60f * i, 0f) * Vector3.forward * 0.24f;
                    Part(b.Body, r + Vector3.up * 0.87f, new Vector3(0.15f, 0.12f, 0.15f), Gold);
                    Part(b.Body, r * 1.1f + Vector3.up * 0.98f, new Vector3(0.09f, 0.2f, 0.09f), Gold);
                }
            }
            Fx.Dust(at, king ? 12 : 6);
            return b;
        }

        void Part(Transform parent, Vector3 pos, Vector3 scale, Color color)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Collider col = go.GetComponent<Collider>();
            col.enabled = false; // Destroy는 프레임 끝에 일어나므로 그 전에도 부딪히지 않게
            Destroy(col);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            if (!_mats.TryGetValue(color, out Material m)) _mats[color] = m = GameMap.NewLit(color);
            go.GetComponent<Renderer>().sharedMaterial = m;
        }
    }
}
