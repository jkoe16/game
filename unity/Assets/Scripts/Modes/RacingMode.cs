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
        public override string RulesText => $"트랙 {Laps}바퀴! ? 상자의 아이템은 들고 있다가 Q로 써요. 앞사람 바로 뒤를 달리면 슬립스트림으로 빨라져요. 지름길 다리도 노려 보세요. 마지막 바퀴엔 상자가 빨리 다시 생겨요!";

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
                    else if (lap == Laps - 1) LastLap(e);
                    else Server.NotifyPlayer(e.PeerId, $"!{lap + 1}바퀴째");
                }
                e.Data["next_cp"] = (next + 1) % Track.CheckpointCount;
                Dirty = true;
            }
        }

        /// <summary>마지막 바퀴: 들어선 사람은 잠깐 빨라지고, 첫 사람부터는 상자가 3초마다 다시 생긴다</summary>
        void LastLap(Entry e)
        {
            ItemRespawnTicks = 3 * 60;
            Server.GiveItem(e.PeerId, "speed", 3f);
            Server.NotifyPlayer(e.PeerId, "!마지막 바퀴! 전력 질주");
        }

        public override Vector3? OnFell(int peerId)
        {
            int n = Track.CheckpointCount;
            int next = Entries.TryGetValue(peerId, out Entry e) ? e.I("next_cp") : 1;
            return Track.CheckpointPoint(((next - 1) % n + n) % n);
        }

        /// <summary>쇼: 통과 인원만큼 들어오면 바로 끝</summary>
        protected override bool ShowDecided() => ShowQualify > 0 && Entries.Values.Count(e => e.Status == "finished") >= ShowQualify;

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
