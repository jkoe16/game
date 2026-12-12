using PartyWorld.CameraRig;
using PartyWorld.Player;
using PartyWorld.UI;
using UnityEngine;

namespace PartyWorld.Sandbox
{
    /// <summary>
    /// 2단계(혼자 이동) 시험장. 실행하면 바닥·계단·경사로·높이별 상자를 만들고 플레이어와 카메라를 놓는다.
    /// Godot 판과 이동 느낌을 비교하는 용도라 맵 꾸미기는 하지 않는다. 화면 왼쪽 위에 FPS와 속도를 보여 준다.
    /// </summary>
    public class MovementSandbox : MonoBehaviour
    {
        const int PlayerLayer = 2; // Ignore Raycast: 카메라·바닥 검사에서 플레이어 자신을 뺀다

        LocalPlayerController _controller;
        PlayerBody _body;

        /// <summary>왼쪽 위 FPS·속도 표시 (시작 메뉴에서 열면 메뉴 쪽 표시를 쓰므로 끈다)</summary>
        public bool ShowHud = true;

        public LocalPlayerController Controller => _controller;
        public PlayerBody Body => _body;
        float _fps;
        float _fpsTimer;
        int _fpsFrames;
        float _startupSeconds;

        void Start()
        {
            _startupSeconds = Time.realtimeSinceStartup;
            Application.targetFrameRate = 60;
            BuildLevel();
            SpawnPlayer(new Vector3(0f, 0.1f, 0f));
        }

        void BuildLevel()
        {
            if (FindAnyObjectByType<Light>() == null)
            {
                var sun = new GameObject("Sun").AddComponent<Light>();
                sun.type = LightType.Directional;
                sun.shadows = LightShadows.Soft;
                sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            }
            var level = new GameObject("Level").transform;

            Block(level, "Ground", new Vector3(0f, -0.5f, 0f), new Vector3(80f, 1f, 80f), new Color(0.55f, 0.75f, 0.5f));

            // 계단: 0.3m씩 8칸 (StepHeight 0.35 이하라 걸어서 올라감)
            for (int i = 0; i < 8; i++)
            {
                float h = 0.3f * (i + 1);
                Block(level, "Stair" + i, new Vector3(8f, h * 0.5f, 4f + i * 0.6f), new Vector3(3f, h, 0.6f), new Color(0.85f, 0.8f, 0.65f));
            }
            Block(level, "StairTop", new Vector3(8f, 1.2f, 10.6f), new Vector3(3f, 2.4f, 2f), new Color(0.85f, 0.8f, 0.65f));

            // 0.5m 턱: 걸어서는 못 넘고 점프해야 함
            Block(level, "Ledge05", new Vector3(-8f, 0.25f, 5f), new Vector3(3f, 0.5f, 3f), new Color(0.9f, 0.6f, 0.5f));

            // 경사로 30°(올라감), 55°(미끄러져 못 올라감, 바닥 각도 한계 46°)
            Ramp(level, "Ramp30", new Vector3(14f, 0f, -4f), 30f, new Color(0.6f, 0.7f, 0.9f));
            Ramp(level, "Ramp55", new Vector3(20f, 0f, -4f), 55f, new Color(0.9f, 0.5f, 0.5f));

            // 높이별 상자: 점프 최고 높이는 10²/(2×26) ≈ 1.92m
            Block(level, "Box10", new Vector3(-4f, 0.5f, -8f), new Vector3(2f, 1f, 2f), new Color(0.95f, 0.85f, 0.4f));
            Block(level, "Box15", new Vector3(-8f, 0.75f, -8f), new Vector3(2f, 1.5f, 2f), new Color(0.95f, 0.7f, 0.3f));
            Block(level, "Box22", new Vector3(-12f, 1.1f, -8f), new Vector3(2f, 2.2f, 2f), new Color(0.8f, 0.4f, 0.3f));

            // 벽 (미끄러지며 막히는지, 카메라가 벽을 뚫지 않는지)
            Block(level, "Wall", new Vector3(0f, 2f, 16f), new Vector3(12f, 4f, 1f), new Color(0.7f, 0.7f, 0.75f));

            // 떨어질 구멍이 있는 다리: 떨어지면 스폰 지점으로 돌아옴
            Block(level, "BridgeA", new Vector3(-20f, 2f, 0f), new Vector3(3f, 0.5f, 6f), new Color(0.6f, 0.5f, 0.4f));
            Block(level, "BridgeB", new Vector3(-20f, 2f, 9f), new Vector3(3f, 0.5f, 6f), new Color(0.6f, 0.5f, 0.4f));
            Block(level, "BridgeStep", new Vector3(-20f, 0.75f, -4.5f), new Vector3(3f, 1.5f, 3f), new Color(0.6f, 0.5f, 0.4f));
        }

