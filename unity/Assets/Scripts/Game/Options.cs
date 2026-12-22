using UnityEngine;

namespace PartyWorld.Game
{
    /// <summary>자동 = 느리면 스스로 낮춤, 가볍게 = 늘 가장 낮게, 선명하게 = 늘 가장 높게</summary>
    public enum GraphicsQuality { Auto, Light, Sharp }

    /// <summary>이 기기에 저장하는 놀이 설정 (소리는 GameAudio가 따로 저장)</summary>
    public static class Options
    {
        public const int MinLookSpeed = 1, MaxLookSpeed = 10, DefaultLookSpeed = 5;
        const string LookKey = "look_speed", QualityKey = "graphics_quality", ShakeKey = "camera_shake", VibrationKey = "vibration";

        public static int LookSpeed { get; private set; } = DefaultLookSpeed;
        public static GraphicsQuality Quality { get; private set; } = GraphicsQuality.Auto;
        /// <summary>넘어지거나 부딪힐 때 화면 흔들림 (어지러운 사람은 끈다)</summary>
        public static bool CameraShake { get; private set; } = true;
        /// <summary>부딪힐 때 휴대폰 진동</summary>
        public static bool Vibration { get; private set; } = true;

        /// <summary>시점 회전에 곱할 값: 기본 5 = 1배, 한 칸에 1.25배씩</summary>
        public static float LookFactor(int speed) => Mathf.Pow(1.25f, speed - DefaultLookSpeed);

        public static void Load()
        {
            LookSpeed = Mathf.Clamp(PlayerPrefs.GetInt(LookKey, DefaultLookSpeed), MinLookSpeed, MaxLookSpeed);
            int q = PlayerPrefs.GetInt(QualityKey, 0);
            Quality = q == (int)GraphicsQuality.Light || q == (int)GraphicsQuality.Sharp ? (GraphicsQuality)q : GraphicsQuality.Auto;
            CameraShake = PlayerPrefs.GetInt(ShakeKey, 1) != 0;
            Vibration = PlayerPrefs.GetInt(VibrationKey, 1) != 0;
        }

        public static void SetVibration(bool on)
        {
            Vibration = on;
            PlayerPrefs.SetInt(VibrationKey, on ? 1 : 0);
            PlayerPrefs.Save();
        }

        public static void SetLookSpeed(int speed)
        {
            LookSpeed = Mathf.Clamp(speed, MinLookSpeed, MaxLookSpeed);
            PlayerPrefs.SetInt(LookKey, LookSpeed);
            PlayerPrefs.Save();
        }

        public static void SetCameraShake(bool on)
        {
            CameraShake = on;
            PlayerPrefs.SetInt(ShakeKey, on ? 1 : 0);
            PlayerPrefs.Save();
        }

        public static void SetQuality(GraphicsQuality quality)
        {
            Quality = quality;
            PlayerPrefs.SetInt(QualityKey, (int)quality);
            PlayerPrefs.Save();
            GraphicsTuning.Init();
        }
    }
}
