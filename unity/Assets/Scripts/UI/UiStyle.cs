using System.Collections.Generic;
using UnityEngine;

namespace PartyWorld.UI
{
    /// <summary>
    /// 화면 글자·버튼·판 모양. 웹 빌드에서도 한글이 나오도록 NanumGothic을 쓴다.
    /// 글자 크기는 720p 기준 값 × 화면 배율이고, 작은 글자가 흐리지 않게 전체를 조금 키워 굵게 그린다.
    /// </summary>
    public static class UiStyle
    {
        const float TextScale = 1.1f;
        const int Corner = 16;
        public static readonly Color PanelColor = new Color(0.16f, 0.17f, 0.36f, 0.8f);

        static Font _font;
        static Texture2D _panel;
        static GUIStyle _panelStyle, _tintStyle, _tintSmallStyle;
        static readonly Dictionary<(int, Color, TextAnchor), GUIStyle> _labels = new Dictionary<(int, Color, TextAnchor), GUIStyle>();

        public static Font Font
        {
            get
            {
                if (_font == null) _font = Resources.Load<Font>("Fonts/NanumGothic-Regular");
                return _font;
            }
        }

        /// <summary>메뉴 배율: 720p 기준. 세로 화면에서는 폭에 맞춘다 (글자가 판 밖으로 나가지 않게)</summary>
        public static float MenuScale => Mathf.Max(0.5f, Mathf.Min(Screen.height / 720f, Screen.width / 640f));

        /// <summary>게임 화면 배율: 휴대폰은 화면이 작으니 더 크게</summary>
        public static float HudScale => Application.isMobilePlatform
            ? Mathf.Max(0.5f, Mathf.Min(Screen.height / 560f, Screen.width / 760f))
            : Mathf.Max(0.8f, Mathf.Min(Screen.height / 720f, Screen.width / 900f));

        public static GUIStyle Label(int size, Color color, TextAnchor anchor = TextAnchor.UpperLeft)
        {
            var key = (size, color, anchor);
            if (_labels.TryGetValue(key, out GUIStyle s)) return s;
            if (_labels.Count > 400) _labels.Clear(); // 서서히 사라지는 글자는 색이 계속 바뀐다
            s = new GUIStyle(GUI.skin.label) { font = Font, fontSize = Mathf.RoundToInt(size * TextScale), fontStyle = FontStyle.Bold, alignment = anchor, wordWrap = false, richText = false, padding = new RectOffset(), clipping = TextClipping.Overflow };
            s.normal.textColor = s.hover.textColor = color;
            _labels[key] = s;
            return s;
        }

        public static GUIStyle TextField(int size) => new GUIStyle(GUI.skin.textField) { font = Font, fontSize = size };

        static readonly Dictionary<(int, TextAnchor), GUIStyle> _texts = new Dictionary<(int, TextAnchor), GUIStyle>();

        /// <summary>Text 전용: 크기·자리마다 하나만 두고 그릴 때 색을 바꾼다 (사라지는 글자가 프레임마다 새 모양을 만들지 않게)</summary>
        static GUIStyle TextStyle(int size, TextAnchor anchor)
        {
            var key = (size, anchor);
            if (_texts.TryGetValue(key, out GUIStyle s)) return s;
            return _texts[key] = new GUIStyle(Label(size, Color.white, anchor));
        }

        const int BigStep = 8;

        /// <summary>
        /// 큰 글자는 8의 배수 크기로만 글자 그림을 만들고, 나머지 차이는 화면에서 늘여 맞춘다.
        /// 톡 튀거나 두근거리는 글자는 크기가 프레임마다 달라서, 그대로 두면 크기마다 글자 그림을 새로 만들어 화면이 멈칫한다.
        /// </summary>
        public static int DrawnSize(int size) => size < 32 ? size : Mathf.RoundToInt(size / (float)BigStep) * BigStep;

