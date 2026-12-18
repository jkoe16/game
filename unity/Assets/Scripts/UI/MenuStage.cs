using PartyWorld.Game;
using PartyWorld.Maps;
using PartyWorld.Player;
using UnityEngine;

namespace PartyWorld.UI
{
    /// <summary>
    /// 메뉴에 나오는 내 캐릭터. 멀리 떨어진 작은 무대를 따로 찍어서(RenderTexture) 메뉴 위에 그린다.
    /// 게임을 시작할 때는 Close 로 치운다 (게임이 장면의 카메라와 햇빛을 찾아 쓰기 때문).
    /// </summary>
    public class MenuStage : MonoBehaviour
    {
        static readonly Vector3 Place = new Vector3(0f, -1000f, 0f);
        static readonly string[] Tricks = { "wave", "dance", "victory" };

        Camera _cam;
        RenderTexture _rt;
        Transform _turn;
        CharacterRig _rig;
        int _color = -1, _hat = -1;
        int _trick;
        float _time;
        bool _close;

        public static MenuStage Open(int color, int hat)
        {
            var stage = new GameObject("MenuStage").AddComponent<MenuStage>();
            stage.transform.position = Place;
            stage.Build();
            stage.Wear(color, hat);
            stage.Trick(); // 인사
            return stage;
        }

        void Build()
        {
            GraphicsTuning.ApplyAmbient();
            Light sun = FindAnyObjectByType<Light>();
            if (sun == null)
            {
                sun = new GameObject("StageSun").AddComponent<Light>();
                sun.transform.SetParent(transform, false);
                sun.type = LightType.Directional;
                sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            }
            // 햇빛이 얼굴 쪽에서 비스듬히 오도록 무대를 돌린다 (캐릭터는 무대의 +Z 를 본다)
            transform.rotation = Quaternion.Euler(0f, sun.transform.eulerAngles.y + 180f + 30f, 0f);

            // 쇼 무대 같은 둥근 발판 (발밑 그림자가 여기에 맺힌다): 크림색 윗판, 분홍·금색 띠, 둘레의 꼬마전구
            Disc(1.05f, 1.12f, 0.16f, -0.08f, new Color(1f, 0.94f, 0.82f));
            Disc(1.18f, 1.24f, 0.1f, -0.2f, new Color(1f, 0.78f, 0.3f));
            Disc(1.26f, 1.36f, 0.2f, -0.35f, new Color(1f, 0.55f, 0.72f));
            for (int i = 0; i < 14; i++)
            {
                float a = Mathf.PI * 2f * i / 14f;
                var bulb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Collider bc = bulb.GetComponent<Collider>();
                bc.enabled = false;
                Destroy(bc);
                bulb.transform.SetParent(transform, false);
                bulb.transform.localPosition = new Vector3(Mathf.Sin(a) * 1.33f, -0.33f, Mathf.Cos(a) * 1.33f);
                bulb.transform.localScale = Vector3.one * 0.11f;
                bulb.GetComponent<Renderer>().sharedMaterial = GameMap.NewLit(i % 2 == 0 ? new Color(1f, 0.95f, 0.6f) : Color.white);
            }
            var floor = gameObject.AddComponent<BoxCollider>();
            floor.size = new Vector3(3f, 0.2f, 3f);
            floor.center = new Vector3(0f, -0.1f, 0f);

            _turn = new GameObject("Turn").transform;
            _turn.SetParent(transform, false);

            _cam = new GameObject("StageCamera").AddComponent<Camera>();
            _cam.transform.SetParent(transform, false);
            _cam.transform.localPosition = new Vector3(0f, 1.35f, 6.4f);
            _cam.transform.localRotation = Quaternion.Euler(5f, 180f, 0f);
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.8f, 0.8f, 1f, 0f); // 투명 (가장자리가 하늘색에 섞이게)
            _cam.allowHDR = false; // HDR 화면에는 투명도가 남지 않는다
            _cam.nearClipPlane = 0.5f;
            _cam.farClipPlane = 20f;
            _cam.enabled = false; // 그릴 크기를 알게 되면 켠다
        }

        void Disc(float top, float bottom, float height, float y, Color color)
        {
            var go = new GameObject("Pedestal");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, y, 0f);
            go.AddComponent<MeshFilter>().sharedMesh = GameMap.CylinderMesh(top, bottom, height, 40);
            go.AddComponent<MeshRenderer>().sharedMaterial = GameMap.NewLit(color);
        }

        /// <summary>색·모자가 바뀌었을 때만 다시 만든다</summary>
        public void Wear(int color, int hat)
        {
            if (color == _color && hat == _hat) return;
            _color = color;
            _hat = hat;
            if (_rig != null) Destroy(_rig.gameObject);
            _rig = CharacterRig.Build(_turn, Auth.Appearance.BodyColors[color], hat);
        }

        /// <summary>누를 때마다 인사 → 춤 → 만세</summary>
        public void Trick() => _rig.PlayEmote(Tricks[_trick++ % Tricks.Length]);

        public void Draw(Rect r)
        {
            if (Event.current.type != EventType.Repaint || _close) return;
            int w = Mathf.Clamp(Mathf.RoundToInt(r.width), 16, 2048), h = Mathf.Clamp(Mathf.RoundToInt(r.height), 16, 2048);
            if (_rt == null || _rt.width != w || _rt.height != h)
            {
                Release();
                _rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4, hideFlags = HideFlags.HideAndDontSave };
                _cam.targetTexture = _rt;
                _cam.enabled = true;
                // 모자까지 세로로 다 들어오고, 좁은 칸에서는 발판 폭에 맞춘다
                float tall = 3.3f, wide = 3f, dist = _cam.transform.localPosition.z;
                _cam.fieldOfView = 2f * Mathf.Atan(Mathf.Max(tall, wide * h / w) * 0.5f / dist) * Mathf.Rad2Deg;
                return; // 아직 찍히지 않았다
            }
            GUI.DrawTexture(r, _rt, ScaleMode.StretchToFill, true);
        }

        void Update()
        {
            _time += Time.deltaTime;
            _turn.localRotation = Quaternion.Euler(0f, 38f * Mathf.Sin(_time * 0.55f), 0f);
            _rig.UpdateMotion(Vector3.zero, true, Time.deltaTime);
        }

        public void Close()
        {
            _close = true;
            gameObject.SetActive(false); // 지워지기 전에 게임이 이 카메라·햇빛을 찾지 않게
            Destroy(gameObject);
        }

        void Release()
        {
            if (_rt == null) return;
            if (_cam != null) _cam.targetTexture = null;
            _rt.Release();
            Destroy(_rt);
            _rt = null;
        }

        void OnDestroy() => Release();
    }
}
