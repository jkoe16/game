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
            StarsTick();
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

        // ---- 별 모으기: 광장에 사람이 있으면 4분마다 40초 동안 별이 뿌려진다. 많이 모은 사람이 다음 이벤트까지 왕관을 쓴다
        const int StarsFirst = 60 * 60, StarsEvery = 4 * 60 * 60, StarsLast = 40 * 60, StarCount = 12;
        const float StarReach = 1.5f;
        int _starsAt = -1, _starsEnd;
        readonly Dictionary<int, int> _stars = new Dictionary<int, int>();
        int _starKing;

        /// <summary>별 모으기가 열려 있는지</summary>
        public bool StarsOpen => _starsEnd > 0;
        public int StarKing => _starKing;

        void StarsTick()
        {
            if (Entries.Count == 0)
            {
                if (StarsOpen) CloseStars();
                _starsAt = -1;
                return;
            }
            if (_starsAt < 0) _starsAt = Tick + StarsFirst;
            if (!StarsOpen)
            {
                if (Tick >= _starsAt) OpenStars();
                return;
            }
            foreach (float[] it in Items)
            {
                var at = new Vector3(it[0], it[1], it[2]);
                foreach (Entry e in Entries.Values)
                {
                    if (Vector3.Distance(Server.GetPlayerPos(e.PeerId) + Vector3.up * 0.8f, at) > StarReach) continue;
                    _stars.TryGetValue(e.PeerId, out int n);
                    _stars[e.PeerId] = n + 1;
                    Place(it); // 주운 별은 곧바로 다른 자리에
                    Dirty = true;
                    break;
                }
            }
            if (Tick >= _starsEnd) CloseStars();
        }

        /// <summary>별 모으기를 연다 (시간이 되면 저절로)</summary>
        public void OpenStars()
        {
            _starsEnd = Tick + StarsLast;
            _stars.Clear();
            _starKing = 0;
            Items.Clear();
            for (int i = 0; i < StarCount; i++)
            {
                var it = new[] { 0f, 1f, 0f, 1f, 1f };
                Place(it);
                Items.Add(it);
            }
            Dirty = true;
            Announce("반짝 별 모으기! 40초 동안 별을 주워요");
        }

        /// <summary>케이크 무대와 포털 사이의 빈 바닥</summary>
        void Place(float[] it)
        {
            double a = Rng.NextDouble() * System.Math.PI * 2.0, r = 10.0 + Rng.NextDouble() * 7.0;
            it[0] = (float)(System.Math.Sin(a) * r);
            it[2] = (float)(System.Math.Cos(a) * r);
        }

        void CloseStars()
        {
            _starsEnd = 0;
            _starsAt = Tick + StarsEvery;
            Items.Clear();
            Dirty = true;
            int best = 0;
            foreach (var kv in _stars)
            {
                if (kv.Value <= best || !Entries.ContainsKey(kv.Key)) continue;
                best = kv.Value;
                _starKing = kv.Key;
            }
            if (_starKing != 0) Announce($"별 {best}개! 광장의 왕은 {Entries[_starKing].Nickname}");
        }

        Dictionary<string, object> LobbyExtra()
        {
            var x = new Dictionary<string, object>
            {
                { "open_modes", Routes.Keys.Cast<object>().ToList() },
                { "items", Items.Select(it => (object)it.Select(v => (object)(double)v).ToList()).ToList() },
            };
            if (_starKing != 0) x["leader"] = _starKing;
            if (StarsOpen)
            {
                x["stars_end"] = _starsEnd;
                x["stars"] = _stars.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value);
            }
            AddSocialState(x);
            return x;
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
            _stars.Remove(peerId);
            if (_starKing == peerId) _starKing = 0;
            _hold.Remove(peerId);
        }

        public override Dictionary<string, object> PublicState() => new Dictionary<string, object>
        {
            { "mode", "lobby" }, { "title", Title }, { "rules", Party ? "방장이 포털에 들어가면 모두 함께 그 게임으로 이동해요" : RulesText },
            { "phase", "lobby" }, { "phase_end_tick", 0 }, { "party", Party }, { "host", HostId },
            { "round_start_tick", 0 }, { "tick", Tick }, { "board", new List<object>() }, { "players", new Dictionary<string, object>() },
            { "results", new List<object>() },
            { "extra", LobbyExtra() },
        };
    }
}
