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
    ///  - 오른쪽 아래 버튼: 점프(크게) · 다이브 · 밀치기 · 아이템 · 감정표현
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
            _circle = MakeCircleTexture(128, false);
            _ring = MakeCircleTexture(128, true);
        }

        float Scale => Mathf.Min(Screen.width / 1280f, Screen.height / 720f);

        // 화면 좌표는 Godot과 같게 왼쪽 위가 (0,0), 아래가 +y 로 맞춘다
        static Vector2 ToTopLeft(Vector2 p) => new Vector2(p.x, Screen.height - p.y);

        /// <summary>버튼 자리: 화면 오른쪽 아래 모서리에서 (왼쪽, 위)로 떨어진 거리와 누르는 반지름 (720p 기준)</summary>
        public static readonly (Vector2 at, float radius) JumpSpot = (new Vector2(130f, 150f), ButtonRadius);
        public static readonly (Vector2 at, float radius) DiveSpot = (new Vector2(290f, 100f), ButtonRadius * 0.85f);
        public static readonly (Vector2 at, float radius) ShoveSpot = (new Vector2(120f, 310f), ButtonRadius * 0.85f);
        public static readonly (Vector2 at, float radius) ItemSpot = (new Vector2(268f, 236f), ButtonRadius * 0.9f);
        public static readonly (Vector2 at, float radius) EmoteSpot = (new Vector2(415f, 80f), ButtonRadius * 0.7f);

        public Vector2 CenterOf((Vector2 at, float radius) spot) => new Vector2(Screen.width - spot.at.x * Scale, Screen.height - spot.at.y * Scale);
        bool Hit((Vector2 at, float radius) spot, Vector2 pos) => Vector2.Distance(pos, CenterOf(spot)) <= spot.radius * Scale;

        Vector2 JumpCenter => CenterOf(JumpSpot);
        Vector2 DiveCenter => CenterOf(DiveSpot);
        Vector2 ShoveCenter => CenterOf(ShoveSpot);
        Vector2 EmoteCenter => CenterOf(EmoteSpot);
        Vector2 ItemCenter => CenterOf(ItemSpot);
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
                        Press(id, pos);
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

        /// <summary>화면의 한 곳을 눌렀다 (왼쪽 위가 0,0)</summary>
        public void Press(int id, Vector2 pos)
        {
            if (Hit(JumpSpot, pos))
            {
                if (Controller != null) Controller.ExternalJump = true;
                return;
            }
            if (Hit(DiveSpot, pos))
            {
                if (Controller != null) Controller.ExternalDive = true;
                return;
            }
            if (Client != null)
            {
                if (Client.CanShove && Hit(ShoveSpot, pos))
                {
                    if (Controller != null) Controller.ExternalInteract = true;
                    return;
                }
                if (ItemSlot && Hit(ItemSpot, pos))
                {
                    if (Controller != null) Controller.ExternalUse = true;
                    return;
                }
                if (Hit(EmoteSpot, pos))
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
            if (!IsTouchActive) return;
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
            float dr = ButtonRadius * 0.8f * s;
            Player.PlayerBody body = Controller != null ? Controller.Body : null;
            bool canDive = body != null && body.DiveTime == 0f && body.StunTime <= 0f && !body.Frozen;
            DrawCircle(_circle, DiveCenter, dr, new Color(0.3f, 0.7f, 0.95f, canDive ? 0.88f : 0.35f));
            GUI.Label(new Rect(DiveCenter.x - dr, DiveCenter.y - dr, dr * 2f, dr * 2f), "다이브", UiStyle.Label(Mathf.RoundToInt(24f * s), Color.white, TextAnchor.MiddleCenter));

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
