using System.Collections.Generic;
using System.Linq;
using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 타일 바닥 생존 (색깔 발판 · 기억 타일 공용): 부른 색 타일 위에 있어야 살아남는다. 떨어지면 바로 탈락(목숨 하나).
    /// 2명 이상 시작했으면 1명 남을 때, 혼자면 떨어질 때까지, 아니면 시간이 끝날 때까지. 시간이 끝까지 가면 살아남은 모두 승리.
    /// 타일 시간표는 맵(TileFloorMap)이 Start·Seed 로 계산한다.
    /// </summary>
    public abstract class TileFloorMode : GameMode
    {
        int _startedWith;
        int _lastCall = -1;

        protected TileFloorMode() { RoundTicks = 150 * 60; }

        TileFloorMap Floor => (TileFloorMap)Map;

        /// <summary>좁은 타일 위라 조금 약하게 (그래도 떨어뜨릴 수는 있다)</summary>
        protected override float ShovePower => 9f;
        public override string[] EventPool => new[] { "부스트 출발", "보호막 출발", BrawlEvent, ChaosRules.LowGravity, ChaosRules.BigHead };

        protected override void InitEntry(Entry e) => e.Data["out_tick"] = 0;

        protected override void OnRoundStart()
        {
            _startedWith = PlayingEntries().Count;
            _lastCall = -1;
            Floor.SetSeed(Rng.Next(1, 1 << 20));
            Floor.Start = RoundStartTick;
            Dirty = true;
        }

        protected override void OnReset() => Floor.Start = 0;

        protected override void ModeTick()
        {
            TileFloorMap.Call c = Floor.CallAt(Tick);
            if (c.Index == _lastCall || c.Step != TileFloorMap.Step.Warn) return;
            _lastCall = c.Index;
            Announce($"{TileFloorMap.ColorNames[c.Target]}!");
        }

        public override Vector3? OnFell(int peerId)
        {
            if (Phase == "playing" && Entries.TryGetValue(peerId, out Entry e) && e.Status == "playing")
            {
                e.Status = "out";
                e.Data["out_tick"] = Tick - RoundStartTick;
                Dirty = true;
                int left = Alive();
                if (left >= 2) Announce($"{e.Nickname} 탈락! 남은 사람 {left}명");
                return null;
            }
            return IsOut(peerId) ? Floor.SpectatorPoint() : Map.GetSpawnPoint(0);
        }

        public override Vector3 SpectatorPoint() => Floor.SpectatorPoint();

        protected int Alive() => Entries.Values.Count(e => e.Status == "playing");

        protected override bool IsOver() => _startedWith >= 2 ? Alive() <= 1 : Alive() == 0;

        protected override bool ShowDecided() => ShowQualify > 0 && _startedWith > ShowQualify && Alive() <= ShowQualify;

        protected override List<Entry> Ranked()
        {
            var arr = Entries.Values.ToList();
            arr.Sort((a, b) =>
            {
                bool aa = a.Status == "playing", ba = b.Status == "playing";
                if (aa != ba) return aa ? -1 : 1;
                return b.I("out_tick").CompareTo(a.I("out_tick"));
            });
            return arr;
        }

        protected override string ScoreText(Entry e) => e.Status == "playing" ? "생존!" : $"{e.I("out_tick") / 60f:0.0}초 버팀";

        protected override bool IsWin(Entry e, int rank) => e.Status == "playing";

        protected override Dictionary<string, object> ExtraState() => new Dictionary<string, object>
        {
            { "alive", Alive() },
            { "tiles", new Dictionary<string, object> { { "start", Floor.Start }, { "seed", Floor.Seed } } },
        };
    }

    /// <summary>색깔 발판: 부르는 색으로 달려가요. 부르는 시간이 점점 짧아진다</summary>
    public class ColorFloorMode : TileFloorMode
    {
        public override string ModeId => "color_floor";
        public override string Title => "색깔 발판";
        public override string RulesText => "부르는 색 발판 위로 달려가요! 다른 색은 잠깐 떨어져요. 갈수록 빨라져요. 떨어지면 탈락!";
    }

    /// <summary>기억 타일: 색을 잠깐 보여 주고 가린 뒤 부른다</summary>
    public class MemoryTilesMode : TileFloorMode
    {
        public override string ModeId => "memory_tiles";
        public override string Title => "기억 타일";
        public override string RulesText => "타일 색을 잘 기억해요! 색이 가려진 뒤 부르는 색이 있던 자리로 가요. 틀리면 떨어져요!";
    }
}
