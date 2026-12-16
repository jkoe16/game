using UnityEngine;

namespace PartyWorld.Maps
{
    /// <summary>
    /// 메인 로비 "하늘 위의 광장" (Godot LobbyPlazaMap 이식).
    /// 충돌 배치(바닥·분수·경사로·계단·포털 기둥·나무 줄기·벤치)는 Godot 판과 같은 숫자다. 서버와 같아야 하므로 바꾸지 않는다.
    /// 장식은 단순한 도형으로 줄였고, 그래픽이 없는 서버에서는 만들지 않는다.
    /// 포털 입장(미니게임 이동)은 5단계에서 붙인다.
    /// </summary>
    public class LobbyPlazaMap : GameMap
    {
        static readonly Color Grass = new Color(0.46f, 0.79f, 0.42f);
        static readonly Color GrassEdge = new Color(0.36f, 0.66f, 0.38f);
        static readonly Color Stone = new Color(0.92f, 0.85f, 0.78f);
        static readonly Color PathColor = new Color(0.97f, 0.8f, 0.64f);
        static readonly Color Rock = new Color(0.72f, 0.6f, 0.58f);
        static readonly Color Water = new Color(0.55f, 0.85f, 1f, 0.85f);
        static readonly Color Wood = new Color(0.78f, 0.55f, 0.4f);

        public struct Portal
        {
            public string Name;
            public Color Color;
            public string Mode;
            public Vector3 Center; // Unity 좌표
            public float Radius;
            public TextMesh Status;
        }

        static readonly (string name, Color color, string mode)[] ModePortals =
        {
            ("장애물 레이스", new Color(1f, 0.5f, 0.45f), "obstacle_race"),
            ("최후의 생존자", new Color(0.62f, 0.52f, 1f), "survival"),
            ("레이싱", new Color(1f, 0.78f, 0.25f), "racing"),
            ("협동 미션", new Color(0.3f, 0.85f, 0.72f), "coop"),
            ("보물 수집", new Color(1f, 0.52f, 0.82f), "party"),
        };

        public readonly System.Collections.Generic.List<Portal> Portals = new System.Collections.Generic.List<Portal>();

        public override bool StaticFloor => true;

