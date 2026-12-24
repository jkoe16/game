using System.Collections.Generic;
using PartyWorld.CameraRig;
using PartyWorld.Modes;
using PartyWorld.Player;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;

namespace PartyWorld.UI
{
    /// <summary>
    /// 모바일 터치 조작 (Godot TouchControls 이식). 규칙은 PC와 같고 입력 방식만 다르다.
    ///  - 화면 왼쪽 아래 아무 곳이나 누르면 그 자리에 가상 조이스틱이 생긴다 (기울기 = 속도, 최대 1)
    ///  - 오른쪽 화면 드래그 = 카메라 회전, 두 손가락 벌리기/모으기 = 줌
    ///  - 큰 점프 버튼. 감정표현 버튼은 3단계(광장 + 온라인)에서 붙인다.
    /// 크기는 Godot 판의 1280x720 기준 화면 숫자를 실제 화면 크기에 맞춰 늘린다.
    /// </summary>
    public class TouchControls : MonoBehaviour
    {
        const float JoyRadius = 110f;
        const float DeadZone = 0.12f;
        const float ButtonRadius = 70f;

        /// <summary>터치 화면이 있으면 true. 카메라는 이때 마우스 잠금을 쓰지 않는다.</summary>
        public static bool IsTouchActive { get; private set; }

        public LocalPlayerController Controller;
        public ThirdPersonCamera Camera;
        /// <summary>감정표현 버튼이 보낼 곳 (없으면 감정표현 버튼을 그리지 않음)</summary>
        public Game.GameClient Client;

        int _joyId = -1;
        bool _emoteOpen;
        Vector2 _joyCenter;
        Vector2 _joyPos;
        readonly Dictionary<int, Vector2> _camTouches = new Dictionary<int, Vector2>();
        float _pinchDist;
        Texture2D _circle;
        Texture2D _ring;

        void OnEnable()
        {
            EnhancedTouchSupport.Enable();
        }

        void OnDisable()
        {
            EnhancedTouchSupport.Disable();
            IsTouchActive = false;
        }

        void Awake()
        {
            useGUILayout = false; // 자리를 직접 정해 그린다 (Bootstrap 과 같은 이유)
            _circle = MakeCircleTexture(128, false);
            _ring = MakeCircleTexture(128, true);
        }

        float Scale => Mathf.Min(Screen.width / 1280f, Screen.height / 720f);

        // 화면 좌표는 Godot과 같게 왼쪽 위가 (0,0), 아래가 +y 로 맞춘다
        static Vector2 ToTopLeft(Vector2 p) => new Vector2(p.x, Screen.height - p.y);

        Vector2 JumpCenter => new Vector2(Screen.width - 130f * Scale, Screen.height - 150f * Scale);
        Vector2 ShoveCenter => new Vector2(Screen.width - 120f * Scale, Screen.height - 310f * Scale);
        Vector2 EmoteCenter => new Vector2(Screen.width - 290f * Scale, Screen.height - 90f * Scale);
        Vector2 ItemCenter => new Vector2(Screen.width - 268f * Scale, Screen.height - 232f * Scale);
        bool ItemSlot => Client != null && Client.HasItemSlot;
        Vector2 EmoteItemCenter(int i) => EmoteCenter + new Vector2(-20f - i * 100f, ItemSlot ? -275f : -150f) * Scale;

        void Update()
        {
            // 휴대폰이면 처음부터, PC면 화면을 실제로 터치했을 때부터 터치 조작을 보여 준다
            // (일부 PC 브라우저는 터치 장치가 없어도 터치 화면이 있다고 알려 준다)
            if (!IsTouchActive)
            {
                IsTouchActive = Touchscreen.current != null && (Application.isMobilePlatform || Touch.activeTouches.Count > 0);
            }
            if (!IsTouchActive) return;
            if (_emoteOpen && Client != null && !Client.ChatOpen) _emoteOpen = false; // 퀵메시지를 골랐다

            foreach (Touch t in Touch.activeTouches)
            {
                Vector2 pos = ToTopLeft(t.screenPosition);
                int id = t.touchId;
                switch (t.phase)
                {
                    case UnityEngine.InputSystem.TouchPhase.Began:
                        OnPress(id, pos);
                        break;
                    case UnityEngine.InputSystem.TouchPhase.Moved:
                        OnDrag(id, pos, new Vector2(t.delta.x, -t.delta.y));
                        break;
                    case UnityEngine.InputSystem.TouchPhase.Ended:
                    case UnityEngine.InputSystem.TouchPhase.Canceled:
                        OnRelease(id);
                        break;
                }
            }
        }

