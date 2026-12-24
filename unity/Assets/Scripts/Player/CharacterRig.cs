using System.Collections.Generic;
using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Player
{
    /// <summary>
    /// 절차적 캐릭터 모델 + 애니메이션 (Godot CharacterVisual 이식, 클라이언트 전용).
    ///  - 몸·머리·손·발이 따로 움직이는 동글동글한 캐릭터. 얼굴(눈·반짝임·볼터치·웃는 입)과 모자 7종.
    ///  - 애니메이션은 Godot 와 같은 키프레임을 코드로 재생한다:
    ///    서기/걷기/뛰기(속도로 섞기) · 점프/낙하(세로 속도로 섞기) · 착지 · 감정표현(인사, 춤, 만세, 시무룩, 넘어짐).
    ///  - 발밑 원형 그림자로 점프 높이를 알려 준다 (모든 렌더러에서 같게 보이도록 캐릭터의 실제 그림자 대신 쓴다).
    /// 좌표: Godot 모델은 +Z 가 앞이다. Unity 도 +Z 가 앞이므로 x 만 뒤집어 옮긴다
    /// (위치 x 부호 반전, 회전은 y·z 축 각도 부호 반전).
    /// </summary>
    public class CharacterRig : MonoBehaviour
    {
        public static readonly string[] Hats = { "sprout", "none", "cap", "crown", "bow", "cat", "bunny", "flower", "party", "shades", "wizard", "halo" };
        /// <summary>감정표현 이름 (NetConfig.Emotes 순서 + 넘어짐)</summary>
        public static readonly string[] EmoteClips = { "wave", "dance", "victory", "defeat", "knockdown" };

        const float GaitLen = 0.4f;
        const float WalkPeriod = 0.44f;
        const float RunPeriod = 0.32f;
        const float WalkPoint = 0.45f;
        const float AirFade = 0.12f;

        // 부위 번호: 0 Rig, 1 Body, 2 Head, 3 HandL, 4 HandR, 5 FootL, 6 FootR
        const int Rig = 0, Body = 1, Head = 2, HandL = 3, HandR = 4, FootL = 5, FootR = 6, PartCount = 7;
        static readonly Vector3[] Rest =
        {
            G(0f, 0f, 0f), G(0f, 0.52f, 0f), G(0f, 1.12f, 0f),
            G(0.50f, 0.55f, 0.05f), G(-0.50f, 0.55f, 0.05f),
            G(0.20f, 0.10f, 0.02f), G(-0.20f, 0.10f, 0.02f),
        };

        readonly Transform[] _parts = new Transform[PartCount];
        Transform _eyes; // 두 눈 묶음 (깜빡임은 세로 크기만 바꾼다)
        Transform _shadow;
        static Material _shadowMat;

        // 애니메이션 상태
        float _locoTime;
        float _airTime;
        float _airWeight;
        bool _grounded = true;
        float _airTimer;
        float _minAirVy;
        float _landTime = -1f;
        Clip _emote;
        float _emoteTime;
        const float FidgetAfter = 4f, FlailSpeed = 7f;
        Clip _fidget;
        float _fidgetTime, _idleFor, _fidgetAt = FidgetAfter;
        int _fidgetCount;
        float _blinkIn = 2.5f;
        float _blinkT = -1f;
        Vector3 _vel;

        static Mesh _sphere, _smallSphere, _tinySphere;
        static Dictionary<string, Clip> _clips;

        // ------------------------------------------------------------------ 만들기

        public static CharacterRig Build(Transform parent, Color color, int hat)
        {
            var go = new GameObject("Character");
            go.transform.SetParent(parent, false);
            var rig = go.AddComponent<CharacterRig>();
            rig.BuildModel(color, Hats[Mathf.Clamp(hat, 0, Hats.Length - 1)]);
            rig.BuildShadow();
            rig._blinkIn = Random.Range(1f, 4f);
            return rig;
        }

        void BuildModel(Color color, string hat)
        {
            Material bodyMat = Mat(color);
            Material bellyMat = Mat(Lighten(color, 0.45f));
            Material limbMat = Mat(Accent(color));
            Material eyeMat = Mat(new Color(0.12f, 0.1f, 0.16f), 0f);
            Material shineMat = Mat(Color.white, 0f);
            Material cheekMat = Mat(new Color(1f, 0.6f, 0.66f), 0f);
            Material mouthMat = Mat(new Color(0.35f, 0.16f, 0.2f), 0f);

            _parts[Rig] = new GameObject("Rig").transform;
            _parts[Rig].SetParent(transform, false);
            string[] names = { "Rig", "Body", "Head", "HandL", "HandR", "FootL", "FootR" };
            for (int i = 1; i < PartCount; i++)
            {
                _parts[i] = new GameObject(names[i]).transform;
                _parts[i].SetParent(_parts[Rig], false);
                _parts[i].localPosition = Rest[i];
            }

            // Blender 모델(Resources/Characters/Malangi.fbx)이 있으면 그 메시를, 없으면 예전 구 조합을 쓴다
            bool model = LoadModel();
            Transform body = _parts[Body];
            if (model)
            {
                ModelPart(body, "Body", bodyMat);
                ModelPart(body, "Belly", bellyMat);
            }
            else
            {
                Sphere(body, 0.42f, G(0f, 0f, 0f), new Vector3(1f, 1f, 0.92f), bodyMat);
                Sphere(body, 0.28f, G(0f, -0.05f, 0.25f), new Vector3(1f, 1f, 0.45f), bellyMat);
            }

            BuildScarf(body, Mat(Accent(color)));

            Transform head = _parts[Head];
            if (model) ModelPart(head, "Head", bodyMat);
            else Sphere(head, 0.46f, Vector3.zero, new Vector3(1f, 0.92f, 0.95f), bodyMat);
            // 표정 묶음: 보통(눈 + 웃는 입)은 늘 만들어 두고, 나머지 표정은 보일 때만 켠다 (꺼진 렌더러는 그리지 않는다)
            _faceNormal = Group(head, "FaceNormal", true);
            _smile = Group(_faceNormal, "Smile", true);
            _eyes = Group(_faceNormal, "Eyes", true);
            _eyes.localPosition = G(0f, 0.03f, 0f);
            SetEyeY(_eyeOpen);
            foreach (float side in new[] { -1f, 1f })
            {
                // 큰 눈 + 반짝임 두 개 (눈 로컬 좌표). 세로로 긴 모양(1.35)은 두 눈 묶음의 크기로 준다
                Transform eye = Sphere(_eyes, 0.075f, G(0.155f * side, 0f, 0.39f), new Vector3(1f, 1f, 0.6f), eyeMat);
                Sphere(eye, 0.028f, G(0.025f, 0.032f, 0.06f), new Vector3(1f, 0.85f, 1f), shineMat);
                Sphere(eye, 0.012f, G(-0.02f, -0.035f, 0.065f), Vector3.one, shineMat);
                // 볼터치: 눈 바로 아래 바깥쪽, 납작한 타원
                Sphere(head, 0.07f, G(0.255f * side, -0.075f, 0.345f), new Vector3(1.2f, 0.65f, 0.35f), cheekMat);
            }
            // 웃는 입: 이어진 곡선 하나
            Shape(_smile, "Mouth", _smileMesh != null ? _smileMesh : _smileMesh = Tube(12, 6, false, t =>
            {
                float s = t * 2f - 1f;
                return G(s * 0.058f, -0.088f - 0.03f * (1f - s * s), 0.432f - 0.012f * s * s);
            }, t => 0.012f), mouthMat);
            BuildFaceExtras(head, eyeMat, shineMat, mouthMat);
            // 모자는 머리 꼭대기의 회전축(HatPivot)에 달아 늦게 따라오며 출렁이게 한다. 부품 위치는 그대로
            _hatPivot = new GameObject("HatPivot").transform;
            _hatPivot.SetParent(head, false);
            _hatPivot.localPosition = HatPivotPos;
            var hatBase = new GameObject("HatBase").transform;
            hatBase.SetParent(_hatPivot, false);
            hatBase.localPosition = -HatPivotPos;
            // 선글라스는 얼굴에 붙는 소품이라 출렁이면 눈에서 벗어난다: 머리에 바로 단다
            BuildHat(hat == "shades" ? head : hatBase, hat, color);

            if (model)
            {
                ModelPart(_parts[HandL], "Hand", bodyMat);
                ModelPart(_parts[HandR], "Hand", bodyMat);
                ModelPart(_parts[FootL], "Foot", limbMat);
                ModelPart(_parts[FootR], "Foot", limbMat);
            }
            else
            {
                Sphere(_parts[HandL], 0.13f, Vector3.zero, Vector3.one, bodyMat);
                Sphere(_parts[HandR], 0.13f, Vector3.zero, Vector3.one, bodyMat);
                Sphere(_parts[FootL], 0.16f, Vector3.zero, new Vector3(1f, 0.6f, 1.3f), limbMat);
                Sphere(_parts[FootR], 0.16f, Vector3.zero, new Vector3(1f, 0.6f, 1.3f), limbMat);
            }

            // 따로 움직이지 않는 조각은 합친다. 안쪽 묶음부터 (바깥 묶음은 안쪽 묶음을 건드리지 않는다)
            _groups.AddRange(new[] { _eyes, _smile, _faceNormal, _faceRun, _faceHit, _faceStunned, _faceWin, hatBase, _hatPivot });
            Combine(_eyes, "eyes");
            Combine(_faceHit, "hit");
            Combine(_faceStunned, "stunned");
            Combine(_faceWin, "win");
            Combine(hatBase, "hat-" + hat);
            Combine(head, "head-" + (hat == "shades" ? hat : ""));
            Combine(body, "body");
        }

        // ------------------------------------------------------------------ 조각 합치기

        readonly List<Transform> _groups = new List<Transform>();
        static readonly Dictionary<string, Mesh> CombinedMeshes = new Dictionary<string, Mesh>();

        /// <summary>
        /// root 아래에서 함께 움직이는 조각을 재질마다 메시 하나로 합친다 (웹에서는 조각 하나마다 그리기 명령이 나가서 사람이 많으면 느려진다).
        /// 조각의 자리·크기는 모든 캐릭터가 같고 색만 다르므로, 합친 메시는 key 마다 한 번만 만들어 함께 쓴다.
        /// Blender 부위(…Mesh)와 따로 켜고 끄거나 움직이는 묶음(_groups)은 그대로 둔다.
        /// </summary>
        void Combine(Transform root, string key)
        {
            var materials = new List<Material>();
            var parts = new List<List<MeshRenderer>>();
            foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r.name.EndsWith("Mesh") && r.name != "Mesh" || InnerGroup(r.transform, root)) continue;
                int i = materials.IndexOf(r.sharedMaterial);
                if (i < 0)
                {
                    i = materials.Count;
                    materials.Add(r.sharedMaterial);
                    parts.Add(new List<MeshRenderer>());
                }
                parts[i].Add(r);
            }
            var old = new HashSet<GameObject>();
            for (int i = 0; i < materials.Count; i++)
            {
                // 같은 key 라도 재질이 겹치는 색이면 묶음 수가 달라질 수 있어 조각 수까지 넣는다
                string id = $"{key}/{materials.Count}/{i}/{parts[i].Count}";
                if (!CombinedMeshes.TryGetValue(id, out Mesh mesh) || mesh == null) CombinedMeshes[id] = mesh = CombineMeshes(root, parts[i]);
                var go = new GameObject("Combined");
                go.transform.SetParent(root, false);
                go.transform.localPosition = CombinedCenters[mesh];
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var to = go.AddComponent<MeshRenderer>();
                to.sharedMaterial = materials[i];
                to.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                to.receiveShadows = parts[i][0].receiveShadows;
                foreach (MeshRenderer r in parts[i])
                {
                    Transform top = r.transform;
                    while (top.parent != root) top = top.parent;
                    old.Add(top.gameObject);
                }
            }
            foreach (GameObject go in old) DestroyImmediate(go);
        }

        bool InnerGroup(Transform t, Transform root)
        {
            for (; t != root; t = t.parent)
                if (_groups.Contains(t)) return true;
            return false;
        }

        static readonly Dictionary<Mesh, Vector3> CombinedCenters = new Dictionary<Mesh, Vector3>();

        /// <summary>root 좌표로 합친 메시. 원점은 조각들의 가운데 (그리는 순서를 정하는 거리가 맞게)</summary>
        static Mesh CombineMeshes(Transform root, List<MeshRenderer> parts)
        {
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var tris = new List<int>();
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            foreach (MeshRenderer r in parts)
            {
                Mesh mesh = r.GetComponent<MeshFilter>().sharedMesh;
                Matrix4x4 m = LocalMatrix(r.transform, root);
                Matrix4x4 nm = m.inverse.transpose; // 납작한 공도 빛이 바르게
                int start = verts.Count;
                mesh.GetVertices(v);
                mesh.GetNormals(n);
                foreach (Vector3 p in v) verts.Add(m.MultiplyPoint3x4(p));
                foreach (Vector3 p in n) normals.Add(nm.MultiplyVector(p).normalized);
                foreach (int i in mesh.triangles) tris.Add(start + i);
            }
            var bounds = new Bounds(verts[0], Vector3.zero);
            foreach (Vector3 p in verts) bounds.Encapsulate(p);
            for (int i = 0; i < verts.Count; i++) verts[i] -= bounds.center;
            var combined = new Mesh { name = "Combined" };
            combined.SetVertices(verts);
            combined.SetNormals(normals);
            combined.SetTriangles(tris, 0);
            combined.RecalculateBounds();
            CombinedCenters[combined] = bounds.center;
            return combined;
        }

        /// <summary>t → root 좌표 변환 (캐릭터가 놓인 자리·크기와 상관없이 늘 같은 값)</summary>
        static Matrix4x4 LocalMatrix(Transform t, Transform root)
        {
            Matrix4x4 m = Matrix4x4.identity;
            for (; t != root; t = t.parent) m = Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale) * m;
            return m;
        }

        // ------------------------------------------------------------------ Blender 모델

        /// <summary>Blender 부위 메시 (tools/blender/make_character.py). 부위 원점 = 리그 회전축이라 그대로 붙인다.</summary>
        public const string ModelPath = "Characters/Malangi";
        static Dictionary<string, Mesh> _modelMeshes;

        /// <summary>모델 메시를 한 번만 읽는다. 필요한 부위가 모두 있어야 쓴다 (하나라도 없으면 예전 구 조합).</summary>
        static bool LoadModel()
        {
            if (_modelMeshes == null)
            {
                _modelMeshes = new Dictionary<string, Mesh>();
                var prefab = Resources.Load<GameObject>(ModelPath);
                if (prefab != null)
                    foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
                        if (mf.sharedMesh != null) _modelMeshes[mf.name] = mf.sharedMesh;
            }
            foreach (string part in new[] { "Body", "Belly", "Head", "Hand", "Foot" })
                if (!_modelMeshes.ContainsKey(part)) return false;
            return true;
        }

        void ModelPart(Transform parent, string part, Material mat)
        {
            var go = new GameObject(part + "Mesh");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = _modelMeshes[part];
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // ------------------------------------------------------------------ 표정

        Transform _faceNormal, _smile, _faceRun, _faceHit, _faceStunned, _faceWin;
        FaceState _face = FaceState.Normal;
        bool _winning;
        float _sinceKnock = 99f;
        float _eyeOpen = 1.35f;

        /// <summary>지금 보이는 표정</summary>
        public FaceState Face => _face;

        /// <summary>결과 화면에서 이긴 사람: 웃는 얼굴로 깡충깡충 응원 (끌 때까지 반복)</summary>
        public void SetWinning(bool on)
        {
            if (on && !_winning && _cheerWeight <= 0f) _cheerTime = 0f;
            if (on) _fidget = null;
            _winning = on;
        }

        float _cheerTime, _cheerWeight;

        static Transform Group(Transform parent, string name, bool on)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.gameObject.SetActive(on);
            return t;
        }

        void BuildFaceExtras(Transform head, Material eyeMat, Material shineMat, Material mouthMat)
        {
            // 달리기: 눈은 가늘게(보통 눈을 납작하게), 입은 꾹 다문 짧은 선
            _faceRun = Group(head, "FaceRun", false);
            Sphere(_faceRun, 0.03f, G(0f, -0.1f, 0.425f), new Vector3(1.6f, 0.45f, 0.5f), mouthMat);

            // 맞은 직후: 동그랗게 커진 눈 + "O" 입
            _faceHit = Group(head, "FaceHit", false);
            foreach (float side in new[] { -1f, 1f })
            {
                Transform eye = Sphere(_faceHit, 0.095f, G(0.16f * side, 0.04f, 0.38f), new Vector3(1f, 1.15f, 0.6f), eyeMat);
                Sphere(eye, 0.03f, G(0.03f, 0.035f, 0.065f), Vector3.one, shineMat);
            }
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI * 2f / 8f;
                Sphere(_faceHit, 0.014f, G(Mathf.Cos(a) * 0.038f, -0.115f + Mathf.Sin(a) * 0.045f, 0.425f), Vector3.one, mouthMat);
            }

            // 기절: X 눈 + 작은 입
            _faceStunned = Group(head, "FaceStunned", false);
            foreach (float side in new[] { -1f, 1f })
            {
                foreach (float tilt in new[] { 45f, -45f })
                {
                    Transform bar = Sphere(_faceStunned, 0.06f, G(0.155f * side, 0.03f, 0.405f), new Vector3(0.3f, 1.5f, 0.3f), eyeMat);
                    bar.localRotation = Quaternion.Euler(0f, 0f, tilt);
                }
            }
            Sphere(_faceStunned, 0.022f, G(0f, -0.1f, 0.428f), new Vector3(1.3f, 0.8f, 0.6f), mouthMat);

            // 우승: 웃느라 감은 ∩ 눈 + 크게 웃는 입
            _faceWin = Group(head, "FaceWin", false);
            foreach (float side in new[] { -1f, 1f })
            {
                for (int i = 0; i < 5; i++)
                {
                    float t = (i - 2) / 2f;
                    Sphere(_faceWin, 0.016f, G(0.155f * side + t * 0.05f, 0.02f + 0.035f * (1f - t * t), 0.41f), Vector3.one, eyeMat);
                }
            }
            for (int i = 0; i < 7; i++)
            {
                float t = (i - 3) / 3f;
                Sphere(_faceWin, 0.02f, G(t * 0.075f, -0.085f - 0.04f * (1f - t * t), 0.43f - 0.015f * t * t), Vector3.one, mouthMat);
            }
        }

        void UpdateFace(float dt, float speedRatio)
        {
            _sinceKnock += dt;
            FaceState f = CharacterFace.Choose(_winning, _stunned, _sinceKnock, speedRatio, _grounded);
            if (f == _face) return;
            _face = f;
            bool eyes = f == FaceState.Normal || f == FaceState.Running;
            _faceNormal.gameObject.SetActive(eyes);
            _smile.gameObject.SetActive(f == FaceState.Normal);
            _faceRun.gameObject.SetActive(f == FaceState.Running);
            _faceHit.gameObject.SetActive(f == FaceState.Hit);
            _faceStunned.gameObject.SetActive(f == FaceState.Stunned);
            _faceWin.gameObject.SetActive(f == FaceState.Win);
            _eyeOpen = f == FaceState.Running ? 0.75f : 1.35f;
            if (_blinkT < 0f) SetEyeY(_eyeOpen);
        }

        void SetEyeY(float y)
        {
            _eyes.localScale = new Vector3(1f, y, 1f);
        }

        void BuildHat(Transform head, string hat, Color color)
        {
            switch (hat)
            {
                case "cat":
                {
                    Material ear = Mat(Darken(color, 0.05f));
                    Material inner = Mat(new Color(1f, 0.7f, 0.76f));
                    foreach (float side in new[] { -1f, 1f })
                    {
                        Transform e = Cylinder(head, 0f, 0.16f, 0.28f, G(0.25f * side, 0.4f, 0f), ear);
                        e.localRotation = R(-5f, 0f, -22f * side);
                        e.localScale = new Vector3(1f, 1f, 0.6f);
                        Transform ie = Cylinder(e, 0f, 0.1f, 0.18f, G(0f, -0.03f, 0.09f), inner);
                        ie.localScale = new Vector3(1f, 1f, 0.4f);
                    }
                    break;
                }
                case "bunny":
                {
                    Material ear = Mat(Lighten(color, 0.1f));
                    Material inner = Mat(new Color(1f, 0.7f, 0.76f));
                    foreach (float side in new[] { -1f, 1f })
                    {
                        Transform e = Sphere(head, 0.09f, G(0.13f * side, 0.56f, -0.02f), new Vector3(0.8f, 2.4f, 0.5f), ear);
                        e.localRotation = R(0f, 0f, -10f * side);
                        Sphere(e, 0.06f, G(0f, 0f, 0.04f), new Vector3(0.7f, 0.9f, 0.4f), inner);
                    }
                    break;
                }
                case "flower":
                {
                    Material petal = Mat(new Color(1f, 0.95f, 0.98f));
                    Material center = Mat(new Color(1f, 0.8f, 0.3f));
                    var pin = new GameObject("FlowerPin").transform;
                    pin.SetParent(head, false);
                    pin.localPosition = G(0.28f, 0.3f, 0.2f);
                    pin.localRotation = R(-25f, 35f, -20f);
                    pin.localScale = Vector3.one * 1.35f;
                    for (int i = 0; i < 5; i++)
                    {
                        float ang = Mathf.PI * 2f * i / 5f;
                        Sphere(pin, 0.06f, G(Mathf.Sin(ang) * 0.07f, Mathf.Cos(ang) * 0.07f, 0f), new Vector3(1f, 1f, 0.45f), petal);
                    }
                    Sphere(pin, 0.045f, G(0f, 0f, 0.02f), new Vector3(1f, 1f, 0.6f), center);
                    break;
                }
                case "sprout":
                {
                    Material green = Mat(new Color(0.4f, 0.8f, 0.35f));
                    Cylinder(head, 0.02f, 0.02f, 0.16f, G(0f, 0.48f, 0f), green);
                    foreach (float side in new[] { -1f, 1f })
                    {
                        Transform leaf = Sphere(head, 0.09f, G(0.08f * side, 0.57f, 0f), new Vector3(1f, 0.25f, 0.55f), green);
                        leaf.localRotation = R(0f, 0f, -25f * side);
                    }
                    break;
                }
                case "cap":
                {
                    Material red = Mat(new Color(0.9f, 0.3f, 0.3f));
                    Cylinder(head, 0.33f, 0.38f, 0.16f, G(0f, 0.36f, 0f), red);
                    Transform brim = Cylinder(head, 0.26f, 0.26f, 0.03f, G(0f, 0.3f, 0.25f), red);
                    brim.localScale = new Vector3(1f, 1f, 0.8f);
                    break;
                }
                case "crown":
                {
                    Material gold = Mat(new Color(1f, 0.82f, 0.25f));
                    Cylinder(head, 0.24f, 0.2f, 0.18f, G(0f, 0.46f, 0f), gold);
                    for (int i = 0; i < 5; i++)
                    {
                        float ang = Mathf.PI * 2f * i / 5f;
                        Sphere(head, 0.045f, G(Mathf.Sin(ang) * 0.22f, 0.57f, Mathf.Cos(ang) * 0.22f), Vector3.one, gold);
                    }
                    break;
                }
                case "party":
                {
                    Material pink = Mat(new Color(1f, 0.45f, 0.65f));
                    Material yellow = Mat(new Color(1f, 0.85f, 0.35f));
                    Cylinder(head, 0.03f, 0.24f, 0.46f, G(0f, 0.6f, 0f), pink);
                    Cylinder(head, 0.2f, 0.215f, 0.05f, G(0f, 0.47f, 0f), yellow);
                    Cylinder(head, 0.12f, 0.135f, 0.05f, G(0f, 0.64f, 0f), yellow);
                    Sphere(head, 0.075f, G(0f, 0.85f, 0f), Vector3.one, yellow);
                    break;
                }
                case "shades":
                {
                    Material dark = Mat(new Color(0.1f, 0.1f, 0.14f));
                    foreach (float side in new[] { -1f, 1f })
                        Sphere(head, 0.13f, G(0.165f * side, 0.04f, 0.415f), new Vector3(1.1f, 0.8f, 0.4f), dark);
                    Transform bridge = Cylinder(head, 0.02f, 0.02f, 0.14f, G(0f, 0.07f, 0.45f), dark);
                    bridge.localRotation = R(0f, 0f, 90f);
                    break;
                }
                case "wizard":
                {
                    Material blue = Mat(new Color(0.34f, 0.28f, 0.75f));
                    Material gold = Mat(new Color(1f, 0.82f, 0.25f));
                    Cylinder(head, 0.5f, 0.5f, 0.03f, G(0f, 0.32f, 0f), blue);
                    Cylinder(head, 0.15f, 0.32f, 0.36f, G(0f, 0.5f, 0f), blue);
                    Cylinder(head, 0.315f, 0.325f, 0.07f, G(0f, 0.37f, 0f), gold);
                    Transform tip = Cylinder(head, 0.01f, 0.15f, 0.34f, G(0.05f, 0.82f, -0.04f), blue);
                    tip.localRotation = R(-12f, 0f, -18f);
                    Sphere(head, 0.06f, G(0f, 0.55f, 0.24f), Vector3.one, gold);
                    break;
                }
                case "halo":
                {
                    Material gold = Mat(new Color(1f, 0.9f, 0.45f));
                    for (int i = 0; i < 16; i++)
                    {
                        float ang = Mathf.PI * 2f * i / 16f;
                        Sphere(head, 0.045f, G(Mathf.Sin(ang) * 0.27f, 0.66f, Mathf.Cos(ang) * 0.27f), new Vector3(1.4f, 0.9f, 1.4f), gold);
                    }
                    break;
                }
                case "bow":
                {
                    Material pink = Mat(new Color(1f, 0.45f, 0.65f));
                    foreach (float side in new[] { -1f, 1f })
                        Sphere(head, 0.11f, G(0.12f * side, 0.4f, 0.08f), new Vector3(1f, 0.7f, 0.45f), pink);
                    Sphere(head, 0.05f, G(0f, 0.4f, 0.1f), Vector3.one, pink);
                    break;
                }
            }
        }

        /// <summary>
        /// 발밑 원형 그림자: 반투명 원판 3장을 겹쳐 가운데가 진한 부드러운 원을 만든다
        /// (Godot 의 방사형 그라디언트 대신. 웹에서도 텍스처 없이 같게 보인다).
        /// </summary>
        void BuildShadow()
        {
            if (_shadowMat == null)
            {
                _shadowMat = GameMap.NewLit(new Color(0.18f, 0.14f, 0.32f, 0.2f));
                if (_shadowMat.HasProperty("_Smoothness")) _shadowMat.SetFloat("_Smoothness", 0f);
                _shadowMat.renderQueue = 2990; // 다른 반투명 물체보다 먼저 (땅 바로 위)
            }
            _shadow = new GameObject("BlobShadow").transform;
            _shadow.SetParent(transform, false);
            foreach (float r in new[] { 0.65f, 0.48f, 0.3f })
            {
                Transform disc = Cylinder(_shadow, r, r, 0.002f, Vector3.zero, _shadowMat);
                var mr = disc.GetComponent<MeshRenderer>();
                mr.receiveShadows = false;
            }
            Combine(_shadow, "shadow");
        }

        // ------------------------------------------------------------------ 매 프레임

        /// <summary>몸 상태를 넣는다 (내 캐릭터는 몸체에서, 다른 플레이어는 스냅샷에서)</summary>
        public void UpdateMotion(Vector3 vel, bool grounded, float dt)
        {
            if (dt > 0f)
            {
                // 가속도(캐릭터 기준, 수평만): 원격 플레이어의 들쭉날쭉한 속도를 조금 다듬어 쓴다
                Vector3 raw = transform.InverseTransformDirection(new Vector3(vel.x - _vel.x, 0f, vel.z - _vel.z)) / dt;
                _accel = Vector3.Lerp(_accel, raw, 1f - Mathf.Exp(-20f * dt));
            }
            _vel = vel;
            if (grounded)
            {
                if (!_grounded && _minAirVy < -5f) _landTime = 0f;
                _grounded = true;
                _airTimer = 0f;
                _minAirVy = 0f;
            }
            else
            {
                _airTimer += dt;
                _minAirVy = Mathf.Min(_minAirVy, vel.y);
                // 작은 턱에서 깜빡이지 않도록 짧은 공중 상태는 무시 (점프로 위로 뜰 때는 즉시 전환)
                if (_grounded && (_airTimer > 0.08f || vel.y > 2f))
                {
                    _grounded = false;
                    _airTime = 0f;
                }
            }
        }

        bool _stunned;
        float _tumble;
        Vector3 _tumbleAxis = Vector3.left;

        /// <summary>넘어진 동안인지. 공중에서는 날아가는 쪽으로 데굴데굴 구르고, 땅에서는 뒤로 누웠다가 일어난다</summary>
        public void SetStunned(bool stunned) => _stunned = stunned;

        // 넘어짐 연출: 찌그러졌다 늘어나는 출렁임(0.35초)과 머리 위를 도는 별 3개 (넘어진 동안만)
        const float SquashSeconds = 0.35f;
        float _squashTime = -1f, _squashAmount = 1f, _starAngle;
        Transform _stars;

        /// <summary>넘어지기 시작: 크게 출렁이고 별이 돈다</summary>
        public void OnKnocked()
        {
            _sinceKnock = 0f;
            _squashTime = 0f;
            _squashAmount = 1f;
        }

        /// <summary>넘어진 채 땅에 닿음: 한 번 더 작게 출렁</summary>
        public void OnLanded()
        {
            _squashTime = 0f;
            _squashAmount = 0.6f;
        }

        void ApplySquash(float dt)
        {
            if (_squashTime >= 0f)
            {
                _squashTime += dt;
                float t = _squashTime / SquashSeconds;
                Vector3 flat = new Vector3(1.25f, 0.7f, 1.25f), tall = new Vector3(0.85f, 1.2f, 0.85f), k;
                if (t < 0.3f) k = Vector3.Lerp(Vector3.one, flat, t / 0.3f);
                else if (t < 0.65f) k = Vector3.Lerp(flat, tall, (t - 0.3f) / 0.35f);
                else k = Vector3.Lerp(tall, Vector3.one, Mathf.Clamp01((t - 0.65f) / 0.35f));
                k = Vector3.LerpUnclamped(Vector3.one, k, _squashAmount);
                _parts[Rig].localScale = Vector3.Scale(_parts[Rig].localScale, k);
                if (t >= 1f) _squashTime = -1f;
            }
            if (_stunned && _stars == null) BuildStars();
            if (_stars == null) return;
            _stars.gameObject.SetActive(_stunned);
            if (!_stunned) return;
            _starAngle = (_starAngle + 360f * 1.5f * dt) % 360f;
            _stars.localRotation = Quaternion.Euler(0f, _starAngle, 0f);
        }

        void BuildStars()
        {
            _stars = new GameObject("DizzyStars").transform;
            _stars.SetParent(_parts[Head], false);
            _stars.localPosition = new Vector3(0f, 0.55f, 0f);
            Material gold = Mat(new Color(1f, 0.86f, 0.25f));
            for (int i = 0; i < 3; i++)
            {
                float a = i * Mathf.PI * 2f / 3f;
                Sphere(_stars, 0.07f, new Vector3(Mathf.Cos(a) * 0.35f, 0f, Mathf.Sin(a) * 0.35f), Vector3.one, gold);
            }
            Combine(_stars, "stars");
        }

        void ApplyTumble(float dt)
        {
            if (_stunned && !_grounded)
            {
                Vector3 flat = transform.InverseTransformDirection(new Vector3(_vel.x, 0f, _vel.z));
                if (flat.magnitude > 1f) _tumbleAxis = Vector3.Cross(Vector3.up, flat.normalized);
                _tumble = (_tumble + 660f * dt) % 360f;
            }
            else if (_tumble > 0f)
            {
                // 누운 자리(270도)에서 잠깐 머물다가 바로 선다
                if (_stunned && _tumble <= 270f) _tumble = Mathf.Min(_tumble + 900f * dt, 270f);
                else _tumble += (_stunned ? 60f : 420f) * dt;
                if (_tumble >= 360f) _tumble = 0f;
            }
            if (_tumble <= 0f) return;
            Quaternion q = Quaternion.AngleAxis(_tumble, _tumbleAxis);
            var pivot = new Vector3(0f, 0.6f, 0f);
            Transform rig = _parts[Rig];
            rig.localPosition = pivot + q * (rig.localPosition - pivot);
            rig.localRotation = q * rig.localRotation;
        }

        float _dive;
        bool _diving;

        /// <summary>다이브 중인지: 두 팔을 앞으로 뻗고 몸을 앞으로 눕힌다 (엎어져 있는 동안도 누운 채)</summary>
        public void SetDiving(bool diving)
        {
            if (diving && !_diving) PlayShove();
            _diving = diving;
        }

        void ApplyDive(float dt)
        {
            _dive = Mathf.MoveTowards(_dive, _diving ? 1f : 0f, (_diving ? 8f : 4f) * dt);
            if (_dive <= 0f) return;
            Quaternion q = Quaternion.AngleAxis(80f * _dive, Vector3.right);
            var pivot = new Vector3(0f, 0.5f, 0f);
            Transform rig = _parts[Rig];
            rig.localPosition = pivot + q * (rig.localPosition - pivot);
            rig.localRotation = q * rig.localRotation;
        }

        const float ShoveSeconds = 0.32f;
        float _shoveTime = -1f;

        /// <summary>두 손을 앞으로 뻗어 민다</summary>
        public void PlayShove() => _shoveTime = 0f;

        void ApplyShove(float dt)
        {
            if (_shoveTime < 0f) return;
            _shoveTime += dt;
            if (_shoveTime >= ShoveSeconds)
            {
                _shoveTime = -1f;
                return;
            }
            float k = Mathf.Sin(Mathf.PI * Mathf.Sqrt(_shoveTime / ShoveSeconds)); // 빠르게 뻗고 천천히 돌아온다
            for (int i = 0; i < PartCount; i++)
            {
                if (i != FootL && i != FootR) _parts[i].localPosition += new Vector3(0f, 0f, 0.14f * k);
            }
            foreach (int hand in new[] { HandL, HandR })
            {
                Vector3 p = _parts[hand].localPosition;
                _parts[hand].localPosition = Vector3.Lerp(p, new Vector3(p.x * 0.5f, p.y + 0.2f, 0.75f), k);
            }
        }

        public void PlayEmote(string name)
        {
            EnsureClips();
            if (!_clips.TryGetValue(name, out Clip c) || System.Array.IndexOf(EmoteClips, name) < 0) return;
            _emote = c;
            _emoteTime = 0f;
            _fidget = null;
        }

        const float HitStopSeconds = 0.05f;
        float _hitStop;

        /// <summary>동작을 0.05초 멈춘다 (타격감). 연달아 맞아도 길어지지 않는다</summary>
        public void HitStop() => _hitStop = HitStopSeconds;

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (_hitStop > 0f)
            {
                _hitStop -= dt;
                dt *= 0.02f; // 0 으로 두면 속도를 나누는 계산이 깨진다
            }
            EnsureClips();
            float hs = new Vector2(_vel.x, _vel.z).magnitude / MovementMath.WalkSpeed;
            _locoTime += dt * GaitTimeScale(hs);
            _airTime += dt;
            _airWeight = Mathf.MoveTowards(_airWeight, _grounded ? 0f : 1f, dt / AirFade);

            // 걷기 블렌드: 서기(0) · 걷기(0.45) · 뛰기(1)
            float b = Mathf.Clamp01(hs);
            Pose pose = b <= WalkPoint
                ? Pose.Lerp(_clips["idle"].Sample(_locoTime), _clips["walk"].Sample(_locoTime), b / WalkPoint)
                : Pose.Lerp(_clips["walk"].Sample(_locoTime), _clips["run"].Sample(_locoTime), (b - WalkPoint) / (1f - WalkPoint));
            if (_airWeight > 0f)
            {
                float a = Mathf.Clamp(_vel.y / 8f, -1f, 1f) * 0.5f + 0.5f; // 낙하(-1) → 점프(1)
                Pose air = Pose.Lerp(_clips["fall"].Sample(_airTime), _clips["jump"].Sample(_airTime), a);
                float flail = Mathf.InverseLerp(-4f, -FlailSpeed, _vel.y); // 빨리 떨어질수록 허우적
                if (flail > 0f) air = Pose.Lerp(air, _clips["flail"].Sample(_airTime), flail);
                pose = Pose.Lerp(pose, air, _airWeight);
            }
            if (_landTime >= 0f)
            {
                _landTime += dt;
                pose = OneShot(pose, _clips["land"], _landTime, 0.02f, 0.1f, out bool done);
                if (done) _landTime = -1f;
            }
            // 우승 응원은 감정표현 아래 층: 이긴 사람이 감정표현을 하면 그게 보인다
            _cheerWeight = Mathf.MoveTowards(_cheerWeight, _winning ? 1f : 0f, dt / 0.2f);
            if (_cheerWeight > 0f)
            {
                _cheerTime += dt;
                pose = Pose.Lerp(pose, _clips["cheer"].Sample(_cheerTime), _cheerWeight);
            }
            // 가만히 몇 초 서 있으면 두리번·깡충 (감정표현·우승·넘어짐·다이브 중에는 안 함)
            bool idle = _grounded && hs < 0.05f && !_stunned && !_diving && !_winning && _emote == null;
            if (!idle)
            {
                _idleFor = 0f;
                _fidget = null;
            }
            else
            {
                _idleFor += dt;
                if (_fidget == null && _idleFor >= _fidgetAt)
                {
                    _fidget = _clips[_fidgetCount++ % 2 == 0 ? "fidget_look" : "fidget_hop"];
                    _fidgetTime = 0f;
                    _idleFor = 0f;
                    _fidgetAt = Random.Range(FidgetAfter, FidgetAfter + 3f);
                }
            }
            if (_fidget != null)
            {
                _fidgetTime += dt;
                pose = OneShot(pose, _fidget, _fidgetTime, 0.2f, 0.25f, out bool done);
                if (done) _fidget = null;
            }
            if (_emote != null)
            {
                _emoteTime += dt;
                pose = OneShot(pose, _emote, _emoteTime, 0.15f, 0.2f, out bool done);
                if (done) _emote = null;
            }
            for (int i = 0; i < PartCount; i++)
            {
                _parts[i].localPosition = pose.Pos[i];
                _parts[i].localRotation = pose.Rot[i];
                _parts[i].localScale = pose.Scl[i];
            }
            // 대왕 머리: 0.3초쯤에 부풀거나 줄어든다
            _headScale = Mathf.Lerp(_headScale, _headTarget, 1f - Mathf.Exp(-10f * dt));
            if (Mathf.Abs(_headScale - _headTarget) < 0.001f) _headScale = _headTarget;
            _parts[Head].localScale *= _headScale;
            ApplyFollowThrough(dt);
            ApplyShove(dt);
            ApplyTumble(dt);
            ApplyDive(dt);
            ApplySquash(dt);
            UpdateFace(dt, hs);
            UpdateBlink(dt);
            UpdateShadow();
        }

        // ------------------------------------------------------------------ 따라 움직임 (스프링)

        static readonly Vector3 HatPivotPos = new Vector3(0f, 0.38f, 0f);
        const float LeanPerAccel = 1.2f, LeanMax = 12f, HatTiltMax = 22f, HeadLagMax = 15f;
        Transform _hatPivot;
        Vector3 _accel;
        Spring _leanP, _leanR, _hatP, _hatR, _headYaw;
        float _lastYaw = float.NaN;
        bool _wasGrounded = true;

        /// <summary>
        /// 몸은 빨라질 때 앞으로, 멈출 때 뒤로 기울고(발은 땅에 둔 채), 모자는 한 박자 늦게 출렁이고,
        /// 머리는 몸이 돌 때 살짝 늦게 따라 돈다. 넘어짐·다이브 동안은 그 자세를 그대로 둔다.
        /// </summary>
        void ApplyFollowThrough(float dt)
        {
            float yaw = transform.eulerAngles.y;
            float turn = float.IsNaN(_lastYaw) ? 0f : Mathf.DeltaAngle(_lastYaw, yaw);
            _lastYaw = yaw;
            if (_stunned || _diving || _dive > 0f || _tumble > 0f)
            {
                _leanP = _leanR = _hatP = _hatR = _headYaw = default;
                _hatPivot.localRotation = Quaternion.identity;
                return;
            }
            Vector2 lean = _grounded ? FollowThrough.Lean(_accel, LeanPerAccel, LeanMax) : Vector2.zero;
            _leanP.Step(lean.x, 160f, 14f, dt);
            _leanR.Step(lean.y, 160f, 14f, dt);
            Quaternion q = Quaternion.Euler(_leanP.Value, 0f, _leanR.Value);
            var pivot = new Vector3(0f, 0.25f, 0f);
            for (int i = Body; i <= HandR; i++)
            {
                _parts[i].localPosition = pivot + q * (_parts[i].localPosition - pivot);
                _parts[i].localRotation = q * _parts[i].localRotation;
            }

            // 모자: 몸 기울기를 느슨한 스프링으로 쫓아가며, 그 차이만큼 반대로 젖혀진다. 착지하면 톡 튄다
            if (_grounded && !_wasGrounded) _hatP.Velocity -= 90f;
            _wasGrounded = _grounded;
            _hatP.Step(_leanP.Value, 45f, 5f, dt);
            _hatR.Step(_leanR.Value, 45f, 5f, dt);
            float hp = Mathf.Clamp((_hatP.Value - _leanP.Value) * 1.6f, -HatTiltMax, HatTiltMax);
            float hr = Mathf.Clamp((_hatR.Value - _leanR.Value) * 1.6f, -HatTiltMax, HatTiltMax);
            _hatPivot.localRotation = Quaternion.Euler(hp, 0f, hr);

            // 머리: 몸이 돈 만큼 잠깐 제자리를 보다가 따라온다
            _headYaw.Value = Mathf.Clamp(_headYaw.Value - turn, -HeadLagMax, HeadLagMax);
            _headYaw.Step(0f, 120f, 16f, dt);
            _parts[Head].localRotation = Quaternion.Euler(0f, _headYaw.Value, 0f) * _parts[Head].localRotation;
        }

        /// <summary>머리 크기 배율 (대왕 머리 2). 모자는 머리의 자식이라 함께 커진다</summary>
        public void SetHeadScale(float scale)
        {
            _headTarget = Mathf.Max(0.1f, scale);
        }

        float _headTarget = 1f, _headScale = 1f;

        static Pose OneShot(Pose under, Clip clip, float t, float fadeIn, float fadeOut, out bool done)
        {
            done = t >= clip.Length;
            if (done) return under;
            float w = Mathf.Min(1f, t / fadeIn) * Mathf.Min(1f, (clip.Length - t) / fadeOut);
            return Pose.Lerp(under, clip.Sample(t), Mathf.Clamp01(w));
        }

        /// <summary>
        /// 걷기·뛰기 재생 속도: 서 있을 땐 1(숨쉬기 그대로), 걷기 지점까지는 걷기 박자,
        /// 그 위로는 속도에 따라 걷기 박자에서 뛰기 박자로 매끄럽게 빨라진다.
        /// </summary>
        public static float GaitTimeScale(float hs)
        {
            float walkScale = GaitLen / WalkPeriod;
            if (hs <= WalkPoint) return Mathf.Lerp(1f, walkScale, Mathf.Clamp01(hs / WalkPoint));
            float t = Mathf.Clamp01((hs - WalkPoint) / (1f - WalkPoint));
            return GaitLen / Mathf.Lerp(WalkPeriod, RunPeriod, t);
        }

        /// <summary>2~5초마다 눈을 깜빡인다</summary>
        void UpdateBlink(float dt)
        {
            if (_blinkT >= 0f)
            {
                _blinkT += dt;
                float k = Mathf.Abs(_blinkT / 0.07f - 1f); // 1 → 0 → 1
                bool end = _blinkT >= 0.14f;
                SetEyeY(end ? _eyeOpen : _eyeOpen * Mathf.Max(k, 0.08f));
                if (end) _blinkT = -1f;
            }
            else
            {
                _blinkIn -= dt;
                if (_blinkIn <= 0f)
                {
                    _blinkT = 0f;
                    _blinkIn = Random.Range(2f, 5f);
                }
            }
        }

        void UpdateShadow()
        {
            if (_shadow == null) return;
            Vector3 from = transform.position + Vector3.up * 0.4f;
            // 시작점이 내 캐릭터 충돌체 안이라 자기 몸은 맞지 않는다
            if (!Physics.Raycast(from, Vector3.down, out RaycastHit hit, 30f, ~0, QueryTriggerInteraction.Ignore))
            {
                _shadow.gameObject.SetActive(false);
                return;
            }
            float h = from.y - 0.4f - hit.point.y;
            _shadow.gameObject.SetActive(true);
            _shadow.position = hit.point + Vector3.up * 0.03f;
            _shadow.rotation = Quaternion.identity;
            // 높이 뛸수록 작아진다 (Godot 는 옅어지기도 했지만, 재질을 모두가 같이 써서 크기로만 보여 준다)
            float k = Mathf.Clamp(1f - h / 6f, 0.35f, 1f);
            _shadow.localScale = new Vector3(k, 1f, k);
        }

        // ------------------------------------------------------------------ 도형

        /// <summary>작은 조각일수록 면이 적은 공 (Unity 기본 공은 눈의 반짝임 하나에도 삼각형 768개)</summary>
        static Mesh SphereFor(float radius)
        {
            if (radius < 0.05f) return _tinySphere != null ? _tinySphere : _tinySphere = GameMap.SphereMesh(10, 6);
            if (radius < 0.2f) return _smallSphere != null ? _smallSphere : _smallSphere = GameMap.SphereMesh(16, 10);
            if (_sphere == null)
            {
                var probe = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                _sphere = probe.GetComponent<MeshFilter>().sharedMesh;
                Destroy(probe);
            }
            return _sphere;
        }

        Transform Sphere(Transform parent, float radius, Vector3 pos, Vector3 scl, Material mat)
        {
            var go = new GameObject("Sphere");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scl;
            // 반지름은 자식 메시 크기로 (Godot 처럼 부모 scale 에 자식 위치가 같이 늘어나게)
            var mesh = new GameObject("Mesh");
            mesh.transform.SetParent(go.transform, false);
            mesh.transform.localScale = Vector3.one * radius * 2f;
            mesh.AddComponent<MeshFilter>().sharedMesh = SphereFor(radius);
            var r = mesh.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go.transform;
        }

        static readonly Dictionary<Vector3, Mesh> CylinderCache = new Dictionary<Vector3, Mesh>();

        Transform Cylinder(Transform parent, float top, float bottom, float height, Vector3 pos, Material mat)
        {
            var key = new Vector3(top, bottom, height);
            if (!CylinderCache.TryGetValue(key, out Mesh m))
                CylinderCache[key] = m = GameMap.CylinderMesh(top, bottom, height, 20);
            var go = new GameObject("Cylinder");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.AddComponent<MeshFilter>().sharedMesh = m;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go.transform;
        }

        static readonly Dictionary<Vector4, Material> MatCache = new Dictionary<Vector4, Material>();

        /// <summary>캐릭터 재질 (툰 명암). edge: 가장자리를 얼마나 어둡게 (얼굴 부품은 0)</summary>
        static Material Mat(Color c, float edge = 0.55f)
        {
            var key = new Vector4(c.r, c.g, c.b, edge + c.a * 10f);
            if (!MatCache.TryGetValue(key, out Material m))
            {
                MatCache[key] = m = GameMap.NewLit(c);
                // 툰 느낌: 반사광을 줄여 파스텔 색이 그대로 보이게
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.15f);
                if (m.HasProperty("_Toon"))
                {
                    m.SetFloat("_Toon", 1f);
                    m.SetFloat("_Edge", edge);
                }
            }
            return m;
        }

        /// <summary>목도리·신발 색: 몸 색의 반대편 색 → 멀리서도 내 캐릭터가 눈에 띈다 (회색·흰색 몸은 산호색)</summary>
        public static Color Accent(Color c)
        {
            Color.RGBToHSV(c, out float h, out float s, out float v);
            return s < 0.22f ? new Color(1f, 0.45f, 0.42f) : Color.HSVToRGB((h + 0.47f) % 1f, 0.62f, v < 0.75f ? 1f : 0.88f);
        }

        static Mesh _smileMesh, _scarfMesh;

        /// <summary>목도리: 목둘레 고리 + 앞쪽 매듭과 짧은 두 가닥</summary>
        void BuildScarf(Transform body, Material mat)
        {
            if (_scarfMesh == null)
                _scarfMesh = Tube(24, 8, true, t => new Vector3(Mathf.Sin(t * Mathf.PI * 2f) * 0.30f, 0.315f, Mathf.Cos(t * Mathf.PI * 2f) * 0.285f), t => 0.075f);
            Shape(body, "Scarf", _scarfMesh, mat);
            Sphere(body, 0.075f, G(0.17f, 0.29f, 0.29f), new Vector3(1f, 0.9f, 0.8f), mat);
            Sphere(body, 0.1f, G(0.14f, 0.17f, 0.36f), new Vector3(0.55f, 1.15f, 0.3f), mat).localRotation = R(-12f, 0f, -8f);
            Sphere(body, 0.09f, G(0.24f, 0.18f, 0.32f), new Vector3(0.55f, 1.1f, 0.3f), mat).localRotation = R(-12f, 25f, 16f);
        }

        static void Shape(Transform parent, string name, Mesh mesh, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>곡선을 따라가는 둥근 관 (closed = 고리). 열린 관의 끝은 한 점으로 오므린다</summary>
        static Mesh Tube(int steps, int sides, bool closed, System.Func<float, Vector3> path, System.Func<float, float> radius)
        {
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var tri = new List<int>();
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps, e = 0.5f / steps;
                Vector3 c = path(t);
                Vector3 along = (closed ? path(t + e) - path(t - e) : path(Mathf.Min(1f, t + e)) - path(Mathf.Max(0f, t - e))).normalized;
                Vector3 a = Vector3.Cross(along, Mathf.Abs(along.y) > 0.9f ? Vector3.forward : Vector3.up).normalized, b = Vector3.Cross(a, along);
                float r = radius(t) * (closed ? 1f : Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow(Mathf.Abs(t * 2f - 1f), 6f))));
                for (int k = 0; k <= sides; k++)
                {
                    float g = Mathf.PI * 2f * k / sides;
                    Vector3 d = a * Mathf.Cos(g) + b * Mathf.Sin(g);
                    v.Add(c + d * r);
                    n.Add(d);
                    if (i == steps || k == sides) continue;
                    int p = i * (sides + 1) + k, q = p + sides + 1;
                    tri.AddRange(new[] { p, p + 1, q, p + 1, q + 1, q });
                }
            }
            var m = new Mesh { name = "Tube" };
            m.SetVertices(v);
            m.SetNormals(n);
            m.SetTriangles(tri, 0);
            // 바깥을 보게: 첫 삼각형이 법선과 반대면 뒤집는다
            Vector3 face = Vector3.Cross(v[tri[steps / 2 * sides * 6 + 1]] - v[tri[steps / 2 * sides * 6]], v[tri[steps / 2 * sides * 6 + 2]] - v[tri[steps / 2 * sides * 6]]);
            if (Vector3.Dot(face, n[tri[steps / 2 * sides * 6]]) < 0f)
            {
                tri.Reverse();
                m.SetTriangles(tri, 0);
            }
            m.RecalculateBounds();
            return m;
        }

        static Color Lighten(Color c, float k) => new Color(c.r + (1f - c.r) * k, c.g + (1f - c.g) * k, c.b + (1f - c.b) * k, c.a);
        static Color Darken(Color c, float k) => new Color(c.r * (1f - k), c.g * (1f - k), c.b * (1f - k), c.a);

        /// <summary>Godot 모델 좌표 → Unity (x 반전)</summary>
        static Vector3 G(float x, float y, float z) => new Vector3(-x, y, z);
        static Vector3 G(Vector3 v) => new Vector3(-v.x, v.y, v.z);
        /// <summary>Godot 오일러 각도(도) → Unity 회전 (x 반전이라 y·z 축 부호가 바뀐다)</summary>
        static Quaternion R(float x, float y, float z) => Quaternion.Euler(x, -y, -z);

        // ------------------------------------------------------------------ 애니메이션 데이터

        struct Pose
        {
            public Vector3[] Pos;
            public Quaternion[] Rot;
            public Vector3[] Scl;

            // 한 프레임에 캐릭터마다 자세를 10개쯤 만들었다 버리면 쓰레기가 쌓여 웹에서 가끔 화면이 멈칫한다 → 돌려쓴다.
            // 자세는 LateUpdate 한 번 안에서만 쓰고 (한 번에 최대 17개), 한 바퀴 돌면 앞의 것을 덮어쓴다.
            static readonly Pose[] Pool = new Pose[32];
            static int _next;

            static Pose Take()
            {
                _next = (_next + 1) % Pool.Length;
                if (Pool[_next].Pos == null) Pool[_next] = new Pose { Pos = new Vector3[PartCount], Rot = new Quaternion[PartCount], Scl = new Vector3[PartCount] };
                return Pool[_next];
            }

            public static Pose RestPose()
            {
                Pose p = Take();
                for (int i = 0; i < PartCount; i++)
                {
                    p.Pos[i] = Rest[i];
                    p.Rot[i] = Quaternion.identity;
                    p.Scl[i] = Vector3.one;
                }
                return p;
            }

            public static Pose Lerp(Pose a, Pose b, float t)
            {
                Pose p = Take();
                for (int i = 0; i < PartCount; i++)
                {
                    p.Pos[i] = Vector3.LerpUnclamped(a.Pos[i], b.Pos[i], t);
                    p.Rot[i] = Quaternion.Slerp(a.Rot[i], b.Rot[i], t);
                    p.Scl[i] = Vector3.LerpUnclamped(a.Scl[i], b.Scl[i], t);
                }
                return p;
            }
        }

        enum Kind { Pos, Rot, Scl }

        class Track
        {
            public int Part;
            public Kind Kind;
            public float[] Times;
            public Vector3[] Values;

            public Vector3 Sample(float t)
            {
                if (t <= Times[0]) return Values[0];
                for (int i = 1; i < Times.Length; i++)
                    if (t <= Times[i])
                        return Vector3.Lerp(Values[i - 1], Values[i], (t - Times[i - 1]) / Mathf.Max(Times[i] - Times[i - 1], 1e-5f));
                return Values[Values.Length - 1];
            }
        }

        class Clip
        {
            public float Length;
            public bool Loop;
            public readonly List<Track> Tracks = new List<Track>();

            /// <summary>keys: 시간, 값 쌍. 위치는 쉬는 자세 기준 오프셋(Godot 좌표), 회전은 오일러 각도(도)</summary>
            public Clip P(int part, params object[] keys) => Add(part, Kind.Pos, keys);
            public Clip R(int part, params object[] keys) => Add(part, Kind.Rot, keys);
            public Clip S(int part, params object[] keys) => Add(part, Kind.Scl, keys);

            Clip Add(int part, Kind kind, object[] keys)
            {
                int n = keys.Length / 2;
                var tr = new Track { Part = part, Kind = kind, Times = new float[n], Values = new Vector3[n] };
                for (int i = 0; i < n; i++)
                {
                    tr.Times[i] = System.Convert.ToSingle(keys[i * 2]);
                    tr.Values[i] = (Vector3)keys[i * 2 + 1];
                }
                Tracks.Add(tr);
                return this;
            }

            public Pose Sample(float t)
            {
                if (Loop && Length > 0f) t = Mathf.Repeat(t, Length);
                Pose p = Pose.RestPose();
                foreach (Track tr in Tracks)
                {
                    Vector3 v = tr.Sample(t);
                    switch (tr.Kind)
                    {
                        case Kind.Pos: p.Pos[tr.Part] = Rest[tr.Part] + G(v); break;
                        case Kind.Rot: p.Rot[tr.Part] = CharacterRig.R(v.x, v.y, v.z); break;
                        default: p.Scl[tr.Part] = v; break;
                    }
                }
                return p;
            }
        }

        static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

        static void EnsureClips()
        {
            if (_clips != null) return;
            Vector3 zero = Vector3.zero, one = Vector3.one;
            _clips = new Dictionary<string, Clip>();

            _clips["idle"] = new Clip { Length = 1.6f, Loop = true }
                .S(Rig, 0f, one, 0.8f, V(1.03f, 0.97f, 1.03f), 1.6f, one)
                .R(Head, 0f, zero, 0.8f, V(0, 0, 3), 1.6f, zero)
                .P(HandL, 0f, zero, 0.8f, V(0, -0.02f, 0), 1.6f, zero)
                .P(HandR, 0f, zero, 0.8f, V(0, -0.02f, 0), 1.6f, zero);

            // 걷기·뛰기 클립 길이를 같게 맞춰 섞일 때 두 발 위치가 엇갈리지 않게 한다
            _clips["walk"] = Gait(GaitLen, 0.2f, 0.1f, 0.06f, 0.14f, 4f, 3f);
            _clips["run"] = Gait(GaitLen, 0.3f, 0.16f, 0.10f, 0.22f, 12f, 4f);

            _clips["jump"] = new Clip { Length = 0.25f }
                .S(Rig, 0f, V(0.85f, 1.2f, 0.85f), 0.25f, V(0.95f, 1.05f, 0.95f))
                .P(HandL, 0f, V(0.05f, 0.3f, 0))
                .P(HandR, 0f, V(-0.05f, 0.3f, 0))
                .P(FootL, 0f, V(0, 0.05f, -0.05f))
                .P(FootR, 0f, V(0, 0.08f, 0.05f));

            _clips["fall"] = new Clip { Length = 0.4f, Loop = true }
                .P(HandL, 0f, V(0.1f, 0.35f, 0), 0.2f, V(0.14f, 0.45f, 0), 0.4f, V(0.1f, 0.35f, 0))
                .P(HandR, 0f, V(-0.14f, 0.45f, 0), 0.2f, V(-0.1f, 0.35f, 0), 0.4f, V(-0.14f, 0.45f, 0))
                .P(FootL, 0f, V(0, 0.04f, 0.06f), 0.2f, V(0, 0.08f, -0.06f), 0.4f, V(0, 0.04f, 0.06f))
                .P(FootR, 0f, V(0, 0.08f, -0.06f), 0.2f, V(0, 0.04f, 0.06f), 0.4f, V(0, 0.08f, -0.06f));

            _clips["land"] = new Clip { Length = 0.25f }
                .S(Rig, 0f, V(1.25f, 0.75f, 1.25f), 0.1f, V(0.94f, 1.07f, 0.94f), 0.25f, one);

            Vector3 up = V(0.05f, 0.55f, 0.1f), side = V(0.2f, 0.55f, 0.1f);
            _clips["wave"] = new Clip { Length = 1.5f }
                .P(HandL, 0f, zero, 0.2f, up, 0.4f, side, 0.6f, up, 0.8f, side, 1.0f, up, 1.3f, up, 1.5f, zero)
                .R(Head, 0f, zero, 0.3f, V(0, 0, 8), 1.2f, V(0, 0, 8), 1.5f, zero);

            var rk = new List<object>();
            var pk = new List<object>();
            var hl = new List<object>();
            var hr = new List<object>();
            for (int i = 0; i < 9; i++)
            {
                float t = i * 0.25f;
                float s = i % 2 == 0 ? 0f : (i % 4 == 1 ? 1f : -1f);
                rk.Add(t); rk.Add(V(0, 25f * s, 8f * s));
                pk.Add(t); pk.Add(V(0, i % 2 == 0 ? 0f : 0.12f, 0));
                hl.Add(t); hl.Add(i % 4 < 2 ? V(0.05f, 0.5f, 0) : V(0.05f, 0f, 0.1f));
                hr.Add(t); hr.Add(i % 4 < 2 ? V(-0.05f, 0f, 0.1f) : V(-0.05f, 0.5f, 0));
            }
            _clips["dance"] = new Clip { Length = 2f }.R(Rig, rk.ToArray()).P(Rig, pk.ToArray()).P(HandL, hl.ToArray()).P(HandR, hr.ToArray());

            var vk = new List<object>();
            for (int i = 0; i < 9; i++)
            {
                vk.Add(i * 0.2f);
                vk.Add(i % 2 == 1 && i < 8 ? V(0, 0.45f, 0) : zero);
            }
            _clips["victory"] = new Clip { Length = 1.6f }
                .P(Rig, vk.ToArray())
                .P(HandL, 0f, zero, 0.15f, V(0.1f, 0.55f, 0), 1.4f, V(0.1f, 0.55f, 0), 1.6f, zero)
                .P(HandR, 0f, zero, 0.15f, V(-0.1f, 0.55f, 0), 1.4f, V(-0.1f, 0.55f, 0), 1.6f, zero);

            _clips["defeat"] = new Clip { Length = 1.8f }
                .R(Head, 0f, zero, 0.3f, V(25, 0, 0), 1.5f, V(25, 0, 5), 1.8f, zero)
                .R(Rig, 0f, zero, 0.3f, V(10, 0, 0), 1.5f, V(10, 0, 0), 1.8f, zero)
                .S(Rig, 0f, one, 0.3f, V(1.05f, 0.9f, 1.05f), 1.5f, V(1.05f, 0.9f, 1.05f), 1.8f, one)
                .P(HandL, 0f, zero, 0.3f, V(-0.1f, -0.15f, 0.12f), 1.5f, V(-0.1f, -0.15f, 0.12f), 1.8f, zero)
                .P(HandR, 0f, zero, 0.3f, V(0.1f, -0.15f, 0.12f), 1.5f, V(0.1f, -0.15f, 0.12f), 1.8f, zero);

            // 우승 응원 (반복): 깡충깡충 뛰며 두 손을 머리 위로
            _clips["cheer"] = new Clip { Length = 1.2f, Loop = true }
                .P(Rig, 0f, zero, 0.3f, V(0, 0.3f, 0), 0.6f, zero, 0.9f, V(0, 0.3f, 0), 1.2f, zero)
                .S(Rig, 0f, V(1.08f, 0.92f, 1.08f), 0.15f, V(0.95f, 1.06f, 0.95f), 0.6f, V(1.08f, 0.92f, 1.08f), 0.75f, V(0.95f, 1.06f, 0.95f), 1.2f, V(1.08f, 0.92f, 1.08f))
                .P(HandL, 0f, V(0.15f, 0.72f, 0), 0.3f, V(0.22f, 0.82f, 0.05f), 0.6f, V(0.15f, 0.72f, 0), 0.9f, V(0.22f, 0.82f, 0.05f), 1.2f, V(0.15f, 0.72f, 0))
                .P(HandR, 0f, V(-0.15f, 0.72f, 0), 0.3f, V(-0.22f, 0.82f, 0.05f), 0.6f, V(-0.15f, 0.72f, 0), 0.9f, V(-0.22f, 0.82f, 0.05f), 1.2f, V(-0.15f, 0.72f, 0))
                .R(Head, 0f, V(-8, 0, 0), 0.6f, V(-8, 0, 6), 1.2f, V(-8, 0, 0));

            // 가만히 서 있을 때 가끔: 두리번 / 제자리 깡충
            _clips["fidget_look"] = new Clip { Length = 1.4f }
                .R(Head, 0f, zero, 0.3f, V(0, 35, 0), 0.6f, V(0, 35, 0), 0.9f, V(0, -35, 0), 1.15f, V(0, -35, 0), 1.4f, zero)
                .R(Body, 0f, zero, 0.3f, V(0, 10, 0), 0.6f, V(0, 10, 0), 0.9f, V(0, -10, 0), 1.15f, V(0, -10, 0), 1.4f, zero);
            _clips["fidget_hop"] = new Clip { Length = 0.8f }
                .P(Rig, 0f, zero, 0.15f, zero, 0.35f, V(0, 0.25f, 0), 0.55f, zero, 0.8f, zero)
                .S(Rig, 0f, one, 0.15f, V(1.12f, 0.88f, 1.12f), 0.3f, V(0.92f, 1.1f, 0.92f), 0.55f, V(1.1f, 0.9f, 1.1f), 0.8f, one)
                .P(HandL, 0f, zero, 0.35f, V(0.05f, 0.25f, 0), 0.8f, zero)
                .P(HandR, 0f, zero, 0.35f, V(-0.05f, 0.25f, 0), 0.8f, zero);

            // 빨리 떨어질 때 (반복): 두 팔을 머리 위로 풍차처럼 허우적, 발은 버둥
            Vector3 a0 = V(0.25f, 0.78f, 0), a1 = V(0.36f, 0.66f, 0.12f), a2 = V(0.27f, 0.6f, 0), a3 = V(0.16f, 0.66f, -0.12f);
            Vector3 b0 = V(-0.25f, 0.78f, 0), b1 = V(-0.36f, 0.66f, 0.12f), b2 = V(-0.27f, 0.6f, 0), b3 = V(-0.16f, 0.66f, -0.12f);
            _clips["flail"] = new Clip { Length = 0.5f, Loop = true }
                .P(HandL, 0f, a0, 0.125f, a1, 0.25f, a2, 0.375f, a3, 0.5f, a0)
                .P(HandR, 0f, b2, 0.125f, b3, 0.25f, b0, 0.375f, b1, 0.5f, b2)
                .P(FootL, 0f, V(0, 0.04f, 0.1f), 0.25f, V(0, 0.1f, -0.1f), 0.5f, V(0, 0.04f, 0.1f))
                .P(FootR, 0f, V(0, 0.1f, -0.1f), 0.25f, V(0, 0.04f, 0.1f), 0.5f, V(0, 0.1f, -0.1f))
                .R(Head, 0f, V(-10, 0, -5), 0.25f, V(-10, 0, 5), 0.5f, V(-10, 0, -5));

            _clips["knockdown"] = new Clip { Length = 1.4f }
                .R(Rig, 0f, zero, 0.25f, V(-80, 0, 0), 1.0f, V(-80, 0, 0), 1.4f, zero)
                .P(Rig, 0f, zero, 0.25f, V(0, 0.4f, -0.3f), 1.0f, V(0, 0.4f, -0.3f), 1.4f, zero);
        }

        static Clip Gait(float length, float stride, float lift, float bob, float swing, float pitch, float roll)
        {
            float q = length / 4f;
            Vector3 zero = Vector3.zero;
            return new Clip { Length = length, Loop = true }
                .P(FootL, 0f, V(0, 0, stride), q, V(0, lift, 0), 2 * q, V(0, 0, -stride), 3 * q, zero, length, V(0, 0, stride))
                .P(FootR, 0f, V(0, 0, -stride), q, zero, 2 * q, V(0, 0, stride), 3 * q, V(0, lift, 0), length, V(0, 0, -stride))
                .P(Rig, 0f, zero, q, V(0, bob, 0), 2 * q, zero, 3 * q, V(0, bob, 0), length, zero)
                .P(HandL, 0f, V(0, 0, -swing), 2 * q, V(0, 0.03f, swing), length, V(0, 0, -swing))
                .P(HandR, 0f, V(0, 0.03f, swing), 2 * q, V(0, 0, -swing), length, V(0, 0.03f, swing))
                .R(Rig, 0f, V(pitch, 0, roll), 2 * q, V(pitch, 0, -roll), length, V(pitch, 0, roll));
        }
    }
}
