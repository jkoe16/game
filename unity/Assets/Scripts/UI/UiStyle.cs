using UnityEngine;

namespace PartyWorld.UI
{
    /// <summary>화면 글자 스타일. 웹 빌드에서도 한글이 나오도록 NanumGothic을 쓴다.</summary>
    public static class UiStyle
    {
        static Font _font;

        public static Font Font
        {
            get
            {
                if (_font == null) _font = Resources.Load<Font>("Fonts/NanumGothic-Regular");
                return _font;
            }
        }

        public static GUIStyle Label(int size, Color color, TextAnchor anchor = TextAnchor.UpperLeft)
        {
            var s = new GUIStyle(GUI.skin.label) { font = Font, fontSize = size, alignment = anchor, wordWrap = false };
            s.normal.textColor = color;
            return s;
        }

        public static GUIStyle Button(int size)
        {
            var s = new GUIStyle(GUI.skin.button) { font = Font, fontSize = size };
            return s;
        }

        public static GUIStyle TextField(int size)
        {
            var s = new GUIStyle(GUI.skin.textField) { font = Font, fontSize = size };
            return s;
        }
    }
}
