using System;
using System.Globalization;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 주말 이벤트: 한국 시각 토·일요일에는 그 주의 대소동 규칙 하나가 모든 판에 켜지고 경험치를 조금 더 준다.
    /// 규칙은 주마다 차례로 바뀐다. 놓쳐도 잃는 것은 없다 (한정 보상 없음).
    /// </summary>
    public sealed class WeekendEvent
    {
        /// <summary>GameMode.EventPool 의 이벤트 이름</summary>
        public string Rule;
        public string Name => "주말 " + Rule;

        public const int BonusPercent = 20;

        static readonly string[] Rules = { ChaosRules.BigHead, ChaosRules.LowGravity, GameMode.BrawlEvent, ChaosRules.Slippery, ChaosRules.Gust };

        /// <summary>주말이 아니면 null</summary>
        public static WeekendEvent At(DateTime utcNow)
        {
            DateTime kst = utcNow.AddHours(9);
            if (kst.DayOfWeek != DayOfWeek.Saturday && kst.DayOfWeek != DayOfWeek.Sunday) return null;
            return new WeekendEvent { Rule = Rules[(int)(WeekNumber(utcNow) % Rules.Length)] };
        }

        /// <summary>한국 시각 월요일에 바뀌는 주 번호 (1970-01-05 월요일부터 센다)</summary>
        public static long WeekNumber(DateTime utcNow) =>
            (long)Math.Floor((utcNow.AddHours(9) - new DateTime(1970, 1, 5, 0, 0, 0, DateTimeKind.Utc)).TotalDays / 7.0);

        /// <summary>그 주의 월요일 날짜 "20261221" (주간 랭킹·공동 목표 저장 이름)</summary>
        public static string WeekKey(DateTime utcNow) =>
            new DateTime(1970, 1, 5, 0, 0, 0, DateTimeKind.Utc).AddDays(WeekNumber(utcNow) * 7).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
    }
}
