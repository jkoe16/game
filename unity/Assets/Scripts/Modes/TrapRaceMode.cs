using System.Collections.Generic;
using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 함정 놓기 레이스: 25초 동안 코스를 돌아다니며 함정 3개를 놓고, 모두 출발선으로 돌아와 그 길을 달린다.
    /// 내 함정에 다른 사람이 걸리면 기록이 2초씩 줄어든다. 함정은 점프로 넘을 수 있고, 내 함정에 내가 걸리기도 한다.
    /// 코스·체크포인트·아이템·완주 규칙은 장애물 레이스 그대로.
    /// </summary>
    public class TrapRaceMode : ObstacleRaceMode
    {
        public const int BuildTicks = 25 * 60, TrapsEach = 3;
        const int ReadyTicks = 3 * 60, BonusTicks = 2 * 60, MaxBonus = 5, TrapUses = 4;
        const float TrapGap = 2f;

        int _raceStart; // 달리기가 시작되는 틱 (0 = 아직 함정 놓는 중)
        bool _dealt;

        public TrapRaceMode()
        {
            RoundTicks = BuildTicks + ReadyTicks + 150 * 60;
        }

        public override string ModeId => "trap_race";
        public override string Title => "함정 놓기 레이스";
        public override string RulesText => "먼저 25초 동안 코스를 돌며 함정 3개를 놓아요 (Q). 그다음 모두 출발선에서 그 길을 달려요! 내 함정에 누가 걸리면 기록이 2초씩 줄어요. 함정은 점프로 넘을 수 있어요";

        public bool Building => Phase == "playing" && _raceStart == 0;

        protected override int RaceStartTick => _raceStart;
        protected override bool ItemsOpen => !Building;
        protected override bool TrapsArmed => !Building && Tick >= _raceStart;
        protected override int TrapMax => 40;

        protected override void InitEntry(Entry e)
        {
            base.InitEntry(e);
            e.Data["traps_left"] = 0;
            e.Data["bonus"] = 0;
        }

        protected override void OnRoundStart()
        {
            _raceStart = 0;
            _dealt = false;
        }

        protected override void OnReset() => _raceStart = 0;

        public override bool IsFrozen(int peerId) => base.IsFrozen(peerId) || (Phase == "playing" && _raceStart > 0 && Tick < _raceStart);

        protected override void ModeTick()
        {
            if (!Building)
            {
                if (Tick >= _raceStart) base.ModeTick();
                return;
            }
            if (!_dealt)
            {
                _dealt = true;
                foreach (Entry e in Entries.Values)
                {
                    if (e.Status != "playing") continue;
                    e.Data["traps_left"] = TrapsEach;
                    Hold(e, NextTrap());
                }
                Announce($"함정 {TrapsEach}개를 놓아요! 25초 뒤에 달려요");
            }
            foreach (Entry e in Entries.Values)
            {
                if (e.Status != "playing") continue;
                e.Data["checkpoint"] = Course.CheckpointIndexAt(Server.GetPlayerPos(e.PeerId)); // 떨어지면 가까운 곳으로
                if (Game.BotBrain.IsBot(e.PeerId) && (Tick + e.PeerId * 37) % 100 == 0) UseItem(e.PeerId, 0f);
            }
            if (Tick - RoundStartTick >= BuildTicks) StartRace();
        }

        void StartRace()
        {
            _raceStart = Tick + ReadyTicks;
            int i = 0;
            foreach (Entry e in Entries.Values)
            {
                if (e.Status != "playing") continue;
                e.Data["checkpoint"] = 0;
                e.Data["progress"] = 0f;
                e.Data["traps_left"] = 0;
                Hold(e, "");
                Server.TeleportPlayer(e.PeerId, Map.GetStartPoint(i++));
            }
            Dirty = true;
            Announce("이제 달려요! 함정 조심!");
        }

        string NextTrap() => Rng.Next(2) == 0 ? "banana" : "spring";

        public override bool UseItem(int peerId, float yawDeg)
        {
            if (!Building) return base.UseItem(peerId, yawDeg);
            string kind = HeldItem(peerId);
            if (kind == "" || !Entries.TryGetValue(peerId, out Entry e) || e.Status != "playing" || e.I("traps_left") <= 0) return false;
            string why = PlaceTrap(e, kind);
            if (why != "")
            {
                Server.NotifyPlayer(peerId, "!" + why);
                return false;
            }
            int left = e.I("traps_left") - 1;
            e.Data["traps_left"] = left;
            Hold(e, left > 0 ? NextTrap() : "");
            Server.NotifyPlayer(peerId, left > 0 ? $"!함정 설치! {left}개 남았어요" : "!함정을 모두 놓았어요");
            return true;
        }

        /// <summary>발밑에 놓는다. 놓았으면 "", 아니면 까닭</summary>
        string PlaceTrap(Entry e, string kind)
        {
            Vector3 pos = Server.GetPlayerPos(e.PeerId);
            if (!Ground(pos, out Vector3 at) || !Course.CanPlaceTrap(at)) return "여기에는 놓을 수 없어요";
            foreach (Trap t in Traps)
                if (Vector3.Distance(t.Pos, at) < TrapGap) return "다른 함정과 너무 가까워요";
            AddTrap(new Trap { Owner = e.PeerId, Pos = at, Kind = kind, Fixed = true, Uses = TrapUses });
            Dirty = true;
            return "";
        }

        protected override void OnTrapHit(Trap t, Entry victim)
        {
            if (!t.Fixed || t.Owner == victim.PeerId || !Entries.TryGetValue(t.Owner, out Entry owner)) return;
            if (owner.I("bonus") < MaxBonus) owner.Data["bonus"] = owner.I("bonus") + 1;
        }

        /// <summary>함정 보너스를 뺀 기록</summary>
        protected override int FinishTicks(Entry e) => Mathf.Max(1, e.I("finish_tick") - e.I("bonus") * BonusTicks);

        protected override string ScoreText(Entry e) =>
            Building ? $"함정 {TrapsEach - e.I("traps_left")}/{TrapsEach}"
            : base.ScoreText(e) + (e.I("bonus") > 0 ? $" (함정 -{e.I("bonus") * BonusTicks / 60}초)" : "");

        protected override Dictionary<string, object> ExtraState()
        {
            Dictionary<string, object> x = base.ExtraState();
            if (Building) x["build_end"] = RoundStartTick + BuildTicks;
            return x;
        }
    }
}
