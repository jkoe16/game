using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PartyWorld.Auth;
using PartyWorld.Game;
using PartyWorld.Modes;
using UnityEngine;
using UnityEngine.TestTools;

namespace PartyWorld.Tests
{
    /// <summary>
    /// 쇼 (ShowPlan): 라운드마다 통과 인원만 다음 단계로, 나머지는 광장으로. 결승은 한 명이 우승.
    /// 규칙은 가짜 서버(ShowHost)로 틱을 직접 돌려 확인하고, 오프라인 쇼는 실제 클라이언트로 시작해 본다.
    /// </summary>
    public class ShowPlayTests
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

        /// <summary>위치·알림·옮겨 가기만 기록하는 가짜 서버</summary>
        class ShowHost : IModeHost
        {
            public readonly Dictionary<int, Vector3> Pos = new Dictionary<int, Vector3>();
            public readonly List<(int id, string text)> Notices = new List<(int, string)>();
            public readonly List<(int id, string route, string target)> Transfers = new List<(int, string, string)>();
            public readonly List<(List<int> ids, string route, string target)> Groups = new List<(List<int>, string, string)>();
            public Vector3 GetPlayerPos(int id) => Pos.TryGetValue(id, out Vector3 p) ? p : Vector3.zero;
            public void TeleportPlayer(int id, Vector3 pos) => Pos[id] = pos;
            public void GiveItem(int id, string kind, float secs) { }
            public bool KnockPlayer(int id, Vector3 impulse, float stun) => true;
            public void NotifyPlayer(int id, string text) => Notices.Add((id, text));
            public void ShowHit(string kind, int from, List<int> targets) { }
            public void TransferPlayer(int id, string route, string target) => Transfers.Add((id, route, target));
            public void TransferAll(string route, string target) { }
            public void TransferGroup(List<int> ids, string route, string target) => Groups.Add((new List<int>(ids), route, target));
        }

        /// <summary>쇼 단계 모드를 만들어 n명을 넣고 경기 시작까지 틱을 돌린다 (대기·카운트다운 0초)</summary>
        static GameMode StartStage(string stageId, int n, ShowHost host, string showNext)
        {
            GameMode m = ModeRegistry.CreateMode(stageId);
            Assert.IsNotNull(m.Show, stageId + " 는 쇼 단계");
            var map = ModeRegistry.CreateMap(ModeRegistry.Modes[stageId].MapId, new GameObject("root").transform);
            m.Setup(host, map, new ModeConfig { MinPlayers = 2, WaitSec = 0f, CountdownSec = 0f, RoundSec = 120f, ResultsSec = 1f, Lobby = "/lobby" });
            m.ShowNext = showNext;
            for (int i = 1; i <= n; i++) host.Pos[i] = m.OnPlayerJoined(i, "P" + i);
            for (int t = 1; t <= 5 && m.Phase != "playing"; t++) m.ServerTick(t);
            Assert.AreEqual("playing", m.Phase);
            return m;
        }

        static void RunTo(GameMode m, string phase, int maxTicks = 200)
        {
            for (int i = 0; i < maxTicks && m.Phase != phase; i++) m.ServerTick(m.Tick + 1);
            Assert.AreEqual(phase, m.Phase);
        }

