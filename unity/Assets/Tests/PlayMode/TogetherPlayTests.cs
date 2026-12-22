using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using PartyWorld.Auth;
using PartyWorld.Game;
using PartyWorld.Maps;
using PartyWorld.Modes;
using PartyWorld.Net;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace PartyWorld.Tests
{
    /// <summary>함께 노는 기능: 한 판 더, 응원, 방장 규칙, 함정 놓기 레이스, 별 모으기, 퀵메시지, 친구·랭킹·신고·공동 목표</summary>
    public class TogetherPlayTests
    {
        static readonly DateTime Weekday = new DateTime(2026, 12, 22, 3, 0, 0, DateTimeKind.Utc);
        static readonly DateTime Saturday = new DateTime(2026, 12, 26, 3, 0, 0, DateTimeKind.Utc);

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            GameClient.HostRule = "";
            foreach (var go in Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
                if (go.transform.parent == null) Object.Destroy(go);
            yield return null;
        }

        class Host : IModeHost
        {
            public readonly Dictionary<int, Vector3> Pos = new Dictionary<int, Vector3>();
            public readonly List<(int id, string text)> Notices = new List<(int, string)>();
            public readonly List<(int id, string kind)> Given = new List<(int, string)>();
            public readonly List<(int id, Vector3 push)> Knocked = new List<(int, Vector3)>();
            public readonly List<int> Sent = new List<int>();
            public bool SentAll;
            public Vector3 GetPlayerPos(int id) => Pos.TryGetValue(id, out Vector3 p) ? p : Vector3.zero;
            public void TeleportPlayer(int id, Vector3 pos) => Pos[id] = pos;
            public void GiveItem(int id, string kind, float secs) => Given.Add((id, kind));
            public bool KnockPlayer(int id, Vector3 impulse, float stun)
            {
                Knocked.Add((id, impulse));
                return true;
            }
            public void NotifyPlayer(int id, string text) => Notices.Add((id, text));
            public void ShowHit(string kind, int from, List<int> targets) { }
            public void TransferPlayer(int id, string route, string target) => Sent.Add(id);
            public void TransferAll(string route, string target) => SentAll = true;
            public void TransferGroup(List<int> ids, string route, string target) { }
        }

        static GameMode Start(string id, int people, Host host, bool party = false, string rule = "", float roundSec = -1f)
        {
            GameMode m = ModeRegistry.CreateMode(id);
            GameMap map = ModeRegistry.CreateMap(ModeRegistry.Modes[id].MapId, new GameObject("root").transform);
            m.Setup(host, map, new ModeConfig { MinPlayers = 1, WaitSec = 0f, CountdownSec = 0f, RoundSec = roundSec, ResultsSec = 1f, Lobby = "/lobby" });
            m.UtcNow = () => Weekday;
            m.Party = party;
            if (rule != "") Assert.IsTrue(m.SetHostRule(rule));
            for (int i = 1; i <= people; i++) host.Pos[i] = m.OnPlayerJoined(i, "사람" + i);
            Physics.SyncTransforms();
            Run(m, () => m.Phase == "playing", 60);
            Assert.AreEqual("playing", m.Phase);
            return m;
        }

        static void Run(GameMode m, Func<bool> until, int max)
        {
            for (int i = 0; i < max && !until(); i++) m.ServerTick(m.Tick + 1);
        }

        // ------------------------------------------------------------------ 한 판 더

        [Test]
        public void OnlyThoseWhoWantStayInAPublicRoom()
        {
            var host = new Host();
            GameMode m = Start("jump_club", 3, host, roundSec: 0.1f);
            Assert.IsFalse(m.VoteAgain(1), "경기 중에는 못 누른다");
            Run(m, () => m.Phase == "results", 120);
            Assert.IsTrue(m.VoteAgain(1));
            Assert.IsTrue(m.VoteAgain(2));
            Assert.IsTrue(m.VoteAgain(2), "다시 누르면 취소");
            Run(m, () => m.Phase != "results", 120);
            CollectionAssert.AreEquivalent(new[] { 2, 3 }, host.Sent, "원하지 않은 사람만 광장으로");
            Assert.IsFalse(host.SentAll);
            Run(m, () => m.Phase == "playing", 200);
            Assert.AreEqual("playing", m.Phase, "남은 사람끼리 곧 다시 시작");
        }

        [Test]
        public void PartyStaysTogetherWhenHalfWantAnother([Values(1, 0)] int votes)
        {
            var host = new Host();
            GameMode m = Start("jump_club", 2, host, party: true, roundSec: 0.1f);
            Run(m, () => m.Phase == "results", 120);
            if (votes == 1) m.VoteAgain(2);
            Run(m, () => m.Phase != "results", 120);
            Assert.AreEqual(0, host.Sent.Count);
            Assert.AreEqual(votes == 0, host.SentAll, "아무도 안 누르면 예전처럼 모두 광장으로");
        }

        // ------------------------------------------------------------------ 응원

        [Test]
        public void EliminatedPlayerCheersARandomSurvivor()
        {
            var host = new Host();
            GameMode m = Start("jump_club", 3, host);
            Assert.AreNotEqual("", m.Cheer(1), "살아 있으면 못 한다");
            Assert.IsNull(m.OnFell(1), "떨어져 탈락");
            host.Given.Clear();
            Assert.AreEqual("", m.Cheer(1));
            Assert.AreEqual(1, host.Given.Count);
            Assert.Contains(host.Given[0].id, new[] { 2, 3 });
            Assert.AreNotEqual("", m.Cheer(1), "기다려야 또 할 수 있다");
            Assert.AreEqual(1, host.Given.Count);
        }

        // ------------------------------------------------------------------ 방장 규칙 · 주말

        [Test]
        public void HostRuleDecidesTheEvent()
        {
            Assert.AreEqual(ChaosRules.BigHead, Start("obstacle_race", 2, new Host(), true, ChaosRules.BigHead).Event);
            Assert.AreEqual("", Start("obstacle_race", 2, new Host(), true, GameMode.NoEventRule).Event);
            GameMode pub = ModeRegistry.CreateMode("obstacle_race");
            Assert.IsFalse(pub.SetHostRule(ChaosRules.BigHead), "공개 방에서는 못 바꾼다");
            pub.Party = true;
            Assert.IsFalse(pub.SetHostRule("모르는 규칙"));
        }

        [Test]
        public void HostRuleNeverTurnsOnAnEventTheModeCannotHandle()
        {
            GameMode m = Start("survival", 2, new Host(), true, ChaosRules.Gust);
            Assert.AreNotEqual(ChaosRules.Gust, m.Event, "생존전은 자체 돌풍이 있어 빠져 있다");
        }

        [Test]
        public void WeekendRuleRunsInEveryRound()
        {
            var host = new Host();
            GameMode m = Start("obstacle_race", 2, host, roundSec: 0.1f);
            m.UtcNow = () => Saturday;
            for (int round = 0; round < 3; round++)
            {
                Run(m, () => m.Phase == "results", 200);
                m.VoteAgain(1);
                m.VoteAgain(2);
                Run(m, () => m.Phase == "playing", 400);
                Assert.AreEqual(WeekendEvent.At(Saturday).Rule, m.Event);
            }
        }

        // ------------------------------------------------------------------ 카운터

        [Test]
        public void ShovingADiverSendsThemFarther()
        {
            var host = new Host();
            GameMode m = Start("jump_club", 3, host, true, GameMode.NoEventRule);
            host.Pos[1] = Vector3.zero;
            host.Pos[2] = new Vector3(0f, 0f, 1.5f);
            host.Pos[3] = new Vector3(0f, 0f, 200f);
            Run(m, () => m.CanShove(1), 400); // 줄넘기 무대는 처음 6초 동안 못 민다
            CollectionAssert.AreEqual(new[] { 2 }, m.Shove(1, 0f));
            float normal = host.Knocked[0].push.z;
            for (int i = 0; i < 180; i++) m.ServerTick(m.Tick + 1);
            m.TrackPlayer(2, host.Pos[2], false, false, 0.3f);
            CollectionAssert.AreEqual(new[] { 2 }, m.Shove(1, 0f));
            Assert.Greater(host.Knocked[host.Knocked.Count - 1].push.z, normal * 1.2f);
        }

        // ------------------------------------------------------------------ 함정 놓기 레이스

        [Test]
        public void TrapRaceBuildsThenRaces()
        {
            var host = new Host();
            var m = (TrapRaceMode)Start("trap_race", 2, host, true, GameMode.NoEventRule);
            var map = (RaceCourseMap)m.Map;
            m.ServerTick(m.Tick + 1);
            Assert.IsTrue(m.Building);
            Assert.AreEqual(3, m.Entries[1].I("traps_left"));
            Assert.AreNotEqual("", m.HeldItem(1));

            host.Pos[1] = map.GetStartPoint(0);
            Assert.IsFalse(m.UseItem(1, 0f), "출발선에는 못 놓는다");
            Vector3 spot = GameMap.G(2f, 0.1f, 25f);
            host.Pos[1] = spot;
            Assert.IsTrue(m.UseItem(1, 0f));
            Assert.IsFalse(m.UseItem(1, 0f), "같은 자리에는 못 놓는다");
            Assert.AreEqual(1, m.Traps.Count);
            host.Pos[1] = GameMap.G(-2f, 0.1f, 25f);
            Assert.IsTrue(m.UseItem(1, 0f));
            host.Pos[1] = GameMap.G(2f, 0.1f, 45f);
            Assert.IsTrue(m.UseItem(1, 0f));
            Assert.AreEqual("", m.HeldItem(1), "셋을 다 놓았다");
            Assert.IsFalse(m.UseItem(1, 0f));

            // 놓는 동안에는 밟아도 괜찮다
            host.Pos[2] = spot;
            m.ServerTick(m.Tick + 1);
            Assert.IsEmpty(host.Knocked);

            Run(m, () => !m.Building, TrapRaceMode.BuildTicks + 5);
            Assert.IsFalse(m.Building);
            Assert.IsTrue(m.IsFrozen(1), "출발 준비");
            Assert.Less(Vector3.Distance(host.Pos[1], map.GetStartPoint(0)), 0.1f, "출발선으로");
            Assert.AreEqual(3, m.Traps.Count, "함정은 남는다");
            Run(m, () => !m.IsFrozen(1), 200);

            host.Pos[2] = spot;
            m.ServerTick(m.Tick + 1);
            Assert.IsTrue(host.Knocked.Exists(k => k.id == 2), "이제 걸린다");
            Assert.AreEqual(1, m.Entries[1].I("bonus"));
            Assert.AreEqual(0, m.Entries[2].I("bonus"));
            m.ServerTick(m.Tick + 1);
            Assert.AreEqual(1, m.Entries[1].I("bonus"), "같은 사람이 곧바로 또 걸리지 않는다");
        }

        [Test]
        public void TrapBonusCanWinTheRace()
        {
            var host = new Host();
            var m = (TrapRaceMode)Start("trap_race", 3, host, true, GameMode.NoEventRule);
            Run(m, () => !m.Building, TrapRaceMode.BuildTicks + 5);
            Run(m, () => !m.IsFrozen(1), 200);
            Vector3 goal = GameMap.G(0f, 3.6f, RaceCourseMap.FinishZ + 1f);
            m.Entries[2].Data["bonus"] = 1;
            for (int i = 0; i < 600; i++) m.ServerTick(m.Tick + 1); // 10초쯤 달린 뒤
            host.Pos[1] = goal;
            m.ServerTick(m.Tick + 1);
            for (int i = 0; i < 60; i++) m.ServerTick(m.Tick + 1);
            host.Pos[2] = goal;
            m.ServerTick(m.Tick + 1);
            host.Pos[3] = goal;
            Run(m, () => m.Phase == "results", 10);
            Assert.AreEqual(2L, MiniJson.Long(m.LastResults[0], "peer_id"), "1초 늦었지만 함정 보너스 2초로 역전");
        }

        [Test]
        public void TrapsAreOnlyAllowedOnSolidGroundAwayFromRespawns()
        {
            var map = (RaceCourseMap)ModeRegistry.CreateMap("race_course", new GameObject("root").transform);
            for (int i = 0; i < map.CheckpointCount; i++)
                for (int peer = 0; peer < 5; peer++)
                    Assert.IsFalse(map.CanPlaceTrap(map.CheckpointPoint(i, peer)), $"체크포인트 {i}");
            Assert.IsFalse(map.CanPlaceTrap(GameMap.G(0f, 0f, 63f)), "이동 발판");
            Assert.IsFalse(map.CanPlaceTrap(GameMap.G(0f, 0f, 87f)), "사라지는 발판");
            Assert.IsTrue(map.CanPlaceTrap(GameMap.G(0f, 0f, 45f)));
        }

        // ------------------------------------------------------------------ 광장 별 모으기

        [Test]
        public void PlazaStarsCrownTheBestCollector()
        {
            var host = new Host();
            var m = (LobbyMode)ModeRegistry.CreateMode("lobby");
            m.Setup(host, ModeRegistry.CreateMap("lobby_plaza", new GameObject("root").transform), null);
            for (int i = 1; i <= 2; i++) host.Pos[i] = m.OnPlayerJoined(i, "사람" + i);
            m.ServerTick(1);
            Assert.IsFalse(m.StarsOpen);
            m.OpenStars();
            for (int n = 0; n < 3; n++)
            {
                float[] it = m.Items[0];
                host.Pos[1] = new Vector3(it[0], 0f, it[2]);
                m.ServerTick(m.Tick + 1);
            }
            host.Pos[1] = Vector3.zero;
            Run(m, () => !m.StarsOpen, 3000);
            Assert.IsFalse(m.StarsOpen);
            Assert.AreEqual(1, m.StarKing);
            var extra = (Dictionary<string, object>)m.PublicState()["extra"];
            Assert.AreEqual(1L, MiniJson.Long(extra, "leader"));
        }

        // ------------------------------------------------------------------ 진짜 서버와 클라이언트

        class FakeStats : IStatsStore
        {
            public readonly List<Dictionary<string, long>> Saves = new List<Dictionary<string, long>>();
            public Task<DocResult> Read(string uid) => Task.FromResult(new DocResult { Ok = true, Status = 200, Data = new Dictionary<string, object> { { "matches", 40L } } });
            public Task<DocResult> SaveRound(string uid, Dictionary<string, object> fields, Dictionary<string, long> inc)
            {
                Saves.Add(inc);
                return Task.FromResult(new DocResult { Ok = true, Status = 200, Data = new Dictionary<string, object>() });
            }
        }

        class FakeSocial : ISocialStore
        {
            public readonly Dictionary<string, Dictionary<string, object>> Docs = new Dictionary<string, Dictionary<string, object>>();
            public Task<DocResult> Read(string path) => Task.FromResult(Docs.TryGetValue(path, out var d)
                ? new DocResult { Ok = true, Status = 200, Data = d }
                : new DocResult { Ok = false, Status = 404, Data = new Dictionary<string, object>() });
            public Task<DocResult> Write(string path, Dictionary<string, object> fields) => Add(path, fields, new Dictionary<string, long>());
            public Task<DocResult> Add(string path, Dictionary<string, object> fields, Dictionary<string, long> inc)
            {
                if (!Docs.TryGetValue(path, out var d)) Docs[path] = d = new Dictionary<string, object>();
                foreach (var kv in fields) d[kv.Key] = kv.Value;
                foreach (var kv in inc) d[kv.Key] = MiniJson.Long(d, kv.Key) + kv.Value;
                return Task.FromResult(new DocResult { Ok = true, Status = 200, Data = d });
            }
            public Task<List<Dictionary<string, object>>> Top(string collection, string field, int count) =>
                Task.FromResult(Docs.Where(kv => kv.Key.StartsWith(collection + "/")).Select(kv => kv.Value).OrderByDescending(d => MiniJson.Long(d, field)).Take(count).ToList());
        }

        static GameServer Serve(string mode, FakeStats stats, FakeSocial social, DateTime now, ModeConfig cfg = null)
        {
            var s = new GameObject("GameServer together").AddComponent<GameServer>();
            s.Port = 0;
            s.ModeId = mode;
            s.ModeCfg = cfg ?? new ModeConfig();
            s.Records = stats;
            s.Social = social;
            s.TestUid = peer => "uid-" + peer;
            s.UtcNow = () => now;
            Assert.IsTrue(s.StartServer());
            s.Mode.UtcNow = () => now;
            return s;
        }

        static GameClient Join(GameServer s, string nick, int title = 0)
        {
            var c = new GameObject("Client " + nick).AddComponent<GameClient>();
            c.Url = $"ws://127.0.0.1:{s.ListeningPort}/";
            c.Nickname = nick;
            c.BotMode = "idle";
            c.ShareServerMap = true;
            c.TitleId = title;
            return c;
        }

        static IEnumerator WaitUntil(Func<bool> cond, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!cond() && Time.realtimeSinceStartup < end) yield return null;
        }

        static List<object> RowsOf(Dictionary<string, object> d) => d != null && d.TryGetValue("rows", out object o) ? (List<object>)o : null;

        [UnityTest]
        public IEnumerator PlayersTalkBefriendAndReportThroughTheServer()
        {
            var social = new FakeSocial();
            GameServer s = Serve("lobby", new FakeStats(), social, Weekday);
            GameClient a = Join(s, "가가", title: 2), b = Join(s, "나나", title: 3);
            yield return WaitUntil(() => a.Remotes.Count == 1 && b.Remotes.Count == 1, 8f);
            Assert.AreEqual(1, a.Remotes.Count);
            Assert.AreEqual(2, b.Remotes[a.MyId].Title, "40판 → 파티 단골");
            Assert.AreEqual(0, a.Remotes[b.MyId].Title, "150판 칭호는 자격이 없어 서버가 뺀다");

            a.RequestSay(1);
            yield return WaitUntil(() => b.Feed.Count > 0, 3f);
            Assert.AreEqual($"가가: {QuickChat.Messages[1]}", b.Feed[0].Text);

            Assert.IsTrue(a.AskFriend(b.MyId));
            yield return WaitUntil(() => b.Notices.Exists(n => n.Contains("친구가 되고 싶대요")), 3f);
            Assert.IsFalse(social.Docs.ContainsKey("stats/uid-" + a.MyId), "한쪽만 눌러서는 친구가 안 된다");
            Assert.IsTrue(b.AskFriend(a.MyId));
            yield return WaitUntil(() => social.Docs.ContainsKey("stats/uid-" + b.MyId), 3f);
            Assert.AreEqual("uid-" + b.MyId, Friend.FromList(social.Docs["stats/uid-" + a.MyId]["friends"])[0].Uid);

            // 접속 표시가 쓰인 뒤 친구 목록에 접속 중으로
            yield return WaitUntil(() => social.Docs.ContainsKey("presence/uid-" + b.MyId), 3f);
            yield return WaitUntil(() => a.AskSocial("friends"), 3f);
            yield return WaitUntil(() => a.FriendsData != null, 3f);
            var row = (Dictionary<string, object>)RowsOf(a.FriendsData)[0];
            Assert.AreEqual("나나", MiniJson.Str(row, "nick"));
            Assert.IsTrue((bool)row["on"]);
            StringAssert.DoesNotContain("uid-", MiniJson.Serialize(row), "계정 번호는 내보내지 않는다");

            yield return WaitUntil(() => a.RemoveFriend(MiniJson.Str(row, "key")), 3f);
            yield return WaitUntil(() => Friend.FromList(social.Docs["stats/uid-" + b.MyId]["friends"]).Count == 0, 3f);
            Assert.AreEqual(0, Friend.FromList(social.Docs["stats/uid-" + a.MyId]["friends"]).Count);
            Assert.AreEqual(0, Friend.FromList(social.Docs["stats/uid-" + b.MyId]["friends"]).Count, "두 사람 모두에게서 지워진다");

            yield return WaitUntil(() => a.Report(b.MyId, 1), 3f);
            yield return WaitUntil(() => social.Docs.Keys.Any(k => k.StartsWith("reports/")), 3f);
            yield return WaitUntil(() => a.Report(b.MyId, 1), 3f);
            yield return WaitUntil(() => a.Notices.Exists(n => n.Contains("이미 신고")), 3f);
            var reports = social.Docs.Where(kv => kv.Key.StartsWith("reports/")).ToList();
            Assert.AreEqual(1, reports.Count, "같은 사람을 두 번 신고해도 하나");
            Assert.AreEqual("uid-" + b.MyId, reports[0].Value["to"]);
        }

        [UnityTest]
        public IEnumerator RoundsFeedRankingAndTheCommunityGoal()
        {
            var stats = new FakeStats();
            var social = new FakeSocial();
            string week = WeekendEvent.WeekKey(Saturday);
            social.Docs["community/" + week] = new Dictionary<string, object> { { "rounds", (long)GameServer.CommunityGoal } };
            GameServer s = Serve("party", stats, social, Saturday, new ModeConfig { MinPlayers = 1, WaitSec = 1.5f, CountdownSec = 0.2f, RoundSec = 0.5f, ResultsSec = 8f });
            GameClient c = Join(s, "랭커");
            yield return WaitUntil(() => stats.Saves.Count > 0, 12f);
            Assert.AreEqual(1, stats.Saves.Count);
            yield return WaitUntil(() => c.ModeState != null && MiniJson.Str(c.ModeState, "phase") == "results", 3f);
            var row = (Dictionary<string, object>)((List<object>)c.ModeState["results"])[0];
            Assert.AreEqual(WeekendEvent.BonusPercent + GameServer.CommunityBonusPercent, MiniJson.Long(row, "xp_bonus"), "주말 + 공동 목표");
            Dictionary<string, object> rank = social.Docs[$"rank_{week}/uid-{c.MyId}"];
            Assert.AreEqual(stats.Saves[0]["xp"], MiniJson.Long(rank, "xp"));
            Assert.AreEqual(GameServer.CommunityGoal + 1, MiniJson.Long(social.Docs["community/" + week], "rounds"));

            Assert.IsTrue(c.AskSocial("rank"));
            yield return WaitUntil(() => c.RankData != null, 3f);
            Assert.AreEqual("랭커", MiniJson.Str((Dictionary<string, object>)RowsOf(c.RankData)[0], "nick"));
        }

        [UnityTest]
        public IEnumerator OfflineTrapRaceRunsWithBots()
        {
            var c = new GameObject("Offline").AddComponent<GameClient>();
            c.Nickname = "연습";
            c.Offline = true;
            c.OfflineModeId = "trap_race";
            yield return WaitUntil(() => c.ModeState != null && MiniJson.Long(MiniJson.Obj(c.ModeState, "extra"), "build_end") > 0, 12f);
            Assert.Greater(MiniJson.Long(MiniJson.Obj(c.ModeState, "extra"), "build_end"), 0);
            Time.timeScale = 4f;
            try
            {
                // 화면 없는 실행에서는 RaceProps 를 만들지 않으므로 상태로 확인한다
                Func<int> traps = () => MiniJson.Obj(c.ModeState, "extra") is Dictionary<string, object> x && x.TryGetValue("traps", out object t) && t is List<object> l ? l.Count : 0;
                yield return WaitUntil(() => traps() > 0, 15f);
                Assert.Greater(traps(), 0, "봇도 함정을 놓는다");
                yield return WaitUntil(() => MiniJson.Long(MiniJson.Obj(c.ModeState, "extra"), "build_end") == 0, 20f);
                Assert.AreEqual(0, MiniJson.Long(MiniJson.Obj(c.ModeState, "extra"), "build_end"), "달리기로 넘어간다");
            }
            finally
            {
                Time.timeScale = 1f;
            }
        }
    }
}
