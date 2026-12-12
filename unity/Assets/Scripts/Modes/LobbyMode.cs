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
        public override string Title => "하늘 위의 광장";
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

        public override void ServerTick(int t)
        {
            Tick = t;
            var portals = ((LobbyPlazaMap)Map).Portals;
            foreach (Entry e in Entries.Values.ToList())
            {
                Vector3 pos = Server.GetPlayerPos(e.PeerId);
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
                        if (Routes.TryGetValue(inside, out string route)) Server.TransferPlayer(e.PeerId, route, inside);
                        else Server.NotifyPlayer(e.PeerId, "아직 열리지 않은 게임이에요");
                    }
                }
                _hold[e.PeerId] = h;
            }
        }

        public override void OnPlayerLeft(int peerId)
        {
            base.OnPlayerLeft(peerId);
            _hold.Remove(peerId);
        }

        public override Dictionary<string, object> PublicState() => new Dictionary<string, object>
        {
            { "mode", "lobby" }, { "title", Title }, { "rules", RulesText }, { "phase", "lobby" }, { "phase_end_tick", 0 },
            { "round_start_tick", 0 }, { "tick", Tick }, { "board", new List<object>() }, { "players", new Dictionary<string, object>() },
            { "results", new List<object>() },
            { "extra", new Dictionary<string, object> { { "open_modes", Routes.Keys.Cast<object>().ToList() } } },
        };
    }
}