        [Test]
        public void QualifyCountsShrinkRoundByRound()
        {
            Assert.AreEqual(5, ShowPlan.RoundCount);
            int[] variants = { 3, 3, 4, 3, 5 };
            for (int r = 0; r < ShowPlan.RoundCount; r++)
            {
                List<ShowPlan.Stage> round = ShowPlan.Round(r);
                Assert.AreEqual(variants[r], round.Count, $"{r + 1}라운드 미니게임 수");
                Assert.AreEqual(1, round.Select(s => s.Size).Distinct().Count(), "한 라운드는 인원이 같다");
                Assert.AreEqual(round.Count, round.Select(s => s.BaseMode).Distinct().Count(), "한 라운드 안에서 미니게임이 겹치지 않는다");
                if (r + 1 < ShowPlan.RoundCount)
                    foreach (ShowPlan.Stage s in round) Assert.AreEqual(ShowPlan.Round(r + 1)[0].Size, s.Qualify, $"{s.Id} 통과 인원 = 다음 라운드 인원");
            }
            ShowPlan.Stage first = ShowPlan.First, final = ShowPlan.Round(4)[0];
            Assert.AreEqual("show_race", first.Id);
            Assert.AreEqual(7, ShowPlan.QualifyCount(first, 8), "꽉 차면 정해진 인원");
            Assert.AreEqual(3, ShowPlan.QualifyCount(first, 4), "모자라면 같은 비율");
            Assert.AreEqual(1, ShowPlan.QualifyCount(first, 2), "적어도 한 명은 떨어진다");
            Assert.AreEqual(1, ShowPlan.QualifyCount(final, 3), "결승은 우승자 한 명");
            Assert.IsTrue(final.Final);
            Assert.IsNull(ShowPlan.PickNext(final, new System.Random(1)));
            StringAssert.StartsWith("결승", final.Name);
            StringAssert.StartsWith("2라운드", ShowPlan.Round(1)[0].Name);
        }

        [Test]
        public void NextRoundIsPickedAtRandomAmongItsGames()
        {
            var rng = new System.Random(3);
            var seen = new HashSet<string>();
            for (int i = 0; i < 200; i++)
            {
                ShowPlan.Stage next = ShowPlan.PickNext(ShowPlan.First, rng);
                Assert.AreEqual(1, next.Index);
                seen.Add(next.Id);
            }
            CollectionAssert.AreEquivalent(ShowPlan.Round(1).Select(s => s.Id), seen, "2라운드 미니게임이 모두 나온다");
        }

        [Test]
        public void FirstRoundIsRandomButTheSameForEveryoneAtTheSameTime()
        {
            var seen = new HashSet<string>();
            for (long t = 1_800_000_000; t < 1_800_000_000 + 90 * 100; t += 90)
            {
                ShowPlan.Stage s = ShowPlan.FirstAt(t);
                Assert.AreEqual(0, s.Index);
                Assert.AreSame(s, ShowPlan.FirstAt(t / 90 * 90 + 89), "같은 때 들어온 사람은 같은 게임");
                seen.Add(s.Id);
            }
            CollectionAssert.AreEquivalent(ShowPlan.Round(0).Select(s => s.Id), seen);
        }

        [Test]
        public void SameGameIsNeverPlayedTwiceInARow()
        {
            var rng = new System.Random(5);
            for (int i = 0; i < 300; i++)
            {
                ShowPlan.Stage s = ShowPlan.Round(0)[rng.Next(3)];
                for (ShowPlan.Stage n = ShowPlan.PickNext(s, rng); n != null; n = ShowPlan.PickNext(s, rng))
                {
                    Assert.AreNotEqual(s.BaseMode, n.BaseMode);
                    s = n;
                }
                Assert.IsTrue(s.Final);
            }
        }

        [Test]
        public void ShowCodesFitGatewayRoomCodes()
        {
            var rng = new System.Random(1);
            ShowPlan.Stage color = ShowPlan.Get("show_color");
            for (int i = 0; i < 50; i++)
            {
                string route = ShowPlan.ResolveNext("/s/{code}/{next}", color, rng);
                StringAssert.IsMatch(@"^/s/[A-Z0-9]{5}/show_color$", route);
            }
            Assert.AreEqual(":7795", ShowPlan.ResolveNext(":{port}", color, rng), "내 PC 서버: 고른 단계 포트");
            Assert.AreEqual(":7792", ShowPlan.ResolveNext(":7792", color, rng), "채울 자리가 없으면 그대로");
            Assert.AreEqual("/r/ABCD/show_color", ShowPlan.ResolveNext("/r/ABCD/{next}", color, rng));
        }