        void OnPress(int id, Vector2 pos)
        {
            if (Vector2.Distance(pos, JumpCenter) <= ButtonRadius * Scale)
            {
                if (Controller != null) Controller.ExternalJump = true;
                return;
            }
            if (Client != null)
            {
                if (Client.CanShove && Vector2.Distance(pos, ShoveCenter) <= ButtonRadius * 0.85f * Scale)
                {
                    if (Controller != null) Controller.ExternalInteract = true;
                    return;
                }
                if (ItemSlot && Vector2.Distance(pos, ItemCenter) <= ButtonRadius * 0.9f * Scale)
                {
                    if (Controller != null) Controller.ExternalUse = true;
                    return;
                }
                if (Vector2.Distance(pos, EmoteCenter) <= ButtonRadius * 0.7f * Scale)
                {
                    _emoteOpen = !_emoteOpen;
                    Client.ChatOpen = _emoteOpen; // 퀵메시지 줄도 함께 (Bootstrap 이 그린다)
                    return;
                }
                if (_emoteOpen)
                {
                    for (int i = 0; i < Net.NetConfig.Emotes.Length; i++)
                    {
                        if (Vector2.Distance(pos, EmoteItemCenter(i)) <= 45f * Scale)
                        {
                            Client.RequestEmote(i);
                            _emoteOpen = Client.ChatOpen = false;
                            return;
                        }
                    }
                }
            }
            if (pos.x < Screen.width * 0.45f && pos.y > Screen.height * 0.3f && _joyId == -1)
            {
                _joyId = id;
                _joyCenter = pos;
                _joyPos = pos;
                UpdateJoy();
            }
            else
            {
                _camTouches[id] = pos;
                _pinchDist = CurrentPinch();
            }
        }

        void OnDrag(int id, Vector2 pos, Vector2 deltaTopLeft)
        {
            if (id == _joyId)
            {
                _joyPos = pos;
                UpdateJoy();
            }
            else if (_camTouches.ContainsKey(id))
            {
                _camTouches[id] = pos;
                if (_camTouches.Count >= 2)
                {
                    float d = CurrentPinch();
                    if (Camera != null && _pinchDist > 0f) Camera.Zoom((_pinchDist - d) / Scale * 0.02f);
                    _pinchDist = d;
                }
                else if (Camera != null)
                {
                    // 감도는 Godot 화면 픽셀 기준이라 실제 픽셀을 그 단위로 바꿔서 넘긴다
                    Camera.RotateBy(deltaTopLeft / Scale, Camera.TouchSensitivity);
                }
            }
        }

        void OnRelease(int id)
        {
            if (id == _joyId)
            {
                _joyId = -1;
                if (Controller != null) Controller.ExternalMove = Vector2.zero;
            }
            _camTouches.Remove(id);
            _pinchDist = CurrentPinch();
        }

        float CurrentPinch()
        {
            if (_camTouches.Count < 2) return 0f;
            var e = _camTouches.Values.GetEnumerator();
            e.MoveNext();
            Vector2 a = e.Current;
            e.MoveNext();
            return Vector2.Distance(a, e.Current);
        }

        /// <summary>조이스틱 벡터: 화면 위쪽 = 앞. 컨트롤러에는 x 오른쪽, y 앞으로 넘긴다.</summary>
        void UpdateJoy()
        {
            float r = JoyRadius * Scale;
            Vector2 off = Vector2.ClampMagnitude(_joyPos - _joyCenter, r);
            Vector2 v = off / r;
            if (v.magnitude < DeadZone) v = Vector2.zero;
            if (Controller != null) Controller.ExternalMove = new Vector2(v.x, -v.y);
        }

