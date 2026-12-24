using System.Collections.Generic;
using UnityEngine;

namespace PartyWorld.Maps
{
    /// <summary>
    /// 메인 로비 "파티 쇼 광장": 하늘에 뜬 둥근 쇼 무대.
    ///  - 가운데: 올라갈 수 있는 3단 케이크 무대 (단 높이 1 · 0.6 · 0.6m, 점프로 오른다)
    ///  - 앞쪽: 큰 금색 아치의 "파티 쇼" 포털 (5라운드 탈락전)
    ///  - 둘레: 미니게임 포털 9개 (뒤쪽 반원), 막대사탕 나무, 벤치, 가장자리 쿠션 벽
    ///  - 장식: 꼬마전구, 둥실 떠 있는 풍선, 깃발, 관중석, 색종이 (그래픽이 있을 때만)
    /// 충돌(바닥·케이크·포털 기둥·나무 줄기·벤치·쿠션 벽)은 서버와 클라이언트가 같은 코드로 만든다.
    /// </summary>
    public class LobbyPlazaMap : GameMap
    {
        static readonly Color Floor = new Color(0.78f, 0.82f, 1f);
        static readonly Color FloorEdge = new Color(0.62f, 0.66f, 0.95f);
        static readonly Color Cream = new Color(1f, 0.95f, 0.86f);
        static readonly Color PathColor = new Color(1f, 0.88f, 0.62f);
        static readonly Color Rock = new Color(0.68f, 0.6f, 0.78f);
        static readonly Color Pink = new Color(1f, 0.58f, 0.74f);
        static readonly Color Gold = new Color(1f, 0.8f, 0.28f);
        static readonly Color Wood = new Color(0.95f, 0.62f, 0.5f);
        static readonly Color[] Candy =
        {
            new Color(1f, 0.55f, 0.7f), new Color(1f, 0.85f, 0.35f), new Color(0.5f, 0.88f, 0.62f), new Color(0.5f, 0.72f, 1f), new Color(0.78f, 0.6f, 1f),
        };

        public const float IslandRadius = 28f;
        const float PortalRing = 20f, ShowDistance = 14f;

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
            ("레이싱", new Color(1f, 0.7f, 0.25f), "racing"),
            ("협동 미션", new Color(0.3f, 0.85f, 0.72f), "coop"),
            ("보물 수집", new Color(1f, 0.52f, 0.82f), "party"),
            ("색깔 발판", new Color(0.95f, 0.45f, 0.75f), "color_floor"),
            ("기억 타일", new Color(0.48f, 0.58f, 1f), "memory_tiles"),
            ("리본 뺏기", new Color(1f, 0.42f, 0.55f), "ribbon_tag"),
            ("팀 공놀이", new Color(0.35f, 0.8f, 0.48f), "team_ball"),
            ("줄넘기 무대", new Color(0.72f, 0.45f, 0.95f), "jump_club"),
            ("언덕 차지하기", new Color(0.95f, 0.75f, 0.25f), "hill"),
            ("별똥별 피하기", new Color(0.4f, 0.5f, 0.95f), "meteor"),
            ("육각 타일", new Color(1f, 0.55f, 0.7f), "hex_fall"),
            ("폭탄 돌리기", new Color(0.5f, 0.45f, 0.7f), "bomb_tag"),
            ("함정 레이스", new Color(0.25f, 0.75f, 0.78f), "trap_race"),
        };

        /// <summary>쇼 포털: 앞쪽 가운데, 다른 포털보다 크다</summary>
        const string ShowName = "파티 쇼";
        const string ShowMode = "show_race";

        public readonly List<Portal> Portals = new List<Portal>();

        public override bool StaticFloor => true;

        /// <summary>미니게임 포털 각도 (도): 뒤쪽 반원 60°~300°에 고르게</summary>
        static float PortalAngle(int i) => 60f + 240f * i / (ModePortals.Length - 1);

        static Vector3 Dir(float deg) => new Vector3(Mathf.Sin(deg * Mathf.Deg2Rad), 0, Mathf.Cos(deg * Mathf.Deg2Rad));

