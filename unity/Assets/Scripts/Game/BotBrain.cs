using System;
using System.Collections.Generic;
using PartyWorld.Auth;
using PartyWorld.Maps;
using PartyWorld.Modes;
using PartyWorld.Net;
using PartyWorld.Player;
using UnityEngine;

namespace PartyWorld.Game
{
    /// <summary>
    /// 미니게임 빈자리를 채우는 컴퓨터 상대. 사람과 똑같이 "입력"만 만들고 이동·판정은 같은 규칙을 탄다 (특혜 없음).
    /// 서버(GameServer)와 오프라인 연습(OfflineHost)이 함께 쓴다.
    /// 봇마다 실력이 달라 출발 반응, 달리는 속도, 장애물을 못 보고 맞는 비율이 다르다.
    /// </summary>
    public class BotBrain
    {
        public const int FirstId = 900001;
        static readonly string[] Names = { "토리봇", "몽실봇", "콩이봇", "보리봇", "두부봇", "감자봇", "라떼봇", "쿠키봇" };

        public readonly int Id;
        public readonly string Nickname;
        public readonly int Color, Hat;
        /// <summary>0 = 서툼, 1 = 잘함</summary>
        public float Skill { get; private set; }

        readonly System.Random _rng;
        int _startDelay;
        int _hintSeen = -1000;
        bool _missHint;
        int _stuckTicks;
        Vector3 _progressPos;
        int _progressTick;
        int _wanderUntil;
        Vector2 _wanderDir;
        float[] _coin;
        int _coinUntil;
        int _chaseId, _chaseUntil, _nextChase;
        int _nextShove;
        int _bombSeen;
        string _held = "";
        int _heldAt, _useDelay;
        float _pace = 1f;
        int _nextPace;
        string _phase = "";
        int _emoteAt;

        /// <summary>
        /// 봇 몸 색: 원래 차례의 색부터 보면서, 사람과 헷갈리게 비슷하거나 다른 봇이 이미 쓰는 색은 건너뛴다.
        /// 사람이 많아 그런 색이 없으면 아무도 쓰지 않는 색, 그것도 없으면 원래 차례의 색.
        /// </summary>
        public static int PickColor(int index, ICollection<int> people, ICollection<int> bots)
        {
            const int n = Appearance.FreeColors;
            int unused = -1;
            for (int k = 0; k < n; k++)
            {
                int c = (index + k) % n;
                if (bots.Contains(c) || people.Contains(c)) continue;
                if (unused < 0) unused = c;
                bool similar = false;
                foreach (int p in people) similar |= Appearance.LooksAlike(c, p);
                if (!similar) return c;
            }
            return unused >= 0 ? unused : index % n;
        }

        public BotBrain(int index, System.Random rng, int color = -1)
        {
            _rng = new System.Random(rng.Next());
            Id = FirstId + index;
            Nickname = Names[index % Names.Length];
            Color = color >= 0 ? color : index % 8;
            Hat = index % 5;
            _index = index;
            StartRound(0);
        }

        /// <summary>판 시작: 이번 판 실력을 정한다</summary>
        public void StartRound(int roundStartTick)
        {
            // 한 방의 봇 실력이 고르게 섞이게 (잘함·서툼·보통), 판 시작 틱으로 돌려 판마다 잘하는 봇이 바뀐다
            int tier = ((_index + roundStartTick) % 3 + 3) % 3;
            Skill = Mathf.Clamp01(Tiers[tier] + (float)(_rng.NextDouble() - 0.5) * 0.2f);
        }

        static readonly float[] Tiers = { 0.85f, 0.25f, 0.55f };
        readonly int _index;

        float Roll() => (float)_rng.NextDouble();

