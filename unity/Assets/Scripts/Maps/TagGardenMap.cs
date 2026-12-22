using System.Collections.Generic;
using UnityEngine;

namespace PartyWorld.Maps
{
    /// <summary>
    /// 리본 뺏기 "사탕 정원": 울타리로 둘러싼 둥근 정원 (떨어지지 않는다). 가운데 높은 무대와 경사로 2개, 점프 패드,
    /// 숨을 곳이 되는 사탕 기둥과 젤리 덤불, 천천히 도는 낮은 막대 하나 (뛰어넘거나 피하며 쫓고 쫓긴다).
    /// </summary>
    public class TagGardenMap : GameMap
    {
        public const float Radius = 15f;
        protected virtual string Sign => "리본을 지켜라!";
        static readonly Color Floor = new Color(0.62f, 0.9f, 0.62f);
        static readonly Color Fence = new Color(1f, 0.95f, 0.88f);
        static readonly Color Candy1 = new Color(1f, 0.55f, 0.7f), Candy2 = new Color(0.55f, 0.75f, 1f), Candy3 = new Color(1f, 0.85f, 0.35f);

        /// <summary>숨을 곳 (Godot 좌표, 반지름) — 봇이 도망칠 때 피해 간다</summary>
        public static readonly (Vector3 c, float r)[] Pillars =
        {
            (new Vector3(-8, 0, -4), 1.1f), (new Vector3(8, 0, 4), 1.1f), (new Vector3(-4, 0, 9), 1.1f), (new Vector3(4, 0, -9), 1.1f),
            (new Vector3(10, 0, -7), 0.9f), (new Vector3(-10, 0, 7), 0.9f),
        };

        public override void Build()
        {
            MapId = "tag_garden";
            DisplayName = "사탕 정원";
            KillHeight = -12f;
            SkyColor = new Color(0.55f, 0.8f, 1f);

            AddCylinder(new Vector3(0, -0.5f, 0), Radius + 1f, 1f, Floor, true, 64);
            // 울타리: 24조각 (높이 1.6m, 넘어가지 않게 2.6m 투명 벽 포함)
            for (int i = 0; i < 24; i++)
            {
                float a = 360f * i / 24f;
                float r = a * Mathf.Deg2Rad;
                var p = new Vector3(Mathf.Sin(r), 0, Mathf.Cos(r)) * (Radius + 0.4f);
                AddBox(p + new Vector3(0, 0.8f, 0), new Vector3(4.1f, 1.6f, 0.5f), i % 2 == 0 ? Fence : Candy1, new Vector3(0, a, 0));
                AddBox(p + new Vector3(0, 2.6f, 0), new Vector3(4.1f, 2f, 0.5f), Color.white, new Vector3(0, a, 0), true, false);
            }
            // 가운데 무대 + 경사로 2개 + 점프 패드
            AddCylinder(new Vector3(0, 0.75f, 0), 3.2f, 1.5f, new Color(1f, 0.8f, 0.9f), true, 40);
            // 경사로: 무대 쪽 끝이 높다 (+X 회전 = -Z 쪽이 올라감)
            AddBox(new Vector3(0, 0.62f, 5.0f), new Vector3(2.6f, 0.3f, 4.2f), Candy3, new Vector3(20, 0, 0));
            AddBox(new Vector3(0, 0.62f, -5.0f), new Vector3(2.6f, 0.3f, 4.2f), Candy3, new Vector3(-20, 0, 0));
            AddPad("jump", new Vector3(0, 0, 10.5f), new Vector3(0.9f, 0.2f, 0.9f), 13f);
            AddPad("jump", new Vector3(0, 0, -10.5f), new Vector3(0.9f, 0.2f, 0.9f), 13f);
            foreach (var p in Pillars) AddCylinder(p.c + new Vector3(0, 1.5f, 0), p.r, 3f, Candy2, true, 24);
            // 무대 위 낮은 막대: 높은 곳에 오래 버티기 어렵게 (점프로 넘는다)
            AddSweeper(new Vector3(0, 1.5f, 0), 3.0f, 1.95f, 70f, 0f, 0f, 2, 0.4f, new Color(1f, 0.5f, 0.45f));

            for (int i = 0; i < 8; i++)
            {
                float a = Mathf.PI * 2f * i / 8f + 0.4f;
                SpawnPoints.Add(G(Mathf.Sin(a) * 7f, 0.5f, Mathf.Cos(a) * 7f));
            }
            foreach (Vector3 p in new[] { new Vector3(0, 2.6f, 0), new Vector3(11, 1.2f, 0), new Vector3(-11, 1.2f, 0) }) ItemSpawns.Add(G(p));
            AddSpectatorStand(21f, 5f);
            Decorate();
        }

