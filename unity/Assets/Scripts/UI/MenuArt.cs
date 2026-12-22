using System.Collections.Generic;
using UnityEngine;

namespace PartyWorld.UI
{
    /// <summary>게임 카드 그림. 이미지 파일 없이 동그라미·둥근 네모를 겹쳐 그린다 (좌표 0~1, 위가 +y).</summary>
    public static class MenuArt
    {
        const int Size = 160;
        static readonly Dictionary<string, Texture2D> Cache = new Dictionary<string, Texture2D>();
        static Color[] _px;

        public static Texture2D Icon(string mode)
        {
            if (Cache.TryGetValue(mode, out Texture2D t) && t != null) return t;
            _px = new Color[Size * Size];
            for (int i = 0; i < _px.Length; i++) _px[i] = new Color(1f, 1f, 1f, 0f);
            Paint(mode);
            PaintItem(mode);
            t = new Texture2D(Size, Size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            t.SetPixels(_px);
            t.Apply(true);
            _px = null;
            Cache[mode] = t;
            return t;
        }

        static readonly Color White = Color.white;
        static readonly Color Ink = new Color(0.2f, 0.2f, 0.38f);
        static readonly Color Gold = new Color(1f, 0.82f, 0.25f);
        static readonly Color DeepGold = new Color(0.93f, 0.62f, 0.12f);

        static void Paint(string mode)
        {
            switch (mode)
            {
                case "obstacle_race": // 계단 발판을 뛰어넘는 공과 깃발
                    Box(0.2f, 0.2f, 0.15f, 0.1f, 0.04f, 0f, White);
                    Box(0.5f, 0.28f, 0.11f, 0.18f, 0.04f, 0f, White);
                    Box(0.8f, 0.36f, 0.13f, 0.26f, 0.04f, 0f, White);
                    Disc(0.34f, 0.66f, 0.13f, Gold);
                    Box(0.34f, 0.66f, 0.125f, 0.03f, 0.02f, 25f, new Color(1f, 0.45f, 0.55f));
                    Box(0.74f, 0.77f, 0.018f, 0.17f, 0.015f, 0f, Ink);
                    Box(0.85f, 0.86f, 0.1f, 0.07f, 0.02f, 0f, new Color(0.35f, 0.85f, 0.5f));
                    break;
                case "survival": // 하트
                    Disc(0.348f, 0.602f, 0.215f, White);
                    Disc(0.652f, 0.602f, 0.215f, White);
                    Box(0.5f, 0.45f, 0.215f, 0.215f, 0.03f, 45f, White);
                    Disc(0.366f, 0.596f, 0.16f, new Color(1f, 0.36f, 0.45f));
                    Disc(0.634f, 0.596f, 0.16f, new Color(1f, 0.36f, 0.45f));
                    Box(0.5f, 0.462f, 0.163f, 0.163f, 0.02f, 45f, new Color(1f, 0.36f, 0.45f));
                    Disc(0.32f, 0.65f, 0.045f, White);
                    break;
                case "racing": // 체크무늬 깃발
                    Box(0.2f, 0.48f, 0.028f, 0.4f, 0.025f, 0f, Ink);
                    Box(0.56f, 0.64f, 0.34f, 0.24f, 0.03f, 0f, White);
                    for (int r = 0; r < 3; r++)
                    for (int c = 0; c < 4; c++)
                        if ((r + c) % 2 == 0) Box(0.305f + c * 0.17f, 0.48f + r * 0.16f, 0.085f, 0.08f, 0.005f, 0f, Ink);
                    break;
                case "coop": // 손잡은 두 친구
                    Buddy(0.29f, new Color(1f, 0.66f, 0.74f));
                    Buddy(0.71f, new Color(0.55f, 0.8f, 1f));
                    Disc(0.5f, 0.36f, 0.075f, White);
                    break;
                case "party": // 금화 더미와 보석
                    Coin(0.3f, 0.3f);
                    Coin(0.68f, 0.32f);
                    Coin(0.48f, 0.5f);
                    Box(0.72f, 0.76f, 0.1f, 0.1f, 0.02f, 45f, White);
                    Box(0.72f, 0.76f, 0.07f, 0.07f, 0.01f, 45f, new Color(0.3f, 0.85f, 0.95f));
                    break;
                case "show_race": // 트로피
                    Box(0.5f, 0.17f, 0.24f, 0.06f, 0.03f, 0f, White);
                    Box(0.5f, 0.31f, 0.07f, 0.1f, 0.02f, 0f, White);
                    Fill((x, y) => Mathf.Max(new Vector2(x - 0.5f, y - 0.66f).magnitude - 0.25f, 0.6f - y), White);
                    Box(0.5f, 0.17f, 0.2f, 0.035f, 0.02f, 0f, DeepGold);
                    Box(0.5f, 0.31f, 0.045f, 0.09f, 0.01f, 0f, DeepGold);
                    Fill((x, y) => Mathf.Max(new Vector2(x - 0.5f, y - 0.66f).magnitude - 0.21f, 0.62f - y), Gold);
                    foreach (float sx in new[] { -1f, 1f }) Ring(0.5f + sx * 0.25f, 0.7f, 0.09f, 0.03f, Gold);
                    Disc(0.43f, 0.74f, 0.045f, White);
                    break;
                case "color_floor": // 색 타일 3×3, 한 칸만 밝게
                    for (int r = 0; r < 3; r++)
                    for (int c = 0; c < 3; c++)
                    {
                        Color[] tiles = { new Color(1f, 0.5f, 0.66f), new Color(1f, 0.86f, 0.3f), new Color(0.45f, 0.88f, 0.55f), new Color(0.45f, 0.7f, 1f) };
                        Box(0.24f + c * 0.26f, 0.24f + r * 0.26f, 0.115f, 0.115f, 0.03f, 0f, White);
                        Box(0.24f + c * 0.26f, 0.24f + r * 0.26f, 0.095f, 0.095f, 0.025f, 0f, tiles[(r * 3 + c) % 4]);
                    }
                    break;
                case "memory_tiles": // 가려진 타일과 물음표 말풍선
                    for (int c = 0; c < 3; c++) Box(0.24f + c * 0.26f, 0.26f, 0.11f, 0.11f, 0.03f, 0f, c == 1 ? new Color(1f, 0.86f, 0.3f) : White);
                    Disc(0.5f, 0.68f, 0.2f, White);
                    Box(0.5f, 0.78f, 0.08f, 0.03f, 0.02f, 0f, Ink);
                    Box(0.57f, 0.71f, 0.03f, 0.06f, 0.015f, 0f, Ink);
                    Box(0.5f, 0.64f, 0.03f, 0.04f, 0.015f, 0f, Ink);
                    Disc(0.5f, 0.55f, 0.022f, Ink);
                    break;
                case "ribbon_tag": // 리본
                    foreach (float sx in new[] { -1f, 1f })
                    {
                        Box(0.5f + sx * 0.18f, 0.58f, 0.16f, 0.12f, 0.08f, sx * 18f, White);
                        Box(0.5f + sx * 0.18f, 0.58f, 0.13f, 0.09f, 0.07f, sx * 18f, new Color(1f, 0.38f, 0.62f));
                        Box(0.5f + sx * 0.1f, 0.33f, 0.05f, 0.15f, 0.02f, sx * 18f, White);
                        Box(0.5f + sx * 0.1f, 0.33f, 0.032f, 0.13f, 0.015f, sx * 18f, new Color(1f, 0.38f, 0.62f));
                    }
                    Disc(0.5f, 0.58f, 0.09f, White);
                    Disc(0.5f, 0.58f, 0.065f, new Color(1f, 0.6f, 0.75f));
                    break;
                case "jump_club": // 막대를 뛰어넘는 친구
                    Buddy(0.5f, new Color(1f, 0.82f, 0.4f));
                    Box(0.5f, 0.2f, 0.36f, 0.055f, 0.05f, 8f, White);
                    Box(0.5f, 0.2f, 0.33f, 0.035f, 0.03f, 8f, new Color(1f, 0.42f, 0.5f));
                    break;
                case "hill": // 언덕과 빛나는 원
                    Box(0.5f, 0.26f, 0.36f, 0.09f, 0.05f, 0f, new Color(0.5f, 0.85f, 0.55f));
                    Box(0.5f, 0.42f, 0.22f, 0.08f, 0.05f, 0f, new Color(0.72f, 0.93f, 0.66f));
                    Ring(0.5f, 0.68f, 0.17f, 0.07f, White);
                    Ring(0.5f, 0.68f, 0.17f, 0.04f, new Color(1f, 0.86f, 0.3f));
                    break;
                case "meteor": // 별똥별과 그림자
                    Box(0.38f, 0.7f, 0.22f, 0.05f, 0.04f, -45f, White);
                    Disc(0.56f, 0.52f, 0.19f, White);
                    Disc(0.56f, 0.52f, 0.155f, new Color(1f, 0.85f, 0.35f));
                    Box(0.56f, 0.17f, 0.22f, 0.045f, 0.04f, 0f, new Color(0.95f, 0.35f, 0.4f));
                    break;
                case "hex_fall": // 육각 타일
                    void Hex(float cx, float cy, Color c)
                    {
                        Fill((x, y) => Mathf.Max(Mathf.Abs(x - cx) - 0.15f, Mathf.Abs(x - cx) * 0.5f + Mathf.Abs(y - cy) * 0.866f - 0.15f), White);
                        Fill((x, y) => Mathf.Max(Mathf.Abs(x - cx) - 0.125f, Mathf.Abs(x - cx) * 0.5f + Mathf.Abs(y - cy) * 0.866f - 0.125f), c);
                    }
                    Hex(0.34f, 0.64f, new Color(1f, 0.86f, 0.3f));
                    Hex(0.66f, 0.64f, new Color(0.45f, 0.88f, 0.55f));
                    Hex(0.5f, 0.36f, new Color(0.45f, 0.7f, 1f));
                    break;
                case "bomb_tag": // 폭탄
                    Box(0.62f, 0.74f, 0.05f, 0.1f, 0.02f, -30f, new Color(0.95f, 0.85f, 0.65f));
                    Disc(0.68f, 0.84f, 0.07f, new Color(1f, 0.8f, 0.25f));
                    Disc(0.48f, 0.44f, 0.3f, White);
                    Disc(0.48f, 0.44f, 0.265f, Ink);
                    Disc(0.39f, 0.54f, 0.055f, White);
                    break;
                case "trap_race": // 용수철 함정과 깃발
                case "spring":
                    foreach (float y in new[] { 0.22f, 0.36f, 0.5f }) Box(0.44f, y, 0.24f, 0.045f, 0.04f, y > 0.3f && y < 0.4f ? -8f : 8f, new Color(1f, 0.4f, 0.55f));
                    Box(0.44f, 0.64f, 0.3f, 0.06f, 0.05f, 0f, new Color(0.45f, 0.9f, 0.6f));
                    if (mode == "spring") break;
                    Box(0.84f, 0.5f, 0.02f, 0.34f, 0.015f, 0f, Ink);
                    Box(0.73f, 0.77f, 0.1f, 0.07f, 0.02f, 0f, Gold);
                    break;
                case "team_ball": // 빨강·파랑 줄무늬 공
                    Disc(0.5f, 0.5f, 0.36f, White);
                    Disc(0.5f, 0.5f, 0.32f, new Color(1f, 0.97f, 0.9f));
                    Fill((x, y) => Mathf.Max(new Vector2(x - 0.5f, y - 0.5f).magnitude - 0.32f, Mathf.Abs(x - 0.38f) - 0.05f), new Color(1f, 0.42f, 0.45f));
                    Fill((x, y) => Mathf.Max(new Vector2(x - 0.5f, y - 0.5f).magnitude - 0.32f, Mathf.Abs(x - 0.62f) - 0.05f), new Color(0.4f, 0.62f, 1f));
                    Disc(0.4f, 0.64f, 0.05f, White);
                    break;
            }
        }

        static void Ring(float cx, float cy, float r, float w, Color c) =>
            Fill((x, y) => Mathf.Abs(Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) - r) - w * 0.5f, c);