        public override void Build()
        {
            MapId = "lobby_plaza";
            DisplayName = "파티 쇼 광장";
            KillHeight = -25f;
            SkyColor = new Color(0.55f, 0.66f, 1f);

            // ---------------------------------------------------------------- 섬 본체 (충돌)
            AddCylinder(new Vector3(0, -1, 0), IslandRadius, 2f, Floor, true, 96);
            AddCylinder(new Vector3(0, -4.5f, 0), IslandRadius - 3f, 5f, Rock, true, 48);
            AddCone(new Vector3(0, -1.55f, 0), IslandRadius + 0.35f, IslandRadius + 0.1f, 0.9f, FloorEdge, 96);
            AddCone(new Vector3(0, -12f, 0), 22f, 6f, 10f, Rock, 32);

            // 가장자리 쿠션 벽 (높이 0.7m: 막아 주지만 뛰어넘을 수도 있다)
            const int bumpers = 36;
            for (int i = 0; i < bumpers; i++)
            {
                float a = 360f * i / bumpers;
                Vector3 p = Dir(a) * (IslandRadius - 0.5f);
                AddBox(p + new Vector3(0, 0.35f, 0), new Vector3(Mathf.PI * 2f * (IslandRadius - 0.5f) / bumpers + 0.05f, 0.7f, 0.8f), i % 2 == 0 ? Pink : Cream, new Vector3(0, a, 0));
            }

            // ---------------------------------------------------------------- 바닥 무늬·길 (시각 전용)
            AddCone(new Vector3(0, 0.02f, 0), 9.2f, 9.2f, 0.04f, PathColor, 72);
            AddCone(new Vector3(0, 0.03f, 0), 7.8f, 7.8f, 0.05f, new Color(0.88f, 0.86f, 1f), 72);
            for (int i = 0; i < ModePortals.Length; i++)
            {
                float a = PortalAngle(i);
                AddBox(Dir(a) * 13.5f + new Vector3(0, 0.025f, 0), new Vector3(2.4f, 0.04f, 9f), PathColor, new Vector3(0, a, 0), false);
            }
            AddBox(new Vector3(0, 0.03f, 7.5f), new Vector3(3.6f, 0.04f, 7.5f), Gold, default, false);

            // ---------------------------------------------------------------- 가운데 3단 케이크 무대
            AddCylinder(new Vector3(0, 0.5f, 0), 3.2f, 1f, Cream);
            AddCylinder(new Vector3(0, 1.3f, 0), 2.1f, 0.6f, Pink);
            AddCylinder(new Vector3(0, 1.9f, 0), 1.1f, 0.6f, Cream);

            // ---------------------------------------------------------------- 스폰 지점: 케이크 둘레 링
            for (int i = 0; i < 12; i++)
            {
                float ang = Mathf.PI * 2f * i / 12f;
                SpawnPoints.Add(G(Mathf.Sin(ang) * 6f, 0.5f, Mathf.Cos(ang) * 6f));
            }

            // ---------------------------------------------------------------- 미니게임 포털
            for (int i = 0; i < ModePortals.Length; i++)
            {
                var info = ModePortals[i];
                float ang = PortalAngle(i);
                AddPortal(info.name, info.color, info.mode, Dir(ang) * PortalRing, ang, 1f);
            }
            // 쇼 포털 (크게)
            AddPortal(ShowName, Gold, ShowMode, Dir(0f) * ShowDistance, 0f, 1.45f);

            // ---------------------------------------------------------------- 막대사탕 나무 (줄기 충돌) & 벤치
            float[] lolli = { 30f, 330f, 165f, 195f };
            float[] lolliR = { 11f, 11f, 13f, 13f };
            for (int i = 0; i < lolli.Length; i++) AddLollipop(Dir(lolli[i]) * lolliR[i], Candy[i % Candy.Length]);
            foreach (float angDeg in new[] { 45f, 135f, 225f, 315f })
            {
                Vector3 bp = Dir(angDeg) * 9f + new Vector3(0, 0.25f, 0);
                AddBox(bp, new Vector3(2.4f, 0.5f, 0.7f), Wood, new Vector3(0, angDeg, 0));
            }

            BuildPlayground();
            Decorate();
            MergeStatic();
        }

        // ---------------------------------------------------------------- 놀이터: 기다리는 동안 노는 곳 (구름 계단 오르기, 트램펄린)

        const int CloudSteps = 15;
        const float CloudRing = 25.4f;
        /// <summary>구름 계단 꼭대기 (Unity 좌표, 윗면)</summary>
        public static readonly Vector3 CloudTop = G(CloudPos(CloudSteps));
        public const float CloudTopRadius = 2.4f;