        /// <summary>이번 틱의 입력. state = 모드 공개 상태(조금 늦어도 된다)</summary>
        public PlayerInputFrame Think(PlayerBody body, GameMap map, GameMode mode, Dictionary<string, object> state, int tick)
        {
            var inp = new PlayerInputFrame();
            if (_phase != mode.Phase)
            {
                _phase = mode.Phase;
                if (_phase == "playing") StartRound(mode.RoundStartTick);
                _startDelay = tick + _rng.Next(6, 40);
                _emoteAt = _phase == "results" ? tick + _rng.Next(20, 120) : 0;
                _progressTick = tick;
                _progressPos = body.transform.position;
                _nextChase = tick + _rng.Next(240, 600);
                _chaseUntil = _wanderUntil = 0;
                _coin = null;
            }
            if (body.Frozen || body.StunTime > 0f || tick < _startDelay) return inp;
            if (mode.Phase != "playing" || !mode.Entries.TryGetValue(Id, out Entry me) || me.Status != "playing") return inp;

            Vector3 pos = body.transform.position;
            Vector3? goal = Goal(pos, map, mode, state, tick);
            if (mode is CoopMode jelly) ShoveJelly(ref inp, body, jelly, tick);
            else if (!(mode is TeamBallMode ball && KickBall(ref inp, body, ball, tick))) Shove(ref inp, pos, mode, tick);
            if (mode.MysteryItems) UseItem(ref inp, body, mode, tick);
            if (goal == null) return inp;

            var to = new Vector2(goal.Value.x - pos.x, goal.Value.z - pos.z);
            bool far = to.magnitude > 0.6f;
            Vector2 dir = far ? to.normalized : Vector2.zero;
            if (to.magnitude > 1.5f) CheckProgress(pos, tick);
            else Progressed(pos, tick);
            bool wander = tick < _wanderUntil;
            if (wander) dir = _wanderDir;
            inp.SetMove(dir * Pace(mode, tick));

            float speed = new Vector2(body.Velocity.x, body.Velocity.z).magnitude;
            _stuckTicks = far && speed < 1.5f ? _stuckTicks + 1 : 0;
            inp.Jump = _stuckTicks > 8 || wander || goal.Value.y - pos.y > 0.8f || (Race(mode) && to.magnitude > 1.5f && tick % 40 == Id % 40);

            int hint = map.BotHint(pos, new Vector3(dir.x, 0f, dir.y), tick + 1);
            if (hint == 0 && TrapAhead(pos, dir, mode)) hint = 1;
            if (hint != 0)
            {
                // 장애물을 새로 만날 때마다 한 번만 정한다: 못 보고 맞거나, 제때 피하거나
                if (tick - _hintSeen > 20) _missHint = Roll() < MissChance(mode);
                _hintSeen = tick;
                if (hint == 1 && !_missHint) inp.Jump = true;
                else if (hint == 2 && !_missHint)
                {
                    inp.SetMove(Vector2.zero);
                    inp.Jump = false;
                    _stuckTicks = 0;
                    Progressed(pos, tick);
                }
            }
            return inp;
        }

        /// <summary>지금 할 감정표현 번호 (-1 = 없음). 결과 화면에서 한 번: 이기면 만세, 지면 아쉬워하기나 손 흔들기</summary>
        public int TakeEmote(GameMode mode, int tick)
        {
            if (_emoteAt == 0 || tick < _emoteAt) return -1;
            _emoteAt = 0;
            foreach (Dictionary<string, object> r in mode.LastResults)
            {
                if ((int)MiniJson.Long(r, "peer_id") == Id) return r["win"] is bool w && w ? _rng.Next(1, 3) : _rng.Next(2) * 3;
            }
            return -1;
        }

        static bool Race(GameMode mode) => mode is ObstacleRaceMode || mode is RacingMode;

        float MissChance(GameMode mode)
        {
            if (mode is CoopMode) return 0.03f;
            return mode is SurvivalMode ? Mathf.Lerp(0.12f, 0.03f, Skill) : Mathf.Lerp(0.3f, 0.08f, Skill);
        }

