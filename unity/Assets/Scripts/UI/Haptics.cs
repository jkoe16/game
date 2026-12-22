using System.Runtime.InteropServices;
using UnityEngine;

namespace PartyWorld.UI
{
    /// <summary>휴대폰 진동 (부딪힘·탈락). 지원하지 않는 기기에서는 아무 일도 없다. 설정에서 끌 수 있다</summary>
    public static class Haptics
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void PW_Vibrate(int ms);
#endif

        public static void Buzz(int ms)
        {
            if (!Game.Options.Vibration) return;
#if UNITY_WEBGL && !UNITY_EDITOR
            PW_Vibrate(ms);
#elif (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            Handheld.Vibrate();
#endif
        }
    }
}
