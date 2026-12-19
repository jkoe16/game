using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PartyWorld.Auth
{
    /// <summary>한 판에서 한 사람에게 일어난 일 (서버가 결과와 하이라이트 집계로 채운다)</summary>
    public struct RoundCounters
    {
        public string Mode;
        public bool Win, Top3, ShowFinal;
        public int Dives, Knocks;
        public float Flight;
    }

    public sealed class Mission
    {
        public string Id, Text;
        public int Target;
        /// <summary>이번 판이 이 미션에 보태는 양</summary>
        public Func<RoundCounters, int> Count;
    }

    /// <summary>stats/{uid}.daily: { day, p: [3], c: [3] } — 오늘 날짜, 미션별 진행, 완료 여부</summary>
    public sealed class DailyState
    {
        public string Day = "";
        public int[] P = new int[3];
        public bool[] C = new bool[3];

        public DailyState Copy() => new DailyState { Day = Day, P = (int[])P.Clone(), C = (bool[])C.Clone() };

        public Dictionary<string, object> ToMap() => new Dictionary<string, object>
        {
            { "day", Day },
            { "p", new List<object> { (long)P[0], (long)P[1], (long)P[2] } },
            { "c", new List<object> { C[0], C[1], C[2] } },
        };

        /// <summary>모양이 조금이라도 이상하면 빈 상태 (진행을 잘못 읽어 보너스를 다시 주지 않게)</summary>
        public static DailyState FromMap(Dictionary<string, object> m)
        {
            var s = new DailyState();
            if (m == null || !(m.TryGetValue("day", out object d) && d is string day)) return s;
            if (!(m.TryGetValue("p", out object po) && po is List<object> p && p.Count == 3)) return s;
            if (!(m.TryGetValue("c", out object co) && co is List<object> c && c.Count == 3)) return s;
            var r = new DailyState { Day = day };
            for (int i = 0; i < 3; i++)
            {
                if (!(c[i] is bool b)) return s;
                switch (p[i])
                {
                    case long l: r.P[i] = (int)Math.Max(0, Math.Min(l, 1000)); break;
                    case double dv: r.P[i] = (int)Math.Max(0, Math.Min(dv, 1000)); break;
                    case int iv: r.P[i] = Math.Max(0, Math.Min(iv, 1000)); break;
                    default: return s;
                }
                r.C[i] = b;
            }
            return r;
        }
    }

    public sealed class DailyUpdate
    {
        public DailyState State;
        public List<int> JustCleared = new List<int>();
        public int BonusXp;

        /// <summary>결과표 줄에 싣는 모양: 상태 + 이번에 끝낸 미션 칸 + 보너스 경험치</summary>
        public Dictionary<string, object> ToRowMap()
        {
            Dictionary<string, object> m = State.ToMap();
            var cleared = new List<object>();
            foreach (int i in JustCleared) cleared.Add((long)i);
            m["cleared"] = cleared;
            m["bonus_xp"] = (long)BonusXp;
            return m;
        }
    }

    /// <summary>
    /// 오늘의 미션: 한국 시각 날짜마다 모두에게 같은 3개 (12개 중에서 날짜로 고른다).
    /// 서버가 판마다 진행을 더하고, 처음 끝낸 미션마다 보너스 경험치, 셋 다 끝내면 추가 보너스.
    /// </summary>
    public static class DailyMissions
    {
        public const int MissionXp = 60, AllDoneXp = 120;

        static Mission M(string id, string text, int target, Func<RoundCounters, int> count) =>
            new Mission { Id = id, Text = text, Target = target, Count = count };

        public static readonly Mission[] Pool =
        {
            M("play3", "판 3번 하기", 3, r => 1),
            M("play5", "판 5번 하기", 5, r => 1),
            M("win1", "1번 우승하기", 1, r => r.Win ? 1 : 0),
            M("top3x2", "3위 안에 2번 들기", 2, r => r.Top3 ? 1 : 0),
            M("dive10", "다이브 10번 하기", 10, r => r.Dives),
            M("knock5", "5번 넘어지기", 5, r => r.Knocks),
            M("fly8", "한 번에 8m 날아가기", 1, r => r.Flight >= 8f ? 1 : 0),
            M("race1", "장애물 레이스 완주하기", 1, r => r.Mode == "obstacle_race" && r.Win ? 1 : 0),
            M("survive1", "최후의 생존자에서 끝까지 버티기", 1, r => r.Mode == "survival" && r.Win ? 1 : 0),
            M("ball1", "팀 공놀이 이기기", 1, r => r.Mode == "team_ball" && r.Win ? 1 : 0),
            M("coins1", "보물 수집 1등 하기", 1, r => r.Mode == "party" && r.Win ? 1 : 0),
            M("final1", "파티 쇼 결승 나가기", 1, r => r.ShowFinal ? 1 : 0),
        };

        /// <summary>한국 시각(UTC+9) 날짜 "yyyy-MM-dd"</summary>
        public static string DayKey(DateTime utcNow) => utcNow.AddHours(9).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        /// <summary>오늘의 미션 3개 (Pool 번호). FNV-1a 해시로 고르므로 서버와 클라이언트가 같은 답을 낸다</summary>
        public static int[] Today(string day)
        {
            uint h = 2166136261;
            foreach (byte b in Encoding.UTF8.GetBytes(day ?? ""))
            {
                h ^= b;
                h *= 16777619;
            }
            var left = new List<int>();
            for (int i = 0; i < Pool.Length; i++) left.Add(i);
            var pick = new int[3];
            for (int k = 0; k < 3; k++)
            {
                h ^= h >> 13;
                h *= 0x5bd1e995;
                h ^= h >> 15;
                int j = (int)(h % (uint)left.Count);
                pick[k] = left[j];
                left.RemoveAt(j);
            }
            return pick;
        }

        /// <summary>메뉴에 보일 오늘의 3개: 문구, 진행, 목표, 완료 (저장된 날짜가 오늘이 아니면 0부터)</summary>
        public static List<(string text, int p, int target, bool done)> View(DailyState s, string today)
        {
            bool fresh = s != null && s.Day == today;
            var list = new List<(string, int, int, bool)>();
            int[] todays = Today(today);
            for (int i = 0; i < 3; i++)
            {
                Mission m = Pool[todays[i]];
                list.Add((m.Text, fresh ? Math.Min(s.P[i], m.Target) : 0, m.Target, fresh && s.C[i]));
            }
            return list;
        }

        /// <summary>결과표의 daily(상태 + cleared + bonus_xp)에서 상태만 화면용 기록에 넣는다 (저장은 서버가 했다)</summary>
        public static void ApplyDailyTo(Dictionary<string, object> stats, Dictionary<string, object> rowDaily)
        {
            if (stats == null || rowDaily == null) return;
            DailyState s = DailyState.FromMap(rowDaily);
            if (s.Day == "") return;
            stats["daily"] = s.ToMap();
        }

        /// <summary>결과 화면 알림: "미션 완료! 판 3번 하기 +60XP" (+ 줄바꿈 "오늘의 미션 모두 완료! +120XP"). 끝낸 게 없으면 ""</summary>
        public static string ClearedText(Dictionary<string, object> rowDaily)
        {
            if (rowDaily == null || !(rowDaily.TryGetValue("cleared", out object co) && co is List<object> cleared) || cleared.Count == 0) return "";
            DailyState s = DailyState.FromMap(rowDaily);
            if (s.Day == "") return "";
            int[] todays = Today(s.Day);
            var names = new List<string>();
            foreach (object o in cleared)
            {
                long i = o is long l ? l : o is double d ? (long)d : -1;
                if (i >= 0 && i < 3) names.Add(Pool[todays[i]].Text + $" +{MissionXp}XP");
            }
            if (names.Count == 0) return "";
            string text = "미션 완료! " + string.Join(" · ", names);
            long bonus = MiniJson.Long(rowDaily, "bonus_xp");
            if (bonus >= MissionXp * names.Count + AllDoneXp) text += $"\n오늘의 미션 모두 완료! +{AllDoneXp}XP";
            return text;
        }

        /// <summary>이번 판을 더한 새 상태 (stored 는 건드리지 않는다). 날짜가 바뀌었으면 0부터</summary>
        public static DailyUpdate Apply(DailyState stored, string today, RoundCounters round)
        {
            DailyState s = stored != null && stored.Day == today ? stored.Copy() : new DailyState { Day = today };
            bool allBefore = s.C[0] && s.C[1] && s.C[2];
            var u = new DailyUpdate { State = s };
            int[] todays = Today(today);
            for (int i = 0; i < 3; i++)
            {
                if (s.C[i]) continue;
                Mission m = Pool[todays[i]];
                s.P[i] = Math.Min(m.Target, s.P[i] + Math.Max(0, m.Count(round)));
                if (s.P[i] < m.Target) continue;
                s.C[i] = true;
                u.JustCleared.Add(i);
            }
            u.BonusXp = MissionXp * u.JustCleared.Count + (!allBefore && s.C[0] && s.C[1] && s.C[2] ? AllDoneXp : 0);
            return u;
        }
    }
}
