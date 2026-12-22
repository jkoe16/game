using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PartyWorld.Auth;
using PartyWorld.Game;
using PartyWorld.Maps;
using PartyWorld.Modes;
using UnityEngine;
using UnityEngine.TestTools;

namespace PartyWorld.Tests
{
    /// <summary>
    /// 새 미니게임 4종 (색깔 발판 · 기억 타일 · 리본 뺏기 · 팀 공놀이)과 새 광장:
    /// 규칙은 가짜 서버로 틱을 직접 돌려 확인하고, 봇과 함께 하는 오프라인 판은 실제 클라이언트로 돌려 본다.
    /// </summary>
    public class NewMinigamePlayTests
    {
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            foreach (var go in Object.FindObjectsByType<GameObject>())
            {
                if (go.transform.parent == null) Object.Destroy(go);
            }
            yield return null;
        }

        class Host : IModeHost
        {
            public readonly Dictionary<int, Vector3> Pos = new Dictionary<int, Vector3>();
            public readonly List<(int id, string text)> Notices = new List<(int, string)>();
            public readonly List<int> Knocked = new List<int>();
            public Vector3 GetPlayerPos(int id) => Pos.TryGetValue(id, out Vector3 p) ? p : Vector3.zero;
            public void TeleportPlayer(int id, Vector3 pos) => Pos[id] = pos;
            public void GiveItem(int id, string kind, float secs) { }
            public bool KnockPlayer(int id, Vector3 impulse, float stun)
            {
                Knocked.Add(id);
                return true;
            }
            public void NotifyPlayer(int id, string text) => Notices.Add((id, text));
            public void ShowHit(string kind, int from, List<int> targets) { }
            public void TransferPlayer(int id, string route, string target) { }
            public void TransferAll(string route, string target) { }
            public void TransferGroup(List<int> ids, string route, string target) { }
        }

        static GameMap MakeMap(string id) => ModeRegistry.CreateMap(id, new GameObject("root").transform);

        static Dictionary<string, object> CoinState(Vector3 coin) => new Dictionary<string, object>
        {
            { "extra", new Dictionary<string, object> { { "coins", new List<object> { new List<object> { coin.x, coin.y, coin.z, 1.0, 3.0 } } } } },
        };

        /// <summary>
        /// 높은 발판(꼭대기 3.0, 점프로는 약 1.9까지)의 보물: 봇이 벽에 붙어 계속 뛰기만 하던 문제.
        /// 땅에서는 비탈 밑으로, 비탈 위에서는 비탈 꼭대기로, 발판 위에서는 보물로 간다.
        /// </summary>
        [Test]
        public void BotsClimbTheRampToTheHighPlatformInsteadOfJumpingAtTheWall()
        {
            var map = (CoinArenaMap)MakeMap("coin_arena");
            Vector3 gem = map.PlatformGem(1);
            var state = CoinState(gem);

            Vector3 t = map.GetBotTarget(new Vector3(3.55f, 0f, -7f), state, 1).Value; // 서쪽 벽에 붙은 자리
            Assert.Less(t.y, 0.5f, "벽 너머 높은 곳이 아니라 땅 위 비탈 밑으로");
            Assert.Greater(t.z, 3f, "비탈은 발판 남쪽(+z)에서 올라간다");
            Assert.AreEqual(7f, t.x, 1f);

            Vector3 up = map.GetBotTarget(new Vector3(7f, 1.2f, 1f), state, 1).Value; // 비탈 중간
            Assert.Less(up.z, -3f, "비탈 위에서는 꼭대기 쪽으로");
            Assert.AreEqual(7f, up.x, 1f);

            Vector3 top = map.GetBotTarget(new Vector3(7f, 3f, -5f), state, 1).Value; // 발판 위
            Assert.AreEqual(gem.x, top.x, 0.01f);
            Assert.AreEqual(gem.z, top.z, 0.01f);
        }

        [Test]
        public void LowPlatformIsStillReachedByJumping()
        {
            var map = (CoinArenaMap)MakeMap("coin_arena");
            Vector3 gem = map.PlatformGem(0); // 꼭대기 1.6: 점프로 오른다
            Vector3 t = map.GetBotTarget(new Vector3(-3f, 0f, 7f), CoinState(gem), 1).Value;
            Assert.AreEqual(gem.x, t.x, 0.01f);
            Assert.AreEqual(gem.z, t.z, 0.01f);
        }

        /// <summary>모드를 만들어 n명을 넣고 경기 시작까지 (대기·카운트다운 0초)</summary>
        static GameMode Start(string modeId, int n, Host host, float roundSec = 120f, string show = null)
        {
            GameMode m = ModeRegistry.CreateMode(show ?? modeId);
            m.Setup(host, MakeMap(ModeRegistry.Modes[modeId].MapId), new ModeConfig { MinPlayers = 1, WaitSec = 0f, CountdownSec = 0f, RoundSec = roundSec, ResultsSec = 1f });
            for (int i = 1; i <= n; i++) host.Pos[i] = m.OnPlayerJoined(i, "P" + i);
            for (int t = 1; t <= 5 && m.Phase != "playing"; t++) m.ServerTick(t);
            Assert.AreEqual("playing", m.Phase);
            return m;
        }

        static void Step(GameMode m, int ticks = 1)
        {
            for (int i = 0; i < ticks; i++) m.ServerTick(m.Tick + 1);
        }

        /// <summary>결과 화면이 나올 때까지 (최대 ticks) — 결과가 지나 다음 판이 시작되지 않게 거기서 멈춘다</summary>
        static void StepUntilResults(GameMode m, int ticks)
        {
            for (int i = 0; i < ticks && m.Phase != "results"; i++) m.ServerTick(m.Tick + 1);
        }

        // ------------------------------------------------------------------ 타일 바닥