        /// <summary>달리는 세기. 레이스에서 사람보다 앞서 있으면 조금 늦춰 끝까지 접전이 되게 한다</summary>
        float Pace(GameMode mode, int tick)
        {
            if (tick < _nextPace) return _pace;
            _nextPace = tick + 30;
            _pace = Mathf.Lerp(0.86f, 1f, Skill);
            if (mode is CoopMode || mode is SurvivalMode || mode is TileFloorMode || mode is TeamBallMode) _pace = 1f;
            else if (Race(mode) && mode.IsAheadOfHumans(Id)) _pace *= 0.9f;
            return _pace;
        }

        // ------------------------------------------------------------------ 어디로 갈까

        Vector3? Goal(Vector3 pos, GameMap map, GameMode mode, Dictionary<string, object> state, int tick)
        {
            if (mode is PartyCoinsMode party) return ChaseGoal(pos, mode, tick) ?? CoinGoal(pos, party, tick);
            if (mode is CoopMode coop) return JellyGoal(pos, coop, map, state, tick);
            if (map is TileFloorMap floor) return TileGoal(pos, floor, mode, state, tick);
            if (mode is RibbonTagMode ribbon) return RibbonGoal(pos, ribbon, (TagGardenMap)map, state, tick);
            if (mode is BombTagMode tag) return BombTagGoal(pos, tag, (TagGardenMap)map, state, tick);
            if (mode is TeamBallMode ballGame) return BallGoal(pos, ballGame);
            if (mode is SurvivalMode survival)
            {
                Vector3? move = BombGoal(pos, survival, map, tick) ?? ChaseGoal(pos, mode, tick);
                if (move != null) return move;
            }
            return map.GetBotTarget(pos, state, Id);
        }

        // ------------------------------------------------------------------ 새 미니게임

        int _tileCall = -1, _tileSeen;
        bool _tileRemember;

        /// <summary>
        /// 타일 바닥: 색을 부르면 조금 뒤(실력에 따라 0.2~0.8초) 그 색 타일로. 기억 타일은 실력에 따라 가끔 잘못 기억한다.
        /// 부르기 전에는 가운데 근처에서 기다린다
        /// </summary>
        Vector3? TileGoal(Vector3 pos, TileFloorMap floor, GameMode mode, Dictionary<string, object> state, int tick)
        {
            TileFloorMap.Call c = floor.CallAt(tick);
            if (c.Index != _tileCall && c.Step == TileFloorMap.Step.Warn)
            {
                _tileCall = c.Index;
                _tileSeen = tick;
                _tileRemember = Roll() < (mode is MemoryTilesMode ? Mathf.Lerp(0.6f, 0.95f, Skill) : Mathf.Lerp(0.9f, 0.99f, Skill));
            }
            bool called = c.Step == TileFloorMap.Step.Warn || c.Step == TileFloorMap.Step.Drop;
            if (!called || tick - _tileSeen < Mathf.Lerp(48f, 12f, Skill)) return called ? (Vector3?)null : floor.GetBotTarget(pos, state, Id);
            Vector3? tile = floor.BotTile(pos, tick, _tileRemember, Id);
            if (tile == null) return null;
            // 이미 맞는 타일 위면 가운데 쪽으로만 살짝 (가장자리에서 밀려 떨어지지 않게)
            return tile.Value - Vector3.up * 0.5f;
        }

