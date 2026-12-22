using System;
using System.Collections.Generic;
using NUnit.Framework;
using PartyWorld.Auth;
using PartyWorld.Game;
using PartyWorld.Modes;
using PartyWorld.Net;

namespace PartyWorld.Tests
{
    /// <summary>함께 노는 기능의 계산 부분: 칭호, 주말 이벤트, 안내, 다음 쇼 주소, 친구 목록</summary>
    public class TogetherTests
    {
        static Dictionary<string, object> Stats(params (string key, long n)[] v)
        {
            var d = new Dictionary<string, object>();
            foreach (var (key, n) in v) d[key] = n;
            return d;
        }

        [Test]
        public void TitlesAreEarnedFromStatsOnly()
        {
            Assert.AreEqual(0, Titles.Allowed(1, null));
            Assert.AreEqual(0, Titles.Allowed(1, Stats()), "한 판도 안 했으면 없음");
            Assert.AreEqual(1, Titles.Allowed(1, Stats(("matches", 1))));
            Assert.AreEqual(0, Titles.Allowed(2, Stats(("matches", 29))));
            Assert.AreEqual(2, Titles.Allowed(2, Stats(("matches", 30))));
            Assert.AreEqual(0, Titles.Allowed(-3, Stats(("matches", 999))));
            Assert.AreEqual(0, Titles.Allowed(999, Stats(("matches", 999))));
            CollectionAssert.AreEqual(new[] { 0 }, Titles.EarnedIds(Stats()));
        }

        [Test]
        public void TitleNamesAreUniqueAndExplained()
        {
            var seen = new HashSet<string>();
            for (int i = 1; i < Titles.All.Length; i++)
            {
                Assert.IsTrue(seen.Add(Titles.Name(i)), Titles.Name(i));
                Assert.IsNotEmpty(Titles.All[i].How);
            }
            Assert.AreEqual("", Titles.Name(0));
            Assert.AreEqual("", Titles.Name(999));
        }

        [Test]
        public void WeekendFollowsKoreanTime()
        {
            // 2026-12-26 은 토요일. 한국 시각 토요일 0시 = UTC 금요일 15시
            Assert.IsNull(WeekendEvent.At(new DateTime(2026, 12, 25, 14, 59, 0, DateTimeKind.Utc)));
            Assert.IsNotNull(WeekendEvent.At(new DateTime(2026, 12, 25, 15, 0, 0, DateTimeKind.Utc)));
            Assert.IsNotNull(WeekendEvent.At(new DateTime(2026, 12, 27, 14, 59, 0, DateTimeKind.Utc)));
            Assert.IsNull(WeekendEvent.At(new DateTime(2026, 12, 27, 15, 0, 0, DateTimeKind.Utc)));
        }

        [Test]
        public void WeekendRuleIsTheSameAllWeekendAndChangesNextWeek()
        {
            var sat = new DateTime(2026, 12, 26, 3, 0, 0, DateTimeKind.Utc);
            string rule = WeekendEvent.At(sat).Rule;
            Assert.AreEqual(rule, WeekendEvent.At(sat.AddDays(1)).Rule);
            Assert.AreNotEqual(rule, WeekendEvent.At(sat.AddDays(7)).Rule);
            CollectionAssert.Contains(new ObstacleRaceMode().EventPool, rule);
        }

        [Test]
        public void WeekKeyIsTheMondayInKorea()
        {
            Assert.AreEqual("20261221", WeekendEvent.WeekKey(new DateTime(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc)));
            Assert.AreEqual("20261221", WeekendEvent.WeekKey(new DateTime(2026, 12, 20, 15, 0, 0, DateTimeKind.Utc)), "한국 시각 월요일 0시부터");
            Assert.AreEqual("20261214", WeekendEvent.WeekKey(new DateTime(2026, 12, 20, 14, 59, 0, DateTimeKind.Utc)));
        }

