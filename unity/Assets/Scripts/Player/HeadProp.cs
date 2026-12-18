using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Player
{
    /// <summary>
    /// 머리 위에 떠 있는 표시: 폭탄 돌리기의 폭탄(시간이 줄수록 빨리 깜빡인다), 보물 수집 1등의 왕관,
    /// 리본 뺏기의 리본, 팀 공놀이의 팀 색 별
    /// </summary>
    public class HeadProp : MonoBehaviour
    {
        static readonly Color BombDark = new Color(0.16f, 0.15f, 0.22f), BombHot = new Color(1f, 0.25f, 0.2f);
        public const int MarkNone = 0, MarkRibbon = 1, MarkRed = 2, MarkBlue = 3;

        Transform _bomb, _crown, _ribbon, _team;
        Renderer _ball, _spark, _teamStar;
        float _left = -1f;
        float _beat;
        int _mark;

        public void Show(float bombSeconds, bool crown, int mark = MarkNone)
        {
            _left = bombSeconds;
            _mark = mark;
            if (bombSeconds >= 0f && _bomb == null) BuildBomb();
            if (crown && _crown == null) BuildCrown();
            if (mark == MarkRibbon && _ribbon == null) BuildRibbon();
            if ((mark == MarkRed || mark == MarkBlue) && _team == null) BuildTeam();
            if (_bomb != null) _bomb.gameObject.SetActive(bombSeconds >= 0f);
            if (_crown != null) _crown.gameObject.SetActive(crown && bombSeconds < 0f);
            if (_ribbon != null) _ribbon.gameObject.SetActive(mark == MarkRibbon);
            if (_team != null)
            {
                _team.gameObject.SetActive(mark == MarkRed || mark == MarkBlue);
                if (mark == MarkRed || mark == MarkBlue) _teamStar.sharedMaterial = Mat(mark == MarkRed ? new Color(1f, 0.4f, 0.45f) : new Color(0.4f, 0.62f, 1f));
            }
        }

        void Update()
        {
            if (_ribbon != null && _ribbon.gameObject.activeSelf)
            {
                _ribbon.localPosition = new Vector3(0f, 0.2f + Mathf.Sin(Time.time * 4f) * 0.06f, 0f);
                _ribbon.localRotation = Quaternion.Euler(0f, Time.time * 120f, Mathf.Sin(Time.time * 6f) * 8f);
            }
            if (_team != null && _team.gameObject.activeSelf) _team.localRotation = Quaternion.Euler(0f, Time.time * 90f, 0f);
            if (_crown != null && _crown.gameObject.activeSelf)
            {
                _crown.localPosition = new Vector3(0f, 0.12f + Mathf.Sin(Time.time * 3f) * 0.05f, 0f);
                _crown.localRotation = Quaternion.Euler(0f, Time.time * 80f, 0f);
            }
            if (_bomb == null || !_bomb.gameObject.activeSelf) return;
            _beat += Time.deltaTime * Mathf.Lerp(7f, 1.6f, Mathf.Clamp01(_left / 8f)); // 초당 깜빡임
            float k = 1f - _beat % 1f;
            _ball.sharedMaterial = Mat(k > 0.6f ? BombHot : BombDark);
            _bomb.localScale = Vector3.one * (1f + 0.22f * k);
            _spark.transform.localScale = Vector3.one * Random.Range(0.14f, 0.26f);
        }

        void BuildBomb()
        {
            _bomb = new GameObject("Bomb").transform;
            _bomb.SetParent(transform, false);
            _bomb.localPosition = new Vector3(0f, 0.4f, 0f);
            _ball = Part(_bomb, Solid(PrimitiveType.Sphere), Vector3.zero, Vector3.one * 0.8f, BombDark);
            Part(_bomb, Tube(), new Vector3(0f, 0.42f, 0f), new Vector3(0.24f, 0.07f, 0.24f), new Color(0.5f, 0.5f, 0.6f));
            Part(_bomb, Tube(), new Vector3(0.05f, 0.56f, 0f), new Vector3(0.05f, 0.1f, 0.05f), new Color(0.95f, 0.85f, 0.65f)).transform.localRotation = Quaternion.Euler(0f, 0f, -25f);
            _spark = Part(_bomb, Solid(PrimitiveType.Sphere), new Vector3(0.1f, 0.68f, 0f), Vector3.one * 0.2f, new Color(1f, 0.8f, 0.25f));
        }

        void BuildCrown()
        {
            var gold = new Color(1f, 0.8f, 0.2f);
            _crown = new GameObject("Crown").transform;
            _crown.SetParent(transform, false);
            Part(_crown, Tube(), Vector3.zero, new Vector3(0.56f, 0.08f, 0.56f), gold);
            for (int i = 0; i < 6; i++)
            {
                float a = Mathf.PI * 2f * i / 6f;
                var p = new Vector3(Mathf.Sin(a) * 0.24f, 0.15f, Mathf.Cos(a) * 0.24f);
                Part(_crown, Solid(PrimitiveType.Cube), p, new Vector3(0.12f, 0.2f, 0.06f), gold).transform.localRotation = Quaternion.Euler(0f, a * Mathf.Rad2Deg, 0f);
                Part(_crown, Solid(PrimitiveType.Sphere), p + Vector3.up * 0.13f, Vector3.one * 0.1f, i % 2 == 0 ? new Color(1f, 0.35f, 0.5f) : new Color(0.4f, 0.75f, 1f));
            }
        }

        /// <summary>리본: 가운데 매듭 + 양쪽 고리 + 늘어진 꼬리 두 가닥</summary>
        void BuildRibbon()
        {
            var pink = new Color(1f, 0.38f, 0.62f);
            _ribbon = new GameObject("Ribbon").transform;
            _ribbon.SetParent(transform, false);
            Part(_ribbon, Solid(PrimitiveType.Sphere), Vector3.zero, new Vector3(0.2f, 0.2f, 0.2f), Color.Lerp(pink, Color.white, 0.2f));
            foreach (float s in new[] { -1f, 1f })
            {
                Part(_ribbon, Solid(PrimitiveType.Sphere), new Vector3(s * 0.24f, 0.04f, 0f), new Vector3(0.34f, 0.24f, 0.1f), pink).transform.localRotation = Quaternion.Euler(0f, 0f, s * 20f);
                Part(_ribbon, Solid(PrimitiveType.Cube), new Vector3(s * 0.1f, -0.2f, 0f), new Vector3(0.08f, 0.3f, 0.03f), pink).transform.localRotation = Quaternion.Euler(0f, 0f, s * 18f);
            }
        }

        /// <summary>팀 표시: 팀 색 마름모 별</summary>
        void BuildTeam()
        {
            _team = new GameObject("Team").transform;
            _team.SetParent(transform, false);
            _team.localPosition = new Vector3(0f, 0.25f, 0f);
            _teamStar = Part(_team, Solid(PrimitiveType.Cube), Vector3.zero, new Vector3(0.26f, 0.26f, 0.26f), Color.white);
            _teamStar.transform.localRotation = Quaternion.Euler(45f, 0f, 45f);
        }

        static readonly System.Collections.Generic.Dictionary<Color, Material> Mats = new System.Collections.Generic.Dictionary<Color, Material>();

        static Material Mat(Color c)
        {
            if (!Mats.TryGetValue(c, out Material m) || m == null) Mats[c] = m = GameMap.NewLit(c);
            return m;
        }

        static Mesh _tube;

        /// <summary>유니티 원기둥은 캡슐 충돌체가 딸려 오는데 웹 빌드에서 빠질 수 있어 모양만 만든다 (지름 1, 높이 2)</summary>
        static GameObject Tube()
        {
            if (_tube == null) _tube = GameMap.CylinderMesh(0.5f, 0.5f, 2f, 18);
            var go = new GameObject("Tube");
            go.AddComponent<MeshFilter>().sharedMesh = _tube;
            go.AddComponent<MeshRenderer>();
            return go;
        }

        static GameObject Solid(PrimitiveType shape)
        {
            GameObject go = GameObject.CreatePrimitive(shape);
            Collider col = go.GetComponent<Collider>();
            col.enabled = false; // Destroy는 프레임 끝에 일어나므로 그 전에도 부딪히지 않게
            Destroy(col);
            return go;
        }

        static Renderer Part(Transform parent, GameObject go, Vector3 pos, Vector3 scale, Color color)
        {
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = Mat(color);
            return r;
        }
    }
}