        /// <summary>레이스 아이템 그림 (GameMode.RaceKinds)</summary>
        static void PaintItem(string kind)
        {
            switch (kind)
            {
                case "speed": // 겹화살표
                    foreach (float x in new[] { 0.36f, 0.64f })
                    {
                        Box(x, 0.61f, 0.19f, 0.065f, 0.05f, -45f, new Color(1f, 0.55f, 0.2f));
                        Box(x, 0.39f, 0.19f, 0.065f, 0.05f, 45f, new Color(1f, 0.55f, 0.2f));
                    }
                    break;
                case "shield":
                    Disc(0.5f, 0.5f, 0.38f, new Color(0.35f, 0.75f, 1f));
                    Disc(0.5f, 0.5f, 0.3f, new Color(0.75f, 0.92f, 1f));
                    Disc(0.37f, 0.64f, 0.07f, White);
                    break;
                case "bolt":
                    Box(0.56f, 0.68f, 0.075f, 0.22f, 0.02f, -25f, Gold);
                    Box(0.5f, 0.5f, 0.19f, 0.065f, 0.02f, 12f, Gold);
                    Box(0.44f, 0.31f, 0.075f, 0.22f, 0.02f, -25f, Gold);
                    break;
                case "shock":
                    Disc(0.5f, 0.5f, 0.4f, new Color(0.7f, 0.5f, 1f));
                    Disc(0.5f, 0.5f, 0.31f, White);
                    Disc(0.5f, 0.5f, 0.23f, new Color(0.7f, 0.5f, 1f));
                    Disc(0.5f, 0.5f, 0.12f, White);
                    break;
                case "banana":
                    Fill((x, y) => Mathf.Max(
                        new Vector2(x - 0.5f, y - 0.62f).magnitude - 0.4f,
                        0.36f - new Vector2(x - 0.5f, y - 0.84f).magnitude), new Color(1f, 0.83f, 0.15f));
                    Box(0.15f, 0.7f, 0.035f, 0.055f, 0.015f, 20f, new Color(0.5f, 0.35f, 0.15f));
                    Box(0.85f, 0.7f, 0.035f, 0.055f, 0.015f, -20f, new Color(0.5f, 0.35f, 0.15f));
                    break;
                case "water":
                    Disc(0.5f, 0.46f, 0.34f, new Color(0.25f, 0.62f, 1f));
                    Box(0.5f, 0.84f, 0.07f, 0.05f, 0.03f, 0f, new Color(0.15f, 0.42f, 0.85f));
                    Disc(0.38f, 0.58f, 0.07f, White);
                    break;
            }
        }

