using System.Collections.Generic;
using PartyWorld.Auth;
using UnityEngine;

namespace PartyWorld.Maps
{
    /// <summary>
    /// 협동 미션 "하늘 신전" (Godot coop_rooms.gd 이식, 충돌 배치 동일): 방 3개 + 목표 방이 +Z(Godot)로 이어지고 문이 막는다.
    /// 각 방에 발판 4개. 모드가 고른 발판(주황)을 모두 동시에 밟으면 다음 문이 열린다.
    /// </summary>
    public class CoopRoomsMap : GameMap
    {
        public const float PlateRadius = 1.2f;
        const float RoomLen = 20f;
        static readonly Color PlateOff = new Color(0.62f, 0.6f, 0.62f);
        static readonly Color PlateActive = new Color(1f, 0.5f, 0.15f);
        static readonly Color PlateOn = new Color(0.45f, 0.95f, 0.5f);

        /// <summary>[단계] → 발판 위치 (Unity 좌표)</summary>
        public readonly List<Vector3[]> StagePlates = new List<Vector3[]>();
        readonly List<Renderer[]> _plateRends = new List<Renderer[]>();

        /// <summary>코스가 Godot +z 로 나아간다 = Unity -z</summary>
        public override float? StartYaw => 180f;

        public override void Build()
        {
            MapId = "coop_rooms";
            DisplayName = "협동 미션: 하늘 신전";
            KillHeight = -10f;
            SkyColor = new Color(0.45f, 0.7f, 0.9f);
            float floorLen = RoomLen * 4f;
            AddBox(new Vector3(0, -0.5f, floorLen * 0.5f - 10f), new Vector3(16, 1, floorLen), new Color(0.9f, 0.85f, 0.7f));
            foreach (float side in new[] { -1f, 1f })
            {
                AddBox(new Vector3(8.5f * side, 2, floorLen * 0.5f - 10f), new Vector3(1, 4, floorLen), new Color(0.9f, 0.8f, 0.65f));
            }
            AddBox(new Vector3(0, 2, -10.5f), new Vector3(18, 4, 1), new Color(0.9f, 0.8f, 0.65f));

            for (int s = 0; s < 3; s++)
            {
                float cz = s * RoomLen;
                var godot = new[] { new Vector3(-4, 0, cz - 3), new Vector3(4, 0, cz - 3), new Vector3(-4, 0, cz + 4), new Vector3(4, 0, cz + 4) };
                var plates = new Vector3[4];
                var rends = new Renderer[4];
                for (int k = 0; k < 4; k++)
                {
                    plates[k] = G(godot[k]);
                    if (!Headless)
                    {
                        GameObject go = AddCylinder(godot[k] + new Vector3(0, 0.04f, 0), PlateRadius, 0.08f, PlateOff, false, 32);
                        rends[k] = go.GetComponentInChildren<Renderer>();
                    }
                }
                StagePlates.Add(plates);
                _plateRends.Add(rends);
                AddGate(new Vector3(0, 2, cz + 9.5f), new Vector3(16, 4, 1));
                AddLabel(new Vector3(0, 5.2f, cz + 9.5f), $"{s + 1}번 문", 64, Color.white);
            }
            AddLabel(new Vector3(0, 3, 3 * RoomLen), "목표 도착!", 96, new Color(1, 0.95f, 0.5f));

            for (int i = 0; i < 8; i++) SpawnPoints.Add(G(-5.25f + i * 1.5f, 0.5f, -7f));
            // 2번 방은 낮은 회전 막대, 3번 방은 반대로 도는 막대 (발판 위에서 점프하며 버티기)
            AddSweeper(new Vector3(0, 0, RoomLen + 0.5f), 6.2f, 0.5f, 55f, 0f, 0f, 2, 0.4f, new Color(1.0f, 0.55f, 0.4f));
            AddSweeper(new Vector3(0, 0, 2 * RoomLen + 0.5f), 6.2f, 0.5f, -70f, 45f, 0f, 2, 0.4f, new Color(0.55f, 0.6f, 1.0f));
            ItemSpawns.Add(G(0, 1.2f, RoomLen - 8f));
            ItemSpawns.Add(G(0, 1.2f, 2 * RoomLen - 8f));
            Decorate();
        }

        void Decorate()
        {
            if (Headless) return;
            Color[] rug = { new Color(0.75f, 0.85f, 1.0f), new Color(1.0f, 0.82f, 0.88f), new Color(0.82f, 0.95f, 0.78f), new Color(1.0f, 0.92f, 0.65f) };
            for (int s = 0; s < 4; s++)
            {
                float cz = s * RoomLen;
                AddBox(new Vector3(0, 0.015f, cz + 0.5f), new Vector3(13f, 0.03f, 15f), rug[s], default, false);
                AddBox(new Vector3(0, 0.02f, cz + 0.5f), new Vector3(11.8f, 0.035f, 13.8f), Color.Lerp(rug[s], Color.white, 0.35f), default, false);
                foreach (float sx in new[] { -1f, 1f })
                {
                    foreach (float pz in new[] { cz - 7f, cz + 7f })
                    {
                        AddCone(new Vector3(6.9f * sx, 0.3f, pz), 0.42f, 0.32f, 0.6f, new Color(0.9f, 0.6f, 0.45f), 12);
                        AddSphere(new Vector3(6.9f * sx, 0.8f, pz), 0.55f, new Color(0.45f, 0.78f, 0.45f));
                    }
                    AddSphere(new Vector3(7.62f * sx, 3.0f, cz), 0.22f, new Color(1.0f, 0.65f, 0.3f), new Vector3(1, 1.5f, 1));
                    foreach (float pz in new[] { cz - 9.5f, cz + 9.5f })
                    {
                        AddCone(new Vector3(7.6f * sx, 2.0f, pz), 0.42f, 0.48f, 4f, new Color(0.95f, 0.88f, 0.75f), 14);
                    }
                }
            }
            float gz = 3 * RoomLen;
            AddCone(new Vector3(0, 0.3f, gz + 5f), 1.3f, 1.5f, 0.6f, new Color(0.95f, 0.9f, 0.85f), 24);
            AddSphere(new Vector3(0, 1.4f, gz + 5f), 0.7f, new Color(1.0f, 0.85f, 0.3f));
        }