        [Test]
        public void TileCallsAreTheSameOnServerAndClient()
        {
            var a = (TileFloorMap)MakeMap("color_grid");
            var b = (TileFloorMap)MakeMap("color_grid");
            a.SetSeed(1234);
            b.ApplyModeState(new Dictionary<string, object>
            {
                { "extra", new Dictionary<string, object> { { "tiles", new Dictionary<string, object> { { "start", 600L }, { "seed", 1234L } } } } },
            });
            a.Start = 600;
            Assert.AreEqual(49, a.TileCount);
            for (int tick = 600; tick < 600 + 90 * 60; tick += 7)
            {
                TileFloorMap.Call ca = a.CallAt(tick), cb = b.CallAt(tick);
                Assert.AreEqual(ca.Step, cb.Step);
                Assert.AreEqual(ca.Index, cb.Index);
                Assert.AreEqual(ca.Target, cb.Target);
                for (int i = 0; i < a.TileCount; i += 5) Assert.AreEqual(a.TileSolid(i, tick), b.TileSolid(i, tick), $"타일 {i} 틱 {tick}");
            }
        }

        [Test]
        public void OnlyTheCalledColorStaysDuringTheDrop()
        {
            var map = (TileFloorMap)MakeMap("color_grid");
            map.SetSeed(77);
            map.Start = 60;
            int tick = 60;
            TileFloorMap.Call c = map.CallAt(tick);
            while (c.Step != TileFloorMap.Step.Drop) c = map.CallAt(++tick);
            int[] colors = map.ColorsOf(c.Index);
            int solid = 0;
            for (int i = 0; i < map.TileCount; i++)
            {
                Assert.AreEqual(colors[i] == c.Target, map.TileSolid(i, tick), $"타일 {i}");
                if (map.TileSolid(i, tick)) solid++;
            }
            Assert.GreaterOrEqual(solid, 9, "부른 색 타일이 넉넉하다 (49칸 / 5색)");
            // 떨어짐이 끝나면 모두 돌아온다
            while (map.CallAt(tick).Step == TileFloorMap.Step.Drop) tick++;
            for (int i = 0; i < map.TileCount; i++) Assert.IsTrue(map.TileSolid(i, tick));
            // 색깔 발판은 갈수록 빨리 부른다
            TileFloorMap.Call early = map.CallAt(60 + 10 * 60);
            Assert.GreaterOrEqual(early.Index, 0);
        }

        [Test]
        public void MemoryTilesShowThenHideBeforeCalling()
        {
            var map = (TileFloorMap)MakeMap("memory_grid");
            map.SetSeed(5);
            map.Start = 60;
            Assert.AreEqual(25, map.TileCount);
            var order = new List<TileFloorMap.Step>();
            for (int tick = 60; tick < 60 + 20 * 60; tick++)
            {
                TileFloorMap.Step s = map.CallAt(tick).Step;
                if (order.Count == 0 || order[order.Count - 1] != s) order.Add(s);
            }
            CollectionAssert.IsSubsetOf(new[] { TileFloorMap.Step.Intro, TileFloorMap.Step.Show, TileFloorMap.Step.Hide, TileFloorMap.Step.Warn, TileFloorMap.Step.Drop, TileFloorMap.Step.Rest }, order);
            Assert.AreEqual(TileFloorMap.Step.Show, order[1], "먼저 보여 주고");
            Assert.AreEqual(TileFloorMap.Step.Hide, order[2], "가린 뒤");
            Assert.AreEqual(TileFloorMap.Step.Warn, order[3], "색을 부른다");
            Assert.IsNotNull(map.HudLine(60 + 3 * 60), "보여 주는 동안 안내가 나온다");
        }

        [Test]
        public void FallingOffTheTilesIsOutAndLastOneWins([Values("color_floor", "memory_tiles")] string id)
        {
            var host = new Host();
            GameMode m = Start(id, 3, host);
            var floor = (TileFloorMap)m.Map;
            Assert.AreEqual(m.RoundStartTick, floor.Start, "라운드가 시작되면 타일 시간표가 돈다");
            var extra = MiniJson.Obj(m.PublicState(), "extra");
            Assert.IsNotNull(MiniJson.Obj(extra, "tiles"), "클라이언트가 같은 시간표를 계산할 값");
            Assert.IsNull(m.OnFell(2), "떨어지면 탈락 (관전석으로)");
            Step(m);
            Assert.AreEqual("playing", m.Phase, "아직 2명");
            Assert.IsNull(m.OnFell(3));
            Step(m);
            Assert.AreEqual("results", m.Phase, "한 명 남으면 끝");
            Assert.AreEqual(1, MiniJson.Long(m.LastResults[0], "peer_id"));
            Assert.IsTrue((bool)m.LastResults[0]["win"]);
            Assert.IsFalse((bool)m.LastResults[1]["win"]);
        }

        [Test]
        public void ShowColorRoundEndsWhenOnlyQualifiersRemain()
        {
            var host = new Host();
            GameMode m = Start("color_floor", 5, host, 120f, "show_color");
            Assert.AreEqual(4, m.ShowQualify);
            m.OnFell(5);
            Step(m);
            Assert.AreEqual("results", m.Phase);
            Assert.AreEqual(4, m.LastResults.Count(r => (bool)r["qualified"]));
        }

        // ------------------------------------------------------------------ 리본 뺏기

        [Test]
        public void ShovingARibbonHolderStealsTheRibbon()
        {
            var host = new Host();
            var m = (RibbonTagMode)Start("ribbon_tag", 4, host);
            List<int> holders = m.Holders.ToList();
            Assert.AreEqual(2, holders.Count, "4명이면 리본 2개");
            int holder = holders[0], other = holders[1];
            int chaser = m.Entries.Keys.First(id => !holders.Contains(id));
            host.Pos[chaser] = Vector3.zero;
            host.Pos[holder] = new Vector3(0, 0, 1.5f);
            host.Pos[other] = new Vector3(20, 0, 0);
            CollectionAssert.Contains(m.Shove(chaser, 0f), holder);
            Assert.IsTrue(m.HasRibbon(chaser), "밀친 사람이 리본을 가진다");
            Assert.IsFalse(m.HasRibbon(holder), "밀린 사람은 리본을 잃는다");
            Assert.AreEqual(2, m.Holders.Count(), "리본 수는 그대로");
            Assert.IsTrue(host.Notices.Any(n => n.id == chaser && n.text.Contains("뺏었다")));

            // 바로 되찾기는 못 한다 (2초 안전)
            m.Tick += GameMode.ShoveCooldownTicks;
            host.Pos[holder] = Vector3.zero;
            host.Pos[chaser] = new Vector3(0, 0, 1.5f);
            CollectionAssert.DoesNotContain(m.Shove(holder, 0f), chaser);
            Assert.IsTrue(m.HasRibbon(chaser));

            var ribbons = (List<object>)MiniJson.Obj(m.PublicState(), "extra")["ribbons"];
            CollectionAssert.Contains(ribbons.Select(o => System.Convert.ToInt32(o)), chaser, "화면에 리본을 그릴 목록");
        }

