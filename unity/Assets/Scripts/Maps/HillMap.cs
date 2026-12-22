using System.Collections.Generic;
using PartyWorld.Auth;
using UnityEngine;

namespace PartyWorld.Maps
{
    /// <summary>언덕 차지하기: 낮은 단과 가운데 언덕이 있는 둥근 섬. 빛나는 원(Zone)이 다섯 자리를 옮겨 다닌다.</summary>
    public class HillMap : GameMap
    {
        public const float Radius = 14f, ZoneRadius = 3f;
        /// <summary>원이 놓이는 자리 (Unity 좌표, 바닥 높이). 0 = 가운데 언덕 위</summary>
        public static readonly Vector3[] Spots =
        {
            new Vector3(0f, 1f, 0f), new Vector3(8.5f, 0f, 0f), new Vector3(-8.5f, 0f, 0f), new Vector3(0f, 0f, 8.5f), new Vector3(0f, 0f, -8.5f),
        };
        static readonly Color Grass = new Color(0.56f, 0.88f, 0.6f), Glow = new Color(1f, 0.86f, 0.3f, 0.45f), Pink = new Color(1f, 0.62f, 0.76f);

        /// <summary>지금 원의 자리 번호 (-1 = 없음)</summary>
        public int Zone { get; private set; } = -1;
        Transform _glow;

        public override void Build()
        {
            MapId = "hill_island";
            DisplayName = "언덕 섬";
            KillHeight = -12f;
            SkyColor = new Color(0.52f, 0.8f, 1f);

            AddCylinder(new Vector3(0, -0.5f, 0), Radius, 1f, Grass, true, 64);
            // 언덕: 뛰어오를 수 있는 높이의 두 단
            AddCylinder(new Vector3(0, 0.25f, 0), 5.2f, 0.5f, new Color(0.72f, 0.93f, 0.66f), true, 40);
            AddCylinder(new Vector3(0, 0.75f, 0), 3.7f, 0.5f, new Color(1f, 0.93f, 0.75f), true, 40);
            AddPad("jump", new Vector3(8.5f, 0, 8.5f), new Vector3(0.9f, 0.2f, 0.9f), 13f);
            AddPad("jump", new Vector3(-8.5f, 0, -8.5f), new Vector3(0.9f, 0.2f, 0.9f), 13f);
            for (int i = 0; i < 8; i++)
            {
                float a = Mathf.PI * 2f * i / 8f + 0.4f;
                SpawnPoints.Add(G(Mathf.Sin(a) * 11f, 0.5f, Mathf.Cos(a) * 11f));
            }
            ItemSpawns.Add(G(8.5f, 1.2f, -8.5f));
            ItemSpawns.Add(G(-8.5f, 1.2f, 8.5f));
            if (Headless) return;
            AddCone(new Vector3(0, -2.6f, 0), Radius, Radius * 0.6f, 3.2f, new Color(0.76f, 0.6f, 0.5f), 48);
            for (int i = 0; i < 12; i++)
            {
                float a = Mathf.PI * 2f * i / 12f + 0.2f;
                AddSphere(new Vector3(Mathf.Sin(a) * (Radius - 0.7f), 0.2f, Mathf.Cos(a) * (Radius - 0.7f)), 0.45f, i % 2 == 0 ? Pink : new Color(1f, 0.95f, 0.8f));
            }
            _glow = new GameObject("Zone").transform;
            _glow.SetParent(transform, false);
            AddCone(new Vector3(0, 0.03f, 0), ZoneRadius, ZoneRadius, 0.04f, new Color(1f, 0.84f, 0.25f), 40, _glow);
            AddCone(new Vector3(0, 1.6f, 0), ZoneRadius, ZoneRadius, 3.2f, Glow, 40, _glow);
            _glow.gameObject.SetActive(false);
        }

        public void SetZone(int spot)
        {
            Zone = spot >= 0 && spot < Spots.Length ? spot : -1;
            if (_glow == null) return;
            _glow.gameObject.SetActive(Zone >= 0);
            if (Zone >= 0) _glow.localPosition = Spots[Zone];
        }

        public bool InZone(Vector3 p)
        {
            if (Zone < 0) return false;
            Vector3 c = Spots[Zone];
            return new Vector2(p.x - c.x, p.z - c.z).magnitude <= ZoneRadius && p.y > c.y - 0.6f && p.y < c.y + 3f;
        }

        public override void ApplyModeState(Dictionary<string, object> state)
        {
            Dictionary<string, object> extra = MiniJson.Obj(state, "extra");
            if (extra != null && extra.ContainsKey("hill")) SetZone((int)MiniJson.Long(extra, "hill", -1));
        }

        public override string HudLine(int tick) => Zone >= 0 ? "빛나는 원을 차지해요!" : null;

        public override Vector3? GetBotTarget(Vector3 pos, Dictionary<string, object> state, int myId)
        {
            if (Zone < 0) return null;
            float a = (((myId % 8) + 8) % 8) / 8f * Mathf.PI * 2f;
            return Spots[Zone] + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * 1.2f;
        }
    }
}
