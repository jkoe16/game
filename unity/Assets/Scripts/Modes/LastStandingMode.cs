using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 목숨 하나로 끝까지 버티는 판의 공통 규칙 (줄넘기 무대 · 별똥별 피하기). 떨어지면 탈락하고 구경한다.
    /// 2명 이상 시작했으면 1명 남을 때, 혼자면 떨어질 때까지. 시간이 끝까지 가면 살아남은 모두 승리.
    /// </summary>
    public abstract class LastStandingMode : GameMode
    {
        int _startedWith;

        protected override float ShovePower => 9f;

        protected override void InitEntry(Entry e) => e.Data["out_tick"] = 0;

        protected override void OnRoundStart()
        {
            _startedWith = PlayingEntries().Count;
            Dirty = true;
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
            return IsOut(peerId) ? SpectatorPoint() : Map.GetSpawnPoint(0);
        }

        public override Vector3 SpectatorPoint() => Map.SpectatorSpot ?? Map.GetSpawnPoint(0);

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
                return aa ? a.PeerId.CompareTo(b.PeerId) : b.I("out_tick").CompareTo(a.I("out_tick"));
            });
            return arr;
        }

        protected override string ScoreText(Entry e) => e.Status == "out" ? $"{e.I("out_tick") / 60f:0.0}초 버팀" : "생존!";

        protected override bool IsWin(Entry e, int rank) => e.Status == "playing";
    }
}