        [Test]
        public void RibbonHoldersWinWhenTimeRunsOut()
        {
            var host = new Host();
            var m = (RibbonTagMode)Start("ribbon_tag", 7, host, 3f, "show_ribbon");
            Assert.AreEqual(5, m.Holders.Count(), "쇼에서는 리본 수 = 통과 인원");
            List<int> holders = m.Holders.ToList();
            StepUntilResults(m, 4 * 60);
            Assert.AreEqual("results", m.Phase);
            foreach (var r in m.LastResults)
            {
                int id = (int)MiniJson.Long(r, "peer_id");
                Assert.AreEqual(holders.Contains(id), (bool)r["win"], $"P{id}");
                Assert.AreEqual(holders.Contains(id), (bool)r["qualified"], $"P{id} 통과");
            }
        }

        // ------------------------------------------------------------------ 팀 공놀이

        [Test]
        public void TeamsSplitOnTheirOwnSides()
        {
            var host = new Host();
            var m = (TeamBallMode)Start("team_ball", 4, host);
            var teams = m.Entries.Values.GroupBy(e => e.I("team")).ToDictionary(g => g.Key, g => g.Count());
            Assert.AreEqual(2, teams[0]);
            Assert.AreEqual(2, teams[1]);
            foreach (Entry e in m.Entries.Values)
            {
                float z = host.Pos[e.PeerId].z;
                Assert.AreEqual(e.I("team") == 0 ? -1f : 1f, Mathf.Sign(z), $"P{e.PeerId} 우리 진영에서 출발");
            }
        }

        [Test]
        public void RunningIntoTheBallPushesItAndKickSendsItFlying()
        {
            var host = new Host();
            var m = (TeamBallMode)Start("team_ball", 2, host);
            foreach (int id in m.Entries.Keys) host.Pos[id] = new Vector3(8f, 0f, -12f + id); // 공에서 멀리
            m.BallPos = Vector2.zero;
            m.BallVel = Vector2.zero;
            // P1 이 -z 쪽에서 공을 향해 달려온다
            host.Pos[1] = new Vector3(0f, 0f, -2f);
            Step(m);
            for (int i = 0; i < 20 && m.BallVel == Vector2.zero; i++)
            {
                host.Pos[1] += new Vector3(0f, 0f, 6.5f / 60f);
                Step(m);
            }
            Assert.Greater(m.BallVel.y, 3f, "몸으로 밀면 앞으로 굴러간다");
            // 밀치기: 세게
            m.BallPos = new Vector2(0f, 1f);
            m.BallVel = Vector2.zero;
            host.Pos[1] = Vector3.zero;
            m.Tick += GameMode.ShoveCooldownTicks * 2;
            m.Shove(1, 0f);
            Assert.Greater(m.BallVel.magnitude, 15f, "밀치기는 세게 찬다");
        }

        [Test]
        public void BallInTheGoalScoresAndBallComesBack()
        {
            var host = new Host();
            var m = (TeamBallMode)Start("team_ball", 2, host);
            foreach (int id in m.Entries.Keys) host.Pos[id] = new Vector3(-6f, 0f, 10f); // 공이 지나가는 길에서 멀리
            m.BallPos = new Vector2(0f, BallFieldMap.HalfLength - 1f);
            m.BallVel = new Vector2(0f, 10f);
            Step(m, 60);
            Assert.AreEqual(1, m.Score[0], "+z 골대에 들어가면 빨강 득점");
            Assert.AreEqual(0, m.Score[1]);
            Assert.AreEqual(Vector2.zero, m.BallPos, "공은 가운데로");
            Assert.IsTrue(host.Notices.Any(n => n.text.Contains("빨강 팀 골")));
            // 옆벽은 튕긴다
            m.BallPos = new Vector2(BallFieldMap.HalfWidth - 1.5f, 0f);
            m.BallVel = new Vector2(8f, 0f);
            Step(m, 3 * 60);
            Assert.Less(m.BallVel.x, 0f, "옆벽에서 튕겨 돌아온다");
            Assert.LessOrEqual(Mathf.Abs(m.BallPos.x), BallFieldMap.HalfWidth);
        }

        // ------------------------------------------------------------------ 대소동 규칙 · 타일 소개 시간

        [Test]
        public void TileGamesHaveNoShovingDuringTheIntro()
        {
            // 판 시작 직후 봇끼리 밀어 소개 중에 떨어지던 문제: 첫 색을 부르기 전에는 밀치기가 없다
            var host = new Host();
            GameMode m = Start("color_floor", 2, host);
            host.Pos[1] = new Vector3(0f, 0.5f, 0f);
            host.Pos[2] = new Vector3(0f, 0.5f, 0.5f);
            Assert.IsNull(m.Shove(1, 0f), "소개 중에는 밀치기 없음");
            Step(m, 160);
            Assert.IsNotNull(m.Shove(1, 0f), "소개가 끝나면 밀칠 수 있다");
        }

