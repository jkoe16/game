using System.Collections.Generic;
using UnityEngine;

namespace PartyWorld.Maps
{
    /// <summary>
    /// 맵 공통 기반 (Godot GameMap 이식, 필요한 도구만).
    /// 좌표는 Godot 맵 코드의 숫자를 그대로 받고 G()로 Unity 좌표로 바꾼다:
    /// Godot은 앞쪽이 -Z(오른손 좌표계), Unity는 +Z(왼손 좌표계)라서 z 부호를 바꾸면 모양이 거울처럼 뒤집히지 않는다.
    /// 회전도 같은 이유로 X·Y축 회전 부호를 바꾼다.
    /// 충돌(바닥·벽)은 서버와 클라이언트가 같아야 하므로 Headless(그래픽 없음)에서도 만들고, 장식은 그래픽이 있을 때만 만든다.
    /// </summary>
    public abstract partial class GameMap : MonoBehaviour
    {
        public string MapId = "";
        public string DisplayName = "";
        public float KillHeight = -25f;
        public readonly List<Vector3> SpawnPoints = new List<Vector3>();
        public Color SkyColor = new Color(0.45f, 0.68f, 0.98f);

        static Material _baseMaterial;
        static Shader _softShader;
        static Material _transparentBase;
        static Font _font;
        readonly Dictionary<Color, Material> _materials = new Dictionary<Color, Material>();
        readonly Dictionary<Color, Material> _groundMaterials = new Dictionary<Color, Material>();

        /// <summary>그래픽이 없는 환경 (전용 서버). 장식·글자를 만들지 않는다.</summary>
        /// <summary>밝기만 바꾼 색 (Color * 숫자는 투명도까지 바꿔 반투명 재질이 되므로 쓰지 않는다)</summary>
        public static Color Shade(Color c, float f) => new Color(Mathf.Clamp01(c.r * f), Mathf.Clamp01(c.g * f), Mathf.Clamp01(c.b * f), c.a);

        public static bool Headless => SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null;

        /// <summary>맵을 만든다. 서버·클라이언트 모두 같은 순서로 호출.</summary>
        public abstract void Build();

        public Vector3 GetSpawnPoint(int index)
        {
            if (SpawnPoints.Count == 0) return Vector3.up;
            int i = ((index % SpawnPoints.Count) + SpawnPoints.Count) % SpawnPoints.Count;
            return SpawnPoints[i];
        }

        // ------------------------------------------------------------ 좌표 변환

        /// <summary>Godot 좌표 → Unity 좌표</summary>
        public static Vector3 G(float x, float y, float z) => new Vector3(x, y, -z);
        public static Vector3 G(Vector3 godot) => new Vector3(godot.x, godot.y, -godot.z);
        /// <summary>Godot 회전(도) → Unity 회전</summary>
        public static Quaternion GRot(Vector3 godotDeg) => Quaternion.Euler(-godotDeg.x, -godotDeg.y, godotDeg.z);

        // ------------------------------------------------------------ 만들기 도구 (위치·회전은 Godot 값)

        public GameObject AddBox(Vector3 pos, Vector3 size, Color color, Vector3 rotDeg = default, bool collide = true, bool show = true)
        {
            GameObject go = Headless || !show ? new GameObject("Box") : GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = G(pos);
            go.transform.localRotation = GRot(rotDeg);
            go.transform.localScale = size;
            var col = go.GetComponent<BoxCollider>();
            if (collide && col == null) go.AddComponent<BoxCollider>();
            if (!collide && col != null) Destroy(col);
            if (!Headless && show) go.GetComponent<Renderer>().sharedMaterial = size.x >= 8f || size.z >= 8f ? GroundMat(color) : Mat(color);
            return go;
        }

        public GameObject AddCylinder(Vector3 pos, float radius, float height, Color color, bool collide = true, int segments = 48)
        {
            var go = new GameObject("Cylinder");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = G(pos);
            if (collide)
            {
                // 볼록 메시 충돌체는 면 255개 제한이 있어 충돌용은 최대 48각으로 만든다
                var mc = go.AddComponent<MeshCollider>();
                mc.sharedMesh = CylinderMesh(radius, radius, height, Mathf.Min(segments, 48));
                mc.convex = true;
            }
            if (!Headless)
            {
                AddVisualMesh(go, CylinderMesh(radius, radius, height, segments), color);
                if (radius >= 5f) go.GetComponent<Renderer>().sharedMaterial = GroundMat(color);
            }
            return go;
        }

        /// <summary>탈락한 사람이 구경하는 자리 (AddSpectatorStand 로 만든 맵만)</summary>
        public Vector3? SpectatorSpot { get; private set; }