        /// <summary>리본 뺏기: 리본이 있으면 가까운 술래에게서 달아나고, 없으면 가까운 리본 주인을 쫓는다</summary>
        Vector3? RibbonGoal(Vector3 pos, RibbonTagMode mode, TagGardenMap garden, Dictionary<string, object> state, int tick)
        {
            bool mine = mode.HasRibbon(Id);
            Vector3? best = null;
            float bestD = float.PositiveInfinity;
            foreach (Entry e in mode.Entries.Values)
            {
                if (e.PeerId == Id || e.Status != "playing" || mode.HasRibbon(e.PeerId) == mine) continue;
                Vector3 p = mode.Server.GetPlayerPos(e.PeerId);
                float d = Flat(p - pos);
                if (d >= bestD) continue;
                bestD = d;
                best = p;
            }
            if (!mine) return best ?? garden.GetBotTarget(pos, state, Id);
            if (best == null || bestD > 7f) return garden.GetBotTarget(pos, state, Id);
            Vector3 away = pos - best.Value;
            away.y = 0f;
            away = away.magnitude > 0.05f ? away.normalized : Vector3.forward;
            Vector3 to = garden.ClampInside(pos + away * 4f);
            // 벽에 몰리면 옆으로 돌아 빠져나간다
            if (Flat(to - pos) < 2f) to = garden.ClampInside(pos + Quaternion.Euler(0f, Id % 2 == 0 ? 80f : -80f, 0f) * away * 4f);
            return to;
        }

        /// <summary>폭탄 돌리기: 들고 있으면 가까운 사람을 쫓고, 아니면 든 사람에게서 달아난다</summary>
        Vector3? BombTagGoal(Vector3 pos, BombTagMode mode, TagGardenMap garden, Dictionary<string, object> state, int tick)
        {
            if (mode.BombHolder != _bombSeen)
            {
                _bombSeen = mode.BombHolder;
                if (_bombSeen == Id) _nextShove = tick + _rng.Next(10, 30 + (int)(40 * (1f - Skill)));
            }
            if (mode.BombHolder == Id)
            {
                Vector3? near = null;
                float nearD = float.PositiveInfinity;
                foreach (Entry e in mode.Entries.Values)
                {
                    if (e.PeerId == Id || e.Status != "playing") continue;
                    Vector3 p = mode.Server.GetPlayerPos(e.PeerId);
                    if (Flat(p - pos) >= nearD) continue;
                    nearD = Flat(p - pos);
                    near = p;
                }
                return near;
            }
            if (mode.BombHolder == 0) return garden.GetBotTarget(pos, state, Id);
            Vector3 away = pos - mode.Server.GetPlayerPos(mode.BombHolder);
            away.y = 0f;
            if (away.magnitude > 8f) return garden.GetBotTarget(pos, state, Id);
            away = away.magnitude > 0.05f ? away.normalized : Vector3.forward;
            Vector3 to = garden.ClampInside(pos + away * 4f);
            if (Flat(to - pos) < 2f) to = garden.ClampInside(pos + Quaternion.Euler(0f, Id % 2 == 0 ? 80f : -80f, 0f) * away * 4f);
            return to;
        }

        /// <summary>
        /// 팀 공놀이: 공 뒤(상대 골대 반대쪽)로 돌아가서 골대 쪽으로 민다. 팀에 봇이 둘 이상이면 번호가 큰 봇은 우리 진영에 공이 오면 지킨다
        /// </summary>
        Vector3? BallGoal(Vector3 pos, TeamBallMode mode)
        {
            int team = mode.TeamOf(Id), s = TeamBallMode.AttackSign(team);
            var b = new Vector2(mode.BallPos.x, mode.BallPos.y);
            var me = new Vector2(pos.x, pos.z);
            var goal = new Vector2(0f, s * BallFieldMap.HalfLength);
            Vector2 toGoal = (goal - b).normalized;
            int mates = 0, higher = 0;
            foreach (Entry e in mode.Entries.Values)
            {
                if (e.Status != "playing" || e.I("team") != team || !IsBot(e.PeerId)) continue;
                mates++;
                if (e.PeerId > Id) higher++;
            }
            if (mates >= 2 && higher == 0 && b.y * s < 2f)
            {
                var own = new Vector2(0f, -s * BallFieldMap.HalfLength);
                Vector2 guard = own + (b - own) * 0.35f;
                if (Vector2.Distance(me, b) > 3f) return new Vector3(guard.x, 0f, guard.y);
            }
            Vector2 behind = b - toGoal * 1.7f;
            Vector2 rel = b - me;
            bool lined = rel.magnitude < 4f && Vector2.Dot(rel.normalized, toGoal) > 0.75f;
            Vector2 target = lined || Vector2.Distance(me, behind) < 0.9f ? b + toGoal * 1.5f : behind;
            // 공을 돌아가는 길이면 공을 건드리지 않게 옆으로 비켜 간다
            if (!lined && Vector2.Dot(rel, toGoal) < 0f && rel.magnitude < 2.6f)
            {
                Vector2 side = new Vector2(toGoal.y, -toGoal.x) * (Vector2.Dot(new Vector2(toGoal.y, -toGoal.x), -rel) >= 0f ? 1f : -1f);
                target = b + side * 2.2f - toGoal * 1f;
            }
            return new Vector3(target.x, 0f, target.y);
        }

