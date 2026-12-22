using System.Collections.Generic;
using System.Linq;
using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 언덕 차지하기: 빛나는 원 안에 있는 동안 점수가 오른다. 원은 12초마다 다른 곳으로 옮겨 가고, 마지막 15초는 점수 2배(역전 기회).
    /// 밀치기로 상대를 원 밖으로 내보낸다. 떨어지면 다시 시작 자리로.
    /// </summary>
    public class HillMode : GameMode
    {
        const int MoveTicks = 12 * 60, DoubleTicks = 15 * 60;
        readonly Dictionary<int, int> _held = new Dictionary<int, int>();
        int _nextMove, _spot = -1;
        bool _double;

        public HillMode() { RoundTicks = 75 * 60; }

        public override string ModeId => "hill";
        public override string Title => "언덕 차지하기";
        public override string RulesText => "빛나는 원 안에서 버티면 점수가 올라요! 밀치기(E)로 상대를 밀어내요. 원은 자꾸 옮겨 가고, 마지막 15초는 점수 2배!";
        public override string[] EventPool => new[] { "부스트 출발", "아이템 폭풍", BrawlEvent, ChaosRules.LowGravity, ChaosRules.Slippery, ChaosRules.Gust, ChaosRules.BigHead };
        protected override float ShovePower => 11f;

        HillMap Hill => (HillMap)Map;

        protected override void InitEntry(Entry e) => e.Data["points"] = 0;

        protected override void OnRoundStart()
        {
            _held.Clear();
            _double = false;
            _spot = -1;
            MoveZone();
        }

        protected override void OnReset()
        {
            _held.Clear();
            Hill.SetZone(-1);
        }

        void MoveZone()
        {
            int next = Rng.Next(HillMap.Spots.Length - (_spot < 0 ? 0 : 1));
            if (_spot >= 0 && next >= _spot) next++; // 같은 자리가 이어지지 않게
            _spot = next;
            Hill.SetZone(_spot);
            _nextMove = Tick + MoveTicks;
            Dirty = true;
        }

        protected override void ModeTick()
        {
            if (Tick >= _nextMove)
            {
                MoveZone();
                Announce("원이 옮겨 갔어요!");
            }
            if (!_double && PhaseEndTick - Tick <= DoubleTicks)
            {
                _double = true;
                Announce("마지막 15초! 점수 2배");
            }
            foreach (Entry e in Entries.Values)
            {
                if (e.Status != "playing" || !Hill.InZone(Server.GetPlayerPos(e.PeerId))) continue;
                int h = Held(e) + (_double ? 2 : 1);
                _held[e.PeerId] = h;
                if (h / 30 == e.I("points")) continue; // 0.5초마다 1점: 점수가 바뀔 때만 알린다
                e.Data["points"] = h / 30;
                Dirty = true;
            }
        }

        int Held(Entry e) => _held.TryGetValue(e.PeerId, out int h) ? h : 0;

        public override void OnPlayerLeft(int peerId)
        {
            base.OnPlayerLeft(peerId);
            _held.Remove(peerId);
        }

        public override Vector3? OnFell(int peerId) => Map.GetSpawnPoint(Rng.Next(8));

        protected override List<Entry> Ranked()
        {
            var arr = Entries.Values.ToList();
            arr.Sort((a, b) => Held(b).CompareTo(Held(a)));
            return arr;
        }

        protected override string ScoreText(Entry e) => $"{e.I("points")}점";

        protected override bool IsWin(Entry e, int rank) => rank == 1;

        protected override Dictionary<string, object> ExtraState() => new Dictionary<string, object> { { "hill", Hill.Zone } };
    }
}
