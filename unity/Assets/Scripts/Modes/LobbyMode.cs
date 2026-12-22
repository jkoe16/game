using System.Collections.Generic;
using System.Linq;
using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 로비: 라운드 없음. 게임 포털 위에 1.5초 서 있으면 그 게임 서버로 이동(transfer).
    /// Routes: {"obstacle_race": ":7781", ...} (실행 인자 --routes, 나중에 매치메이커가 대신함)
    /// </summary>
    public class LobbyMode : GameMode
    {
        const int HoldTicks = 90;

        public Dictionary<string, string> Routes = new Dictionary<string, string>();
        readonly Dictionary<int, (string mode, int ticks)> _hold = new Dictionary<int, (string, int)>();

        public override string ModeId => "lobby";
        public override string Title => "파티 쇼 광장";
        public override bool AllowShove => false;
        public override string RulesText => "포털 위에 서 있으면 게임에 입장해요";
        public override bool IsLobby => true;

        public override Vector3 OnPlayerJoined(int peerId, string nickname)
        {
            Entries[peerId] = new Entry { PeerId = peerId, Nickname = nickname, Status = "lobby" };
            Dirty = true;
            return Map.GetSpawnPoint(Entries.Count - 1);
        }

        public override bool IsFrozen(int peerId) => false;
        public override bool IsOut(int peerId) => false;

        readonly List<Entry> _scan = new List<Entry>();

        public override void ServerTick(int t)
        {
            Tick = t;
            var portals = ((LobbyPlazaMap)Map).Portals;
            _scan.Clear();
            _scan.AddRange(Entries.Values); // 매 틱 새 목록을 만들지 않는다
            foreach (Entry e in _scan)
            {
                Vector3 pos = Server.GetPlayerPos(e.PeerId);
                Climb(e, pos);
                string inside = "";
                foreach (LobbyPlazaMap.Portal p in portals)
                {
                    if (new Vector2(pos.x - p.Center.x, pos.z - p.Center.z).magnitude <= p.Radius && pos.y < 1.5f)
                    {
                        inside = p.Mode;
                        break;
                    }
                }
                (string mode, int ticks) h = _hold.TryGetValue(e.PeerId, out var cur) ? cur : ("", 0);
                if (inside == "" || inside != h.mode) h = (inside, 0);
                else
                {
                    h.ticks++;
                    if (h.ticks == HoldTicks)
                    {
                        string target = inside;
                        if (inside == ShowPlan.First.Id)
                        {
                            string pick = ShowPlan.FirstAt(System.DateTimeOffset.UtcNow.ToUnixTimeSeconds()).Id;
                            if (Routes.ContainsKey(pick)) target = pick;
                        }
                        if (!Routes.TryGetValue(target, out string route)) Server.NotifyPlayer(e.PeerId, "아직 열리지 않은 게임이에요");
                        else if (!Party) Server.TransferPlayer(e.PeerId, route, target);
                        else if (e.PeerId == HostId)
                        {
                            // 친구 방: 방장이 고른 게임으로 모두 함께 이동
                            Server.TransferAll(route, target);
                            _hold[e.PeerId] = h; // 다음 틱에 또 보내지 않게 (HoldTicks를 지난 상태로 남긴다)
                            break;
                        }
                        else Server.NotifyPlayer(e.PeerId, "!방장이 게임을 고르면 모두 함께 이동해요");
                    }
                }
                _hold[e.PeerId] = h;
            }
        }

        readonly Dictionary<int, int> _climbed = new Dictionary<int, int>();

        /// <summary>구름 계단 꼭대기에 오르면 모두에게 알린다 (한 사람이 1분에 한 번)</summary>
        void Climb(Entry e, Vector3 pos)
        {
            Vector3 d = pos - LobbyPlazaMap.CloudTop;
            if (d.y < -0.2f || d.y > 0.5f || new Vector2(d.x, d.z).magnitude > LobbyPlazaMap.CloudTopRadius) return;
            if (_climbed.TryGetValue(e.PeerId, out int at) && Tick - at < 3600) return;
            _climbed[e.PeerId] = Tick;
            Announce($"{e.Nickname}, 구름 꼭대기 정복!");
        }

        public override void OnPlayerLeft(int peerId)
        {
            base.OnPlayerLeft(peerId);
            _climbed.Remove(peerId);
            _hold.Remove(peerId);
        }

        public override Dictionary<string, object> PublicState() => new Dictionary<string, object>
        {
            { "mode", "lobby" }, { "title", Title }, { "rules", Party ? "방장이 포털에 들어가면 모두 함께 그 게임으로 이동해요" : RulesText },
            { "phase", "lobby" }, { "phase_end_tick", 0 }, { "party", Party }, { "host", HostId },
            { "round_start_tick", 0 }, { "tick", Tick }, { "board", new List<object>() }, { "players", new Dictionary<string, object>() },
            { "results", new List<object>() },
            { "extra", new Dictionary<string, object> { { "open_modes", Routes.Keys.Cast<object>().ToList() } } },
        };
    }
}
