using PartyWorld.Maps;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PartyWorld.Game
{
    /// <summary>화질: 하늘·햇빛·안개 색을 맵에 맞추고, 느린 기기에서는 화질을 스스로 낮춘다.</summary>
    public static class GraphicsTuning
    {
        static Material _sky;
        static float _slowTime;
        static int _level;

        static UniversalRenderPipelineAsset Urp => GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;

        /// <summary>그늘진 곳의 밝기 (맵과 메뉴 캐릭터가 같은 값을 쓴다)</summary>
        public static void ApplyAmbient()
        {
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.62f, 0.7f, 0.9f);
            RenderSettings.ambientEquatorColor = new Color(0.62f, 0.6f, 0.7f);
            RenderSettings.ambientGroundColor = new Color(0.45f, 0.4f, 0.45f);
        }

        public static void ApplyWorld(GameMap map, Camera cam, Light sun)
        {
            Color horizon = Color.Lerp(map.SkyColor, Color.white, 0.62f);
            RenderSettings.fog = true;
            RenderSettings.fogColor = horizon;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = 45f;
            RenderSettings.fogEndDistance = 170f;
            ApplyAmbient();
            if (sun != null)
            {
                sun.color = new Color(1f, 0.95f, 0.86f);
                sun.intensity = 1.12f;
                sun.shadowStrength = 1f;
            }
            cam.backgroundColor = horizon;
            if (_sky == null)
            {
                var shader = Resources.Load<Shader>("Shaders/PartySky");
                if (shader == null || !shader.isSupported) return; // 단색 하늘로
                _sky = new Material(shader);
            }
            _sky.SetColor("_Top", Color.Lerp(map.SkyColor, new Color(0.2f, 0.42f, 0.92f), 0.45f));
            _sky.SetColor("_Horizon", horizon);
            if (sun != null) _sky.SetVector("_Sun", -sun.transform.forward);
            RenderSettings.skybox = _sky;
            cam.clearFlags = CameraClearFlags.Skybox;
        }

        /// <summary>낮추는 단계 (0 = 낮추지 않음)</summary>
        public const int MaxLevel = 3;
        public static int Level => _level;
        static bool _known;
        static int _fullMsaa;
        static float _fullShadow;

        /// <summary>자동은 휴대폰에서 조금 가볍게 시작한다 (Mobile_RPAsset 값이 PC 웹 기준)</summary>
        public static int StartLevel(GraphicsQuality quality, bool mobile) =>
            quality == GraphicsQuality.Light ? MaxLevel : quality == GraphicsQuality.Auto && mobile ? 1 : 0;

        /// <summary>시작할 때와 설정을 바꿀 때</summary>
        public static void Init()
        {
            _slowTime = 0f;
            _level = StartLevel(Options.Quality, Application.isMobilePlatform);
            Apply();
        }

        /// <summary>
        /// 이보다 느리면 낮춘다. 첫 단계(가장자리 다듬기 4→2배, 해상도 90%)는 거의 티가 안 나므로 60에 조금만 못 미쳐도 쓰고,
        /// 흐려지는 단계일수록 정말 느릴 때만 쓴다. 내장 그래픽 PC 는 가장자리 다듬기가 그리는 시간의 1/4 이었다.
        /// </summary>
        static float SlowFps => _level == 0 ? 54f : _level < MaxLevel - 1 ? 45f : 30f;

        /// <summary>0.5초마다: 자동이면 4초 넘게 느릴 때 한 단계씩 낮춘다</summary>
        public static void Watch(float fps, float dt) => WatchFocused(fps, dt, Application.isFocused);

        public static void WatchFocused(float fps, float dt, bool focused)
        {
            _slowTime = fps < SlowFps && focused ? _slowTime + dt : 0f;
            if (Options.Quality != GraphicsQuality.Auto || _slowTime < 4f || _level >= MaxLevel) return;
            _slowTime = 0f;
            _level++;
            Apply();
        }

        static void Apply()
        {
            if (Application.isEditor || Urp == null) return; // 에디터에서는 에셋 파일이 바뀌어 버린다
            if (!_known)
            {
                _known = true;
                _fullMsaa = Urp.msaaSampleCount;
                _fullShadow = Urp.shadowDistance;
            }
            Urp.msaaSampleCount = _level == 0 ? _fullMsaa : _level == 1 ? 2 : 1;
            Urp.renderScale = _level == 0 ? 1f : _level == 1 ? 0.9f : _level == 2 ? 0.8f : 0.65f;
            Urp.shadowDistance = _level >= MaxLevel ? 25f : _fullShadow;
        }
    }
}
