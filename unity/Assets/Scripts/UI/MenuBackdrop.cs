using UnityEngine;

namespace PartyWorld.UI
{
    /// <summary>
    /// 메뉴·로그인 배경: 파티 쇼 무대 느낌. 분홍→보라 그라디언트 위에 천천히 도는 햇살 무늬, 흐르는 물방울 점무늬,
    /// 떨어지는 색종이. OnGUI 에서 메뉴보다 먼저 Draw 를 부른다. 그리기만 하므로 가볍다.
    /// focus 를 주면 햇살이 그 자리(캐릭터 뒤)에서 퍼진다.
    /// </summary>
    public static class MenuBackdrop
    {
        static readonly Color Top = new Color(0.58f, 0.5f, 1f);
        static readonly Color Bottom = new Color(1f, 0.62f, 0.8f);
        static readonly Color[] Confetti =
        {
            new Color(1f, 0.85f, 0.3f), new Color(0.45f, 0.88f, 0.6f), new Color(0.45f, 0.75f, 1f), new Color(1f, 0.55f, 0.7f), Color.white,
        };

        static Texture2D _gradient;
        static Texture2D _circle;
        static Texture2D _ray;
        static Vector3[] _dots;   // x(0~1), y(0~1), 크기
        static Vector4[] _bits;   // x, y, 회전 속도, 색 번호

        static void Init()
        {
            if (_gradient != null) return;
            const int bands = 24;
            _gradient = new Texture2D(1, bands, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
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

            // 햇살 한 줄기: 아래(가운데)에서 위로 넓어지는 쐐기, 끝으로 갈수록 옅게
            const int rw = 64, rh = 256;
            _ray = new Texture2D(rw, rh, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < rh; y++)
            for (int x = 0; x < rw; x++)
            {
                float v = y / (float)(rh - 1), half = v * 0.5f, u = Mathf.Abs(x + 0.5f - rw * 0.5f) / rw;
                float a = Mathf.Clamp01((half - u) * rw) * Mathf.Clamp01(v * 4f) * (1f - v * 0.6f);
                _ray.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
            _ray.Apply();

            var rng = new System.Random(7);
            _dots = new Vector3[18];
            for (int i = 0; i < _dots.Length; i++)
                _dots[i] = new Vector3((float)rng.NextDouble(), (float)rng.NextDouble(), 0.5f + (float)rng.NextDouble());
            _bits = new Vector4[34];
            for (int i = 0; i < _bits.Length; i++)
                _bits[i] = new Vector4((float)rng.NextDouble(), (float)rng.NextDouble(), (float)(rng.NextDouble() - 0.5) * 300f, rng.Next(Confetti.Length));
        }

        /// <summary>화면 전체에 배경을 그린다. scale 은 UI 배율 (720p 기준), focus = 햇살 중심 (없으면 화면 위쪽 가운데)</summary>
        public static void Draw(float scale, Vector2? focus = null)
        {
            if (Event.current.type != EventType.Repaint) return;
            Init();
            float t = Time.unscaledTime;
            float w = Screen.width, h = Screen.height;
            Color old = GUI.color;
            Matrix4x4 oldM = GUI.matrix;
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(0, 0, w, h), _gradient, ScaleMode.StretchToFill);

            // 햇살: 16줄기가 천천히 돈다
            Vector2 c = focus ?? new Vector2(w * 0.5f, h * 0.35f);
            float len = Mathf.Sqrt(w * w + h * h);
            GUI.color = new Color(1f, 1f, 1f, 0.13f);
            for (int i = 0; i < 16; i++)
            {
                GUI.matrix = oldM;
                GUIUtility.RotateAroundPivot(t * 4f + i * 22.5f, c);
                GUI.DrawTexture(new Rect(c.x - len * 0.2f, c.y - len, len * 0.4f, len), _ray);
            }
            GUI.matrix = oldM;

            // 물방울 점무늬: 비스듬히 천천히 흐른다
            foreach (Vector3 d in _dots)
            {
                GUI.color = new Color(1f, 1f, 1f, 0.12f + 0.06f * d.z);
                float x = Mathf.Repeat(d.x + t * 0.006f, 1.1f) - 0.05f, y = Mathf.Repeat(d.y - t * 0.004f, 1.1f) - 0.05f;
                Circle(new Vector2(x * w, y * h), 34f * d.z * scale);
            }

            // 색종이: 흔들리며 떨어진다
            foreach (Vector4 b in _bits)
            {
                Color col = Confetti[(int)b.w];
                GUI.color = new Color(col.r, col.g, col.b, 0.85f);
                float y = Mathf.Repeat(b.y + t * 0.035f * (0.7f + b.x * 0.6f), 1.1f) - 0.05f;
                var p = new Vector2((b.x + Mathf.Sin(t * 1.3f + b.z) * 0.015f) * w, y * h);
                GUI.matrix = oldM;
                GUIUtility.RotateAroundPivot(t * b.z, p);
                GUI.DrawTexture(new Rect(p.x - 5f * scale, p.y - 2.5f * scale, 10f * scale, 5f * scale), Texture2D.whiteTexture);
            }
            GUI.matrix = oldM;
            GUI.color = old;
        }

        static void Circle(Vector2 center, float r) =>
            GUI.DrawTexture(new Rect(center.x - r, center.y - r, r * 2f, r * 2f), _circle);
    }
}