        /// <summary>구름 i 의 윗면 가운데 (Godot). 트램펄린으로 첫 구름에 올라 포털 뒤쪽 둘레를 반 바퀴 돌며 올라간다</summary>
        public static Vector3 CloudPos(int i) => Dir(42f + 11.4f * i) * CloudRing + new Vector3(0, 3.6f + 0.75f * i, 0);

        void BuildPlayground()
        {
            AddPad("jump", Dir(30f) * CloudRing, new Vector3(1.1f, 0.2f, 1.1f), 17f);
            for (int i = 0; i <= CloudSteps; i++)
            {
                bool top = i == CloudSteps;
                float r = top ? CloudTopRadius : 1.6f;
                Vector3 p = CloudPos(i);
                AddCylinder(p + new Vector3(0, -0.25f, 0), r, 0.5f, top ? Gold : i % 2 == 0 ? Cream : new Color(0.84f, 0.9f, 1f), true, 24);
                if (Headless) continue;
                for (int k = 0; k < 6; k++)
                {
                    float a = Mathf.PI * 2f * k / 6f + i;
                    NoShadow(AddSphere(p + new Vector3(Mathf.Sin(a) * r * 0.8f, -0.45f, Mathf.Cos(a) * r * 0.8f), 0.75f, Color.white, new Vector3(1.1f, 0.6f, 1.1f))); // 그림자는 발판이 만든다
                }
            }
            AddLabel(CloudPos(CloudSteps) + new Vector3(0, 3f, 0), "구름 꼭대기!", 90, Gold);
            AddLabel(Dir(30f) * CloudRing + new Vector3(0, 2.4f, 0), "구름 계단 오르기", 56, Cream);
            // 둘레 트램펄린
            foreach (float a in new[] { 100f, 150f, 210f, 260f }) AddPad("jump", Dir(a) * 25.2f, new Vector3(0.9f, 0.2f, 0.9f), 16f);
            if (Headless) return;
            // 둘레 젤리 언덕
            for (int i = 0; i < 24; i++)
            {
                float a = i * 15f + 6f;
                if (Mathf.Abs(Mathf.DeltaAngle(a, 0f)) < 14f) continue;
                Vector3 p = Dir(a) * (IslandRadius - 1.6f);
                float s = 0.45f + i % 3 * 0.15f;
                AddCone(p + new Vector3(0, s * 0.8f, 0), s * 0.55f, s, s * 1.6f, Candy[i % Candy.Length], 18);
                AddSphere(p + new Vector3(0, s * 1.6f, 0), s * 0.55f, Candy[i % Candy.Length]);
            }
        }

        /// <summary>포털: 충돌 기둥 2개 + 모습 + 이름·상태 글자. size 1 = 보통 (쇼는 1.45)</summary>
        void AddPortal(string name, Color c, string mode, Vector3 center, float angDeg, float size)
        {
            float ang = angDeg * Mathf.Deg2Rad;
            Vector3 side = new Vector3(Mathf.Cos(ang), 0, -Mathf.Sin(ang)) * 2.2f * size;
            Vector3 rot = new Vector3(0, angDeg, 0);
            float h = 3.5f * size;
            AddBox(center + side + new Vector3(0, h * 0.5f, 0), new Vector3(0.5f * size, h, 0.5f * size), c, rot);
            AddBox(center - side + new Vector3(0, h * 0.5f, 0), new Vector3(0.5f * size, h, 0.5f * size), c, rot);
            BuildPortalVisual(center, ang, c, size, mode == ShowMode);
            AddLabel(center + new Vector3(0, 5.6f * size, 0), name, size > 1f ? 120 : 84, Color.Lerp(c, Color.white, 0.55f));
            TextMesh status = AddLabel(center + new Vector3(0, 5.6f * size - 0.75f, 0), "곧 열려요", 44, new Color(1, 1, 1, 0.9f));
            if (mode == ShowMode) AddLabel(center + new Vector3(0, 5.6f * size + 1.1f, 0), "5라운드 · 판마다 다른 게임 · 마지막 한 명이 우승", 40, Cream);
            Portals.Add(new Portal { Name = name, Color = c, Mode = mode, Center = G(center), Radius = 2f * size, Status = status });
        }

