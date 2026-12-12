using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace PartyWorld.UI
{
    /// <summary>
    /// 글자 입력 칸. 웹에서는 캔버스 위에 브라우저 입력 칸을 겹쳐서 한글 조합과 휴대폰 키보드가 되게 하고,
    /// 그 밖에는 Unity 입력 칸을 그대로 쓴다. OnGUI에서 매번 부르고, 부르지 않은 칸은 EndFrame이 숨긴다.
    /// </summary>
    public static class TextInput
    {
        public enum Kind { Text = 0, Email = 1, Password = 2, RoomCode = 3, Url = 4 }

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void PW_InputShow(string id, float x, float y, float w, float h, float fontRatio, int kind, int maxLength, int enabled, string placeholder);
        [DllImport("__Internal")] static extern void PW_InputHide(string id);
        [DllImport("__Internal")] static extern void PW_InputSet(string id, string value);
        [DllImport("__Internal")] static extern int PW_InputVersion(string id);
        [DllImport("__Internal")] static extern string PW_InputGet(string id);
        [DllImport("__Internal")] static extern int PW_InputFocused();

        class State { public string Value; public int Version; public int Frame; public bool Visible; }
        static readonly Dictionary<string, State> _states = new Dictionary<string, State>();
        static bool _captured = true;
#endif

        /// <summary>id: 칸마다 다른 이름. 돌려주는 값 = 지금 칸에 적힌 글자</summary>
        public static string Field(string id, Rect r, string value, int maxLength, int fontSize, Kind kind = Kind.Text, string placeholder = "")
        {
            value = value ?? "";
#if UNITY_WEBGL && !UNITY_EDITOR
            if (Event.current.type != EventType.Repaint) return value;
            if (!_states.TryGetValue(id, out State st)) _states[id] = st = new State();
            float sw = Screen.width, sh = Screen.height;
            PW_InputShow(id, r.x / sw, r.y / sh, r.width / sw, r.height / sh, fontSize / sh, (int)kind, maxLength, GUI.enabled ? 1 : 0, placeholder);
            st.Frame = Time.frameCount;
            st.Visible = true;
            int version = PW_InputVersion(id);
            if (version != st.Version)
            {
                st.Version = version;
                st.Value = PW_InputGet(id);
                return st.Value;
            }
            if (value != st.Value) // 게임 쪽에서 값을 바꿈 (로그아웃으로 비우기, 초대 코드 채우기 등)
            {
                st.Value = value;
                PW_InputSet(id, value);
            }
            return value;
#else
            if (kind == Kind.Password) return GUI.PasswordField(r, value, '●', maxLength, UiStyle.TextField(fontSize));
            value = GUI.TextField(r, value, maxLength, UiStyle.TextField(fontSize));
            if (kind == Kind.RoomCode) value = value.ToUpperInvariant();
            if (value == "" && placeholder != "")
            {
                GUI.Label(new Rect(r.x + fontSize * 0.5f, r.y, r.width, r.height), placeholder, UiStyle.Label(Mathf.RoundToInt(fontSize * 0.9f), new Color(1, 1, 1, 0.45f), TextAnchor.MiddleLeft));
            }
            return value;
#endif
        }

        /// <summary>매 프레임 한 번: 화면에서 사라진 칸을 숨기고, 입력 칸을 쓰는 동안에는 게임이 키보드를 가로채지 않게 한다</summary>
        public static void EndFrame()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            foreach (KeyValuePair<string, State> kv in _states)
            {
                if (!kv.Value.Visible || Time.frameCount - kv.Value.Frame <= 2) continue;
                kv.Value.Visible = false;
                PW_InputHide(kv.Key);
            }
            bool capture = PW_InputFocused() == 0;
            if (capture == _captured) return;
            _captured = capture;
            WebGLInput.captureAllKeyboardInput = capture;
#endif
        }
    }
}