        [Test]
        public void ChaosRulesSetAndResetTheMap()
        {
            GameMap map = MakeMap("race_course");
            ChaosRules.Apply(map, ChaosRules.LowGravity);
            Assert.AreEqual(0.45f, map.GravityScale, 0.0001f);
            ChaosRules.Apply(map, ChaosRules.Slippery);
            Assert.AreEqual(1f, map.GravityScale, 0.0001f, "다른 이벤트로 바뀌면 저중력은 꺼진다");
            Assert.AreEqual(0.12f, map.GroundGrip, 0.0001f);
            ChaosRules.Apply(map, ChaosRules.Gust);
            Assert.IsTrue(map.Gusts);
            ChaosRules.Apply(map, ChaosRules.BigHead);
            Assert.IsTrue(map.BigHeads);
            Assert.IsFalse(map.Gusts);
            ChaosRules.Apply(map, "");
            Assert.AreEqual(1f, map.GravityScale);
            Assert.AreEqual(1f, map.GroundGrip);
            Assert.IsFalse(map.BigHeads);
        }

        [Test]
        public void ChaosResetsWhenTheRoundEnds()
        {
            var host = new Host();
            GameMode m = Start("survival", 2, host, 1f);
            m.Event = ChaosRules.LowGravity;
            ChaosRules.Apply(m.Map, m.Event);
            Assert.AreEqual(0.45f, m.Map.GravityScale, 0.0001f);
            for (int i = 0; i < 10 * 60 && m.Map.GravityScale != 1f; i++) Step(m);
            Assert.AreEqual(1f, m.Map.GravityScale, "판이 끝나면 배율이 돌아온다");
        }

        // ------------------------------------------------------------------ 코스 변형 (장애물 레이스)

        static int TickFor(int variant, int count)
        {
            for (int t = 1; t < 10000; t++) if (GameMap.VariantFor(t, count) == variant) return t;
            Assert.Fail($"변형 {variant} 이 나오는 판 시작 틱이 없다");
            return 0;
        }

        [Test]
        public void RaceCourseHasThreeVariantsPickedByTheRoundStart()
        {
            GameMap a = MakeMap("race_course"), b = MakeMap("race_course");
            Assert.AreEqual(3, a.VariantCount);
            var seen = new System.Collections.Generic.HashSet<int>();
            for (int t = 100; t < 160; t++)
            {
                a.RoundStartTick = b.RoundStartTick = t;
                Assert.AreEqual(a.Variant, b.Variant, "서버와 화면이 같은 변형");
                seen.Add(a.Variant);
            }
            Assert.AreEqual(3, seen.Count, "판마다 세 변형이 모두 나온다");
            a.RoundStartTick = 0;
            Assert.AreEqual(0, a.Variant, "판이 아니면 기본 코스");
        }

        [Test]
        public void PracticeRoundsDoNotAlwaysGetTheSameVariant()
        {
            // 혼자 연습은 틱이 늘 0부터라 판 시작 틱이 매번 같았다 → 늘 같은 변형
            var seen = new System.Collections.Generic.HashSet<int>();
            for (int run = 0; run < 12; run++)
            {
                GameMode m = ModeRegistry.CreateMode("obstacle_race");
                m.Setup(new Host(), MakeMap("race_course"), new ModeConfig { MinPlayers = 1, WaitSec = 0f, CountdownSec = 3f, RoundSec = 60f, ResultsSec = 1f });
                m.OnPlayerJoined(1, "P1");
                for (int t = 1; t <= 400 && m.Phase != "playing"; t++) m.ServerTick(t);
                Assert.AreEqual("playing", m.Phase);
                seen.Add(GameMap.VariantFor(m.RoundStartTick, 3));
            }
            Assert.Greater(seen.Count, 1, "같은 순서로 시작해도 판마다 변형이 달라질 수 있다");
        }

        [Test]
        public void ReversedVariantSpinsTheBarsTheOtherWay()
        {
            GameMap map = MakeMap("race_course");
            map.RoundStartTick = TickFor(0, 3);
            float normal = map.SweeperAngleAt(0, 1060) - map.SweeperAngleAt(0, 1000);
            map.RoundStartTick = TickFor(1, 3);
            float reversed = map.SweeperAngleAt(0, 1060) - map.SweeperAngleAt(0, 1000);
            Assert.AreEqual(-normal, reversed, 0.001f, "변형 1: 첫 막대가 반대로 돈다");
            map.RoundStartTick = TickFor(0, 3);
            Assert.AreEqual(normal, map.SweeperAngleAt(0, 1060) - map.SweeperAngleAt(0, 1000), 0.001f, "다시 기본으로 돌아온다");
        }

        [Test]
        public void NarrowGateVariantFunnelsPlayersThroughTheMiddle()
        {
            GameMap map = MakeMap("race_course");
            Vector3 side = GameMap.G(-4f, 1f, 35f), middle = GameMap.G(0f, 1f, 35f);
            map.RoundStartTick = TickFor(2, 3);
            Physics.SyncTransforms();
            Assert.IsTrue(Physics.CheckBox(side, Vector3.one * 0.3f), "변형 2: 옆은 벽");
            Assert.IsFalse(Physics.CheckBox(middle, Vector3.one * 0.3f), "가운데는 좁은 문");
            map.RoundStartTick = TickFor(0, 3);
            Physics.SyncTransforms();
            Assert.IsFalse(Physics.CheckBox(side, Vector3.one * 0.3f), "기본 코스에는 벽이 없다");
        }

        [Test]
        public void ResultsCarryTheRoundHighlights()
        {
            GameMode m = Start("obstacle_race", 2, new Host(), roundSec: 1f);
            Assert.IsFalse(((Dictionary<string, object>)m.PublicState()["extra"]).ContainsKey("highlights"), "판 중에는 없다");
            m.TrackPlayer(1, Vector3.zero, false, true, 0f);
            for (int i = 1; i <= 5; i++) m.TrackPlayer(1, new Vector3(i, 1f, 0f), true, false, 0f);
            m.TrackPlayer(1, new Vector3(6f, 0f, 0f), true, true, 0f);
            for (int t = 0; t < 400 && m.Phase != "results"; t++) Step(m);
            Assert.AreEqual("results", m.Phase);
            var lines = (List<object>)((Dictionary<string, object>)m.PublicState()["extra"])["highlights"];
            CollectionAssert.Contains(lines, "가장 멀리 날아간 사람: P1 (6.0m)");
        }

