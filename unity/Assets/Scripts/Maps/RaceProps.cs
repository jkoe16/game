using System.Collections.Generic;
using PartyWorld.Game;
using PartyWorld.Sound;
using UnityEngine;

namespace PartyWorld.Maps
{
    /// <summary>
    /// 레이스의 바나나와 날아가는 물풍선을 그린다 (클라이언트). 서버 상태의 traps [번호, x, y, z] 와
    /// shots [번호, 시작 xyz, 도착 xyz, 시작 틱, 도착 틱] 을 보고 그리기만 하고, 맞았는지는 서버가 정한다.
    /// </summary>
    public class RaceProps : MonoBehaviour
    {
        static readonly Color Spring = new Color(1f, 0.4f, 0.55f), SpringTop = new Color(0.45f, 0.85f, 0.6f);
        static readonly Color Peel = new Color(1f, 0.85f, 0.2f), PeelDark = new Color(0.75f, 0.55f, 0.2f), Water = new Color(0.35f, 0.7f, 1f);

        public GameClient Client;

        class Flying
        {
            public Transform T;
            public Vector3 From, To;
            public int Start, End;
        }

        readonly Dictionary<int, Transform> _bananas = new Dictionary<int, Transform>();
        readonly Dictionary<int, Flying> _shots = new Dictionary<int, Flying>();
        readonly HashSet<int> _done = new HashSet<int>();
        readonly Dictionary<Color, Material> _mats = new Dictionary<Color, Material>();
        float _tick;

        public int BananaCount => _bananas.Count;
        public int ShotCount => _shots.Count;

        static List<float[]> Read(Dictionary<string, object> extra, string key, int size)
        {
            var list = new List<float[]>();
            if (extra == null || !extra.TryGetValue(key, out object o) || !(o is List<object> rows)) return list;
            foreach (object row in rows)
            {
                if (!(row is List<object> a) || a.Count < size) continue;
                var f = new float[size];
                for (int i = 0; i < size; i++) f[i] = System.Convert.ToSingle(a[i]);
                list.Add(f);
            }
            return list;
        }

        public void Apply(Dictionary<string, object> state)
        {
            Dictionary<string, object> extra = Auth.MiniJson.Obj(state, "extra");
            var keep = new HashSet<int>();
            foreach (float[] t in Read(extra, "traps", 5))
            {
                int id = (int)t[0];
                keep.Add(id);
                if (_bananas.ContainsKey(id)) continue;
                var at = new Vector3(t[1], t[2], t[3]);
                _bananas[id] = t[4] > 0.5f ? Coil(at) : Banana(at);
                Fx.Dust(at, 4);
            }
            foreach (int id in new List<int>(_bananas.Keys))
            {
                if (keep.Contains(id)) continue;
                Fx.Burst(_bananas[id].position + Vector3.up * 0.3f, Peel, 10, 5f, 0.2f);
                Destroy(_bananas[id].gameObject);
                _bananas.Remove(id);
            }
            foreach (float[] s in Read(extra, "shots", 9))
            {
                int id = (int)s[0];
                if (_shots.ContainsKey(id) || _done.Contains(id)) continue;
                var f = new Flying { From = new Vector3(s[1], s[2], s[3]), To = new Vector3(s[4], s[5], s[6]), Start = (int)s[7], End = (int)s[8], T = Balloon() };
                f.T.position = f.From;
                _shots[id] = f;
                GameAudio.Play(Sfx.Shove, 0.7f * Nearness(f.From));
            }
            if (_shots.Count == 0 && Read(extra, "shots", 9).Count == 0) _done.Clear();
        }

