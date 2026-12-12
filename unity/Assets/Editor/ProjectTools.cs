using PartyWorld.Game;
using PartyWorld.Sandbox;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PartyWorld.EditorTools
{
    /// <summary>명령줄(-executeMethod)과 메뉴에서 쓰는 프로젝트 작업: 장면 만들기, 웹·서버 빌드.</summary>
    public static class ProjectTools
    {
        const string MainScene = "Assets/Scenes/Main.unity";
        const string MovementScene = "Assets/Scenes/Movement.unity";

        const string FirebaseCfg = "../config/firebase.cfg";
        const string FirebaseJson = "Assets/Resources/firebase.json";

        /// <summary>편집기가 켜질 때 config/firebase.cfg 가 바뀌었으면 Resources/firebase.json 을 다시 만든다</summary>
        [InitializeOnLoadMethod]
        static void AutoSyncFirebaseConfig()
        {
            if (!System.IO.File.Exists(FirebaseCfg)) return;
            if (System.IO.File.Exists(FirebaseJson) &&
                System.IO.File.GetLastWriteTimeUtc(FirebaseJson) >= System.IO.File.GetLastWriteTimeUtc(FirebaseCfg)) return;
            SyncFirebaseConfig();
        }

        /// <summary>Godot 판과 같은 설정 파일에서 공개 값(웹 API 키, 프로젝트 ID)만 옮긴다. 값은 로그에 쓰지 않는다.</summary>
        [MenuItem("PartyWorld/Sync Firebase Config")]
        /// <summary>
        /// 맵·캐릭터가 코드로 만드는 재질의 셰이더(URP Lit)가 빌드에 들어가도록 Resources 에 재질을 둔다.
        /// 씬에 Lit 재질이 하나도 없으면 빌드가 셰이더를 빼 버려서 웹에서 모두 분홍색으로 보인다.
        /// 불투명·반투명 두 가지를 두어 두 변형이 모두 빌드에 들어간다.
        /// </summary>
        public static void EnsureRuntimeMaterials()
        {
            const string dir = "Assets/Resources/Materials";
            if (!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder("Assets/Resources", "Materials");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) throw new System.Exception("Universal Render Pipeline/Lit shader not found");
            if (AssetDatabase.LoadAssetAtPath<Material>(dir + "/LitOpaque.mat") == null)
            {
                AssetDatabase.CreateAsset(new Material(lit) { name = "LitOpaque" }, dir + "/LitOpaque.mat");
            }
            if (AssetDatabase.LoadAssetAtPath<Material>(dir + "/LitTransparent.mat") == null)
            {
                var t = new Material(lit) { name = "LitTransparent" };
                PartyWorld.Maps.GameMap.MakeTransparent(t);
                AssetDatabase.CreateAsset(t, dir + "/LitTransparent.mat");
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[PartyWorld] runtime materials ready");
        }

        public static void SyncFirebaseConfig()
        {
            if (!System.IO.File.Exists(FirebaseCfg))
            {
                Debug.LogWarning("[PartyWorld] " + FirebaseCfg + " not found — Firebase login disabled in this build");
                return;
            }
            var cfg = new PartyWorld.Auth.FirebaseConfig();
            string section = "";
            foreach (string raw in System.IO.File.ReadAllLines(FirebaseCfg))
            {
                string line = raw.Trim();
                if (line.StartsWith(";") || line.Length == 0) continue;
                if (line.StartsWith("[")) { section = line.Trim('[', ']'); continue; }
                int eq = line.IndexOf('=');
                if (section != "firebase" || eq < 0) continue;
                string key = line.Substring(0, eq).Trim();
                string value = line.Substring(eq + 1).Trim().Trim('"');
                if (key == "api_key") cfg.apiKey = value;
                else if (key == "project_id") cfg.projectId = value;
            }
            System.IO.Directory.CreateDirectory("Assets/Resources");
            System.IO.File.WriteAllText(FirebaseJson, JsonUtility.ToJson(new PublicFirebaseConfig { apiKey = cfg.apiKey, projectId = cfg.projectId }, true));
            AssetDatabase.ImportAsset(FirebaseJson);
            Debug.Log("[PartyWorld] firebase.json synced (project " + cfg.projectId + ", api key " + (cfg.apiKey != "" ? "set" : "EMPTY") + ")");
        }

        [System.Serializable]
        class PublicFirebaseConfig
        {
            public string apiKey;
            public string projectId;
        }

        [MenuItem("PartyWorld/Create Scenes")]
        public static void CreateScenes()
        {
            CreateScene(MainScene, go => go.AddComponent<Bootstrap>(), "Bootstrap");
            CreateScene(MovementScene, go => go.AddComponent<MovementSandbox>(), "MovementSandbox");
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(MainScene, true),
                new EditorBuildSettingsScene(MovementScene, true),
            };
            AssetDatabase.SaveAssets();
            Debug.Log("[PartyWorld] scenes created: " + MainScene + ", " + MovementScene);
        }

        static void CreateScene(string path, System.Action<GameObject> addRoot, string rootName)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            var cam = new GameObject("Main Camera").AddComponent<Camera>();
            cam.tag = "MainCamera";
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.38f, 0.62f, 0.98f);
            addRoot(new GameObject(rootName));
            EditorSceneManager.SaveScene(scene, path);
        }

        /// <summary>화면에 보여 줄 빌드 버전 (git 커밋 앞 7자리, 아직 커밋 안 한 변경이 있으면 끝에 +). git 이 없으면 "dev".</summary>
        static void WriteBuildVersion()
        {
            string version = "dev";
            try
            {
                string head = RunGit("rev-parse --short=7 HEAD");
                if (head != "") version = head + (RunGit("status --porcelain --untracked-files=no -- .") != "" ? "+" : "");
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning("[PartyWorld] git version unavailable: " + ex.Message);
            }
            System.IO.Directory.CreateDirectory("Assets/Resources");
            System.IO.File.WriteAllText("Assets/Resources/build_version.txt", version);
            AssetDatabase.ImportAsset("Assets/Resources/build_version.txt");
            Debug.Log("[PartyWorld] build version " + version);
        }

        static string RunGit(string args)
        {
            var psi = new System.Diagnostics.ProcessStartInfo("git", args)
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using (var p = System.Diagnostics.Process.Start(psi))
            {
                string output = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit(5000);
                return p.ExitCode == 0 ? output : "";
            }
        }

        [MenuItem("PartyWorld/Build WebGL")]
        public static void BuildWebGL()
        {
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
            // 아무 웹 호스팅에서나 열리게 (서버가 gzip 헤더를 안 붙여도 브라우저가 직접 푼다)
            PlayerSettings.WebGL.decompressionFallback = true;
            // 창을 꽉 채우는 게임 전용 페이지 (Assets/WebGLTemplates/PartyWorld)
            PlayerSettings.WebGL.template = "PROJECT:PartyWorld";
            PlayerSettings.runInBackground = true;
            Build(BuildTarget.WebGL, StandaloneBuildSubtarget.Player, "Builds/WebGL");
        }

        /// <summary>내 PC에서 서버를 돌릴 때: 일반 PC 빌드를 -batchmode -nographics --server 로 실행</summary>
        [MenuItem("PartyWorld/Build Windows (server + client)")]
        public static void BuildWindows()
        {
            PlayerSettings.runInBackground = true;
            Build(BuildTarget.StandaloneWindows64, StandaloneBuildSubtarget.Player, "Builds/Windows/PartyWorld.exe");
        }

        /// <summary>시험용 두 번째 PC 빌드 (Builds/Windows 의 서버가 돌고 있을 때 게이트웨이 시험용)</summary>
        public static void BuildWindowsTest()
        {
            PlayerSettings.runInBackground = true;
            Build(BuildTarget.StandaloneWindows64, StandaloneBuildSubtarget.Player, "Builds/WindowsTest/PartyWorld.exe");
        }

        /// <summary>클라우드(Render 등)용 리눅스 전용 서버</summary>
        [MenuItem("PartyWorld/Build Linux Server")]
        public static void BuildLinuxServer()
        {
            Build(BuildTarget.StandaloneLinux64, StandaloneBuildSubtarget.Server, "Builds/LinuxServer/PartyWorldServer.x86_64");
        }

        /// <summary>게임 파일 주소에 빌드 번호를 붙인다: 배포한 뒤 캐시에 남은 옛 파일과 섞이지 않게</summary>
        static void StampWebPage(string path)
        {
            const string token = "__BUILD_STAMP__";
            string html = System.IO.File.ReadAllText(path);
            if (!html.Contains(token)) throw new BuildFailedException(path + ": " + token + " 자리가 없음");
            System.IO.File.WriteAllText(path, html.Replace(token, System.DateTime.UtcNow.ToString("yyyyMMddHHmmss")));
        }

        static void Build(BuildTarget target, StandaloneBuildSubtarget subtarget, string output)
        {
            SyncFirebaseConfig();
            WriteBuildVersion();
            var options = new BuildPlayerOptions
            {
                scenes = new[] { MainScene, MovementScene },
                locationPathName = output,
                target = target,
                subtarget = (int)subtarget,
                options = BuildOptions.None,
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            Debug.Log($"[PartyWorld] {target} build {report.summary.result}, {report.summary.totalSize / (1024f * 1024f):0.0} MB, {report.summary.totalTime}");
            if (target == BuildTarget.WebGL && report.summary.result == BuildResult.Succeeded) StampWebPage(output + "/index.html");
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
            }
        }
    }
}
