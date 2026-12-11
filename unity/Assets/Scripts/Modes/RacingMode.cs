using System.Collections.Generic;
using System.Linq;
using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 레이싱(달리기): 순환 트랙 3바퀴 (Godot racing_mode.gd 이식). 체크포인트를 순서대로 통과해야 바퀴 인정(지름길 방지).
    /// 30초·60초에 새 장애물. 완주 순서로 순위.
    /// </summary>
    public class RacingMode : GameMode
    {
        public const int Laps = 3;
        const int FinishWindow = 25;

        public RacingMode()
        {
            RoundTicks = 180 * 60;
            MysteryItems = true;
        }

        public override string ModeId => "racing";
        public override string Title => "레이싱";
        public override string RulesText => $"트랙 {Laps}바퀴! 부스터·점프대·지름길 다리를 노려요. ? 상자: 뒤처질수록 번개(앞사람 감전)가 잘 나와요. 시간이 지나면 장애물이 늘어나요";

        RaceTrackMap Track => (RaceTrackMap)Map;

        protected override void InitEntry(Entry e)
        {
            e.Data["lap"] = 0;
            e.Data["next_cp"] = 1;
            e.Data["finish_tick"] = 0;
        }

        protected override void ModeTick()
        {
            int el = Tick - RoundStartTick;
            if (el == (int)(RaceTrackMap.Stage2Sec * 60)) Announce("2단계! 골목에서 공이 굴러와요");
            else if (el == (int)(RaceTrackMap.Stage3Sec * 60)) Announce("3단계! 동쪽 직선에 밀어내는 벽 등장");
            foreach (Entry e in Entries.Values)
            {
                if (e.Status != "playing") continue;
                int next = e.I("next_cp");
                if (!Track.InCheckpoint(Server.GetPlayerPos(e.PeerId), next)) continue;
                if (next == 0)
                {
                    int lap = e.I("lap") + 1;
                    e.Data["lap"] = lap;
                    if (lap >= Laps)
                    {
                        e.Status = "finished";
                        e.Data["finish_tick"] = Tick - RoundStartTick;
                        int n = Entries.Values.Count(x => x.Status == "finished");
                        if (n == 1) StartFinishTimer(FinishWindow);
                        else Server.NotifyPlayer(e.PeerId, $"!완주! {n}등");
                    }
                    else if (lap == Laps - 1) Server.NotifyPlayer(e.PeerId, "!마지막 바퀴!");
                    else Server.NotifyPlayer(e.PeerId, $"!{lap + 1}바퀴째");
                }
                e.Data["next_cp"] = (next + 1) % Track.CheckpointCount;
                Dirty = true;
            }
        }

        public override Vector3? OnFell(int peerId)
        {
            int n = Track.CheckpointCount;
            int next = Entries.TryGetValue(peerId, out Entry e) ? e.I("next_cp") : 1;
            return Track.CheckpointPoint(((next - 1) % n + n) % n);
        }

        protected override bool IsOver()
        {
            List<Entry> active = PlayingEntries();
            return active.Count > 0 && active.All(e => e.Status == "finished");
        }

        int Progress(Entry e)
        {
            int n = Track.CheckpointCount;
            return e.I("lap") * n + ((e.I("next_cp") - 1) % n + n) % n;
        }

        protected override List<Entry> Ranked()
        {
            var arr = Entries.Values.ToList();
            arr.Sort((a, b) =>
            {
                bool af = a.Status == "finished", bf = b.Status == "finished";
                if (af != bf) return af ? -1 : 1;
                if (af) return a.I("finish_tick").CompareTo(b.I("finish_tick"));
                return Progress(b).CompareTo(Progress(a));
            });
            return arr;
        }

        protected override string ScoreText(Entry e) =>
            e.Status == "finished" ? $"완주 {e.I("finish_tick") / 60f:0.0}초" : $"{Mathf.Min(e.I("lap") + 1, Laps)}/{Laps} 바퀴";

        protected override bool IsWin(Entry e, int rank) => e.Status == "finished";
    }
}
