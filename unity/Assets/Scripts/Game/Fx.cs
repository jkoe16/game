using System.Collections.Generic;
using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Game
{
    /// <summary>작은 조각이 톡 터지는 효과 (줍기·밀치기·착지). 조각은 돌려쓰고 개수에 상한이 있어 휴대폰에서도 가볍다.</summary>
    public class Fx : MonoBehaviour
    {
        const int MaxPieces = 90;

        class Piece
        {
            public Transform T;
            public Renderer R;
            public Vector3 Vel;
            public float Age, Life, Size, Gravity;
        }

        static Fx _instance;
        static readonly Dictionary<Color, Material> Mats = new Dictionary<Color, Material>();
        readonly List<Piece> _live = new List<Piece>();
        readonly Stack<Piece> _free = new Stack<Piece>();

        /// <summary>사방으로 튀는 조각</summary>
        public static void Burst(Vector3 pos, Color color, int count = 10, float speed = 4.5f, float size = 0.16f)
        {
            for (int i = 0; i < count; i++)
            {
                Vector3 d = Random.onUnitSphere;
                d.y = Mathf.Abs(d.y) * 0.8f + 0.4f;
                Spawn(pos, d * (speed * Random.Range(0.6f, 1.1f)), color, size * Random.Range(0.6f, 1.1f), Random.Range(0.4f, 0.65f), 14f);
            }
        }

        /// <summary>바닥에 깔리는 먼지</summary>
        public static void Dust(Vector3 pos, int count = 6)
        {
            for (int i = 0; i < count; i++)
            {
                float a = Random.value * Mathf.PI * 2f;
                Spawn(pos + Vector3.up * 0.1f, new Vector3(Mathf.Cos(a) * 2f, 0.7f, Mathf.Sin(a) * 2f), new Color(1f, 0.98f, 0.95f), Random.Range(0.12f, 0.22f), 0.35f, 1f);
            }
        }

        /// <summary>슬립스트림: 옆으로 스쳐 가는 바람 조각</summary>
        public static void Wind(Vector3 pos, Vector3 dir)
        {
            Vector3 side = Vector3.Cross(Vector3.up, dir) * (Random.value < 0.5f ? -1f : 1f);
            Spawn(pos + dir * 2.2f + side * Random.Range(0.6f, 1.1f) + Vector3.up * Random.Range(0.3f, 1.6f), dir * -9f, Color.white, Random.Range(0.08f, 0.15f), 0.4f, 0f);
        }

        static void Spawn(Vector3 pos, Vector3 vel, Color color, float size, float life, float gravity)
        {
            if (GameMap.Headless) return;
            if (_instance == null) _instance = new GameObject("Fx").AddComponent<Fx>();
            Fx fx = _instance;
            if (fx._live.Count >= MaxPieces) return;
            Piece p = fx._free.Count > 0 ? fx._free.Pop() : fx.MakePiece();
            if (!Mats.TryGetValue(color, out Material m) || m == null) Mats[color] = m = GameMap.NewLit(color);
            p.R.sharedMaterial = m;
            p.R.enabled = true;
            p.T.SetPositionAndRotation(pos, Random.rotation);
            p.T.localScale = Vector3.one * size;
            p.Vel = vel;
            p.Age = 0f;
            p.Life = life;
            p.Size = size;
            p.Gravity = gravity;
            fx._live.Add(p);
        }

        Piece MakePiece()
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Collider col = go.GetComponent<Collider>();
            col.enabled = false; // Destroy는 프레임 끝에 일어나므로 그 전에도 부딪히지 않게
            Destroy(col);
            go.transform.SetParent(transform, false);
            Renderer r = go.GetComponent<Renderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return new Piece { T = go.transform, R = r };
        }

        void Update()
        {
            float dt = Time.deltaTime;
            for (int i = _live.Count - 1; i >= 0; i--)
            {
                Piece p = _live[i];
                p.Age += dt;
                if (p.Age >= p.Life)
                {
                    p.R.enabled = false;
                    _free.Push(p);
                    _live.RemoveAt(i);
                    continue;
                }
                p.Vel += Vector3.down * (p.Gravity * dt);
                p.T.position += p.Vel * dt;
                p.T.Rotate(300f * dt, 220f * dt, 0f);
                p.T.localScale = Vector3.one * (p.Size * (1f - p.Age / p.Life));
            }
        }
    }
}