        /// <summary>공이 앞에 있고 골대 쪽을 보고 있으면 세게 찬다. 찼으면 true</summary>
        bool KickBall(ref PlayerInputFrame inp, PlayerBody body, TeamBallMode mode, int tick)
        {
            if (tick < _nextShove) return false;
            Vector3 pos = body.transform.position;
            var d = new Vector2(mode.BallPos.x - pos.x, mode.BallPos.y - pos.z);
            if (d.magnitude > 2.4f) return false;
            Vector3 f3 = Quaternion.Euler(0f, body.FacingYaw, 0f) * Vector3.forward;
            var f = new Vector2(f3.x, f3.z);
            var toGoal = new Vector2(0f, TeamBallMode.AttackSign(mode.TeamOf(Id)) * BallFieldMap.HalfLength) - new Vector2(mode.BallPos.x, mode.BallPos.y);
            if (Vector2.Dot(f, d.normalized) < 0.5f || Vector2.Dot(f, toGoal.normalized) < 0.4f) return false;
            inp.Interact = true;
            _nextShove = tick + GameMode.ShoveCooldownTicks + _rng.Next(10, 30 + (int)(60 * (1f - Skill)));
            return true;
        }

        /// <summary>가치가 크고 가까운 보물. 봇마다 조금씩 다르게 골라 한곳에 몰리지 않는다</summary>
        Vector3? CoinGoal(Vector3 pos, PartyCoinsMode mode, int tick)
        {
            if (_coin == null || _coin[3] < 0.5f || tick >= _coinUntil)
            {
                float[] skip = _coin != null && _coin[3] > 0.5f ? _coin : null; // 4초 넘게 못 주운 것은 포기
                _coin = null;
                float best = 0f;
                foreach (float[] c in mode.Coins)
                {
                    // 높은 발판의 보석과 숨은 상자는 사람이 찾는 재미로 남겨 둔다
                    if (c == skip || c[3] < 0.5f || c[1] > 3f || c[4] >= 10f) continue;
                    float d = Vector3.Distance(pos, new Vector3(c[0], c[1], c[2]));
                    float want = c[4] / (d + 2f) * Mathf.Lerp(0.6f, 1.4f, Roll());
                    if (want <= best) continue;
                    best = want;
                    _coin = c;
                }
                _coinUntil = tick + 240;
            }
            return _coin == null ? (Vector3?)null : new Vector3(_coin[0], _coin[1] - 1f, _coin[2]);
        }