        void Update()
        {
            if (Client == null) return;
            // 상태는 띄엄띄엄 오므로 틱을 이어서 센다
            _tick += Time.deltaTime * 60f;
            if (Mathf.Abs(_tick - Client.LatestTick) > 8f) _tick = Client.LatestTick;
            foreach (int id in new List<int>(_shots.Keys))
            {
                Flying f = _shots[id];
                float u = Mathf.Clamp01((_tick - f.Start) / Mathf.Max(1, f.End - f.Start));
                float high = 1.5f + Vector3.Distance(f.From, f.To) * 0.18f;
                f.T.position = Vector3.Lerp(f.From, f.To, u) + Vector3.up * (4f * high * u * (1f - u));
                f.T.Rotate(220f * Time.deltaTime, 160f * Time.deltaTime, 0f);
                if (u < 1f) continue;
                Fx.Burst(f.To + Vector3.up * 0.4f, Water, 26, 8f, 0.34f);
                Fx.Burst(f.To + Vector3.up * 0.4f, Color.white, 8, 6f, 0.2f);
                GameAudio.Play(Sfx.Splash, Nearness(f.To));
                Destroy(f.T.gameObject);
                _shots.Remove(id);
                _done.Add(id);
            }
        }

        float Nearness(Vector3 at) =>
            Client == null || Client.LocalBody == null ? 0f : Mathf.Clamp01(1.2f - Vector3.Distance(at, Client.LocalBody.transform.position) / 25f);

        // ------------------------------------------------------------------ 모양

        Transform Banana(Vector3 at)
        {
            Transform root = new GameObject("Banana").transform;
            root.SetParent(transform, false);
            root.position = at;
            // 벗겨진 껍질 네 갈래 + 가운데 꼭지
            for (int i = 0; i < 4; i++)
            {
                Quaternion turn = Quaternion.Euler(0f, 45f + 90f * i, 0f);
                Part(root, turn * new Vector3(0f, 0.2f, 0.24f), turn * Quaternion.Euler(28f, 0f, 0f), new Vector3(0.24f, 0.12f, 0.52f), Peel);
                Part(root, turn * new Vector3(0f, 0.07f, 0.5f), turn * Quaternion.Euler(5f, 0f, 0f), new Vector3(0.18f, 0.1f, 0.22f), PeelDark);
            }
            Part(root, new Vector3(0f, 0.36f, 0f), Quaternion.identity, new Vector3(0.28f, 0.3f, 0.28f), Peel);
            Part(root, new Vector3(0f, 0.55f, 0f), Quaternion.identity, new Vector3(0.1f, 0.18f, 0.1f), PeelDark);
            return root;
        }

        /// <summary>용수철 함정: 납작한 고리를 쌓고 위에 초록 발판</summary>
        Transform Coil(Vector3 at)
        {
            Transform root = new GameObject("Spring").transform;
            root.SetParent(transform, false);
            root.position = at;
            for (int i = 0; i < 4; i++) Part(root, new Vector3(0f, 0.08f + 0.11f * i, 0f), Quaternion.Euler(0f, 0f, i % 2 == 0 ? 8f : -8f), new Vector3(0.72f, 0.09f, 0.72f), Spring);
            Part(root, new Vector3(0f, 0.52f, 0f), Quaternion.identity, new Vector3(0.95f, 0.14f, 0.95f), SpringTop);
            return root;
        }

        Transform Balloon()
        {
            Transform root = new GameObject("WaterBalloon").transform;
            root.SetParent(transform, false);
            Part(root, Vector3.zero, Quaternion.identity, new Vector3(0.75f, 0.85f, 0.75f), Water);
            Part(root, new Vector3(-0.16f, 0.2f, -0.24f), Quaternion.identity, Vector3.one * 0.2f, Color.white);
            Part(root, new Vector3(0f, -0.46f, 0f), Quaternion.identity, new Vector3(0.2f, 0.14f, 0.2f), new Color(0.2f, 0.5f, 0.9f));
            return root;
        }

        void Part(Transform parent, Vector3 pos, Quaternion rot, Vector3 scale, Color color)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Collider col = go.GetComponent<Collider>();
            col.enabled = false; // Destroy는 프레임 끝에 일어나므로 그 전에도 부딪히지 않게
            Destroy(col);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            if (!_mats.TryGetValue(color, out Material m)) _mats[color] = m = GameMap.NewLit(color);
            go.GetComponent<Renderer>().sharedMaterial = m;
        }
    }
}