        void OnGUI()
        {
            if (!IsTouchActive || Event.current.type != EventType.Repaint) return; // 누르기는 Update 가 처리한다
            float s = Scale;
            Color white = new Color(1f, 1f, 1f, 0.55f);
            Color dark = new Color(0.15f, 0.15f, 0.3f, 0.35f);
            if (_joyId != -1)
            {
                DrawCircle(_circle, _joyCenter, JoyRadius * s, dark);
                DrawCircle(_ring, _joyCenter, JoyRadius * s, white);
                Vector2 knob = _joyCenter + Vector2.ClampMagnitude(_joyPos - _joyCenter, JoyRadius * s);
                DrawCircle(_circle, knob, 48f * s, new Color(1f, 1f, 1f, 0.8f));
            }
            else
            {
                Vector2 hint = new Vector2(200f * s, Screen.height - 190f * s);
                DrawCircle(_ring, hint, JoyRadius * s, new Color(1f, 1f, 1f, 0.3f));
                DrawCircle(_circle, hint, 40f * s, new Color(1f, 1f, 1f, 0.3f));
            }
            DrawCircle(_circle, JumpCenter, ButtonRadius * s, new Color(1f, 0.6f, 0.35f, 0.85f));
            GUIStyle style = UiStyle.Label(Mathf.RoundToInt(30f * s), Color.white, TextAnchor.MiddleCenter);
            float br = ButtonRadius * s;
            GUI.Label(new Rect(JumpCenter.x - br, JumpCenter.y - br, br * 2f, br * 2f), "점프", style);

            if (Client == null) return;
            if (Client.CanShove)
            {
                float pr = ButtonRadius * 0.8f * s;
                DrawCircle(_circle, ShoveCenter, pr, new Color(1f, 0.42f, 0.55f, Client.ShoveWait > 0f ? 0.35f : 0.88f));
                GUI.Label(new Rect(ShoveCenter.x - pr, ShoveCenter.y - pr, pr * 2f, pr * 2f), "밀치기", UiStyle.Label(Mathf.RoundToInt(24f * s), Color.white, TextAnchor.MiddleCenter));
            }
            if (ItemSlot)
            {
                float ir = ButtonRadius * 0.85f * s;
                bool ready = Client.CanUseItem;
                DrawCircle(_circle, ItemCenter, ir, ready ? new Color(1f, 0.95f, 0.75f, 0.95f) : new Color(0.2f, 0.2f, 0.4f, 0.35f));
                DrawCircle(_ring, ItemCenter, ir, white);
                if (ready)
                {
                    float w = ir * 1.35f;
                    GUI.DrawTexture(new Rect(ItemCenter.x - w * 0.5f, ItemCenter.y - w * 0.5f, w, w), MenuArt.Icon(Client.HeldItem));
                    GUI.Label(new Rect(ItemCenter.x - ir, ItemCenter.y + ir * 0.55f, ir * 2f, 30f * s), GameMode.ItemName(Client.HeldItem), UiStyle.Label(Mathf.RoundToInt(20f * s), new Color(0.3f, 0.25f, 0.5f), TextAnchor.MiddleCenter));
                }
            }
            float er = ButtonRadius * 0.7f * s;
            DrawCircle(_circle, EmoteCenter, er, new Color(0.6f, 0.5f, 1f, 0.85f));
            GUI.Label(new Rect(EmoteCenter.x - er, EmoteCenter.y - er, er * 2f, er * 2f), "♥", UiStyle.Label(Mathf.RoundToInt(34f * s), Color.white, TextAnchor.MiddleCenter));
            if (!_emoteOpen) return;
            GUIStyle itemStyle = UiStyle.Label(Mathf.RoundToInt(22f * s), new Color(0.3f, 0.25f, 0.5f), TextAnchor.MiddleCenter);
            for (int i = 0; i < Net.NetConfig.Emotes.Length; i++)
            {
                Vector2 c = EmoteItemCenter(i);
                float r = 45f * s;
                DrawCircle(_circle, c, r, new Color(1f, 1f, 1f, 0.9f));
                GUI.Label(new Rect(c.x - r, c.y - r, r * 2f, r * 2f), Net.NetConfig.EmoteLabels[i], itemStyle);
            }
        }

        static void DrawCircle(Texture2D tex, Vector2 center, float radius, Color color)
        {
            Color old = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(new Rect(center.x - radius, center.y - radius, radius * 2f, radius * 2f), tex);
            GUI.color = old;
        }

        static Texture2D MakeCircleTexture(int size, bool ring)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            float c = (size - 1) * 0.5f;
            float outer = c;
            float inner = ring ? c - size * 0.035f : -1f;
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                    float a = Mathf.Clamp01(outer - d + 0.5f);
                    if (ring) a *= Mathf.Clamp01(d - inner + 0.5f);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }
    }
}