        static void Block(Transform parent, string name, Vector3 center, Vector3 size, Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = PartyWorld.Maps.GameMap.NewLit(color);
        }

        static void Ramp(Transform parent, string name, Vector3 foot, float angle, Color color)
        {
            const float length = 8f;
            const float width = 3f;
            float rad = angle * Mathf.Deg2Rad;
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localScale = new Vector3(width, 0.4f, length);
            go.transform.localRotation = Quaternion.Euler(-angle, 0f, 0f);
            // 경사면 아래쪽 끝이 foot에 오도록
            go.transform.localPosition = foot + new Vector3(0f, Mathf.Sin(rad) * length * 0.5f, Mathf.Cos(rad) * length * 0.5f);
            go.GetComponent<Renderer>().sharedMaterial = PartyWorld.Maps.GameMap.NewLit(color);
        }

        void SpawnPlayer(Vector3 spawn)
        {
            var bodyGo = new GameObject("Player");
            bodyGo.layer = PlayerLayer;
            bodyGo.transform.position = spawn;
            bodyGo.AddComponent<CharacterController>();
            _body = bodyGo.AddComponent<PlayerBody>();
            _body.Teleport(spawn);

            PlayerVisual visual = PlayerVisual.Create(_body, new Color(0.35f, 0.6f, 1f));

            foreach (var cam in FindObjectsByType<Camera>(FindObjectsSortMode.None)) Destroy(cam.gameObject);
            var camGo = new GameObject("PlayerCamera");
            camGo.tag = "MainCamera";
            if (FindAnyObjectByType<AudioListener>() == null) camGo.AddComponent<AudioListener>();
            var rig = camGo.AddComponent<ThirdPersonCamera>();
            rig.Target = _body;
            rig.TargetVisual = visual;

            _controller = bodyGo.AddComponent<LocalPlayerController>();
            _controller.Body = _body;
            _controller.Camera = rig;
            _controller.SpawnPoint = spawn;

            var touch = new GameObject("TouchControls").AddComponent<TouchControls>();
            touch.Controller = _controller;
            touch.Camera = rig;
        }

        void Update()
        {
            _fpsFrames++;
            _fpsTimer += Time.unscaledDeltaTime;
            if (_fpsTimer >= 0.5f)
            {
                _fps = _fpsFrames / _fpsTimer;
                _fpsFrames = 0;
                _fpsTimer = 0f;
            }
        }

        void OnGUI()
        {
            if (_body == null || !ShowHud) return;
            var style = new GUIStyle(GUI.skin.label) { fontSize = Mathf.Max(14, Screen.height / 45) };
            style.normal.textColor = Color.white;
            float speed = new Vector2(_body.Velocity.x, _body.Velocity.z).magnitude;
            string text = $"FPS {_fps:0}   speed {speed:0.00} m/s   floor {(_body.OnFloor ? "yes" : "no")}   " +
                          $"y {_body.transform.position.y:0.00}   startup {_startupSeconds:0.0}s";
            GUI.Label(new Rect(10, 8, Screen.width - 20, 40), text, style);
        }
    }
}