        /// <summary>구경석: 앞에 난간이 있는 떠 있는 발판. dist = 가운데에서 거리, y = 바닥 높이</summary>
        protected void AddSpectatorStand(float dist, float y)
        {
            var c = new Color(0.85f, 0.82f, 0.95f);
            AddBox(new Vector3(0, y - 0.5f, -dist), new Vector3(10f, 1f, 5f), c);
            foreach (float z in new[] { -2.4f, 2.4f }) AddBox(new Vector3(0, y + 0.6f, -dist + z), new Vector3(10f, 1.2f, 0.3f), c);
            foreach (float x in new[] { -4.9f, 4.9f }) AddBox(new Vector3(x, y + 0.6f, -dist), new Vector3(0.3f, 1.2f, 5f), c);
            SpectatorSpot = G(0, y + 0.5f, -dist);
            if (!Headless) AddLabel(new Vector3(0, y + 2.8f, -dist), "구경석", 60, Color.white);
        }

        /// <summary>시각 전용 원뿔대 (위 반지름, 아래 반지름)</summary>
        public GameObject AddCone(Vector3 pos, float topRadius, float bottomRadius, float height, Color color, int segments = 32, Transform parent = null)
        {
            if (Headless) return null;
            var go = new GameObject("Cone");
            go.transform.SetParent(parent != null ? parent : transform, false);
            go.transform.localPosition = parent != null ? pos : G(pos);
            AddVisualMesh(go, CylinderMesh(topRadius, bottomRadius, height, segments), color);
            return go;
        }

        /// <summary>시각 전용 구</summary>
        public GameObject AddSphere(Vector3 pos, float radius, Color color, Vector3 scale = default, Transform parent = null)
        {
            if (Headless) return null;
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent != null ? parent : transform, false);
            go.transform.localPosition = parent != null ? pos : G(pos);
            go.transform.localScale = (scale == default ? Vector3.one : scale) * radius * 2f;
            go.GetComponent<Renderer>().sharedMaterial = Mat(color);
            Mesh light = SphereMeshFor(radius);
            if (light != null) go.GetComponent<MeshFilter>().sharedMesh = light;
            return go;
        }

        /// <summary>나무: 줄기 충돌(원기둥) + 잎 장식 (Godot add_tree와 같은 줄기 크기)</summary>
        public void AddTree(Vector3 pos, int style = 0, float size = 1f, bool collide = true)
        {
            float trunkH = 2.2f * size;
            if (collide)
            {
                var root = new GameObject("TreeTrunk");
                root.transform.SetParent(transform, false);
                root.transform.localPosition = G(pos + new Vector3(0f, trunkH * 0.5f, 0f));
                var mc = root.AddComponent<MeshCollider>();
                mc.sharedMesh = CylinderMesh(0.35f * size, 0.35f * size, trunkH, 16);
                mc.convex = true;
            }
            if (Headless) return;
            var wood = new Color(0.66f, 0.45f, 0.33f);
            AddCone(pos + new Vector3(0f, trunkH * 0.5f, 0f), 0.28f * size, 0.38f * size, trunkH, wood, 12);
            Color[] leaves = { new Color(0.42f, 0.78f, 0.45f), new Color(0.98f, 0.72f, 0.8f), new Color(0.55f, 0.82f, 0.4f) };
            Color leaf = leaves[((style % 3) + 3) % 3];
            AddSphere(pos + new Vector3(0f, trunkH + 0.9f * size, 0f), 1.4f * size, leaf);
            AddSphere(pos + new Vector3(0.7f * size, trunkH + 0.4f * size, 0.3f * size), 0.9f * size, Shade(leaf, 0.95f));
            AddSphere(pos + new Vector3(-0.6f * size, trunkH + 0.5f * size, -0.4f * size), 0.85f * size, Shade(leaf, 1.05f));
        }

        /// <summary>떠 있는 글자 (항상 카메라를 바라봄)</summary>
        public TextMesh AddLabel(Vector3 pos, string text, int size, Color color)
        {
            if (Headless) return null;
            var go = new GameObject("Label");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = G(pos);
            TextMesh tm = MakeText(go, text, size / 72f * 0.5f, color);
            go.AddComponent<Billboard>();
            return tm;
        }

        /// <summary>한글이 나오는 3D 글자 (NanumGothic). scale 1 ≈ 글자 높이 1m</summary>
        public static TextMesh MakeText(GameObject go, string text, float scale, Color color)
        {
            if (_font == null) _font = Resources.Load<Font>("Fonts/NanumGothic-Regular");
            var tm = go.AddComponent<TextMesh>();
            tm.font = _font;
            tm.text = text;
            tm.fontSize = 48;
            tm.fontStyle = FontStyle.Bold;
            tm.characterSize = scale / 4.8f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = color;
            go.GetComponent<MeshRenderer>().sharedMaterial = _font.material;
            return tm;
        }

