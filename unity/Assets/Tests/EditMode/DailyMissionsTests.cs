using System;
using System.Collections.Generic;
using NUnit.Framework;
using PartyWorld.Auth;

namespace PartyWorld.Tests
{
    /// <summary>오늘의 미션: 한국 시각 날짜, 오늘의 3개, 진행·보너스 계산</summary>
    public class DailyMissionsTests
    {
        static readonly RoundCounters Played = new RoundCounters { Mode = "racing" };

        static string DayWith(string missionId)
        {
            DateTime d = new DateTime(2026, 1, 1, 3, 0, 0, DateTimeKind.Utc);
            for (int i = 0; i < 400; i++)
            {
                string day = DailyMissions.DayKey(d.AddDays(i));
                foreach (int m in DailyMissions.Today(day))
                    if (DailyMissions.Pool[m].Id == missionId) return day;
            }
            Assert.Fail("no day picks " + missionId);
            return "";
        }

        static int Slot(string day, string missionId) => Array.FindIndex(DailyMissions.Today(day), m => DailyMissions.Pool[m].Id == missionId);

        [Test]
        public void DayKeyUsesKoreanMidnight()
        {
            Assert.AreEqual("2026-12-19", DailyMissions.DayKey(new DateTime(2026, 12, 19, 14, 59, 0, DateTimeKind.Utc)));
            Assert.AreEqual("2026-12-20", DailyMissions.DayKey(new DateTime(2026, 12, 19, 15, 0, 0, DateTimeKind.Utc)));
        }

        [Test]
        public void TodayIsThreeDistinctAndStable()
        {
            var seen = new HashSet<int>();
            DateTime d = new DateTime(2026, 12, 1, 3, 0, 0, DateTimeKind.Utc);
            for (int i = 0; i < 60; i++)
            {
                string day = DailyMissions.DayKey(d.AddDays(i));
                int[] t = DailyMissions.Today(day);
                Assert.AreEqual(3, t.Length);
                Assert.AreEqual(3, new HashSet<int>(t).Count, "서로 다른 3개");
                foreach (int m in t) Assert.That(m, Is.InRange(0, DailyMissions.Pool.Length - 1));
                CollectionAssert.AreEqual(t, DailyMissions.Today(day), "같은 날은 늘 같은 미션");
                seen.UnionWith(t);
            }
            Assert.GreaterOrEqual(seen.Count, 8, "날마다 고르게 바뀐다");
        }

        [Test]
        public void ProgressAddsAndCaps()
        {
            string day = DayWith("play3");
            int s = Slot(day, "play3");
            var st = new DailyState();
            for (int i = 1; i <= 4; i++)
            {
                DailyUpdate u = DailyMissions.Apply(st, day, Played);
                st = u.State;
                Assert.AreEqual(Math.Min(i, 3), st.P[s]);
                Assert.AreEqual(i >= 3, st.C[s]);
                Assert.AreEqual(i == 3, u.JustCleared.Contains(s), "완료 알림은 처음 한 번");
            }
        }

        [Test]
        public void BonusPaidOnceIncludingAllDone()
        {
            string day = DayWith("play3");
            int s = Slot(day, "play3");
            var st = new DailyState { Day = day };
            for (int i = 0; i < 3; i++)
            {
                if (i == s) st.P[i] = 2;
                else
                {
                    st.P[i] = DailyMissions.Pool[DailyMissions.Today(day)[i]].Target;
                    st.C[i] = true;
                }
            }
            DailyUpdate u = DailyMissions.Apply(st, day, Played);
            Assert.AreEqual(DailyMissions.MissionXp + DailyMissions.AllDoneXp, u.BonusXp);
            CollectionAssert.AreEqual(new[] { s }, u.JustCleared);
            Assert.AreEqual(0, DailyMissions.Apply(u.State, day, Played).BonusXp, "두 번 주지 않는다");
        }

        [Test]
        public void TwoMissionsInOneRound()
        {
            // 우승 한 번이 '1번 우승'과 '판 3번'(마지막 판)을 함께 채울 수 있다
            DateTime d = new DateTime(2026, 1, 1, 3, 0, 0, DateTimeKind.Utc);
            for (int i = 0; i < 400; i++)
            {
                string day = DailyMissions.DayKey(d.AddDays(i));
                int a = Slot(day, "win1"), b = Slot(day, "play3");
                if (a < 0 || b < 0) continue;
                var st = new DailyState { Day = day };
                st.P[b] = 2;
                DailyUpdate u = DailyMissions.Apply(st, day, new RoundCounters { Mode = "racing", Win = true, Top3 = true });
                CollectionAssert.IsSupersetOf(u.JustCleared, new[] { a, b });
                Assert.GreaterOrEqual(u.BonusXp, 2 * DailyMissions.MissionXp);
                return;
            }
            Assert.Inconclusive("no day with win1 and play3");
        }

        [Test]
        public void NewDayStartsFromZero()
        {
            var stored = DailyState.FromMap(new Dictionary<string, object>
            {
                { "day", "2026-12-18" }, { "p", new List<object> { 2L, 2L, 2L } }, { "c", new List<object> { true, true, true } },
            });
            DailyUpdate u = DailyMissions.Apply(stored, "2026-12-19", new RoundCounters { Mode = "lobby_never_counts_here" });
            Assert.AreEqual("2026-12-19", u.State.Day);
            // 어제 진행(2)은 사라지고 이번 판 몫(판 N번 미션은 1, 나머지는 0)만 남는다
            int[] todays = DailyMissions.Today("2026-12-19");
            for (int i = 0; i < 3; i++)
                Assert.AreEqual(DailyMissions.Pool[todays[i]].Id.StartsWith("play") ? 1 : 0, u.State.P[i], DailyMissions.Pool[todays[i]].Id);
            CollectionAssert.AreEqual(new[] { false, false, false }, u.State.C);
            Assert.AreEqual(0, u.BonusXp);
        }

        [Test]
        public void MalformedMapIsEmpty()
        {
            foreach (var m in new[]
            {
                null,
                new Dictionary<string, object> { { "p", new List<object> { 1L } } },
                new Dictionary<string, object> { { "day", 5L }, { "p", "x" } },
                new Dictionary<string, object> { { "day", "2026-12-19" }, { "p", new List<object> { "a", 1L, 2L } }, { "c", new List<object> { 1L, true, false } } },
            })
            {
                DailyState s = DailyState.FromMap(m);
                Assert.AreEqual("", s.Day);
                CollectionAssert.AreEqual(new[] { 0, 0, 0 }, s.P);
            }
            var real = new DailyState { Day = "2026-12-19", P = new[] { 1, 0, 2 }, C = new[] { false, false, true } };
            DailyState back = DailyState.FromMap(real.ToMap());
            Assert.AreEqual(real.Day, back.Day);
            CollectionAssert.AreEqual(real.P, back.P);
            CollectionAssert.AreEqual(real.C, back.C);
        }

        [Test]
        public void ApplyDoesNotMutateStored()
        {
            string day = DayWith("play3");
            var st = new DailyState { Day = day };
            DailyMissions.Apply(st, day, Played);
            CollectionAssert.AreEqual(new[] { 0, 0, 0 }, st.P);
        }
    }
}