        public override void Build()
        {
            MapId = "lobby_plaza";
            DisplayName = "하늘 위의 광장";
            KillHeight = -25f;
            SkyColor = new Color(0.38f, 0.62f, 0.98f);

            // ---------------------------------------------------------------- 섬 본체 (충돌)
            AddCylinder(new Vector3(0, -1, 0), 28f, 2f, Grass, true, 96);
            AddCylinder(new Vector3(0, -4.5f, 0), 25f, 5f, Rock, true, 48);
            AddCone(new Vector3(0, -1.55f, 0), 28.35f, 28.1f, 0.9f, GrassEdge, 96);
            AddCone(new Vector3(0, -12f, 0), 22f, 6f, 10f, Rock, 32);

            // ---------------------------------------------------------------- 길 (시각 전용)
            AddCone(new Vector3(0, 0.02f, 0), 9f, 9f, 0.04f, PathColor, 72);
            AddCone(new Vector3(0, 0.03f, 0), 7.6f, 7.6f, 0.05f, Grass, 72);
            for (int i = 0; i < ModePortals.Length; i++)
            {
                float ang = Mathf.Deg2Rad * (-60f + 30f * i);
                Vector3 mid = new Vector3(Mathf.Sin(ang), 0, Mathf.Cos(ang)) * 13.5f;
                AddBox(mid + new Vector3(0, 0.025f, 0), new Vector3(2.4f, 0.04f, 9f), PathColor, new Vector3(0, ang * Mathf.Rad2Deg, 0), false);
            }

            // ---------------------------------------------------------------- 중앙 분수
            AddCylinder(new Vector3(0, 0.5f, 0), 3.2f, 1f, Stone);
            AddCylinder(new Vector3(0, 1.8f, 0), 0.45f, 2.6f, Stone);
            AddCone(new Vector3(0, 1.04f, 0), 2.95f, 2.95f, 0.06f, Water, 48);
            AddCone(new Vector3(0, 3.1f, 0), 1.4f, 0.6f, 0.5f, Stone, 32);
            AddSphere(new Vector3(0, 3.75f, 0), 0.55f, new Color(0.75f, 0.93f, 1f), new Vector3(1, 0.75f, 1));

            // ---------------------------------------------------------------- 스폰 지점: 분수 주변 링
            for (int i = 0; i < 12; i++)
            {
                float ang = Mathf.PI * 2f * i / 12f;
                SpawnPoints.Add(G(Mathf.Sin(ang) * 6f, 0.5f, Mathf.Cos(ang) * 6f));
            }

            // ---------------------------------------------------------------- 경사로(20°) → 전망대
            AddBox(new Vector3(12, 1.6f, -8), new Vector3(4, 0.5f, 10), Stone, new Vector3(20, 0, 0));
            AddBox(new Vector3(12, 2.95f, -15.7f), new Vector3(6, 1f, 6), Stone);
            AddLabel(new Vector3(12, 5.6f, -15.7f), "전망대", 72, new Color(1f, 0.96f, 0.8f));
            foreach (float x in new[] { -2.8f, 2.8f })
            {
                foreach (float z in new[] { -2.8f, 2.8f })
                {
                    AddCone(new Vector3(12 + x, 3.9f, -15.7f + z), 0.18f, 0.22f, 0.9f, Wood, 10);
                }
            }

            // ---------------------------------------------------------------- 계단 (단 높이 0.2m)
            for (int i = 0; i < 8; i++)
            {
                float h = 0.2f * (i + 1);
                Color c = Color.Lerp(Stone, Color.black, 0.03f * (i % 2));
                AddBox(new Vector3(-12, h * 0.5f, -6 - 0.8f * i), new Vector3(4, h, 0.8f), c);
            }
            AddBox(new Vector3(-12, 0.8f, -14), new Vector3(4, 1.6f, 2.4f), Stone);
            AddTree(new Vector3(-12, 1.6f, -14.6f), 2, 0.6f, false);

            // ---------------------------------------------------------------- 게임 모드 포털
            for (int i = 0; i < ModePortals.Length; i++)
            {
                float ang = Mathf.Deg2Rad * (-60f + 30f * i);
                Vector3 center = new Vector3(Mathf.Sin(ang) * 19f, 0, Mathf.Cos(ang) * 19f);
                Color c = ModePortals[i].color;
                Vector3 side = new Vector3(Mathf.Cos(ang), 0, -Mathf.Sin(ang)) * 2.2f;
                Vector3 rot = new Vector3(0, ang * Mathf.Rad2Deg, 0);
                // 충돌용 기둥 (위치·크기는 Godot 판과 같음)
                AddBox(center + side + new Vector3(0, 1.75f, 0), new Vector3(0.5f, 3.5f, 0.5f), c, rot);
                AddBox(center - side + new Vector3(0, 1.75f, 0), new Vector3(0.5f, 3.5f, 0.5f), c, rot);
                BuildPortalVisual(center, ang, c);
                AddLabel(center + new Vector3(0, 5.6f, 0), ModePortals[i].name, 84, Color.Lerp(c, Color.white, 0.55f));
                TextMesh status = AddLabel(center + new Vector3(0, 4.85f, 0), "곧 열려요", 44, new Color(1, 1, 1, 0.9f));
                Portals.Add(new Portal { Name = ModePortals[i].name, Color = c, Mode = ModePortals[i].mode, Center = G(center), Radius = 2f, Status = status });
            }

            // ---------------------------------------------------------------- 나무 (줄기 충돌 위치 유지) & 벤치
            Vector3[] trees = { new Vector3(18, 0, 6), new Vector3(-19, 0, 2), new Vector3(5, 0, -21), new Vector3(-5, 0, -22), new Vector3(22, 0, -6) };
            int[] styles = { 0, 2, 1, 0, 2 };
            for (int i = 0; i < trees.Length; i++) AddTree(trees[i], styles[i], 1f, true);
            foreach (float angDeg in new[] { 45f, 135f, 225f, 315f })
            {
                float a = angDeg * Mathf.Deg2Rad;
                Vector3 bp = new Vector3(Mathf.Sin(a) * 9f, 0.25f, Mathf.Cos(a) * 9f);
                AddBox(bp, new Vector3(2.4f, 0.5f, 0.7f), Wood, new Vector3(0, angDeg, 0));
            }

            // ---------------------------------------------------------------- 시각 장식
            foreach (Vector3 p in new[] { new Vector3(-24, 0, -10), new Vector3(25, 0, 3), new Vector3(-10, 0, -24), new Vector3(14, 0, -22) })
            {
                AddTree(p, 1, 0.85f, false);
            }
            for (int i = 0; i < 6; i++)
            {
                float a = Mathf.PI * 2f * i / 6f + 0.4f;
                Vector3 p = new Vector3(Mathf.Sin(a) * 45f, -6f + (i % 3) * 4f, Mathf.Cos(a) * 45f);
                AddCone(p, 4f, 4f, 1.5f, Grass, 32);
                AddCone(p + new Vector3(0, -3.5f, 0), 3.9f, 0.8f, 5.5f, Rock, 24);
                AddTree(p + new Vector3(0.8f, 0.75f, -0.5f), i % 3, 0.75f, false);
            }
            for (int i = 0; i < 12; i++)
            {
                float a = Mathf.PI * 2f * i / 12f + 0.2f;
                float r = 62f + (i % 3) * 10f;
                AddCloud(new Vector3(Mathf.Sin(a) * r, 4f + (i % 4) * 4f, Mathf.Cos(a) * r), 1f + (i % 3) * 0.3f);
            }
        }

