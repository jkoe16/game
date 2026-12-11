using System.Collections.Generic;
using System.Linq;
using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 협동 미션 (Godot coop_mode.gd 이식): 각 방의 발판을 "동시에" 필요한 수만큼 밟고 버티면 다음 문이 열린다.
    /// 3단계 클리어 = 팀 전원 승리. 필요 발판 수 = 참가 인원(최대 4). 순위 경쟁 없음 — 결과도 팀 단위.
    /// </summary>
    public class CoopMode : GameMode
    {
        const int HoldTicks = 60;

        public int Stage;
        public int Required = 1;
        int _hold;
        List<object> _occupied = new List<object>();
        public bool Success;
        int _clearTick;

        public CoopMode() { RoundTicks = 180 * 60; }

        public override string ModeId => "coop";
        public override string Title => "협동 미션";
        public override string RulesText => $"주황 발판 {Required}개를 동시에 밟고 버티면 문이 열려요! 2·3번 방은 막대를 점프로 넘으며 버티기. 빨리 깰수록 보너스";
        protected override string[] EventPool => new[] { "부스트 출발", "보호막 출발" };

        CoopRoomsMap Rooms => (CoopRoomsMap)Map;

        protected override void OnRoundStart()
        {
            Stage = 0;
            _hold = 0;
            Success = false;
            _clearTick = 0;
            _occupied = new List<object>();
            Required = Mathf.Clamp(PlayingEntries().Count, 1, 4);
            for (int i = 0; i < Rooms.GateCount; i++) Rooms.SetGateOpen(i, false);
        }

        protected override void OnReset() => OnRoundStart();

        protected override void ModeTick()
        {
            if (Stage >= Rooms.StagePlates.Count) return;
            // 중간에 나간 사람이 있어도 막히지 않게 필요 인원을 매 틱 다시 계산
            int need = Mathf.Clamp(Entries.Values.Count(e => e.Status == "playing"), 1, 4);
            if (need != Required)
            {
                Required = need;
                Dirty = true;
            }
            var occ = new List<object>();
            foreach (Vector3 p in Rooms.StagePlates[Stage])
            {
                bool on = false;
                foreach (Entry e in Entries.Values)
                {
                    if (e.Status != "playing") continue;
                    Vector3 pos = Server.GetPlayerPos(e.PeerId);
                    float dy = pos.y - p.y;
                    // 발판 위에서 점프해도 인정
                    if (new Vector2(pos.x - p.x, pos.z - p.z).magnitude <= CoopRoomsMap.PlateRadius && dy > -0.5f && dy < 2.5f)
                    {
                        on = true;
                        break;
                    }
                }
                occ.Add(on);
            }
            if (!occ.SequenceEqual(_occupied))
            {
                _occupied = occ;
                Dirty = true;
            }
            int count = occ.Count(o => (bool)o);
            _hold = count >= Required ? _hold + 1 : 0;
            // 방이 깊어질수록 조금 더 오래 버텨야 한다 (1초 → 1.5초 → 2초)
            if (_hold < HoldTicks + Stage * 30) return;
            Rooms.SetGateOpen(Stage, true);
            Stage++;
            _hold = 0;
            _occupied = new List<object>();
            foreach (Entry e in Entries.Values)
            {
                if (e.Status == "playing") e.Score = Stage;
            }
            if (Stage >= Rooms.StagePlates.Count)
            {
                Success = true;
                _clearTick = Tick - RoundStartTick;
            }
            else Announce($"{Stage}번 문 열림! 다음 방으로");
            Dirty = true;
        }

        protected override bool IsOver() => Success;

        public override Vector3? OnFell(int peerId) => Rooms.StageStart(Stage);

        protected override string ScoreText(Entry e) => Success ? $"성공! {_clearTick / 60f:0}초" : $"{Stage}/3 단계";

        protected override bool IsWin(Entry e, int rank) => Success;

        /// <summary>협동: 순위 없이 모두 같은 보상. 실패해도 연 문만큼, 빨리 깨면 팀 보너스</summary>
        protected override int XpForRank(int rank, int n, bool win)
        {
            if (!win) return 25 + Stage * 5;
            return 60 + (_clearTick < 90 * 60 ? 30 : _clearTick < 130 * 60 ? 15 : 0);
        }

        protected override Dictionary<string, object> ExtraState() => new Dictionary<string, object>
        {
            { "stage", Stage }, { "required", Required }, { "occupied", new List<object>(_occupied) },
            { "opened", Enumerable.Range(0, Stage).Cast<object>().ToList() }, { "success", Success },
        };
    }
}