        [Test]
        public void GustIsTheSameOnServerAndClient()
        {
            GameMap a = MakeMap("race_course"), b = MakeMap("race_course");
            a.RoundStartTick = b.RoundStartTick = 500;
            a.Gusts = b.Gusts = true;
            bool any = false;
            for (int t = 400; t <= 2000; t++)
            {
                Assert.AreEqual(a.EventGustAt(t), b.EventGustAt(t), $"틱 {t}");
                if (a.EventGustAt(t) != Vector3.zero) any = true;
            }
            Assert.IsTrue(any, "판 동안 돌풍이 분다");
            Assert.AreEqual(Vector3.zero, a.EventGustAt(500 + 5 * 60), "첫 돌풍 전에는 조용");
        }

        [Test]
        public void GustPushesPlayers()
        {
            GameMap map = MakeMap("race_course");
            map.RoundStartTick = 500;
            map.Gusts = true;
            var body = new GameObject("Body").AddComponent<PartyWorld.Player.PlayerBody>();
            body.World = map;
            body.Teleport(new Vector3(0f, 50f, 0f));
            Vector3 start = body.transform.position;
            int first = map.NextEventGustTick(500);
            Assert.Greater(first, 500);
            for (int t = first; t < first + 90; t++) map.PreMove(body, t);
            Vector3 moved = body.transform.position - start;
            moved.y = 0f;
            Assert.Greater(moved.magnitude, 2f, "1.5초 돌풍에 2m 넘게 밀린다");
        }

        [Test]
        public void NoGustWhenOff()
        {
            GameMap map = MakeMap("race_course");
            map.RoundStartTick = 500;
            for (int t = 500; t < 2000; t += 7) Assert.AreEqual(Vector3.zero, map.EventGustAt(t));
            Assert.AreEqual(-1, map.NextEventGustTick(500));
        }

        [Test]
        public void EventPoolsLeaveOutChaosThatBreaksTheGame()
        {
            foreach (string id in new[] { "color_floor", "memory_tiles", "coop" })
            {
                string[] pool = ModeRegistry.CreateMode(id).EventPool;
                CollectionAssert.DoesNotContain(pool, ChaosRules.Slippery, id);
                CollectionAssert.DoesNotContain(pool, ChaosRules.Gust, id);
            }
            CollectionAssert.DoesNotContain(ModeRegistry.CreateMode("survival").EventPool, ChaosRules.Gust, "생존전은 자체 돌풍");
            CollectionAssert.DoesNotContain(ModeRegistry.CreateMode("coop").EventPool, ChaosRules.LowGravity, "협동: 저중력이면 봇이 1단계에서 멈춘다");
            foreach (string ev in new[] { ChaosRules.LowGravity, ChaosRules.Slippery, ChaosRules.Gust, ChaosRules.BigHead })
            {
                CollectionAssert.Contains(ModeRegistry.CreateMode("obstacle_race").EventPool, ev);
            }
        }

        [Test]
        public void ShowBallLetsTheBestLoserThroughLikeOtherThirdRoundGames()
        {
            // 쇼 4라운드는 4명 중 3명 통과: 이긴 팀 2명 + 진 팀에서 1명 (다른 4라운드 게임과 같은 탈락 수)
            var host = new Host();
            var m = (TeamBallMode)Start("team_ball", 4, host, 2f, "show_ball");
            Assert.AreEqual(3, m.ShowQualify);
            foreach (int id in m.Entries.Keys) host.Pos[id] = new Vector3(-6f, 0f, 10f); // 공에서 멀리
            m.Score[0] = 1;
            StepUntilResults(m, 3 * 60);
            Assert.AreEqual("results", m.Phase);
            int qualified = 0;
            foreach (Entry e in m.Entries.Values)
            {
                if (!m.IsQualified(e.PeerId)) continue;
                qualified++;
            }
            Assert.AreEqual(3, qualified);
            foreach (Entry e in m.Entries.Values)
            {
                if (e.I("team") == 0) Assert.IsTrue(m.IsQualified(e.PeerId), $"이긴 팀 P{e.PeerId} 통과");
            }
        }

        [Test]
        public void BallBotsFillToAnEvenCount()
        {
            var m = (TeamBallMode)ModeRegistry.CreateMode("team_ball");
            Assert.AreEqual(4, m.BotFillTo(4, 1));
            Assert.AreEqual(4, m.BotFillTo(4, 3));
            Assert.AreEqual(6, m.BotFillTo(4, 5), "사람 5명이면 봇 1명을 더해 3대3");
            Assert.AreEqual(8, m.BotFillTo(4, 7));
            Assert.AreEqual(4, m.BotFillTo(3, 2), "홀수로 채우라고 해도 짝수");
            Assert.AreEqual(4, ModeRegistry.CreateMode("survival").BotFillTo(4, 5), "다른 모드는 그대로");
        }

        [Test]
        public void TiedGameGoesToGoldenGoal()
        {
            var host = new Host();
            var m = (TeamBallMode)Start("team_ball", 2, host, 2f);
            foreach (int id in m.Entries.Keys) host.Pos[id] = new Vector3(-6f, 0f, 10f); // 공이 지나가는 길에서 멀리
            int end = m.PhaseEndTick;
            Step(m, 2 * 60 + 5);
            Assert.AreEqual("playing", m.Phase, "동점이면 연장");
            Assert.Greater(m.PhaseEndTick, end);
            m.BallPos = new Vector2(0f, -BallFieldMap.HalfLength + 1f);
            m.BallVel = new Vector2(0f, -10f);
            StepUntilResults(m, 4 * 60);
            Assert.AreEqual("results", m.Phase, "골든골이 나면 끝");
            Assert.AreEqual(1, m.Score[1]);
            foreach (var r in m.LastResults)
            {
                int id = (int)MiniJson.Long(r, "peer_id");
                Assert.AreEqual(m.Entries[id].I("team") == 1, (bool)r["win"]);
            }
        }