        /// <summary>밝은 배경 위에서도 읽히게 그림자를 깐 글자</summary>
        public static void Text(Rect r, string text, int size, Color color, TextAnchor anchor = TextAnchor.UpperLeft)
        {
            if (Event.current.type != EventType.Repaint) return;
            int drawn = DrawnSize(size);
            if (drawn != size)
            {
                float k = size / (float)drawn;
                Matrix4x4 old = GUI.matrix;
                GUI.matrix = old * Matrix4x4.TRS(new Vector3(r.x, r.y, 0f), Quaternion.identity, new Vector3(k, k, 1f));
                Text(new Rect(0f, 0f, r.width / k, r.height / k), text, drawn, color, anchor);
                GUI.matrix = old;
                return;
            }
            float d = Mathf.Max(1f, size * 0.07f);
            GUIStyle style = TextStyle(size, anchor);
            style.normal.textColor = style.hover.textColor = new Color(0.1f, 0.1f, 0.28f, 0.75f * color.a);
            GUI.Label(new Rect(r.x + d, r.y + d, r.width, r.height), text, style);
            GUI.Label(new Rect(r.x - d * 0.5f, r.y + d * 0.5f, r.width, r.height), text, style);
            style.normal.textColor = style.hover.textColor = color;
            GUI.Label(r, text, style);
        }

        /// <summary>색을 고를 수 있는 도톰한 버튼 (마우스를 올리면 밝아지고 누르면 내려간다). 글자에는 그림자를 깐다.</summary>
        public static bool ColorButton(Rect r, string text, int size, Color color)
        {
            Init();
            bool pressed = GUI.Button(r, GUIContent.none, GUIStyle.none);
            if (pressed) Sound.GameAudio.Play(Sound.Sfx.Click);
            if (Event.current.type != EventType.Repaint) return pressed;
            bool hover = GUI.enabled && r.Contains(Event.current.mousePosition);
            Color old = GUI.color;
            // 선형 색 공간에서는 GUI.color 가 그대로 곱해져 옅게 나오므로 선형 값으로 바꿔 넣는다
            Color c = (hover ? Color.Lerp(color, Color.white, 0.18f) : color).linear;
            c.a = GUI.enabled ? 1f : 0.55f;
            GUI.color = c;
            // 휴대폰의 낮은 버튼은 모서리가 작은 그림으로 (큰 모서리는 찌그러진다)
            (r.height < Corner * 2 + 8 ? _tintSmallStyle : _tintStyle).Draw(r, GUIContent.none, false, false, false, false);
            GUI.color = old;
            if (text != "") Text(new Rect(r.x, r.y - size * 0.08f, r.width, r.height), text, size, GUI.enabled ? Color.white : new Color(1f, 1f, 1f, 0.6f), TextAnchor.MiddleCenter);
            return pressed;
        }

        /// <summary>모서리가 둥근 판</summary>
        public static void Panel(Rect r, Color color)
        {
            if (Event.current.type != EventType.Repaint) return;
            Init();
            Color old = GUI.color;
            // 선형 색 공간에서는 어두운 판이 훨씬 옅게 섞이므로 불투명도를 보정한다
            color.a = 1f - Mathf.Pow(1f - color.a, 1.8f);
            GUI.color = color;
            _panelStyle.Draw(r, GUIContent.none, false, false, false, false);
            GUI.color = old;
        }

        static void Init()
        {
            if (_panel != null) return;
            _panel = Rounded(Color.white, Color.white);
            _panelStyle = new GUIStyle { border = new RectOffset(Corner, Corner, Corner, Corner) };
            _panelStyle.normal.background = _panel;
            _tintStyle = Tint(Corner, 5f);
            _tintSmallStyle = Tint(Corner / 2, 3f);
        }

        static GUIStyle Tint(int corner, float edge)
        {
            var style = new GUIStyle { border = new RectOffset(corner, corner, corner, corner) };
            style.normal.background = Rounded(Color.white, new Color(0.74f, 0.74f, 0.8f), corner, edge);
            return style;
        }

        /// <summary>둥근 사각형 그림. 아래 edgeHeight 픽셀은 어두운 색이라 도톰한 버튼처럼 보인다.</summary>
        static Texture2D Rounded(Color face, Color edge, int corner = Corner, float edgeHeight = 5f)
        {
            const int n = 48;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float a = Inside(x, y, 0f);
                Color c = Color.Lerp(edge, face, Inside(x, y, edgeHeight)); // 텍스처는 아래가 0
                c.a = a;
                t.SetPixel(x, y, c);
            }
            t.Apply();
            return t;

            float Inside(int x, int y, float bottom)
            {
                float px = x + 0.5f, py = y + 0.5f;
                float cx = Mathf.Clamp(px, corner, n - corner), cy = Mathf.Clamp(py, corner + bottom, n - corner);
                return Mathf.Clamp01(corner - 0.5f - new Vector2(px - cx, py - cy).magnitude + 0.5f);
            }
        }
    }
}
