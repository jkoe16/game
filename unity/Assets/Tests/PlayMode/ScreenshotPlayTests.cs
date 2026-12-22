using System.Collections;
using System.IO;
using NUnit.Framework;
using PartyWorld.Maps;
using PartyWorld.Modes;
using PartyWorld.Player;
using UnityEngine;
using UnityEngine.TestTools;

namespace PartyWorld.Tests
{
    /// <summary>눈으로 확인할 그림을 찍는다 (직접 고를 때만 실행). 저장 자리: 환경 변수 SHOT_DIR (없으면 임시 폴더)</summary>
    public class ScreenshotPlayTests
    {
        static string Dir => System.Environment.GetEnvironmentVariable("SHOT_DIR") ?? Path.Combine(Application.temporaryCachePath, "shots");

        static void Shoot(string name, Vector3 from, Vector3 at, float fov = 60f)
        {
            Directory.CreateDirectory(Dir);
            var cam = new GameObject("ShotCam").AddComponent<Camera>();
            cam.transform.position = from;
            cam.transform.LookAt(at);
            cam.fieldOfView = fov;
            cam.farClipPlane = 300f;
            var rt = new RenderTexture(1280, 720, 24) { antiAliasing = 4 };
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            RenderTexture.active = null;
            File.WriteAllBytes(Path.Combine(Dir, name + ".png"), tex.EncodeToPNG());
            Object.Destroy(cam.gameObject);
            Object.Destroy(rt);
            Object.Destroy(tex);
        }

        /// <summary>게임과 같은 하늘·빛</summary>
        static void Look(GameMap map, GameObject sun)
        {
            var cam = new GameObject("LookCam").AddComponent<Camera>();
            Game.GraphicsTuning.ApplyWorld(map, cam, sun.GetComponent<Light>());
            Object.Destroy(cam.gameObject);
        }

        static GameObject Light()
        {
            var l = new GameObject("Sun").AddComponent<Light>();
            l.type = LightType.Directional;
            l.intensity = 1.1f;
            l.shadows = LightShadows.Soft;
            l.transform.rotation = Quaternion.Euler(48f, 30f, 0f);
            return l.gameObject;
        }

        [UnityTest, Explicit]
        public IEnumerator Maps([Values("lobby_plaza", "jump_stage", "hill_island", "meteor_isle", "hex_tower", "bomb_garden")] string id)
        {
            GameObject sun = Light();
            var root = new GameObject("root");
            GameMap map = ModeRegistry.CreateMap(id, root.transform);
            Look(map, sun);
            if (map is HillMap h) h.SetZone(1);
            if (map is MeteorMap m) m.Begin(7, 1);
            for (int t = 0; t < 1500; t += 30) map.UpdateWorld(t);
            yield return null;
            yield return null;
            if (id == "lobby_plaza")
            {
                Shoot("lobby_spawn", new Vector3(0f, 4.5f, 13f), new Vector3(0f, 1.5f, -8f));
                Shoot("lobby_show", new Vector3(0f, 4f, 0f), new Vector3(0f, 3f, -14f));
                Shoot("lobby_clouds", new Vector3(24f, 5f, -10f), new Vector3(0f, 7f, 8f));
                Shoot("lobby_top", new Vector3(0f, 42f, 34f), Vector3.zero);
            }
            else Shoot(id, new Vector3(0f, 13f, -19f), Vector3.zero);
            Object.Destroy(root);
            Object.Destroy(sun);
        }

        [UnityTest, Explicit]
        public IEnumerator Characters()
        {
            GameObject sun = Light();
            var root = new GameObject("root");
            GameMap sky = ModeRegistry.CreateMap("hill_island", root.transform);
            Look(sky, sun);
            Object.Destroy(sky.gameObject);
            int n = Mathf.Min(Auth.Appearance.HatNames.Length, 12);
            var rigs = new CharacterRig[n];
            for (int i = 0; i < n; i++)
            {
                var holder = new GameObject("c" + i).transform;
                holder.SetParent(root.transform, false);
                holder.position = new Vector3((i % 6 - 2.5f) * 1.5f, 0f, i / 6 * -2.2f);
                holder.rotation = Quaternion.Euler(0f, 0f, 0f);
                rigs[i] = CharacterRig.Build(holder, Auth.Appearance.BodyColors[i % Auth.Appearance.BodyColors.Length], i);
            }
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.transform.SetParent(root.transform, false);
            for (int f = 0; f < 10; f++)
            {
                for (int i = 0; i < n; i++) rigs[i].UpdateMotion(i >= 6 ? new Vector3(0, 0, 6f) : Vector3.zero, true, Time.deltaTime);
                yield return null;
            }
            sun.transform.rotation = Quaternion.Euler(40f, 200f, 0f);
            Shoot("chars_front", new Vector3(0f, 2.6f, 7f), new Vector3(0f, 0.6f, 0f), 45f);
            Shoot("chars_back", new Vector3(0f, 2.6f, -9f), new Vector3(0f, 0.6f, 0f), 45f);
            Shoot("char_close", new Vector3(-0.7f, 1.2f, 2.6f), new Vector3(-0.7f, 0.6f, 0f), 45f);
            Object.Destroy(root);
            Object.Destroy(sun);
        }
    }
}