        [Test]
        public void ClientBallMatchesServerBall()
        {
            var p = new Vector2(1f, -2f);
            var v = new Vector2(6f, 9f);
            Vector2 sp = p, sv = v;
            for (int n = 1; n <= 90; n++)
            {
                sp += sv / 60f;
                sv *= BallFieldMap.FrictionPerTick;
                if (n % 15 != 0) continue;
                Vector2 cp = BallFieldMap.BallAt(new[] { p.x, p.y, v.x, v.y, 100f, 0f }, 100 + n);
                Assert.Less(Vector2.Distance(sp, cp), 0.01f, $"{n}틱 뒤");
            }
        }

        [Test]
        public void ClientBallFollowsServerBallThroughWallBounces()
        {
            // 화면 공이 벽에 붙어 서버 소식을 기다리지 않고, 서버와 같이 튕겨 나와야 한다
            var host = new Host();
            var m = (TeamBallMode)Start("team_ball", 2, host);
            foreach (int id in m.Entries.Keys) host.Pos[id] = new Vector3(-8f, 0f, 12f); // 공이 지나가는 길에서 멀리
            m.BallPos = new Vector2(BallFieldMap.HalfWidth - 3f, -5f);
            m.BallVel = new Vector2(12f, 4f);
            int t0 = m.Tick;
            var seg = new[] { m.BallPos.x, m.BallPos.y, m.BallVel.x, m.BallVel.y, t0, 0f };
            for (int n = 1; n <= 120; n++)
            {
                Step(m);
                Vector2 cp = BallFieldMap.BallAt(seg, t0 + n);
                Assert.Less(Vector2.Distance(m.BallPos, cp), 0.01f, $"{n}틱 뒤");
            }
            Assert.Less(m.BallVel.x, 0f, "시험 중에 벽에서 튕겼다");
        }

        [Test]
        public void ClientBallWaitsUntilTheResumeTick()
        {
            var seg = new[] { 0f, 0f, 0f, 6f, 100f, 130f };
            Assert.AreEqual(Vector2.zero, BallFieldMap.BallAt(seg, 129f), "다시 굴러가기 전에는 제자리");
            Assert.Greater(BallFieldMap.BallAt(seg, 130f).y, 0f, "서버는 다시 굴러가는 틱에 첫 걸음을 간다");
        }

        [Test]
        public void ClientPredictsItsOwnBodyTouchLikeTheServer()
        {
            // 내 몸으로 공을 밀면 서버 답을 기다리지 않고 바로 같은 결과를 그린다
            var host = new Host();
            var m = (TeamBallMode)Start("team_ball", 2, host);
            foreach (int id in m.Entries.Keys) host.Pos[id] = new Vector3(8f, 0f, -12f + id); // 공에서 멀리
            m.BallPos = Vector2.zero;
            m.BallVel = Vector2.zero;
            var seg = new[] { 0f, 0f, 0f, 0f, m.Tick, 0f };
            host.Pos[1] = new Vector3(0.3f, 0f, -2f);
            Step(m);
            Vector3 last = host.Pos[1];
            bool predicted = false;
            for (int i = 0; i < 20 && !predicted && m.BallVel == Vector2.zero; i++)
            {
                host.Pos[1] += new Vector3(0f, 0f, 6.5f / 60f);
                Step(m);
                predicted = BallFieldMap.PredictBodyTouch(ref seg, m.Tick, host.Pos[1], last);
                last = host.Pos[1];
            }
            Assert.IsTrue(predicted, "화면도 밀었다고 본다");
            Assert.AreNotEqual(Vector2.zero, m.BallVel, "서버도 같은 틱에 밀었다");
            Assert.AreEqual(m.Tick, (int)seg[4]);
            Assert.Less(Vector2.Distance(m.BallPos, new Vector2(seg[0], seg[1])), 0.001f);
            Assert.Less(Vector2.Distance(m.BallVel, new Vector2(seg[2], seg[3])), 0.001f);
        }

        // ------------------------------------------------------------------ 봇과 함께 하는 판 (오프라인)

        [Test]
        public void BallIsDrawnAtTheSameMomentAsWhoeverIsNearIt()
        {
            var others = new List<Vector3> { new Vector3(1f, 0f, 0f) };
            Assert.AreEqual(1f, BallFieldMap.LagGoal(Vector2.zero, new Vector3(8f, 0f, 0f), others, 0f), "다른 사람이 가까우면 그 사람 시점");
            Assert.AreEqual(0f, BallFieldMap.LagGoal(Vector2.zero, new Vector3(0.5f, 0f, 0f), others, 1f), "내가 더 가까우면 지금");
            Assert.AreEqual(0.3f, BallFieldMap.LagGoal(new Vector2(0f, 14f), Vector3.zero, others, 0.3f), "아무도 가깝지 않으면 그대로");

            // 멈춘 공을 다른 사람이 100틱에 찼다: 그 사람을 94틱으로 그리는 동안 공도 아직 멈춰 있어야 한다
            var segs = new List<float[]> { new[] { 0f, 0f, 0f, 0f, 50f, 0f }, new[] { 0f, 0f, 0f, 17f, 100f, 0f } };
            Assert.AreEqual(Vector2.zero, BallFieldMap.BallAt(BallFieldMap.SegAt(segs, 94f), 94f), "발이 닿기 전에 튀지 않는다");
            Assert.Greater(BallFieldMap.BallAt(BallFieldMap.SegAt(segs, 106f), 106f).y, 1f, "닿은 뒤에는 굴러간다");
        }

        [Test]
        public void ClientKickMatchesTheServerKick()
        {
            var host = new Host();
            var m = (TeamBallMode)Start("team_ball", 2, host);
            Step(m);
            m.BallPos = new Vector2(0f, 1f);
            m.BallVel = Vector2.zero;
            host.Pos[1] = Vector3.zero;
            Assert.IsTrue(TeamBallMode.Kick(m.BallPos, host.Pos[1], Vector3.forward, out Vector2 predicted));
            Assert.IsNotNull(m.Shove(1, 0f));
            Assert.Less(Vector2.Distance(predicted, m.BallVel), 0.001f);
        }