        /// <summary>
        /// 협동: 사람이 선 발판은 비켜 주고 남은 발판을 봇끼리 번호 순으로 나눠 맡는다.
        /// 사람이 발판에 서지도, 젤리를 막지도 않으면 마지막 하나를 사람 몫으로 남긴다 (봇끼리 다 깨 버리지 않게).
        /// </summary>
        Vector3? PlateGoal(CoopMode mode, GameMap map, Dictionary<string, object> state)
        {
            _guard = false;
            var rooms = (CoopRoomsMap)map;
            if (mode.Stage >= rooms.StagePlates.Count) return map.GetBotTarget(Vector3.zero, state, Id);
            Vector3[] plates = rooms.StagePlates[mode.Stage];
            var free = new List<int>(CoopMode.ActivePlates(mode.Stage, mode.Step, mode.Required));
            var bots = new List<int>();
            bool anyHuman = false, humanHelps = false;
            foreach (Entry e in mode.Entries.Values)
            {
                if (e.Status != "playing") continue;
                if (IsBot(e.PeerId))
                {
                    bots.Add(e.PeerId);
                    continue;
                }
                Vector3 p = mode.Server.GetPlayerPos(e.PeerId);
                int on = free.FindIndex(k => Flat(plates[k] - p) < CoopRoomsMap.PlateRadius + 0.3f);
                if (on >= 0) free.RemoveAt(on);
                anyHuman = true;
                humanHelps |= on >= 0 || mode.IsGuarding(e.PeerId);
            }
            if (anyHuman && !humanHelps && free.Count > 0) free.RemoveAt(free.Count - 1);
            bots.Sort();
            foreach (int id in bots)
            {
                if (free.Count == 0) break;
                Vector3 p = mode.Server.GetPlayerPos(id);
                int pick = 0;
                for (int i = 1; i < free.Count; i++)
                {
                    if (Flat(plates[free[i]] - p) < Flat(plates[free[pick]] - p)) pick = i;
                }
                if (id == Id) return plates[free[pick]];
                free.RemoveAt(pick);
            }
            // 남은 봇은 안 빛나는 발판 옆에서 젤리를 기다린다
            _guard = true;
            int[] lit = CoopMode.ActivePlates(mode.Stage, mode.Step, mode.Required);
            for (int k = 0; k < plates.Length; k++)
            {
                if (Array.IndexOf(lit, k) < 0) return plates[k];
            }
            return plates[0];
        }

        bool _guard;

        static CoopMode.Jelly NearestJelly(Vector3 pos, CoopMode mode)
        {
            CoopMode.Jelly best = null;
            foreach (CoopMode.Jelly j in mode.Jellies)
            {
                if (j.FlungBy == 0 && (best == null || Flat(j.At(mode.Tick) - pos) < Flat(best.At(mode.Tick) - pos))) best = j;
            }
            return best;
        }

        /// <summary>협동: 발판을 맡은 봇은 코앞에 온 젤리만, 남는 봇은 방 안의 젤리를 찾아가 밀친다</summary>
        Vector3? JellyGoal(Vector3 pos, CoopMode mode, GameMap map, Dictionary<string, object> state, int tick)
        {
            Vector3? plate = PlateGoal(mode, map, state);
            CoopMode.Jelly j = NearestJelly(pos, mode);
            if (j == null) return plate;
            Vector3 at = j.At(tick), d = at - pos;
            if (tick >= _nextShove && mode.CanShove(Id) && (_guard || Flat(d) < 2.6f)) return at;
            if (!_guard || Flat(d) > 2.6f + j.Radius) return plate;
            // 다시 밀칠 수 있을 때까지 물러난다
            d.y = 0f;
            return ((CoopRoomsMap)map).ClampToRoom(mode.Stage, pos - d.normalized * 3f, 0.6f);
        }

        void ShoveJelly(ref PlayerInputFrame inp, PlayerBody body, CoopMode mode, int tick)
        {
            if (tick < _nextShove) return;
            Vector3 pos = body.transform.position;
            CoopMode.Jelly j = NearestJelly(pos, mode);
            if (j == null) return;
            Vector3 d = j.At(tick) - pos;
            d.y = 0f;
            if (d.magnitude > 2.3f + j.Radius * 0.5f || Vector3.Dot(d.normalized, Quaternion.Euler(0f, body.FacingYaw, 0f) * Vector3.forward) < 0.7f) return;
            inp.Interact = true;
            _nextShove = tick + GameMode.ShoveCooldownTicks + _rng.Next(5, 20 + (int)(70 * (1f - Skill)));
        }