        static void Buddy(float x, Color c)
        {
            Disc(x, 0.64f, 0.215f, White);
            Box(x, 0.32f, 0.18f, 0.2f, 0.15f, 0f, White);
            Disc(x, 0.64f, 0.18f, c);
            Box(x, 0.32f, 0.145f, 0.165f, 0.13f, 0f, c);
            Disc(x - 0.07f, 0.64f, 0.03f, Ink);
            Disc(x + 0.07f, 0.64f, 0.03f, Ink);
        }

        static void Coin(float x, float y)
        {
            Disc(x, y, 0.21f, White);
            Disc(x, y, 0.18f, DeepGold);
            Disc(x, y + 0.012f, 0.15f, Gold);
            Box(x, y + 0.012f, 0.025f, 0.075f, 0.02f, 0f, DeepGold);
        }

        static void Disc(float cx, float cy, float r, Color c) => Fill((x, y) => Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) - r, c);

        /// <summary>둥근 네모 (hw·hh = 절반 크기, angle = 도)</summary>
        static void Box(float cx, float cy, float hw, float hh, float round, float angle, Color c)
        {
            float cos = Mathf.Cos(angle * Mathf.Deg2Rad), sin = Mathf.Sin(angle * Mathf.Deg2Rad);
            Fill((x, y) =>
            {
                float dx = x - cx, dy = y - cy;
                float qx = Mathf.Abs(dx * cos + dy * sin) - hw + round, qy = Mathf.Abs(-dx * sin + dy * cos) - hh + round;
                return new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0f) - round;
            }, c);
        }

        static void Fill(System.Func<float, float, float> distance, Color c)
        {
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float a = Mathf.Clamp01(0.5f - distance((x + 0.5f) / Size, (y + 0.5f) / Size) * Size);
                if (a <= 0f) continue;
                Color old = _px[y * Size + x];
                float outA = a + old.a * (1f - a);
                Color mix = (c * a + old * (old.a * (1f - a))) / outA;
                mix.a = outA;
                _px[y * Size + x] = mix;
            }
        }
    }
}