        /// <summary>막대사탕 나무: 줄기 충돌(원기둥) + 둥근 사탕</summary>
        void AddLollipop(Vector3 pos, Color c)
        {
            var root = new GameObject("LollipopStick");
            root.transform.SetParent(transform, false);
            root.transform.localPosition = G(pos + new Vector3(0, 1.6f, 0));
            var mc = root.AddComponent<MeshCollider>();
            mc.sharedMesh = CylinderMesh(0.25f, 0.25f, 3.2f, 12);
            mc.convex = true;
            if (Headless) return;
            AddCone(pos + new Vector3(0, 1.6f, 0), 0.16f, 0.16f, 3.2f, Color.white, 10);
            Transform candy = new GameObject("Candy").transform;
            candy.SetParent(transform, false);
            candy.localPosition = G(pos + new Vector3(0, 4f, 0));
            AddSphere(Vector3.zero, 1.25f, c, new Vector3(1f, 1f, 0.45f), candy);
            AddSphere(Vector3.zero, 0.85f, Color.white, new Vector3(1.02f, 1.02f, 0.5f), candy);
            AddSphere(Vector3.zero, 0.5f, c, new Vector3(1.04f, 1.04f, 0.55f), candy);
            candy.gameObject.AddComponent<Spin>().Speed = 25f;
        }

        // ---------------------------------------------------------------- 장식 (그래픽이 있을 때만)

        void Decorate()
        {
            if (Headless) return;

            // 케이크 장식: 크림 방울, 꼭대기의 도는 별
            for (int t = 0; t < 3; t++)
            {
                float r = new[] { 3.2f, 2.1f, 1.1f }[t], y = new[] { 1f, 1.6f, 2.2f }[t];
                int n = new[] { 22, 15, 9 }[t];
                for (int k = 0; k < n; k++)
                {
                    float a = Mathf.PI * 2f * k / n;
                    AddSphere(new Vector3(Mathf.Sin(a) * r, y, Mathf.Cos(a) * r), 0.22f, t == 1 ? Cream : Candy[k % Candy.Length]);
                }
            }
            Transform star = new GameObject("TopStar").transform;
            star.SetParent(transform, false);
            star.localPosition = G(0, 3.6f, 0);
            for (int k = 0; k < 5; k++)
            {
                float a = Mathf.PI * 2f * k / 5f;
                AddSphere(new Vector3(Mathf.Sin(a) * 0.45f, Mathf.Cos(a) * 0.45f, 0), 0.32f, Gold, new Vector3(1f, 1f, 0.5f), star);
            }
            AddSphere(Vector3.zero, 0.42f, new Color(1f, 0.9f, 0.45f), new Vector3(1f, 1f, 0.6f), star);
            star.gameObject.AddComponent<Spin>().Speed = 60f;
            star.gameObject.AddComponent<Bob>().Height = 0.15f;

            // 쿠션 벽 위 깃발
            for (int i = 0; i < 12; i++) AddFlag(Dir(i * 30f + 15f) * (IslandRadius - 0.5f) + new Vector3(0, 0.7f, 0), Candy[i % Candy.Length], 2.4f);

            // 풍선: 섬 둘레에 둥실
            for (int i = 0; i < 14; i++)
            {
                float a = i * 360f / 14f + 7f;
                Vector3 p = Dir(a) * (IslandRadius + 3f + (i % 3) * 2f) + new Vector3(0, 3f + (i % 4) * 1.6f, 0);
                Transform b = new GameObject("Balloon").transform;
                b.SetParent(transform, false);
                b.localPosition = G(p);
                AddSphere(Vector3.zero, 0.9f, Candy[i % Candy.Length], new Vector3(1f, 1.2f, 1f), b);
                AddSphere(new Vector3(-0.3f, 0.4f, 0.55f), 0.18f, Color.white, default, b);
                var str = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(str.GetComponent<Collider>());
                str.transform.SetParent(b, false);
                str.transform.localPosition = new Vector3(0, -2f, 0);
                str.transform.localScale = new Vector3(0.04f, 2.4f, 0.04f);
                str.GetComponent<Renderer>().sharedMaterial = Mat(Color.white);
                Bob bob = b.gameObject.AddComponent<Bob>();
                bob.Height = 0.5f;
                bob.Phase = i * 0.7f;
            }

            // 관중석: 섬 뒤편 하늘에 떠 있는 계단식 관중석과 동글동글 관중
            foreach (float a in new[] { 150f, 210f })
            {
                Vector3 c = Dir(a) * 38f;
                for (int row = 0; row < 3; row++)
                {
                    Vector3 rp = c + Dir(a) * row * 1.6f + new Vector3(0, row * 1.2f, 0);
                    AddBox(rp, new Vector3(12f, 1f, 1.6f), row % 2 == 0 ? Cream : new Color(0.85f, 0.82f, 1f), new Vector3(0, a, 0), false);
                    Vector3 across = new Vector3(Mathf.Cos(a * Mathf.Deg2Rad), 0, -Mathf.Sin(a * Mathf.Deg2Rad));
                    for (int k = 0; k < 7; k++)
                    {
                        Vector3 fan = rp + across * (-5f + k * 1.65f) + new Vector3(0, 1.1f, 0);
                        Transform f = new GameObject("Fan").transform;
                        f.SetParent(transform, false);
                        f.localPosition = G(fan);
                        AddSphere(Vector3.zero, 0.5f, Color.HSVToRGB((k * 0.17f + row * 0.31f + a * 0.01f) % 1f, 0.45f, 1f), new Vector3(1f, 1.25f, 1f), f);
                        Bob fb = f.gameObject.AddComponent<Bob>();
                        fb.Height = 0.25f;
                        fb.Speed = 5f;
                        fb.Phase = k + row * 2f;
                    }
                }
                AddCone(c + new Vector3(0, -2.5f, 0), 6f, 2f, 4f, Rock, 24);
            }

            // 떠 있는 작은 섬과 구름
            for (int i = 0; i < 6; i++)
            {
                float a = Mathf.PI * 2f * i / 6f + 0.4f;
                Vector3 p = new Vector3(Mathf.Sin(a) * 52f, -6f + (i % 3) * 4f, Mathf.Cos(a) * 52f);
                AddCone(p, 4f, 4f, 1.5f, Floor, 32);
                AddCone(p + new Vector3(0, -3.5f, 0), 3.9f, 0.8f, 5.5f, Rock, 24);
                AddLollipopDeco(p + new Vector3(0.8f, 0.75f, -0.5f), Candy[i % Candy.Length]);
            }
            for (int i = 0; i < 12; i++)
            {
                float a = Mathf.PI * 2f * i / 12f + 0.2f;
                float r = 64f + (i % 3) * 10f;
                AddCloud(new Vector3(Mathf.Sin(a) * r, 4f + (i % 4) * 4f, Mathf.Cos(a) * r), 1f + (i % 3) * 0.3f);
            }

            BuildConfetti();
        }

