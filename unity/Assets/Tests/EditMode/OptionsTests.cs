using NUnit.Framework;
using PartyWorld.CameraRig;
using PartyWorld.Game;
using UnityEngine;

namespace PartyWorld.Tests
{
    /// <summary>설정: 시점 속도와 그래픽 품질. 저장된 값은 시험이 끝나면 되돌린다</summary>
    public class OptionsTests
    {
        int _look;
        GraphicsQuality _quality;
        bool _shake;

        [SetUp]
        public void Remember()
        {
            Options.Load();
            _look = Options.LookSpeed;
            _quality = Options.Quality;
            _shake = Options.CameraShake;
        }

        [TearDown]
        public void Restore()
        {
            Options.SetLookSpeed(_look);
            Options.SetQuality(_quality);
            Options.SetCameraShake(_shake);
        }

        [Test]
        public void ShakeOptionPersists()
        {
            Options.SetCameraShake(false);
            Options.Load();
            Assert.IsFalse(Options.CameraShake, "끈 화면 흔들림은 다시 켜도 꺼져 있다");
            Options.SetCameraShake(true);
            Options.Load();
            Assert.IsTrue(Options.CameraShake);
        }

        [Test]
        public void DefaultLookSpeedKeepsTheOldFeelAndHigherIsFaster()
        {
            Assert.AreEqual(1f, Options.LookFactor(Options.DefaultLookSpeed), 0.0001f);
            for (int v = Options.MinLookSpeed; v < Options.MaxLookSpeed; v++)
                Assert.Greater(Options.LookFactor(v + 1), Options.LookFactor(v));
            Assert.Greater(Options.LookFactor(Options.MinLookSpeed), 0.2f, "가장 느려도 돌아간다");
        }

        [Test]
        public void SettingsAreClampedAndSurviveAReload()
        {
            Options.SetLookSpeed(99);
            Assert.AreEqual(Options.MaxLookSpeed, Options.LookSpeed);
            Options.SetLookSpeed(-3);
            Options.SetQuality(GraphicsQuality.Light);
            Options.Load();
            Assert.AreEqual(Options.MinLookSpeed, Options.LookSpeed);
            Assert.AreEqual(GraphicsQuality.Light, Options.Quality);
        }

        [Test]
        public void CameraTurnsByTheChosenSpeed()
        {
            float Turn(int speed)
            {
                Options.SetLookSpeed(speed);
                var go = new GameObject("cam");
                var cam = go.AddComponent<ThirdPersonCamera>();
                cam.YawDegrees = 0f;
                cam.RotateBy(new Vector2(100f, 0f), cam.MouseSensitivity);
                float yaw = cam.YawDegrees;
                Object.DestroyImmediate(go);
                return yaw;
            }
            float normal = Turn(Options.DefaultLookSpeed);
            Assert.AreEqual(100f * 0.0028f * Mathf.Rad2Deg, normal, 0.01f, "기본값은 예전과 같다");
            Assert.AreEqual(normal * Options.LookFactor(9), Turn(9), 0.01f);
        }

        [Test]
        public void OnlyAutoQualityMayLowerItself()
        {
            Assert.AreEqual(0, GraphicsTuning.StartLevel(GraphicsQuality.Auto, false));
            Assert.AreEqual(1, GraphicsTuning.StartLevel(GraphicsQuality.Auto, true), "휴대폰은 조금 가볍게 시작");
            Assert.AreEqual(GraphicsTuning.MaxLevel, GraphicsTuning.StartLevel(GraphicsQuality.Light, false));
            Assert.AreEqual(0, GraphicsTuning.StartLevel(GraphicsQuality.Sharp, true));
            foreach (GraphicsQuality q in new[] { GraphicsQuality.Auto, GraphicsQuality.Light, GraphicsQuality.Sharp })
            {
                Options.SetQuality(q);
                int start = GraphicsTuning.StartLevel(q, Application.isMobilePlatform);
                Assert.AreEqual(start, GraphicsTuning.Level, q + ": 고르면 바로 적용");
                for (int i = 0; i < 20; i++) GraphicsTuning.WatchFocused(10f, 0.5f, true);
                Assert.AreEqual(q == GraphicsQuality.Auto ? start + 2 : start, GraphicsTuning.Level, q + ": 느린 화면 10초 뒤");
            }
            Options.SetQuality(GraphicsQuality.Auto);
            int first = GraphicsTuning.Level;
            for (int i = 0; i < 60; i++) GraphicsTuning.WatchFocused(58f, 0.5f, true);
            Assert.AreEqual(first, GraphicsTuning.Level, "잘 돌아가면 그대로");
            for (int i = 0; i < 60; i++) GraphicsTuning.WatchFocused(50f, 0.5f, true);
            Assert.AreEqual(1, GraphicsTuning.Level, "조금 느리면 티 안 나는 한 단계만");
            for (int i = 0; i < 60; i++) GraphicsTuning.WatchFocused(38f, 0.5f, true);
            Assert.AreEqual(GraphicsTuning.MaxLevel - 1, GraphicsTuning.Level, "30~45프레임도 낮추지만 가장 흐린 단계까지는 가지 않는다");
        }
    }
}
