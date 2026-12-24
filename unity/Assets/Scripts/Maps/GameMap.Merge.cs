using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PartyWorld.Maps
{
    /// <summary>
    /// 그리기 부담 줄이기. 웹에서는 물체 하나마다 그리기 명령이 따로 나가서, 장식이 수백 개인 광장은 느린 PC 에서 30~50프레임에 머물렀다.
    ///  - 작은 공은 면이 적은 메시를 쓴다
    ///  - 다 만든 뒤 움직이지 않는 물체를 같은 재질끼리 한 메시로 합친다
    /// </summary>
    public abstract partial class GameMap
    {
        static Mesh _tinySphere, _smallSphere, _midSphere;

        /// <summary>반지름에 맞는 공 메시. 큰 공은 null (기본 메시 그대로)</summary>
        static Mesh SphereMeshFor(float radius)
        {
            if (radius < 0.3f) return _tinySphere != null ? _tinySphere : _tinySphere = SphereMesh(10, 6);
            if (radius < 0.4f) return _smallSphere != null ? _smallSphere : _smallSphere = SphereMesh(12, 8);
            if (radius < 1.2f) return _midSphere != null ? _midSphere : _midSphere = SphereMesh(16, 10);
            return null;
        }

        /// <summary>지름 1인 공 (Unity 기본 공과 같은 크기, 기본 공은 삼각형 768개)</summary>
        public static Mesh SphereMesh(int around, int rings)
        {
            var normals = new List<Vector3>();
            var verts = new List<Vector3>();
            var tris = new List<int>();
            for (int r = 0; r <= rings; r++)
            {
                float v = Mathf.PI * r / rings;
                for (int i = 0; i <= around; i++)
                {
                    float u = Mathf.PI * 2f * i / around;
                    var n = new Vector3(Mathf.Sin(v) * Mathf.Sin(u), Mathf.Cos(v), Mathf.Sin(v) * Mathf.Cos(u));
                    normals.Add(n);
                    verts.Add(n * 0.5f);
                }
            }
            for (int r = 0; r < rings; r++)
            {
                for (int i = 0; i < around; i++)
                {
                    int a = r * (around + 1) + i, b = a + around + 1;
                    if (r > 0) tris.AddRange(new[] { a, b, a + 1 });
                    if (r < rings - 1) tris.AddRange(new[] { a + 1, b, b + 1 });
                }
            }
            var mesh = new Mesh { name = "Sphere" + around };
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// 움직이지 않는 불투명 물체를 재질별로 한 메시로 합친다. Build 맨 끝에, 만든 뒤 색이나 보임을 바꾸지 않는 맵에서만 부른다.
        /// 움직이는 것(Spin·Bob 같은 스크립트가 붙은 것), 글자, 반투명은 그대로 둔다. 충돌체는 건드리지 않는다.
        /// </summary>
        protected void MergeStatic()
        {
            if (Headless) return;
            var mine = new HashSet<Material>(_materials.Values);
            mine.UnionWith(_groundMaterials.Values);
            var groups = new Dictionary<(Material, ShadowCastingMode), List<MeshRenderer>>();
            foreach (MeshRenderer r in GetComponentsInChildren<MeshRenderer>())
            {
                Material m = r.sharedMaterial;
                if (!r.enabled || m == null || !mine.Contains(m) || m.renderQueue >= (int)RenderQueue.Transparent || Moves(r.transform)) continue;
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;
                var key = (m, r.shadowCastingMode); // 그림자를 만들지 않는 것은 따로 (그림자 그릴 때 빠지게)
                if (!groups.TryGetValue(key, out List<MeshRenderer> list)) groups[key] = list = new List<MeshRenderer>();
                list.Add(r);
            }
            foreach (var kv in groups)
                if (kv.Value.Count > 1) Merge(kv.Key.Item1, kv.Key.Item2, kv.Value);
        }

        bool Moves(Transform t)
        {
            for (; t != null && t != transform; t = t.parent)
                if (t.GetComponent<MonoBehaviour>() != null) return true;
            return false;
        }

        void Merge(Material material, ShadowCastingMode shadows, List<MeshRenderer> parts)
        {
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var tris = new List<int>();
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var t = new List<int>();
            foreach (MeshRenderer r in parts)
            {
                Mesh mesh = r.GetComponent<MeshFilter>().sharedMesh;
                Matrix4x4 m = transform.worldToLocalMatrix * r.transform.localToWorldMatrix;
                Matrix4x4 nm = m.inverse.transpose; // 찌그러진 공도 빛이 바르게
                int start = verts.Count;
                mesh.GetVertices(v);
                mesh.GetNormals(n);
                foreach (Vector3 p in v) verts.Add(m.MultiplyPoint3x4(p));
                foreach (Vector3 p in n) normals.Add(nm.MultiplyVector(p).normalized);
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    mesh.GetTriangles(t, s);
                    foreach (int i in t) tris.Add(start + i);
                }
                r.enabled = false;
            }
            var merged = new Mesh { name = "Merged" };
            if (verts.Count > 65000) merged.indexFormat = IndexFormat.UInt32;
            merged.SetVertices(verts);
            merged.SetNormals(normals);
            merged.SetTriangles(tris, 0);
            merged.RecalculateBounds();
            merged.UploadMeshData(true);
            _merged.Add(merged);
            var go = new GameObject("Merged");
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = merged;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = shadows;
        }

        readonly List<Mesh> _merged = new List<Mesh>();

        /// <summary>맵을 옮겨 다녀도 합친 메시가 쌓이지 않게 (메시는 GameObject 와 함께 지워지지 않는다)</summary>
        void OnDestroy()
        {
            foreach (Mesh m in _merged) Destroy(m);
            _merged.Clear();
        }
    }
}