        void AddLollipopDeco(Vector3 pos, Color c)
        {
            AddCone(pos + new Vector3(0, 1.2f, 0), 0.12f, 0.12f, 2.4f, Color.white, 8);
            AddSphere(pos + new Vector3(0, 2.9f, 0), 0.9f, c, new Vector3(1f, 1f, 0.45f));
        }

        void AddCloud(Vector3 p, float s)
        {
            Color white = new Color(1f, 1f, 1f);
            NoShadow(AddSphere(p, 2.2f * s, white, new Vector3(1.4f, 0.7f, 1f)));
            NoShadow(AddSphere(p + new Vector3(2f * s, -0.3f * s, 0), 1.6f * s, white, new Vector3(1.3f, 0.7f, 1f)));
            NoShadow(AddSphere(p + new Vector3(-2f * s, -0.4f * s, 0.4f * s), 1.5f * s, white, new Vector3(1.3f, 0.7f, 1f)));
        }

        /// <summary>그림자가 땅에 닿지 않는 장식: 그림자 지도에 그리지 않는다</summary>
        static void NoShadow(GameObject go) => go.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        /// <summary>포털 모습: 받침 + 빛나는 원판 + 둥근 아치(구슬 고리). 쇼 포털은 꼬마전구 아치·별·조명 기둥</summary>
        void BuildPortalVisual(Vector3 center, float ang, Color c, float size, bool show)
        {
            if (Headless) return;
            var root = new GameObject("Portal").transform;
            root.SetParent(transform, false);
            root.localPosition = G(center);
            root.localRotation = GRot(new Vector3(0, ang * Mathf.Rad2Deg, 0));
            root.localScale = Vector3.one * size;
            AddCone(new Vector3(0, 0.1f, 0), 2.6f, 2.8f, 0.25f, Cream, 40, root);
            AddCone(new Vector3(0, 0.25f, 0), 2.05f, 2.05f, 0.06f, Color.Lerp(c, Color.white, 0.25f), 40, root);
            int beads = show ? 36 : 28;
            for (int k = 0; k < beads; k++)
            {
                float t = Mathf.PI * 2f * k / beads;
                Color bead = show ? (k % 2 == 0 ? new Color(1f, 0.97f, 0.7f) : c) : c;
                AddSphere(new Vector3(Mathf.Cos(t) * 2.28f, 2.1f + Mathf.Sin(t) * 2.28f, 0f), show ? 0.2f : 0.26f, bead, default, root);
            }
            AddSphere(new Vector3(0f, 2.1f, 0f), 1.9f, new Color(c.r, c.g, c.b, 0.35f), new Vector3(1f, 1f, 0.05f), root);
            if (!show) return;
            // 쇼 포털: 줄무늬 기둥, 꼭대기 별, 양옆 조명 빛기둥
            foreach (float sx in new[] { -1f, 1f })
            {
                for (int k = 0; k < 4; k++) AddCone(new Vector3(sx * 2.2f, 0.45f + k * 0.85f, 0), 0.3f, 0.3f, 0.3f, k % 2 == 0 ? Pink : Color.white, 16, root);
                AddCone(new Vector3(sx * 3.4f, 4f, 0.6f), 0.25f, 1.6f, 8f, new Color(1f, 0.95f, 0.7f, 0.18f), 20, root);
            }
            Transform star = new GameObject("ShowStar").transform;
            star.SetParent(root, false);
            star.localPosition = new Vector3(0, 4.9f, 0);
            for (int k = 0; k < 5; k++)
            {
                float a = Mathf.PI * 2f * k / 5f;
                AddSphere(new Vector3(Mathf.Sin(a) * 0.4f, Mathf.Cos(a) * 0.4f, 0), 0.28f, Gold, new Vector3(1f, 1f, 0.5f), star);
            }
            star.gameObject.AddComponent<Spin>().Speed = 45f;
        }