        /// <summary>폭탄: 들었으면 가장 가까운 사람을 쫓아가 넘기고, 아니면 든 사람에게서 물러난다</summary>
        Vector3? BombGoal(Vector3 pos, SurvivalMode mode, GameMap map, int tick)
        {
            if (mode.BombHolder != _bombSeen)
            {
                _bombSeen = mode.BombHolder;
                // 받고 나서 알아차리는 데 걸리는 시간
                if (_bombSeen == Id) _nextShove = tick + _rng.Next(10, 30 + (int)(40 * (1f - Skill)));
            }
            if (mode.BombHolder == 0) return null;
            if (mode.BombHolder != Id)
            {
                Vector3 away = pos - mode.Server.GetPlayerPos(mode.BombHolder);
                away.y = 0f;
                if (away.magnitude > 4.5f || away.magnitude < 0.05f) return null;
                // 바깥으로 몰리면 옆으로 돌아 피한다
                Vector3 to = pos + away.normalized * 3f;
                if (Flat(to) > 6.5f) to = Quaternion.Euler(0f, Id % 2 == 0 ? 50f : -50f, 0f) * pos.normalized * 5f;
                return ((SurvivalArenaMap)map).IsSolidAt(to) ? to : (Vector3?)null;
            }
            Vector3? best = null;
            float bestD = float.PositiveInfinity;
            foreach (Entry e in mode.Entries.Values)
            {
                if (e.PeerId == Id || e.Status != "playing") continue;
                Vector3 p = mode.Server.GetPlayerPos(e.PeerId);
                if (Flat(p - pos) >= bestD) continue;
                bestD = Flat(p - pos);
                best = p;
            }
            return best;
        }

        /// <summary>생존: 가끔 가까운 사람에게 다가가 밀친다. 너무 바깥이면 쫓지 않는다</summary>
        Vector3? ChaseGoal(Vector3 pos, GameMode mode, int tick)
        {
            if (tick >= _nextChase)
            {
                _nextChase = tick + _rng.Next(300, 780);
                float best = 8f;
                _chaseUntil = 0;
                foreach (Entry e in mode.Entries.Values)
                {
                    if (e.PeerId == Id || e.Status != "playing") continue;
                    float d = Flat(mode.Server.GetPlayerPos(e.PeerId) - pos);
                    if (mode is PartyCoinsMode party)
                    {
                        if (e.Score < 3) continue; // 쏟을 것이 없으면 안 쫓는다
                        if (e.PeerId == party.Leader) d *= 0.5f; // 왕관을 먼저 노린다
                    }
                    if (d >= best) continue;
                    best = d;
                    _chaseId = e.PeerId;
                    _chaseUntil = tick + 150;
                }
            }
            if (tick >= _chaseUntil || !mode.Entries.TryGetValue(_chaseId, out Entry t) || t.Status != "playing") return null;
            Vector3 p = mode.Server.GetPlayerPos(_chaseId);
            return mode is PartyCoinsMode || Flat(p) < 8f ? p : (Vector3?)null;
        }