        [Test]
        public void EveryModeHasItsOwnPort()
        {
            var ports = ModeRegistry.Modes.Values.Select(i => i.Port).ToList();
            Assert.AreEqual(ports.Count, ports.Distinct().Count(), "포트가 겹치지 않는다");
        }

        [Test]
        public void ShowStagesBorrowMinigameMapsOnTheirOwnPorts()
        {
            foreach (ShowPlan.Stage s in ShowPlan.Stages)
            {
                Assert.IsTrue(ModeRegistry.Has(s.Id));
                Assert.AreEqual(ModeRegistry.Modes[s.BaseMode].MapId, ModeRegistry.Modes[s.Id].MapId);
                Assert.AreEqual(s.Port, ModeRegistry.Modes[s.Id].Port);
                Assert.AreEqual(s.BaseMode, ModeRegistry.CreateMode(s.Id).ModeId, "규칙·화면은 빌려 온 미니게임 그대로");
            }
            Assert.IsNull(ModeRegistry.CreateMode("obstacle_race").Show, "보통 미니게임은 쇼가 아님");
        }

        [Test]
        public void RaceRoundEndsWhenEnoughFinishAndSendsWinnersOnTogether()
        {
            var host = new ShowHost();
            GameMode m = StartStage("show_race", 8, host, "/s/{code}/{next}");
            Assert.AreEqual(7, m.ShowQualify);
            var state = m.PublicState();
            StringAssert.StartsWith("쇼 1라운드", (string)state["title"]);
            StringAssert.Contains("상위 7명", (string)state["rules"]);
            var show = MiniJson.Obj(MiniJson.Obj(state, "extra"), "show");
            Assert.AreEqual(1, MiniJson.Long(show, "stage"));
            Assert.AreEqual(5, MiniJson.Long(show, "stages"));

            // 6명 완주: 아직 진행 / 7명째 완주: 바로 끝
            for (int i = 1; i <= 7; i++)
            {
                Entry e = m.Entries[i];
                e.Status = "finished";
                e.Data["finish_tick"] = 100 + i;
                m.ServerTick(m.Tick + 1);
                Assert.AreEqual(i < 7 ? "playing" : "results", m.Phase, $"{i}명 완주");
            }
            Assert.AreEqual(8, m.LastResults.Count);
            foreach (var r in m.LastResults)
            {
                int id = (int)MiniJson.Long(r, "peer_id");
                Assert.AreEqual(id <= 7, (bool)r["qualified"], $"P{id} 통과 여부");
            }
            Assert.IsTrue(host.Notices.Any(n => n.id == 1 && n.text.Contains("통과")));
            Assert.IsTrue(host.Notices.Any(n => n.id == 8 && n.text.Contains("탈락")));

            RunTo(m, "waiting");
            Assert.AreEqual(1, host.Groups.Count, "통과한 사람은 한 일행으로");
            CollectionAssert.AreEquivalent(new[] { 1, 2, 3, 4, 5, 6, 7 }, host.Groups[0].ids);
            StringAssert.IsMatch(@"^/s/[A-Z0-9]{5}/show_[a-z]+$", host.Groups[0].route);
            string target = host.Groups[0].target;
            StringAssert.EndsWith("/" + target, host.Groups[0].route, "경로와 옮겨 갈 단계가 같다");
            CollectionAssert.Contains(ShowPlan.Round(1).Select(s => s.Id), target, "다음은 2라운드 미니게임 중 하나");
            Assert.AreSame(m.ShowNextStage, ShowPlan.Get(target));
            CollectionAssert.AreEquivalent(new[] { 8 }, host.Transfers.Select(t => t.id), "탈락한 사람만 광장으로");
            Assert.IsTrue(host.Transfers.All(t => t.route == "/lobby"));
        }