        [Test]
        public void PushingTheBallAlongTheWallKeepsItInTheField()
        {
            float hw = BallFieldMap.HalfWidth - TeamBallMode.BallRadius;
            var ball = new Vector2(hw, 0f);
            Assert.IsTrue(TeamBallMode.BodyTouch(ball, Vector2.zero, new Vector3(hw - 1f, 0f, 0f), new Vector3(hw - 1.1f, 0f, 0f), out Vector2 p, out _));
            Assert.LessOrEqual(p.x, hw + 0.001f);
        }

        // ------------------------------------------------------------------ 줄넘기 · 언덕 · 별똥별

        [Test]
        public void LastOneStandingWinsJumpClubAndMeteor([Values("jump_club", "meteor", "hex_fall", "bomb_tag")] string id)
        {
            GameMode m = Start(id, 3, new Host());
            Assert.IsNull(m.OnFell(2), "떨어지면 탈락");
            Step(m);
            Assert.AreEqual("playing", m.Phase);
            Assert.IsNull(m.OnFell(3));
            Step(m);
            Assert.AreEqual("results", m.Phase);
            Assert.AreEqual(1, MiniJson.Long(m.LastResults[0], "peer_id"));
            Assert.AreEqual(2, MiniJson.Long(m.LastResults[2], "peer_id"), "먼저 떨어진 사람이 꼴찌");
        }

        [Test]
        public void HexTileVanishesAfterBeingStoodOnAndClientAgrees()
        {
            var host = new Host();
            var m = (HexFallMode)Start("hex_fall", 2, host);
            var map = (HexFallMap)m.Map;
            host.Pos[1] = map.Top(30);
            host.Pos[2] = map.Top(0) + Vector3.up * 2f; // 뛰는 중
            Step(m, 100);
            Assert.AreEqual(0, map.VanishAt(30), "시작하고 잠깐은 사라지지 않는다");
            Step(m, 60);
            int at = map.VanishAt(30);
            Assert.Greater(at, 0);
            Assert.AreEqual(0, map.VanishAt(0), "공중에서는 밟지 않은 것");
            var client = (HexFallMap)MakeMap("hex_tower");
            client.ApplyModeState(m.PublicState());
            Assert.AreEqual(at, client.VanishAt(30), "사라질 때를 미리 안다");
            Assert.AreEqual(30, client.StoodOn(map.Top(30), at - 1));
            Assert.AreNotEqual(30, client.StoodOn(map.Top(30), at));
            Step(m, 400);
            var late = (HexFallMap)MakeMap("hex_tower");
            late.ApplyModeState(m.PublicState());
            for (int i = 0; i < map.Count; i++) Assert.AreEqual(map.VanishAt(i) != 0, late.VanishAt(i) != 0, "늦게 들어와도 같은 바닥");
        }

        [Test]
        public void BombPassesByShoveAndHolderIsOutWhenItBlows()
        {
            var host = new Host();
            var m = (BombTagMode)Start("bomb_tag", 3, host);
            Step(m, 160);
            int first = m.BombHolder, second = first % 3 + 1;
            Assert.AreNotEqual(0, first);
            foreach (int id in m.Entries.Keys) host.Pos[id] = new Vector3(id == first ? 0f : id == second ? 0f : 9f, 0f, id == second ? 1.2f : 0f);
            m.Shove(first, 0f);
            Assert.AreEqual(second, m.BombHolder, "밀치면 폭탄이 넘어간다");
            Step(m, m.BombEnd - m.Tick + 1);
            Assert.AreEqual("out", m.Entries[second].Status);
            Assert.AreEqual("playing", m.Entries[first].Status);
            Assert.AreEqual("playing", m.Phase, "두 명 남아 계속");
        }

        [Test]
        public void EliminatedPlayersWatchFromOutsideTheArena([Values("jump_club", "meteor", "hex_fall", "bomb_tag")] string id)
        {
            GameMode m = Start(id, 3, new Host());
            Vector3 p = m.SpectatorPoint();
            Assert.Greater(new Vector2(p.x, p.z).magnitude, 14f);
            Physics.SyncTransforms();
            Assert.IsTrue(Physics.Raycast(p + Vector3.up, Vector3.down, 3f), "구경석 바닥이 있다");
        }

        [Test]
        public void CloudStairsCanBeClimbedByJumping()
        {
            for (int i = 1; ; i++)
            {
                Vector3 a = LobbyPlazaMap.CloudPos(i - 1), b = LobbyPlazaMap.CloudPos(i);
                Assert.Less(b.y - a.y, 1.6f, "점프 높이(1.9m) 안");
                Assert.Less(new Vector2(b.x - a.x, b.z - a.z).magnitude - 3.2f, 3f, "건너뛸 수 있는 틈");
                if ((GameMap.G(b) - LobbyPlazaMap.CloudTop).magnitude < 0.01f) break;
                Assert.Less(i, 40);
            }
        }

        [Test]
        public void HillZoneGivesPointsOnlyInsideAndMovesOn()
        {
            var host = new Host();
            var m = (HillMode)Start("hill", 2, host);
            var map = (HillMap)m.Map;
            int first = map.Zone;
            Assert.GreaterOrEqual(first, 0);
            host.Pos[1] = HillMap.Spots[first];
            host.Pos[2] = HillMap.Spots[first] + new Vector3(HillMap.ZoneRadius + 1f, 0f, 0f);
            Step(m, 120);
            Assert.GreaterOrEqual(m.Entries[1].I("points"), 3);
            Assert.AreEqual(0, m.Entries[2].I("points"));
            Step(m, 12 * 60);
            Assert.AreNotEqual(first, map.Zone, "원은 다른 자리로 옮겨 간다");
            var client = (HillMap)MakeMap("hill_island");
            client.ApplyModeState(m.PublicState());
            Assert.AreEqual(map.Zone, client.Zone, "화면도 같은 자리");
            StepUntilResults(m, 130 * 60);
            Assert.AreEqual(1, MiniJson.Long(m.LastResults[0], "peer_id"));
        }

