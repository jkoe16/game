using System.Collections.Generic;
using System.Linq;
using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 장애물 레이스: 회전 막대·이동 발판·점프 패드 코스를 지나 결승선 통과 순서로 순위.
    /// 떨어지면 마지막 체크포인트에서 재출발(벌칙 없음). 첫 완주 후 25초 안에 들어와야 완주 인정.
    /// </summary>
    public class ObstacleRaceMode : GameMode
    {
        const int FinishWindow = 25;

        public ObstacleRaceMode()
        {
            RoundTicks = 150 * 60;
            MysteryItems = true;
        }

        public override string ModeId => "obstacle_race";
        public override string Title => "장애물 레이스";
        public override string RulesText => "공은 점프로 넘고, 주먹 벽과 사라지는 발판을 조심! ? 상자의 아이템은 들고 있다가 Q로 써요. 앞사람 바로 뒤를 달리면 빨라져요. 떨어지면 체크포인트부터";

        protected RaceCourseMap Course => (RaceCourseMap)Map;

        /// <summary>기록을 재기 시작하는 틱</summary>
        protected virtual int RaceStartTick => RoundStartTick;

        /// <summary>순위를 정하는 기록 (틱)</summary>
        protected virtual int FinishTicks(Entry e) => e.I("finish_tick");

        /// <summary>꼴찌로 달리다 떨어진 사람: 다시 출발할 때 잠깐 빨라진다 (순간이동이 효과를 지우므로 다음 틱에 준다)</summary>
        readonly List<int> _chase = new List<int>();
        const float ChaseSecs = 2f;

        protected override void InitEntry(Entry e)
        {
            e.Data["checkpoint"] = 0;
            e.Data["progress"] = 0f;
            e.Data["finish_tick"] = 0;
        }

        protected override void ModeTick()
        {
            foreach (int id in _chase)
            {
                Server.GiveItem(id, "speed", ChaseSecs);
                Server.NotifyPlayer(id, "!따라잡기 찬스! 잠깐 빨라져요");
            }
            _chase.Clear();
            foreach (Entry e in Entries.Values)
            {
                if (e.Status != "playing") continue;
                Vector3 pos = Server.GetPlayerPos(e.PeerId);
                int cp = Course.CheckpointIndexAt(pos);
                if (cp > e.I("checkpoint"))
                {
                    e.Data["checkpoint"] = cp;
                    Server.NotifyPlayer(e.PeerId, $"!체크포인트 {cp}/{Course.CheckpointCount - 1}");
                }
                e.Data["progress"] = Mathf.Max(e.F("progress"), Course.ProgressAt(pos));
                if (Course.IsFinished(pos))
                {
                    e.Status = "finished";
                    e.Data["finish_tick"] = Tick - RaceStartTick;
                    e.Data["progress"] = 1f;
                    Dirty = true;
                    if (FinishedCount() == 1) StartFinishTimer(FinishWindow);
                    else Server.NotifyPlayer(e.PeerId, $"!완주! {FinishedCount()}등");
                }
            }
        }

        int FinishedCount() => Entries.Values.Count(e => e.Status == "finished");

        /// <summary>쇼: 통과 인원만큼 들어오면 바로 끝 (나머지는 탈락)</summary>
        protected override bool ShowDecided() => ShowQualify > 0 && FinishedCount() >= ShowQualify;

        protected override bool CanQualify(Entry e) => e.Status == "finished";

        protected override bool IsOver()
        {
            List<Entry> active = PlayingEntries();
            return active.Count > 0 && active.All(e => e.Status == "finished");
        }

        public override Vector3? OnFell(int peerId)
        {
            int cp = Entries.TryGetValue(peerId, out Entry e) ? e.I("checkpoint") : 0;
            if (e != null && e.Status == "playing" && Phase == "playing" && !_chase.Contains(peerId))
            {
                List<Entry> ranked = Ranked();
                if (ranked.Count >= 2 && ranked[ranked.Count - 1] == e) _chase.Add(peerId);
            }
            return Course.CheckpointPoint(cp, peerId);
        }

        protected override List<Entry> Ranked()
        {
            var arr = Entries.Values.ToList();
            arr.Sort((a, b) =>
            {
                bool af = a.Status == "finished", bf = b.Status == "finished";
                if (af != bf) return af ? -1 : 1;
                if (af) return FinishTicks(a).CompareTo(FinishTicks(b));
                return b.F("progress").CompareTo(a.F("progress"));
            });
            return arr;
        }

        protected override string ScoreText(Entry e) =>
            e.Status == "finished" ? $"완주 {FinishTicks(e) / 60f:0.0}초" : $"진행 {(int)(e.F("progress") * 100)}%";

        /// <summary>완주자는 모두 승리 보너스</summary>
        protected override bool IsWin(Entry e, int rank) => e.Status == "finished";
    }
}
