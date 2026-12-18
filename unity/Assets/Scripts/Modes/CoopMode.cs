using System.Collections.Generic;
using System.Linq;
using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 협동 미션 (Godot coop_mode.gd 이식 + 난이도 조정): "빛나는" 발판을 모두 동시에 밟고 버티면 다음으로 넘어간다.
    /// 빛나는 발판 수 = 참가 인원보다 하나 적게(1~4, 정원 8명) — 남는 사람(5명 이상이면 여럿)은 젤리 몬스터를 막는다 (CoopMode.Jelly.cs). 2·3번 방은 다 채우면 다른 발판이 빛나서 막대를 피해 옮겨 가야 한다.
    /// 3단계 클리어 = 팀 전원 승리. 순위 경쟁 없음 — 결과도 팀 단위.
    /// </summary>
    public partial class CoopMode : GameMode
    {
        /// <summary>방마다 발판을 채워야 하는 횟수와 한 번에 버티는 시간(틱)</summary>
        public static readonly int[] StepsPerRoom = { 1, 2, 3 };
        public static readonly int[] HoldTicks = { 120, 210, 180 };
        /// <summary>빛나는 발판 순서: 앞에서부터 필요한 수만큼 켠다 (차례로 돌려 쓴다)</summary>
        static readonly int[][] PlateOrders = { new[] { 0, 1, 2, 3 }, new[] { 3, 2, 1, 0 }, new[] { 1, 3, 0, 2 } };

        public int Stage;
        public int Required = 1;
        /// <summary>이 방에서 몇 번째 발판 묶음인지 (0부터)</summary>
        public int Step;
        int _hold, _holdShown;
        List<object> _occupied = new List<object>();
        public bool Success;
        int _clearTick;

        public CoopMode() { RoundTicks = 180 * 60; }

        public override string ModeId => "coop";
        public override string Title => "협동 미션";
        public override string RulesText => $"빛나는 발판 {Required}개를 동시에 밟고 버텨요! 몰려오는 젤리 몬스터는 밀치기(E)로 날려요. 2·3번 방은 빛나는 발판이 바뀌고, 막대는 점프로 넘어요. 빨리 깰수록 보너스";
        public override string[] EventPool => new[] { "부스트 출발", "보호막 출발", ChaosRules.LowGravity, ChaosRules.BigHead };

        CoopRoomsMap Rooms => (CoopRoomsMap)Map;

        /// <summary>지금 밟아야 하는 발판 번호</summary>
        public static int[] ActivePlates(int stage, int step, int required) =>
            PlateOrders[(stage + step) % PlateOrders.Length].Take(required).ToArray();

        /// <summary>둘 이상이면 한 명은 젤리를 막을 수 있게 하나 적게</summary>
        public static int PlatesFor(int players) => Mathf.Clamp(players - 1, 1, 4);

        protected override void OnRoundStart()
        {
            Stage = 0;
            Step = 0;
            _hold = _holdShown = 0;
            Success = false;
            _clearTick = 0;
            _occupied = new List<object>();
            Required = PlatesFor(PlayingEntries().Count);
            ResetJellies();
            for (int i = 0; i < Rooms.GateCount; i++) Rooms.SetGateOpen(i, false);
        }

        protected override void OnReset() => OnRoundStart();

        protected override void ModeTick()
        {
            if (Stage >= Rooms.StagePlates.Count) return;
            // 중간에 나간 사람이 있어도 막히지 않게 필요 인원을 매 틱 다시 계산
            int need = PlatesFor(Entries.Values.Count(e => e.Status == "playing"));
            if (need != Required)
            {
                Required = need;
                Dirty = true;
            }
            JellyTick();
            int[] active = ActivePlates(Stage, Step, Required);
            var occ = new List<object>();
            for (int k = 0; k < Rooms.StagePlates[Stage].Length; k++)
            {
                bool on = false;
                Vector3 p = Rooms.StagePlates[Stage][k];
                if (!active.Contains(k))
                {
                    occ.Add(false);
                    continue;
                }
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
            // 놓치면 0으로 돌아가지 않고 두 배 속도로 줄어든다 (막대에 한 번 맞아도 만회할 수 있게)
            _hold = count >= Required ? _hold + 1 : Mathf.Max(0, _hold - 2);
            int shown = _hold * 10 / HoldTicks[Stage];
            if (shown != _holdShown)
            {
                _holdShown = shown; // 진행 막대는 10%마다만 보낸다
                Dirty = true;
            }
            if (_hold < HoldTicks[Stage]) return;
            _hold = _holdShown = 0;
            _occupied = new List<object>();
            Dirty = true;
            if (++Step < StepsPerRoom[Stage])
            {
                Announce($"좋아요! {(Required < 4 ? "이제 다른 발판이 빛나요" : "한 번 더 버텨요")} ({Step + 1}/{StepsPerRoom[Stage]})");
                return;
            }
            Step = 0;
            Rooms.SetGateOpen(Stage, true);
            Stage++;
            NextRoomJellies();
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
        }

        protected override bool IsOver() => Success;

        public override Vector3? OnFell(int peerId) => Rooms.StageStart(Stage);

        protected override string ScoreText(Entry e) => (Success ? $"성공! {_clearTick / 60f:0}초" : $"{Stage}/3 단계") + (e.I("jelly") > 0 ? $" · 젤리 {e.I("jelly")}" : "");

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
            { "active", Stage < StepsPerRoom.Length ? ActivePlates(Stage, Step, Required).Cast<object>().ToList() : new List<object>() },
            { "step", Step }, { "steps", Stage < StepsPerRoom.Length ? StepsPerRoom[Stage] : 0 }, { "hold", _holdShown * 10 },
            { "opened", Enumerable.Range(0, Stage).Cast<object>().ToList() }, { "success", Success }, { "jellies", JellyState() },
        };
    }
}