        void AddCloud(Vector3 p, float s)
        {
            Color white = new Color(1f, 1f, 1f);
            AddSphere(p, 2.2f * s, white, new Vector3(1.4f, 0.7f, 1f));
            AddSphere(p + new Vector3(2f * s, -0.3f * s, 0), 1.6f * s, white, new Vector3(1.3f, 0.7f, 1f));
            AddSphere(p + new Vector3(-2f * s, -0.4f * s, 0.4f * s), 1.5f * s, white, new Vector3(1.3f, 0.7f, 1f));
        }

        /// <summary>포털 모습: 받침 + 빛나는 원판 + 둥근 아치(구슬 고리)</summary>
        void BuildPortalVisual(Vector3 center, float ang, Color c)
        {
            if (Headless) return;
            var root = new GameObject("Portal").transform;
            root.SetParent(transform, false);
            root.localPosition = G(center);
            root.localRotation = GRot(new Vector3(0, ang * Mathf.Rad2Deg, 0));
            AddCone(new Vector3(0, 0.1f, 0), 2.6f, 2.8f, 0.25f, Stone, 40, root);
            AddCone(new Vector3(0, 0.25f, 0), 2.05f, 2.05f, 0.06f, Color.Lerp(c, Color.white, 0.25f), 40, root);
            for (int k = 0; k < 28; k++)
            {
                float t = Mathf.PI * 2f * k / 28f;
                AddSphere(new Vector3(Mathf.Cos(t) * 2.28f, 2.1f + Mathf.Sin(t) * 2.28f, 0f), 0.26f, c, default, root);
            }
            AddSphere(new Vector3(0f, 2.1f, 0f), 1.9f, new Color(c.r, c.g, c.b, 0.35f), new Vector3(1f, 1f, 0.05f), root);
        }

        /// <summary>서버가 열어 둔 게임은 "들어가기", 아니면 "곧 열려요"</summary>
        public override void ApplyModeState(System.Collections.Generic.Dictionary<string, object> state)
        {
            var extra = PartyWorld.Auth.MiniJson.Obj(state, "extra");
            var open = extra != null && extra.TryGetValue("open_modes", out object o) ? o as System.Collections.Generic.List<object> : null;
            foreach (Portal p in Portals)
            {
                if (p.Status == null) continue;
                p.Status.text = open != null && open.Contains(p.Mode) ? "서 있으면 들어가요" : "곧 열려요";
            }
        }
    }
}
