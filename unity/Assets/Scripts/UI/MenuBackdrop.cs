using UnityEngine;

namespace PartyWorld.UI
{
    /// <summary>
    /// 메뉴·로그인 배경 (Godot MenuBackdrop 이식): 하늘색→분홍 그라디언트 + 천천히 흘러가는 구름과 반짝이.
    /// OnGUI 에서 메뉴보다 먼저 Draw 를 부른다. 그리기만 하므로 가볍다.
    /// </summary>
    public static class MenuBackdrop
    {
        static readonly Color Top = new Color(0.45f, 0.66f, 1f);
        static readonly Color Bottom = new Color(1f, 0.78f, 0.88f);

        static Texture2D _gradient;
        static Texture2D _circle;
        static Vector3[] _clouds; // x(0~1), y(0~1), 크기
        static Vector3[] _sparks;

        static void Init()
        {
            if (_gradient != null) return;
            const int bands = 24; // Godot 판처럼 띠 24개
            _gradient = new Texture2D(1, bands, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            for (int i = 0; i < bands; i++)
                _gradient.SetPixel(0, bands - 1 - i, Color.Lerp(Top, Bottom, i / (float)(bands - 1))); // 텍스처는 아래가 0
            _gradient.Apply();

            const int size = 64;
            _circle = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = new Vector2(x + 0.5f - size * 0.5f, y + 0.5f - size * 0.5f).magnitude;
                _circle.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(size * 0.5f - d))); // 가장자리 1px 부드럽게
            }
            _circle.Apply();

            var rng = new System.Random(7);
            _clouds = new Vector3[7];
            for (int i = 0; i < _clouds.Length; i++)
                _clouds[i] = new Vector3((float)rng.NextDouble(), 0.08f + (float)rng.NextDouble() * 0.8f, 0.6f + (float)rng.NextDouble() * 0.8f);
            _sparks = new Vector3[26];
            for (int i = 0; i < _sparks.Length; i++)
                _sparks[i] = new Vector3((float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble() * Mathf.PI * 2f);
        }

        /// <summary>화면 전체에 배경을 그린다. scale 은 UI 배율 (720p 기준)</summary>
        public static void Draw(float scale)
        {
            if (Event.current.type != EventType.Repaint) return;
            Init();
            float t = Time.unscaledTime;
            float w = Screen.width, h = Screen.height;
            Color old = GUI.color;
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(0, 0, w, h), _gradient, ScaleMode.StretchToFill);

            // 구름: 원 네 개를 겹친 뭉게구름
            GUI.color = new Color(1f, 1f, 1f, 0.55f);
            foreach (Vector3 c in _clouds)
            {
                float x = Mathf.Repeat(c.x + t * 0.008f * c.z, 1.3f) - 0.15f;
                var p = new Vector2(x * w, c.y * h);
                float r = 46f * c.z * scale;
                Circle(p, r);
                Circle(p + new Vector2(r * 0.9f, r * 0.2f), r * 0.75f);
                Circle(p + new Vector2(-r * 0.9f, r * 0.25f), r * 0.7f);
                Circle(p + new Vector2(r * 0.2f, -r * 0.45f), r * 0.7f);
            }
            // 반짝이: 천천히 위로 흐르며 깜빡인다
            foreach (Vector3 sp in _sparks)
            {
                float a = 0.25f + 0.35f * (0.5f + 0.5f * Mathf.Sin(t * 1.6f + sp.z));
                GUI.color = new Color(1f, 1f, 1f, a);
                Circle(new Vector2(sp.x * w, Mathf.Repeat(sp.y - t * 0.01f, 1f) * h), 2.5f * scale);
            }
            GUI.color = old;
        }

        static void Circle(Vector2 center, float r) =>
            GUI.DrawTexture(new Rect(center.x - r, center.y - r, r * 2f, r * 2f), _circle);
    }
}