        [Test]
        public void RaceRunnersWhoDoNotFinishCannotQualify()
        {
            var host = new ShowHost();
            GameMode m = StartStage("show_race", 8, host, ":7792");
            m.Entries[1].Status = "finished";
            m.Entries[1].Data["finish_tick"] = 50;
            m.PhaseEndTick = m.Tick + 1; // 시간 끝
            RunTo(m, "results");
            Assert.AreEqual(1, m.LastResults.Count(r => (bool)r["qualified"]), "완주한 한 명만 통과 (자리가 남아도)");
        }

        [Test]
        public void SurvivalRoundEndsWhenOnlyQualifiersRemain()
        {
            var host = new ShowHost();
            GameMode m = StartStage("show_survival", 5, host, ":7793");
            Assert.AreEqual(4, m.ShowQualify);
            Assert.AreEqual(2, m.Entries[1].I("lives"), "3라운드는 목숨 2개");
            foreach (int id in new[] { 5 })
            {
                m.OnFell(id);
                m.OnFell(id);
            }
            m.ServerTick(m.Tick + 1);
            Assert.AreEqual("results", m.Phase, "4명 남으면 끝");
            CollectionAssert.AreEquivalent(new[] { 1, 2, 3, 4 },
                m.LastResults.Where(r => (bool)r["qualified"]).Select(r => (int)MiniJson.Long(r, "peer_id")));
        }

        [Test]
        public void FinalHasOneLifeAndOneWinnerAndEveryoneGoesHome()
        {
            var host = new ShowHost();
            GameMode m = StartStage("show_final", 3, host, "none");
            Assert.AreEqual(1, m.Entries[1].I("lives"), "결승은 목숨 하나");
            StringAssert.Contains("결승", (string)m.PublicState()["rules"]);
            m.OnFell(2);
            m.OnFell(3);
            m.ServerTick(m.Tick + 1);
            Assert.AreEqual("results", m.Phase);
            var winner = m.LastResults.Single(r => (bool)r["qualified"]);
            Assert.AreEqual(1, MiniJson.Long(winner, "peer_id"));
            Assert.IsTrue(host.Notices.Any(n => n.id == 1 && n.text.Contains("우승")));
            RunTo(m, "waiting");
            Assert.AreEqual(0, host.Groups.Count, "결승 뒤에는 다음 단계가 없다");
            CollectionAssert.AreEquivalent(new[] { 1, 2, 3 }, host.Transfers.Select(t => t.id), "모두 광장으로");
        }

        [Test]
        public void HostCannotStartLaterRoundsEarly()
        {
            var host = new ShowHost();
            GameMode m = ModeRegistry.CreateMode("show_hill");
            m.Setup(host, ModeRegistry.CreateMap("hill_island", new GameObject("root").transform), new ModeConfig { MinPlayers = 2 });
            m.Party = true;
            for (int i = 1; i <= 3; i++) m.OnPlayerJoined(i, "P" + i);
            m.HostId = 1;
            StringAssert.Contains("저절로", m.HostStart(1));
            Assert.AreEqual("waiting", m.Phase);
        }

        [UnityTest]
        public IEnumerator OfflineShowStartsWithFullStageOfBots()
        {
            var c = new GameObject("Offline show").AddComponent<GameClient>();
            c.Offline = true;
            c.Nickname = "연습";
            c.OfflineModeId = "show_race";
            float end = Time.realtimeSinceStartup + 10f;
            while ((c.ModeState == null || (c.ModeState["phase"] as string) != "playing") && Time.realtimeSinceStartup < end) yield return null;
            Assert.AreEqual("playing", c.ModeState["phase"]);
            Assert.AreEqual("obstacle_race", c.ModeState["mode"], "화면은 장애물 레이스 그대로");
            Assert.AreEqual(8, ((Dictionary<string, object>)c.ModeState["players"]).Count, "나 + 봇 7 = 1라운드 인원");
            Assert.AreEqual("{next}", c.GetComponent<OfflineHost>().Mode.ShowNext, "혼자 하는 쇼도 다음 라운드(무작위 단계)로 이어진다");
        }
    }
}