        /// <summary>앞에 상대가 있으면 가끔 밀친다 (규칙·쿨다운은 모드가 정한다)</summary>
        void Shove(ref PlayerInputFrame inp, Vector3 pos, GameMode mode, int tick)
        {
            if (!mode.AllowShove || tick < _nextShove) return;
            foreach (Entry e in mode.Entries.Values)
            {
                if (e.PeerId == Id || e.Status != "playing") continue;
                // 리본 뺏기: 리본이 없을 때 리본 주인만 민다
                bool ribbon = mode is RibbonTagMode;
                if (ribbon && (((RibbonTagMode)mode).HasRibbon(Id) || !((RibbonTagMode)mode).HasRibbon(e.PeerId))) continue;
                Vector3 d = mode.Server.GetPlayerPos(e.PeerId) - pos;
                if (Flat(d) > 2.4f || Mathf.Abs(d.y) > 1.5f) continue;
                inp.Interact = true;
                bool bomb = (mode is SurvivalMode sm && sm.BombHolder == Id) || (mode is BombTagMode bt && bt.BombHolder == Id);
                _nextShove = tick + (bomb || ribbon ? GameMode.ShoveCooldownTicks + _rng.Next(5, 30 + (int)(60 * (1f - Skill))) : _rng.Next(150, 420));
                return;
            }
        }

        /// <summary>들고 있는 아이템을 쓸 때를 고른다: 잠깐 들고 있다가 알맞은 때, 오래 기회가 없으면 그냥 쓴다</summary>
        void UseItem(ref PlayerInputFrame inp, PlayerBody body, GameMode mode, int tick)
        {
            string held = mode.HeldItem(Id);
            if (held != _held)
            {
                _held = held;
                _heldAt = tick;
                _useDelay = _rng.Next(40, 160);
            }
            if (held == "" || tick - _heldAt < _useDelay) return;
            Vector3 pos = body.transform.position;
            Vector3 fwd = Quaternion.Euler(0f, body.FacingYaw, 0f) * Vector3.forward;
            bool good = tick - _heldAt > 480;
            switch (held)
            {
                case "speed": case "shield": good = true; break;
                case "bolt": good |= mode.IsBehindSomeone(Id); break;
                case "shock": good |= Someone(mode, pos, fwd, -1f, 5f); break;
                case "banana": good |= Someone(mode, pos, -fwd, 0.7f, 9f); break;
                case "water": good |= Someone(mode, pos, fwd, 0.9f, 14f); break;
            }
            if (!good) return;
            inp.Use = true;
            _useDelay = 30 + (tick - _heldAt); // 못 썼으면(낭떠러지 등) 잠시 뒤 다시
        }

        bool Someone(GameMode mode, Vector3 pos, Vector3 dir, float minDot, float range)
        {
            foreach (Entry e in mode.Entries.Values)
            {
                if (e.PeerId == Id || e.Status != "playing") continue;
                Vector3 d = mode.Server.GetPlayerPos(e.PeerId) - pos;
                d.y = 0f;
                if (d.magnitude < range && d.magnitude > 0.5f && Vector3.Dot(d.normalized, dir) >= minDot) return true;
            }
            return false;
        }

        static bool TrapAhead(Vector3 pos, Vector2 dir, GameMode mode)
        {
            foreach (GameMode.Trap t in mode.Traps)
            {
                var d = new Vector2(t.Pos.x - pos.x, t.Pos.z - pos.z);
                if (Mathf.Abs(t.Pos.y - pos.y) < 1.5f && d.magnitude < 2.4f && Vector2.Dot(d, dir) > 0f && Mathf.Abs(d.x * dir.y - d.y * dir.x) < 1.1f) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ 막힘 풀기

        void Progressed(Vector3 pos, int tick)
        {
            _progressPos = pos;
            _progressTick = tick;
        }

        /// <summary>2.5초 동안 1.5m도 못 갔으면 잠깐 아무 방향으로나 뛰어 빠져나온다</summary>
        void CheckProgress(Vector3 pos, int tick)
        {
            if (Flat(pos - _progressPos) > 1.5f)
            {
                Progressed(pos, tick);
                return;
            }
            if (tick - _progressTick < 150) return;
            Progressed(pos, tick);
            float a = Roll() * Mathf.PI * 2f;
            _wanderDir = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
            _wanderUntil = tick + 30;
        }

        static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        public static bool IsBot(int peerId) => peerId >= FirstId;
    }
}
