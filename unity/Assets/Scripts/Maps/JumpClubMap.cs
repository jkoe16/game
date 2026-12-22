using System.Collections.Generic;
using UnityEngine;

namespace PartyWorld.Maps
{
    /// <summary>줄넘기 무대: 둥근 디스코 무대 위를 낮은 막대 둘이 서로 반대로 돌며 점점 빨라진다.</summary>
    public class JumpClubMap : GameMap
    {
        public const float Radius = 8.5f;
        static readonly Color Stage = new Color(0.5f, 0.42f, 0.85f), Neon = new Color(1f, 0.5f, 0.8f), Sky = new Color(0.4f, 0.85f, 1f), Gold = new Color(1f, 0.82f, 0.35f);

        public override void Build()
        {
            MapId = "jump_stage";
            DisplayName = "줄넘기 무대";
            KillHeight = -12f;
            SkyColor = new Color(0.42f, 0.4f, 0.8f);

            AddCylinder(new Vector3(0, -0.5f, 0), Radius, 1f, Stage, true, 64);
            AddCylinder(new Vector3(0, 0.6f, 0), 0.9f, 1.2f, Gold, true, 24);
            AddSweeper(Vector3.zero, Radius + 0.4f, 0.5f, 46f, 0f, 2.2f, 2, 0.42f, new Color(1f, 0.42f, 0.5f));
            AddSweeper(Vector3.zero, Radius + 0.4f, 0.5f, -28f, 90f, -1.1f, 1, 0.42f, Gold);
            for (int i = 0; i < 8; i++)
            {
                float a = Mathf.PI * 2f * i / 8f + 0.35f;
                SpawnPoints.Add(G(Mathf.Sin(a) * 5f, 0.5f, Mathf.Cos(a) * 5f));
            }
            AddSpectatorStand(15f, 4f);
            if (Headless) return;
            AddCone(new Vector3(0, -2.4f, 0), Radius, Radius * 0.55f, 2.8f, new Color(0.38f, 0.3f, 0.68f), 48);
            // 겹친 원 무늬 (위로 갈수록 작게)
            Color[] rings = { Neon, Stage, Sky, Stage };
            for (int i = 0; i < rings.Length; i++) AddCone(new Vector3(0, 0.012f + i * 0.006f, 0), 7.6f - i * 1.5f, 7.6f - i * 1.5f, 0.012f, rings[i], 48);
            for (int i = 0; i < 16; i++)
            {
                float a = Mathf.PI * 2f * i / 16f;
                AddSphere(new Vector3(Mathf.Sin(a) * Radius, 0f, Mathf.Cos(a) * Radius), 0.22f, i % 2 == 0 ? Gold : Neon);
            }
            for (int i = 0; i < 8; i++)
            {
                float a = Mathf.PI * 2f * i / 8f;
                AddSphere(new Vector3(Mathf.Sin(a) * 18f, 3f + i % 3 * 2.5f, Mathf.Cos(a) * 18f), 1.3f, i % 2 == 0 ? Neon : Sky);
            }
            AddSphere(new Vector3(0, 7.5f, 0), 1.2f, new Color(0.92f, 0.95f, 1f));
        }

        /// <summary>처음 6초는 밀치기 없음: 막대에 익숙해지기도 전에 밀려 떨어지지 않게</summary>
        public override bool ShoveOpen(int tick) => tick - RoundStartTick > 360;

        public override Vector3? GetBotTarget(Vector3 pos, Dictionary<string, object> state, int myId)
        {
            float a = (((myId % 8) + 8) % 8) / 8f * Mathf.PI * 2f + 0.35f;
            return G(Mathf.Sin(a) * 4.5f, 0f, Mathf.Cos(a) * 4.5f);
        }
    }
}