        void AddVisualMesh(GameObject go, Mesh mesh, Color color)
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = Mat(color);
        }

        public Material Mat(Color color)
        {
            if (_materials.TryGetValue(color, out Material m)) return m;
            m = NewLit(color);
            _materials[color] = m;
            return m;
        }

        /// <summary>넓은 바닥용: 은은한 타일 무늬 (달릴 때 속도가 느껴지게)</summary>
        Material GroundMat(Color color)
        {
            if (color.a < 0.999f) return Mat(color);
            if (_groundMaterials.TryGetValue(color, out Material m)) return m;
            m = NewLit(color);
            if (m.HasProperty("_Pattern")) m.SetFloat("_Pattern", 1f);
            _groundMaterials[color] = m;
            return m;
        }

        /// <summary>
        /// 새 재질: 불투명은 파스텔 조명 셰이더(PartySoft), 반투명은 URP Lit. CreatePrimitive 의 기본 재질은 웹 빌드에서 셰이더가 빠져
        /// 분홍으로 보이므로, 도형 색은 항상 이것으로 입힌다.
        /// </summary>
        public static Material NewLit(Color color)
        {
            if (_baseMaterial == null)
            {
                // Resources 의 재질을 쓰면 URP Lit 셰이더가 빌드에 확실히 들어간다 (없으면 기본 재질)
                _baseMaterial = Resources.Load<Material>("Materials/LitOpaque");
                if (_baseMaterial == null)
                {
                    var probe = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    _baseMaterial = probe.GetComponent<Renderer>().sharedMaterial;
                    Destroy(probe);
                }
            }
            if (color.a < 0.999f)
            {
                // 반투명: 에디터에서 만든 재질을 바탕으로 (실행 중에 불투명 재질을 바꾸면 웹 빌드에서 반투명이 안 먹었다)
                if (_transparentBase == null) _transparentBase = Resources.Load<Material>("Materials/LitTransparent");
                if (_transparentBase != null) return new Material(_transparentBase) { color = color };
                var t = new Material(_baseMaterial) { color = color };
                MakeTransparent(t);
                return t;
            }
            if (_softShader == null) _softShader = Resources.Load<Shader>("Shaders/PartySoft");
            if (_softShader != null && _softShader.isSupported) return new Material(_softShader) { color = color };
            return new Material(_baseMaterial) { color = color };
        }

        /// <summary>URP Lit 재질을 반투명으로</summary>
        public static void MakeTransparent(Material m)
        {
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite", 0);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }

        /// <summary>가운데가 원점인 원뿔대 메시 (높이 방향 Y)</summary>
        public static Mesh CylinderMesh(float topRadius, float bottomRadius, float height, int segments)
        {
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var tris = new List<int>();
            float h = height * 0.5f;
            float slope = (bottomRadius - topRadius) / Mathf.Max(height, 0.0001f);
            for (int i = 0; i <= segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                float s = Mathf.Sin(a), c = Mathf.Cos(a);
                Vector3 n = new Vector3(s, slope, c).normalized;
                verts.Add(new Vector3(s * topRadius, h, c * topRadius)); normals.Add(n);
                verts.Add(new Vector3(s * bottomRadius, -h, c * bottomRadius)); normals.Add(n);
            }
            for (int i = 0; i < segments; i++)
            {
                int k = i * 2;
                tris.AddRange(new[] { k, k + 1, k + 2, k + 1, k + 3, k + 2 }); // 바깥에서 보면 시계 방향 (Unity 앞면)
            }
            AddCap(verts, normals, tris, h, topRadius, segments, true);
            AddCap(verts, normals, tris, -h, bottomRadius, segments, false);
            var mesh = new Mesh();
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        static void AddCap(List<Vector3> verts, List<Vector3> normals, List<int> tris, float y, float r, int segments, bool top)
        {
            if (r <= 0f) return;
            int center = verts.Count;
            Vector3 n = top ? Vector3.up : Vector3.down;
            verts.Add(new Vector3(0f, y, 0f)); normals.Add(n);
            for (int i = 0; i <= segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                verts.Add(new Vector3(Mathf.Sin(a) * r, y, Mathf.Cos(a) * r)); normals.Add(n);
            }
            for (int i = 0; i < segments; i++)
            {
                int a = center + 1 + i, b = center + 2 + i;
                if (top) tris.AddRange(new[] { center, a, b });
                else tris.AddRange(new[] { center, b, a });
            }
        }
    }

    /// <summary>항상 카메라를 바라보는 글자·아이콘. 글자는 벽을 뚫고 보이므로 멀면 숨긴다.</summary>
    public class Billboard : MonoBehaviour
    {
        const float HideDistance = 42f;
        Renderer _renderer;

        void Awake() => _renderer = GetComponent<Renderer>();

        void LateUpdate()
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 d = transform.position - cam.transform.position;
            transform.rotation = Quaternion.LookRotation(d);
            if (_renderer != null) _renderer.enabled = d.sqrMagnitude < HideDistance * HideDistance;
        }
    }
}
