using System.Collections.Generic;
using System.Linq;
using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 리본 뺏기 (술래잡기 유형): 판이 시작되면 절반쯤이 머리 위에 리본을 단다. 리본이 없는 사람이 리본 단 사람을 밀치면(E) 리본을 뺏는다.
    /// 시간이 끝날 때 리본을 가진 사람이 승리 (쇼에서는 리본 수 = 통과 인원). 뺏은 직후 2초는 다시 뺏기지 않는다.
    /// </summary>
    public class RibbonTagMode : GameMode
    {
        const int GrabSafeTicks = 120;
        readonly Dictionary<int, int> _held = new Dictionary<int, int>();
        int _ribbons;
        bool _warned;

        public RibbonTagMode() { RoundTicks = 75 * 60; }

        public override string ModeId => "ribbon_tag";
        public override string Title => "리본 뺏기";
        public override string RulesText => "리본 단 사람을 밀쳐서(E) 리본을 뺏어요! 끝날 때 리본을 가진 사람이 이겨요. 뺏은 뒤 2초는 안전해요.";
        public override string[] EventPool => new[] { "부스트 출발", "아이템 폭풍", BrawlEvent, ChaosRules.LowGravity, ChaosRules.Slippery, ChaosRules.Gust, ChaosRules.BigHead };
        /// <summary>정원 안에서는 잘 밀리게</summary>
        protected override float ShovePower => 11f;

        TagGardenMap Garden => (TagGardenMap)Map;

        protected override void InitEntry(Entry e) => e.Data["ribbon"] = 0;

        public bool HasRibbon(int peerId) => Entries.TryGetValue(peerId, out Entry e) && e.I("ribbon") == 1 && e.Status == "playing";

        public IEnumerable<int> Holders => Entries.Values.Where(e => e.I("ribbon") == 1 && e.Status == "playing").Select(e => e.PeerId);

        protected override void OnRoundStart()
        {
            _held.Clear();
            _warned = false;
            List<Entry> all = PlayingEntries();
            _ribbons = Show != null ? ShowQualify : Mathf.Max(1, all.Count / 2);
            _ribbons = Mathf.Clamp(_ribbons, 1, Mathf.Max(1, all.Count - 1));
            foreach (Entry e in all.OrderBy(_ => Rng.Next()).Take(_ribbons))
            {
                e.Data["ribbon"] = 1;
                Server.NotifyPlayer(e.PeerId, "!리본을 달았어요! 끝까지 지켜요");
            }
            Dirty = true;
        }

        protected override void OnReset() => _held.Clear();

        protected override void ModeTick()
        {
            foreach (int id in Holders.ToList()) _held[id] = (_held.TryGetValue(id, out int h) ? h : 0) + 1;
            if (!_warned && PhaseEndTick - Tick <= 10 * 60)
            {
                _warned = true;
                Announce("10초 남았어요! 리본을 지켜요");
            }
            // 리본 단 사람이 나가면 리본은 다른 사람에게 (리본 수를 지킨다)
            int now = Holders.Count();
            if (now >= _ribbons || Tick % 30 != 0) return;
            Entry pick = Entries.Values.Where(e => e.Status == "playing" && e.I("ribbon") == 0).OrderBy(_ => Rng.Next()).FirstOrDefault();
            if (pick == null) return;
            pick.Data["ribbon"] = 1;
            Dirty = true;
            Server.NotifyPlayer(pick.PeerId, "!주인 없는 리본이 왔어요!");
        }

        protected override void OnShoved(Entry from, Entry to) => Steal(from, to);
        protected override void OnBowled(Entry from, Entry to) { }

        void Steal(Entry from, Entry to)
        {
            if (to.I("ribbon") != 1 || from.I("ribbon") == 1) return;
            to.Data["ribbon"] = 0;
            from.Data["ribbon"] = 1;
            MakeShoveSafe(from.PeerId, GrabSafeTicks);
            Dirty = true;
            Server.NotifyPlayer(from.PeerId, $"!{to.Nickname}의 리본을 뺏었다! 이제 지켜요");
            Server.NotifyPlayer(to.PeerId, $"!{from.Nickname}에게 리본을 뺏겼다! 다시 뺏어요");
        }

        public override void OnPlayerLeft(int peerId)
        {
            base.OnPlayerLeft(peerId);
            _held.Remove(peerId);
        }

        public override Vector3? OnFell(int peerId) => Garden.GetSpawnPoint(Rng.Next(8));

        int Held(Entry e) => _held.TryGetValue(e.PeerId, out int h) ? h : 0;

        protected override List<Entry> Ranked()
        {
            var arr = Entries.Values.ToList();
            arr.Sort((a, b) =>
            {
                int ra = a.I("ribbon"), rb = b.I("ribbon");
                if (ra != rb) return rb.CompareTo(ra);
                return Held(b).CompareTo(Held(a));
            });
            return arr;
        }

        protected override string ScoreText(Entry e) => (e.I("ribbon") == 1 ? "리본 지킴! " : "") + $"{Held(e) / 60f:0}초 가짐";

        protected override bool IsWin(Entry e, int rank) => e.I("ribbon") == 1;

        protected override bool CanQualify(Entry e) => e.I("ribbon") == 1;

        protected override Dictionary<string, object> ExtraState() => new Dictionary<string, object>
        {
            { "ribbons", Holders.Select(id => (object)id).ToList() },
        };
    }
}