        Vector3 RoomCenter(int stage) => G(0f, 0f, stage * RoomLen - 0.5f);

        public bool InRoom(int stage, Vector3 p) => Mathf.Abs(p.z - RoomCenter(stage).z) < 9.6f;

        /// <summary>벽과 문 안쪽으로 (바닥 높이)</summary>
        public Vector3 ClampToRoom(int stage, Vector3 p, float radius)
        {
            Vector3 c = RoomCenter(stage);
            return new Vector3(Mathf.Clamp(p.x, radius - 7.9f, 7.9f - radius), 0f, Mathf.Clamp(p.z, c.z - 9.3f + radius, c.z + 9.3f - radius));
        }

        /// <summary>젤리가 솟아나는 자리: 양옆 벽과 문 앞 모서리</summary>
        public Vector3[] JellyHoles(int stage)
        {
            float cz = stage * RoomLen;
            return new[] { G(-6.3f, 0f, cz), G(6.3f, 0f, cz), G(-5f, 0f, cz + 7.6f), G(5f, 0f, cz + 7.6f) };
        }

        public Vector3 StageStart(int stage) => G(0, 0.5f, Mathf.Clamp(stage, 0, 3) * RoomLen - 6f);

        public override void ApplyModeState(Dictionary<string, object> state)
        {
            Dictionary<string, object> extra = MiniJson.Obj(state, "extra");
            var opened = extra != null && extra.TryGetValue("opened", out object o) ? o as List<object> : null;
            for (int i = 0; i < GateCount; i++) SetGateOpen(i, opened != null && opened.Exists(v => System.Convert.ToInt32(v) == i));
            if (Headless) return;
            int stage = (int)MiniJson.Long(extra, "stage");
            var occ = extra != null && extra.TryGetValue("occupied", out object oc) ? oc as List<object> : null;
            List<int> active = Active(extra);
            for (int s = 0; s < _plateRends.Count; s++)
            {
                for (int k = 0; k < _plateRends[s].Length; k++)
                {
                    bool on = s < stage || (s == stage && occ != null && k < occ.Count && occ[k] is bool b && b);
                    if (_plateRends[s][k] != null) _plateRends[s][k].sharedMaterial = Mat(on ? PlateOn : s == stage && active.Contains(k) ? PlateActive : PlateOff);
                }
            }
        }

        static List<int> Active(Dictionary<string, object> extra)
        {
            var r = new List<int>();
            if (extra != null && extra.TryGetValue("active", out object o) && o is List<object> l)
            {
                foreach (object v in l) r.Add(System.Convert.ToInt32(v));
            }
            return r;
        }

        public override Vector3? GetBotTarget(Vector3 pos, Dictionary<string, object> state, int myId)
        {
            Dictionary<string, object> extra = MiniJson.Obj(state, "extra");
            int stage = (int)MiniJson.Long(extra, "stage");
            if (stage >= StagePlates.Count) return G(0, 0, 3 * RoomLen);
            // 봇마다 다른 발판: 참가자 id를 정렬한 순번으로 배정
            var ids = new List<int>();
            Dictionary<string, object> players = MiniJson.Obj(state, "players");
            if (players != null)
            {
                foreach (string k in players.Keys)
                {
                    if (int.TryParse(k, out int id)) ids.Add(id);
                }
            }
            ids.Sort();
            int idx = Mathf.Max(ids.IndexOf(myId), 0);
            Vector3[] plates = StagePlates[stage];
            List<int> active = Active(extra);
            return plates[active.Count > 0 ? active[idx % active.Count] : idx % plates.Length];
        }

        /// <summary>손이 닿는 가장 가까운 젤리 (상태 모양은 CoopMode.JellyState)</summary>
        public override Vector3? GetBotShoveTarget(Vector3 pos, Dictionary<string, object> state, int tick)
        {
            Dictionary<string, object> extra = MiniJson.Obj(state, "extra");
            if (extra == null || !extra.TryGetValue("jellies", out object o) || !(o is List<object> rows)) return null;
            Vector3? best = null;
            float bestDist = float.PositiveInfinity;
            foreach (object row in rows)
            {
                if (!(row is List<object> a) || a.Count < 10) continue;
                float F(int i) => System.Convert.ToSingle(a[i]);
                if (F(8) > 0.5f) continue; // 이미 날아가는 중
                float u = F(7) > F(6) ? Mathf.Clamp01((tick - F(6)) / (F(7) - F(6))) : 1f;
                var at = new Vector3(Mathf.Lerp(F(2), F(4), u), 0f, Mathf.Lerp(F(3), F(5), u));
                float d = new Vector2(at.x - pos.x, at.z - pos.z).magnitude;
                if (d > (F(1) > 0.5f ? 2.9f : 2.5f) || d >= bestDist) continue;
                bestDist = d;
                best = at;
            }
            return best;
        }
    }
}
