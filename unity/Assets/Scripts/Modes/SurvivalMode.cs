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

        // ---- 폭탄 돌리기: 한 명이 폭탄을 들고, 밀치면 맞은 사람에게 넘어간다. 시간이 다 되면 든 사람이 멀리 날아간다
        const int BombFirst = 6 * 60, BombGap = 4 * 60, BombMinLeft = 3 * 60;
        const float BlastRadius = 3.5f;
        /// <summary>폭탄을 든 사람 (0 = 없음)</summary>
        public int BombHolder;
        public int BombEnd;
        int _nextBomb, _bombCount, _bombPasses;

        public SurvivalMode() { RoundTicks = 100 * 60; }

        public override string ModeId => "survival";
        /// <summary>돌풍은 이 경기장이 이미 따로 분다 (겹치지 않게 뺀다)</summary>
        public override string[] EventPool => new[] { "아이템 폭풍", "부스트 출발", "보호막 출발", BrawlEvent, ChaosRules.LowGravity, ChaosRules.Slippery, ChaosRules.BigHead };
        public override string Title => "최후의 생존자";
        public override string RulesText => "폭탄을 들면 밀쳐서(E) 남에게 넘겨요! 터지면 멀리 날아가요. 흔들리는 타일은 피하고, 돌풍엔 반대로 걸어요. 빨간 막대는 점프·파란 막대는 점프 금지! 목숨 " + StartLives + "개";

        SurvivalArenaMap Arena => (SurvivalArenaMap)Map;

        /// <summary>섬이 좁아서 조금 약하게 (그래도 가장자리 쪽이면 떨어진다)</summary>
        protected override float ShovePower => 10.5f;

        /// <summary>쇼 결승은 목숨 하나</summary>
        int StartLives => Show != null && Show.Final ? 1 : Lives;

        protected override void InitEntry(Entry e)
        {
            e.Data["out_tick"] = 0;
            e.Data["lives"] = StartLives;
        }

        /// <summary>쇼: 남은 사람이 통과 인원 이하가 되면 끝 (모두 통과)</summary>
        protected override bool ShowDecided() => ShowQualify > 0 && _startedWith > ShowQualify && Alive() <= ShowQualify;

        protected override void OnRoundStart()
        {
            _startedWith = PlayingEntries().Count;
            _stage = 0;
            Arena.CrumbleStart = RoundStartTick;
            BombHolder = _bombCount = 0;
            _nextBomb = Tick + BombFirst;
            Dirty = true;
        }

        protected override void OnReset()
        {
            Arena.CrumbleStart = 0;
            BombHolder = 0;
        }

        protected override void ModeTick()
        {
            BombTick();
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

        /// <summary>폭탄이 터질 때까지 걸리는 시간: 점점 짧아진다 (11 → 7초)</summary>
        int Fuse => Mathf.Max(7, 11 - _bombCount) * 60;

        void BombTick()
        {
            if (BombHolder != 0)
            {
                // 든 사람이 나갔거나 탈락했으면 없던 일로
                if (!Entries.TryGetValue(BombHolder, out Entry h) || h.Status != "playing") DropBomb();
                else if (Tick >= BombEnd) Explode(h);
                return;
            }
            if (Tick < _nextBomb) return;
            // 목숨이 많은 사람 중에서 고른다
            List<Entry> alive = Entries.Values.Where(e => e.Status == "playing").ToList();
            if (alive.Count < 2) return;
            int most = alive.Max(e => e.I("lives"));
            alive = alive.Where(e => e.I("lives") == most).ToList();
            Entry pick = alive[Rng.Next(alive.Count)];
            BombHolder = pick.PeerId;
            BombEnd = Tick + Fuse;
            _bombPasses = 0;
            Dirty = true;
            Announce($"{pick.Nickname}에게 폭탄! {Fuse / 60}초 뒤 터져요");
            _bombCount++; // 다음 폭탄은 더 빨리
        }

        void DropBomb()
        {
            BombHolder = 0;
            _nextBomb = Tick + BombGap;
            Dirty = true;
        }

        void Explode(Entry h)
        {
            Vector3 at = Server.GetPlayerPos(h.PeerId);
            var hit = new List<int>();
            Vector3 Away(Vector3 d)
            {
                d.y = 0f;
                return d.magnitude > 0.3f ? d.normalized : Quaternion.Euler(0f, Rng.Next(360), 0f) * Vector3.forward;
            }
            if (Server.KnockPlayer(h.PeerId, Away(at) * 15f + Vector3.up * 9f, 1.1f)) hit.Add(h.PeerId);
            else Server.NotifyPlayer(h.PeerId, "!보호막이 폭발을 막았다!");
            foreach (Entry o in Entries.Values)
            {
                if (o == h || o.Status != "playing") continue;
                Vector3 d = Server.GetPlayerPos(o.PeerId) - at;
                if (d.magnitude > BlastRadius) continue;
                if (Server.KnockPlayer(o.PeerId, Away(d) * 9f + Vector3.up * 6f, 0.7f)) hit.Add(o.PeerId);
            }
            Server.ShowHit("boom", h.PeerId, hit);
            Announce($"펑! {h.Nickname}의 폭탄이 터졌다!");
            DropBomb();
        }

        protected override void OnShoved(Entry from, Entry to)
        {
            if (from.PeerId != BombHolder) return;
            BombHolder = to.PeerId;
            BombEnd = Mathf.Max(BombEnd, Tick + Mathf.Max(60, BombMinLeft - 20 * _bombPasses++)); // 받자마자 터지지는 않게 (주고받을수록 짧아져 끝없이 늘어나지 않는다)
            Dirty = true;
            Server.NotifyPlayer(from.PeerId, $"!{to.Nickname}에게 폭탄을 넘겼다!");
            Server.NotifyPlayer(to.PeerId, $"!{from.Nickname}이(가) 폭탄을 넘겼다! 빨리 밀쳐요");
        }

        public override Vector3? OnFell(int peerId)
        {
            if (peerId == BombHolder) DropBomb();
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
            { "bomb", BombHolder }, { "bomb_end", BombEnd },
        };
    }
}
