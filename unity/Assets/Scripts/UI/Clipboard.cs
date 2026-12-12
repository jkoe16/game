using System.Runtime.InteropServices;
using UnityEngine;

namespace PartyWorld.UI
{
    /// <summary>클립보드에 글자 넣기 (웹은 브라우저 클립보드, 그 밖은 Unity 시스템 클립보드)</summary>
    public static class Clipboard
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void PW_CopyText(string text);
#endif

        public static void Copy(string text)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            PW_CopyText(text);
#else
            GUIUtility.systemCopyBuffer = text;
#endif
        }
    }
}