        /// <summary>Unity 좌표를 정원 안쪽(가장자리에서 margin m)으로</summary>
        public Vector3 ClampInside(Vector3 p, float margin = 1.5f)
        {
            var flat = new Vector2(p.x, p.z);
            float max = Radius - margin;
            if (flat.magnitude > max) flat = flat.normalized * max;
            return new Vector3(flat.x, 0f, flat.y);
        }

        public override Vector3? GetBotTarget(Vector3 pos, Dictionary<string, object> state, int myId)
        {
            float a = (((myId % 8) + 8) % 8) / 8f * Mathf.PI * 2f;
            return G(Mathf.Sin(a) * 7f, 0, Mathf.Cos(a) * 7f);
        }

        void Decorate()
        {
            if (Headless) return;
            AddCone(new Vector3(0, -2.2f, 0), Radius + 1.2f, Radius - 3f, 2.4f, new Color(0.75f, 0.6f, 0.5f), 48);
            AddCone(new Vector3(0, 0.02f, 0), 9.5f, 9.5f, 0.03f, new Color(0.7f, 0.94f, 0.68f), 48);
            foreach (var p in Pillars)
            {
                for (int k = 0; k < 3; k++) AddCone(p.c + new Vector3(0, 0.5f + k, 0), p.r + 0.04f, p.r + 0.04f, 0.3f, Color.white, 24);
                AddSphere(p.c + new Vector3(0, 3.3f, 0), p.r * 1.1f, Candy1);
            }
            for (int i = 0; i < 10; i++)
            {
                float a = Mathf.PI * 2f * i / 10f + 0.15f;
                var p = new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a)) * (Radius - 2.2f);
                AddSphere(p + new Vector3(0, 0.45f, 0), 0.75f, i % 3 == 0 ? Candy1 : i % 3 == 1 ? Candy3 : new Color(0.55f, 0.88f, 0.6f), new Vector3(1.4f, 0.8f, 1.4f));
            }
            for (int i = 0; i < 8; i++)
            {
                float a = Mathf.PI * 2f * i / 8f;
                var p = new Vector3(Mathf.Sin(a) * 24f, 4f + (i % 3) * 2f, Mathf.Cos(a) * 24f);
                AddSphere(p, 1.2f, i % 2 == 0 ? Candy1 : Candy2, new Vector3(1f, 1.2f, 1f));
                AddBox(p + new Vector3(0, -2.2f, 0), new Vector3(0.05f, 3f, 0.05f), Color.white, default, false);
            }
            AddLabel(new Vector3(0, 4.2f, 0), Sign, 64, Candy1);
        }
    }

    /// <summary>폭탄 돌리기: 사탕 정원을 저녁 하늘 아래에서</summary>
    public class BombGardenMap : TagGardenMap
    {
        protected override string Sign => "폭탄을 넘겨라!";

        public override void Build()
        {
            base.Build();
            MapId = "bomb_garden";
            DisplayName = "폭탄 정원";
            SkyColor = new Color(0.85f, 0.55f, 0.75f);
        }
    }
}
