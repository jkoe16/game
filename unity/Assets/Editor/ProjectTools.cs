using System.IO;
using PartyWorld.Sandbox;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PartyWorld.EditorTools
{
    /// <summary>명령줄(-executeMethod)과 메뉴에서 쓰는 프로젝트 작업: 시험장 장면 만들기, 웹 빌드.</summary>
    public static class ProjectTools
    {
        const string MovementScene = "Assets/Scenes/Movement.unity";
        const string WebGLOutput = "Builds/WebGL";

        [MenuItem("PartyWorld/Create Movement Scene")]
        public static void CreateMovementScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            new GameObject("MovementSandbox").AddComponent<MovementSandbox>();
            EditorSceneManager.SaveScene(scene, MovementScene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(MovementScene, true) };
            AssetDatabase.SaveAssets();
            Debug.Log("[PartyWorld] Movement scene created: " + MovementScene);
        }

        [MenuItem("PartyWorld/Build WebGL")]
        public static void BuildWebGL()
        {
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
            // 아무 웹 호스팅에서나 열리게 (서버가 gzip 헤더를 안 붙여도 브라우저가 직접 푼다)
            PlayerSettings.WebGL.decompressionFallback = true;
            PlayerSettings.runInBackground = true;
            var options = new BuildPlayerOptions
            {
                scenes = new[] { MovementScene },
                locationPathName = WebGLOutput,
                target = BuildTarget.WebGL,
                options = BuildOptions.None,
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            Debug.Log($"[PartyWorld] WebGL build {report.summary.result}, {report.summary.totalSize / (1024f * 1024f):0.0} MB, {report.summary.totalTime}");
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
            }
        }
    }
}
