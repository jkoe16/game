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

        /// <summary>시작할 때: 휴대폰은 조금 가볍게 (Mobile_RPAsset 값이 PC 웹 기준)</summary>
        public static void Init()
        {
            _level = 0;
            _slowTime = 0f;
            if (Application.isMobilePlatform) Lower();
        }

        /// <summary>0.5초마다: 4초 넘게 30프레임을 못 넘으면 한 단계씩 낮춘다 (최대 세 단계)</summary>
        public static void Watch(float fps, float dt)
        {
            _slowTime = fps < 30f && Application.isFocused ? _slowTime + dt : 0f;
            if (_slowTime < 4f || _level >= 3) return;
            _slowTime = 0f;
            Lower();
        }

        static void Lower()
        {
            _level++;
            if (Application.isEditor || Urp == null) return; // 에디터에서는 에셋 파일이 바뀌어 버린다
            Urp.msaaSampleCount = _level >= 2 ? 1 : 2;
            Urp.renderScale = _level == 1 ? 0.9f : _level == 2 ? 0.8f : 0.65f;
            if (_level >= 3) Urp.shadowDistance = 25f;
        }
    }
}