        [Test]
        public void MeteorsAreTheSameOnClientAndHitWhoStandsBelow()
        {
            var host = new Host();
            var m = (MeteorMode)Start("meteor", 2, host);
            var sky = (MeteorMap)m.Map;
            var client = (MeteorMap)MakeMap("meteor_isle");
            client.ApplyModeState(m.PublicState());
            Assert.Greater(sky.Count, 100);
            Assert.AreEqual(sky.Count, client.Count);
            for (int i = 0; i < sky.Count; i++)
            {
                Assert.AreEqual(sky.Land(i), client.Land(i));
                Assert.AreEqual(sky.Spot(i), client.Spot(i));
                Assert.Less(sky.Spot(i).magnitude, MeteorMap.Radius);
            }
            host.Pos[1] = sky.Spot(0);
            host.Pos[2] = sky.Spot(0) + new Vector3(MeteorMap.HitRadius + 0.5f, 0f, 0f);
            Step(m, sky.Land(0) - m.Tick - 1);
            Assert.AreEqual(0, host.Knocked.Count, "떨어지기 전에는 맞지 않는다");
            Step(m);
            CollectionAssert.AreEqual(new[] { 1 }, host.Knocked);
        }

        [UnityTest]
        public IEnumerator OfflineRoundRunsWithBots([Values("color_floor", "memory_tiles", "ribbon_tag", "team_ball", "jump_club", "hill", "meteor", "hex_fall", "bomb_tag", "trap_race")] string id)
        {
            var c = new GameObject("Offline " + id).AddComponent<GameClient>();
            c.Offline = true;
            c.Nickname = "연습";
            c.OfflineModeId = id;
            float end = Time.realtimeSinceStartup + 10f;
            while ((c.ModeState == null || (c.ModeState["phase"] as string) != "playing") && Time.realtimeSinceStartup < end) yield return null;
            Assert.AreEqual("playing", c.ModeState["phase"]);
            Assert.AreEqual(id, c.ModeState["mode"]);
            Assert.AreEqual(4, ((Dictionary<string, object>)c.ModeState["players"]).Count, "나 + 봇 3");
            // 봇이 몇 초 동안 규칙대로 움직여도 오류가 없다
            GameMode mode = c.GetComponent<OfflineHost>().Mode;
            Vector3[] start = mode.Entries.Keys.Where(BotBrain.IsBot).Select(b => mode.Server.GetPlayerPos(b)).ToArray();
            yield return new WaitForSeconds(9f);
            Vector3[] now = mode.Entries.Keys.Where(BotBrain.IsBot).Select(b => mode.Server.GetPlayerPos(b)).ToArray();
            Assert.IsTrue(start.Zip(now, (a, b) => Vector3.Distance(a, b)).Any(d => d > 1f), "봇이 움직인다");
        }

        // ------------------------------------------------------------------ 광장

        [Test]
        public void PlazaHasAPortalForEveryGameAndABigShowPortal()
        {
            var plaza = (LobbyPlazaMap)MakeMap("lobby_plaza");
            var modes = plaza.Portals.Select(p => p.Mode).ToList();
            Assert.AreEqual(16, modes.Count);
            Assert.AreEqual(modes.Count, modes.Distinct().Count());
            foreach (string m in modes) Assert.IsTrue(ModeRegistry.Has(m), m + " 등록됨");
            foreach (string m in new[] { "color_floor", "memory_tiles", "ribbon_tag", "team_ball", "jump_club", "hill", "meteor", "hex_fall", "bomb_tag", "trap_race", "show_race" }) CollectionAssert.Contains(modes, m);
            if (!GameMap.Headless)
            {
                // 웹에서는 물체 하나가 그리기 명령 하나 (그림자까지 둘). 합치기 전에는 천 개쯤이었다
                MeshRenderer[] shown = plaza.GetComponentsInChildren<MeshRenderer>().Where(r => r.enabled).ToArray();
                long tris = shown.Select(r => r.GetComponent<MeshFilter>()).Where(f => f != null && f.sharedMesh != null).Sum(f => (long)f.sharedMesh.GetIndexCount(0) / 3);
                Debug.Log($"[PLAZA] renderers={shown.Length} tris={tris}");
                Assert.Less(shown.Length, 260, "광장에서 따로 그리는 물체 수");
                Assert.Less(tris, 260000, "광장 삼각형 수");
            }
            LobbyPlazaMap.Portal show = plaza.Portals.Single(p => p.Mode == "show_race");
            Assert.IsTrue(plaza.Portals.All(p => p.Mode == "show_race" || p.Radius < show.Radius), "쇼 포털이 가장 크다");
            for (int i = 0; i < plaza.Portals.Count; i++)
            {
                LobbyPlazaMap.Portal a = plaza.Portals[i];
                Assert.Less(new Vector2(a.Center.x, a.Center.z).magnitude + a.Radius, LobbyPlazaMap.IslandRadius - 1f, a.Mode + " 섬 안");
                Assert.Greater(new Vector2(a.Center.x, a.Center.z).magnitude, 8f, a.Mode + " 스폰 자리와 떨어져 있다");
                for (int j = i + 1; j < plaza.Portals.Count; j++)
                {
                    LobbyPlazaMap.Portal b = plaza.Portals[j];
                    Assert.Greater(Vector3.Distance(a.Center, b.Center), a.Radius + b.Radius + 1f, $"{a.Mode} 와 {b.Mode} 가 겹치지 않는다");
                }
            }
            for (int i = 0; i < 12; i++)
            {
                Vector3 sp = plaza.GetSpawnPoint(i);
                Assert.IsFalse(plaza.Portals.Any(p => Vector3.Distance(new Vector3(sp.x, 0, sp.z), p.Center) < p.Radius + 1f), "스폰 자리는 포털 밖");
            }
        }
    }
}