        [Test]
        public void EveryMinigameHasAShortGuide()
        {
            foreach (string id in ModeRegistry.Modes.Keys)
            {
                if (id == "lobby" || ShowPlan.IsShow(id)) continue;
                string line = ModeGuide.Line(id);
                Assert.IsNotEmpty(line, id);
                Assert.LessOrEqual(line.Length, 24, id + ": 3초에 읽을 수 있게");
            }
            Assert.AreEqual("", ModeGuide.Line("lobby"));
        }

        [Test]
        public void NextShowGoesFromTheLobbyRouteToTheOpenShow()
        {
            ShowPlan.Stage first = ShowPlan.First;
            Assert.AreEqual("/" + first.Id, GameClient.ShowRoute("/lobby", first));
            Assert.AreEqual("/p/2/" + first.Id, GameClient.ShowRoute("/p/2/lobby", first));
            Assert.AreEqual(":" + first.Port, GameClient.ShowRoute(":7777", first));
            Assert.AreEqual("", GameClient.ShowRoute("", first));
        }

        [Test]
        public void FriendListSurvivesBadData()
        {
            var list = new List<object>
            {
                new Dictionary<string, object> { { "uid", "a" }, { "nick", "가나" } },
                "이상한 값", null,
                new Dictionary<string, object> { { "nick", "uid 없음" } },
                new Dictionary<string, object> { { "uid", "a" }, { "nick", "중복" } },
            };
            List<Friend> f = Friend.FromList(list);
            Assert.AreEqual(1, f.Count);
            Assert.AreEqual("가나", f[0].Nick);
            Assert.AreEqual(0, Friend.FromList(null).Count);
            Assert.AreEqual(1, Friend.FromList(Friend.ToList(f)).Count);
        }

        [Test]
        public void ScreenTextsDoNotOverlap([Values(600f, 855f, 1080f, 1440f)] float sh, [Values(0.7f, 1f, 1.3f)] float s, [Values] bool coop)
        {
            foreach (bool line in new[] { false, true })
            {
                float announce = GameHud.AnnounceTop(sh, s, coop, line);
                if (line) Assert.GreaterOrEqual(announce, sh * 0.15f + 46f * s, "안내 줄 아래에 알림");
                Assert.GreaterOrEqual(GameHud.GustTop(sh, s, coop, line, true), announce + 50f * s, "알림 아래에 돌풍");
                Assert.GreaterOrEqual(GameHud.BigCenter(sh, s, coop, line, true) - 58f * s, announce + 55f * s, "알림 아래에 큰 글자");
            }
            Assert.LessOrEqual(GameHud.QuickChatTop(sh, s, false, true) + 94f * s, GameHud.ItemNameTop(sh, s), "퀵메시지는 아이템 이름 위에");
        }

        [Test]
        public void SpectatorGoesAroundThePeopleStillPlaying()
        {
            Assert.AreEqual(0, GameClient.NextAlive(new List<int>(), 5), "아무도 없으면 내 캐릭터로");
            Assert.AreEqual(3, GameClient.NextAlive(new List<int> { 7, 3 }, 0));
            Assert.AreEqual(7, GameClient.NextAlive(new List<int> { 7, 3 }, 3));
            Assert.AreEqual(3, GameClient.NextAlive(new List<int> { 7, 3 }, 7), "끝이면 처음으로");
            Assert.AreEqual(7, GameClient.NextAlive(new List<int> { 7, 3 }, 5), "보던 사람이 떨어져도 다음 사람으로");
        }

        [Test]
        public void BigWordsFadeButCountdownStays()
        {
            Assert.AreEqual(1f, GameHud.BigAlpha("3", 60f));
            Assert.AreEqual(1f, GameHud.BigAlpha("탈락!", 1f));
            Assert.AreEqual(0f, GameHud.BigAlpha("탈락!", 3f));
        }

        [Test]
        public void QuickMessagesAndReportsAreBounded()
        {
            Assert.IsFalse(QuickChat.IsValid(-1));
            Assert.IsFalse(QuickChat.IsValid(QuickChat.Messages.Length));
            Assert.AreEqual(8, QuickChat.Messages.Length, "숫자 키 1~8");
            Assert.IsFalse(ReportReasons.IsValid(ReportReasons.Names.Length));
        }
    }
}
