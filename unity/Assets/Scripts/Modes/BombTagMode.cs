using System.Collections.Generic;
using System.Linq;
using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 폭탄 돌리기: 폭탄을 든 사람은 다른 사람을 밀쳐서(E) 넘긴다. 터질 때 들고 있으면 탈락. 한 명 남을 때까지 되풀이하고 폭탄은 점점 빨라진다.
    /// 폭탄은 상태의 bomb·bomb_end 로 알려 머리 위 폭탄과 초읽기가 그대로 나온다.
    /// </summary>
    public class BombTagMode : LastStandingMode
    {
        const int GapTicks = 150, MinLeftTicks = 90, BackSafeTicks = 45;
        public int BombHolder { get; private set; }
        public int BombEnd { get; private set; }
        int _next, _count, _passes;

        public BombTagMode() { RoundTicks = 150 * 60; }

        public override string ModeId => "bomb_tag";
        public override string Title => "폭탄 돌리기";
        public override string RulesText => "폭탄을 들었으면 다른 사람을 밀쳐서(E) 넘겨요! 터질 때 들고 있으면 탈락. 폭탄이 없으면 멀리 도망쳐요!";
        public override string[] EventPool => new[] { "부스트 출발", ChaosRules.LowGravity, ChaosRules.Slippery, ChaosRules.BigHead };

        int Fuse => Mathf.Max(8, 14 - _count) * 60;

        protected override void OnRoundStart()
        {
            base.OnRoundStart();
            BombHolder = _count = 0;
            _next = Tick + GapTicks;
        }

        protected override void OnReset() => BombHolder = 0;

        protected override void ModeTick()
        {
            if (BombHolder != 0)
            {
                if (!Entries.TryGetValue(BombHolder, out Entry h) || h.Status != "playing") Drop(); // 나간 사람의 폭탄은 없던 일로
                else if (Tick >= BombEnd) Explode(h);
                return;
            }
            if (Tick < _next) return;
            List<Entry> alive = PlayingEntries().Where(e => e.Status == "playing").ToList();
            if (alive.Count == 0) return;
            Entry pick = alive[Rng.Next(alive.Count)];
            BombHolder = pick.PeerId;
            BombEnd = Tick + Fuse;
            _passes = 0;
            Dirty = true;
            Announce($"{pick.Nickname}에게 폭탄! {Fuse / 60}초 뒤 터져요");
            _count++;
        }

        void Drop()
        {
            BombHolder = 0;
            _next = Tick + GapTicks;
            Dirty = true;
        }

        void Explode(Entry h)
        {
            Server.ShowHit("boom", h.PeerId, new List<int> { h.PeerId });
            Drop();
            OnFell(h.PeerId); // 탈락 처리는 떨어진 것과 같다
            Server.TeleportPlayer(h.PeerId, SpectatorPoint());
        }

        protected override void OnShoved(Entry from, Entry to)
        {
            if (from.PeerId != BombHolder || to.Status != "playing") return;
            BombHolder = to.PeerId;
            // 받자마자 터지지는 않게 (주고받을수록 짧아져 끝없이 늘어나지 않는다)
            BombEnd = Mathf.Max(BombEnd, Tick + Mathf.Max(30, MinLeftTicks - 15 * _passes++));
            MakeShoveSafe(from.PeerId, BackSafeTicks); // 바로 되돌려 받지 않게
            Dirty = true;
            Server.NotifyPlayer(from.PeerId, $"!{to.Nickname}에게 폭탄을 넘겼다! 도망쳐요");
            Server.NotifyPlayer(to.PeerId, $"!{from.Nickname}이(가) 폭탄을 넘겼다! 빨리 밀쳐요");
        }

        protected override Dictionary<string, object> ExtraState() => new Dictionary<string, object> { { "bomb", BombHolder }, { "bomb_end", BombEnd } };
    }
}
