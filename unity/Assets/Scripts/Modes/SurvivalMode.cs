using System.Collections.Generic;
using System.Linq;
using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 최후의 생존자: 점점 빨라지는 회전 막대를 넘으며 무너지는 섬에서 버티기 (Godot survival_mode.gd 이식).
    /// 목숨 2개 — 처음 떨어지면 무대로 돌아오고, 두 번째에 탈락(관전).
    /// 2명 이상 시작했으면 1명 남을 때, 혼자면 탈락할 때까지. 시간이 끝까지 가면 살아남은 모두 승리.
    /// </summary>
    public class SurvivalMode : GameMode
    {
        const int Lives = 2;
        static readonly int[] StageTimes = { 11, 34, 49 };
        static readonly string[] StageText = { "섬 가장자리가 무너지기 시작해요!", "막대가 더 빨라져요! 집중!", "안쪽 타일도 무너져요! 가운데로!" };

        int _startedWith;
        int _stage;
        int _gustWarned = -1;

        public SurvivalMode() { RoundTicks = 100 * 60; }

        public override string ModeId => "survival";
        public override string Title => "최후의 생존자";
        public override string RulesText => "섬이 무너져요! 흔들리는 타일을 피하고, 돌풍엔 반대로 걸어 버텨요. 빨간 막대는 점프·파란 막대는 점프 금지! 가장자리에서 상대를 밀쳐요(E). 목숨 2개";

        SurvivalArenaMap Arena => (SurvivalArenaMap)Map;

        protected override void InitEntry(Entry e)
        {
            e.Data["out_tick"] = 0;
            e.Data["lives"] = Lives;
        }

        protected override void OnRoundStart()
        {
            _startedWith = PlayingEntries().Count;
            _stage = 0;
            Arena.CrumbleStart = RoundStartTick;
            Dirty = true;
        }

        protected override void OnReset() => Arena.CrumbleStart = 0;

        protected override void ModeTick()
        {
            int g = Arena.NextGustTick(Tick);
            if (g > 0 && g - Tick <= 120 && g != _gustWarned)
            {
                _gustWarned = g;
                Announce("2초 뒤 돌풍! 바람 반대쪽으로 걸어요");
            }
            if (_stage < StageTimes.Length && Tick - RoundStartTick >= StageTimes[_stage] * 60)
            {
                _stage++;
                Announce(StageText[_stage - 1]);
            }
        }

        public override Vector3? OnFell(int peerId)
        {
            if (Phase == "playing" && Entries.TryGetValue(peerId, out Entry e) && e.Status == "playing")
            {
                int lives = e.I("lives") - 1;
                e.Data["lives"] = lives;
                Dirty = true;
                if (lives > 0)
                {
                    Server.NotifyPlayer(peerId, $"!목숨 {lives}개 남았어요");
                    return SafeRespawn();
                }
                e.Status = "out";
                e.Data["out_tick"] = Tick - RoundStartTick;
                int left = Alive();
                if (left >= 2) Announce($"{e.Nickname} 탈락! 남은 사람 {left}명");
                return null;
            }
            return IsOut(peerId) ? Arena.SpectatorPoint() : Map.GetSpawnPoint(0);
        }

        /// <summary>다시 떨어질 때 막대 바로 앞에 놓이지 않게: 가운데 원판 위, 두 막대에서 가장 먼 지점</summary>
        Vector3 SafeRespawn()
        {
            var best = new Vector3(0, 0.5f, 3f);
            float bestD = -1f;
            for (int i = 0; i < 8; i++)
            {
                float a = Mathf.PI * 2f * i / 8f;
                var p = new Vector3(Mathf.Sin(a) * 3.2f, 0.5f, Mathf.Cos(a) * 3.2f);
                float d = float.PositiveInfinity;
                for (int s = 0; s < Map.SweeperCount; s++)
                {
                    float da = Map.SweeperAngleAt(s, Tick + 30) - Mathf.Atan2(p.x, p.z);
                    d = Mathf.Min(d, Mathf.Abs(Mathf.DeltaAngle(0, da * Mathf.Rad2Deg)));
                    if (Map.SweeperArms(s) == 2) d = Mathf.Min(d, Mathf.Abs(Mathf.DeltaAngle(0, da * Mathf.Rad2Deg + 180f)));
                }
                if (d > bestD)
                {
                    bestD = d;
                    best = p;
                }
            }
            return GameMap.G(best);
        }

        public override Vector3 SpectatorPoint() => Arena.SpectatorPoint();

        int Alive() => Entries.Values.Count(e => e.Status == "playing");

        protected override bool IsOver() => _startedWith >= 2 ? Alive() <= 1 : Alive() == 0;

        protected override List<Entry> Ranked()
        {
            var arr = Entries.Values.ToList();
            arr.Sort((a, b) =>
            {
                bool aa = a.Status == "playing", ba = b.Status == "playing";
                if (aa != ba) return aa ? -1 : 1;
                if (aa) return b.I("lives").CompareTo(a.I("lives"));
                return b.I("out_tick").CompareTo(a.I("out_tick"));
            });
            return arr;
        }

        protected override string ScoreText(Entry e) =>
            e.Status == "playing" ? $"생존! 목숨 {e.I("lives")}" : $"{e.I("out_tick") / 60f:0.0}초 버팀";

        protected override bool IsWin(Entry e, int rank) => e.Status == "playing";

        protected override Dictionary<string, object> ExtraState() => new Dictionary<string, object>
        {
            { "alive", Alive() }, { "crumble", Arena.CrumbleStart },
        };
    }
}