        void BuildConfetti()
        {
            var go = new GameObject("Confetti");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0, 14f, 0);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.startLifetime = 9f;
            main.startSpeed = 0.4f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.22f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = 0.05f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 260;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Candy[0], 0f), new GradientColorKey(Candy[1], 0.33f), new GradientColorKey(Candy[2], 0.66f), new GradientColorKey(Candy[3], 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
            main.startColor = new ParticleSystem.MinMaxGradient(grad) { mode = ParticleSystemGradientMode.RandomColor };
            var em = ps.emission;
            em.rateOverTime = 26f;
            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Circle;
            sh.radius = IslandRadius - 4f;
            sh.rotation = new Vector3(90f, 0f, 0f);
            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-3f, 3f);
            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.6f;
            noise.frequency = 0.3f;
            go.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat(Color.white);
            ps.Play();
        }

        /// <summary>서버가 열어 둔 게임은 "들어가기", 아니면 "곧 열려요"</summary>
        public override void ApplyModeState(Dictionary<string, object> state)
        {
            var extra = PartyWorld.Auth.MiniJson.Obj(state, "extra");
            var open = extra != null && extra.TryGetValue("open_modes", out object o) ? o as List<object> : null;
            foreach (Portal p in Portals)
            {
                if (p.Status == null) continue;
                p.Status.text = open != null && open.Contains(p.Mode) ? "서 있으면 들어가요" : "곧 열려요";
            }
        }
    }

    /// <summary>장식: 제자리에서 Y축으로 돈다 (그리기 전용)</summary>
    public class Spin : MonoBehaviour
    {
        public float Speed = 30f;
        void Update() => transform.Rotate(0f, Speed * Time.deltaTime, 0f, Space.World);
    }

    /// <summary>장식: 위아래로 둥실 (그리기 전용)</summary>
    public class Bob : MonoBehaviour
    {
        public float Height = 0.3f, Speed = 1.6f, Phase;
        Vector3 _base;
        bool _init;

        void Update()
        {
            if (!_init)
            {
                _base = transform.localPosition;
                _init = true;
            }
            transform.localPosition = _base + Vector3.up * Mathf.Sin(Time.time * Speed + Phase) * Height;
        }
    }
}
