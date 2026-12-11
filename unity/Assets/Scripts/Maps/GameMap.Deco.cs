using UnityEngine;

namespace PartyWorld.Maps
{
    /// <summary>미니게임 맵 장식 (충돌 없음, 단순 도형). 위치는 Godot 값.</summary>
    public abstract partial class GameMap
    {
        /// <summary>출발·결승 아치</summary>
        public void AddArch(Vector3 pos, float width, float height, Color color)
        {
            if (Headless) return;
            AddBox(pos + new Vector3(-width * 0.5f, height * 0.5f, 0), new Vector3(0.5f, height, 0.5f), color, default, false);
            AddBox(pos + new Vector3(width * 0.5f, height * 0.5f, 0), new Vector3(0.5f, height, 0.5f), color, default, false);
            AddBox(pos + new Vector3(0, height, 0), new Vector3(width + 0.5f, 0.6f, 0.6f), Color.Lerp(color, Color.white, 0.2f), default, false);
        }

        /// <summary>바둑판 줄 (결승선)</summary>
        public void AddChecker(Vector3 center, float width, float depth, float cell = 0.7f)
        {
            if (Headless) return;
            int nx = Mathf.Max(1, Mathf.RoundToInt(width / cell));
            int nz = Mathf.Max(1, Mathf.RoundToInt(depth / cell));
            float cx = width / nx, cz = depth / nz;
            for (int i = 0; i < nx; i++)
            {
                for (int k = 0; k < nz; k++)
                {
                    Color c = (i + k) % 2 == 0 ? Color.white : new Color(0.25f, 0.22f, 0.35f);
                    AddBox(center + new Vector3(-width * 0.5f + (i + 0.5f) * cx, 0.02f, -depth * 0.5f + (k + 0.5f) * cz),
                        new Vector3(cx, 0.04f, cz), c, default, false);
                }
            }
        }

        public void AddFlag(Vector3 pos, Color color, float height = 3.2f)
        {
            if (Headless) return;
            AddBox(pos + new Vector3(0, height * 0.5f, 0), new Vector3(0.1f, height, 0.1f), Color.white, default, false);
            AddBox(pos + new Vector3(0.5f, height - 0.4f, 0), new Vector3(0.9f, 0.6f, 0.05f), color, default, false);
        }

        /// <summary>발판 가장자리 흰 테두리</summary>
        public void AddEdgeTrim(Vector3 pos, Vector3 size, Color color, float w = 0.35f)
        {
            if (Headless) return;
            float top = pos.y + size.y * 0.5f + 0.03f;
            AddBox(new Vector3(pos.x, top, pos.z - size.z * 0.5f + w * 0.5f), new Vector3(size.x, 0.06f, w), color, default, false);
            AddBox(new Vector3(pos.x, top, pos.z + size.z * 0.5f - w * 0.5f), new Vector3(size.x, 0.06f, w), color, default, false);
            AddBox(new Vector3(pos.x - size.x * 0.5f + w * 0.5f, top, pos.z), new Vector3(w, 0.06f, size.z), color, default, false);
            AddBox(new Vector3(pos.x + size.x * 0.5f - w * 0.5f, top, pos.z), new Vector3(w, 0.06f, size.z), color, default, false);
        }
    }
}
