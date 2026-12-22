using System.Collections.Generic;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 쇼: 미니게임 여러 판을 이어서 하며 판마다 일부가 탈락하고, 마지막 결승에서 한 명이 우승한다.
    /// 라운드마다 같은 유형의 미니게임 중 하나를 무작위로 고른다 (판마다 구성이 다르다):
    ///   1라운드 레이스/점수 · 2라운드 술래/자리/피하기 · 3라운드 생존 · 4라운드 기억/팀 · 결승 목숨 하나 생존.
    /// 단계(Stage) = 라운드 × 미니게임 하나. 단계마다 서버가 따로 돈다 (모드 ID "show_color" 등, 규칙은 기존 미니게임 그대로 + 통과 판정).
    /// 판이 끝나면 통과한 사람은 다음 라운드의 무작위 단계 서버로 함께 옮겨 가고(방장 일행 기능), 탈락한 사람은 광장으로 돌아간다.
    /// 인원은 Size 까지 봇이 채운다 → 통과 인원(Qualify) = 다음 라운드 Size.
    /// </summary>
    public static class ShowPlan
    {
        public sealed class Stage
        {
            /// <summary>서버 모드 ID (게이트웨이 경로·포트에 쓰인다)</summary>
            public string Id;
            /// <summary>규칙을 빌려 오는 미니게임</summary>
            public string BaseMode;
            /// <summary>라운드 번호 (0부터)</summary>
            public int Index;
            /// <summary>이 단계 시작 인원 (모자라면 봇)</summary>
            public int Size;
            /// <summary>다음 라운드로 가는 인원 (결승은 1 = 우승자)</summary>
            public int Qualify;
            /// <summary>미니게임 이름 (예: "색깔 발판")</summary>
            public string Game;
            public int Port;
            public bool Final => Index == RoundCount - 1;
            public int Count => RoundCount;
            /// <summary>"2라운드 · 색깔 발판", "결승 · 생존전"</summary>
            public string Name => (Final ? "결승" : $"{Index + 1}라운드") + " · " + Game;
        }

        public const int RoundCount = 5;
        static readonly int[] Sizes = { 8, 7, 5, 4, 3 };
        static readonly int[] Qualifies = { 7, 5, 4, 3, 1 };

        public static readonly Stage[] Stages =
        {
            S("show_race", "obstacle_race", 0, "장애물 레이스", 7791),
            S("show_racing", "racing", 0, "레이싱", 7802),
            S("show_party", "party", 0, "보물 수집", 7793),
            S("show_ribbon", "ribbon_tag", 1, "리본 뺏기", 7796),
            S("show_hill", "hill", 1, "언덕 차지하기", 7803),
            S("show_meteor", "meteor", 1, "별똥별 피하기", 7804),
            S("show_survival", "survival", 2, "최후의 생존자", 7792),
            S("show_color", "color_floor", 2, "색깔 발판", 7795),
            S("show_jump", "jump_club", 2, "줄넘기 무대", 7805),
            S("show_hex", "hex_fall", 2, "사라지는 육각 타일", 7811),
            S("show_memory", "memory_tiles", 3, "기억 타일", 7797),
            S("show_ball", "team_ball", 3, "팀 공놀이", 7798),
            S("show_bomb", "bomb_tag", 3, "폭탄 돌리기", 7810),
            S("show_final", "survival", 4, "목숨 하나 생존전", 7794),
            S("show_final_color", "color_floor", 4, "색깔 발판 끝장전", 7799),
            S("show_final_jump", "jump_club", 4, "줄넘기 끝장전", 7806),
            S("show_final_meteor", "meteor", 4, "별똥별 끝장전", 7807),
            S("show_final_hex", "hex_fall", 4, "육각 타일 끝장전", 7812),
        };

        static Stage S(string id, string baseMode, int round, string game, int port) => new Stage
        {
            Id = id, BaseMode = baseMode, Index = round, Size = Sizes[round], Qualify = Qualifies[round], Game = game, Port = port,
        };

        const int FirstWindowSec = 90;

        /// <summary>
        /// 지금 쇼 포털이 여는 1라운드. 90초마다 무작위로 바뀐다: 시각으로 정하므로 같은 때 들어온 사람은 (광장이 달라도) 같은 게임에 모인다.
        /// </summary>
        public static Stage FirstAt(long unixSec)
        {
            List<Stage> first = Round(0);
            return first[new System.Random((int)(unixSec / FirstWindowSec)).Next(first.Count)];
        }

        /// <summary>쇼 포털·카드의 대표 ID (실제로 여는 게임은 FirstAt)</summary>
        public static Stage First => Stages[0];

        public static bool IsShow(string modeId) => Get(modeId) != null;

        public static Stage Get(string modeId)
        {
            foreach (Stage s in Stages)
            {
                if (s.Id == modeId) return s;
            }
            return null;
        }

        /// <summary>라운드 round 의 단계들</summary>
        public static List<Stage> Round(int round)
        {
            var list = new List<Stage>();
            foreach (Stage s in Stages)
            {
                if (s.Index == round) list.Add(s);
            }
            return list;
        }

        /// <summary>사람끼리 직접 부딪히는 놀이 (리본·언덕·공·폭탄): 웃긴 순간이 많아 쇼에 두 배 자주 나온다</summary>
        static readonly HashSet<string> Rowdy = new HashSet<string> { "ribbon_tag", "hill", "team_ball", "bomb_tag" };

        /// <summary>다음 라운드에서 무작위로 고른 단계 (결승이면 null)</summary>
        public static Stage PickNext(Stage s, System.Random rng)
        {
            if (s == null || s.Final) return null;
            List<Stage> next = Round(s.Index + 1);
            // 방금 한 미니게임이 바로 이어지지 않게
            if (next.Exists(n => n.BaseMode != s.BaseMode)) next.RemoveAll(n => n.BaseMode == s.BaseMode);
            next.AddRange(next.FindAll(n => Rowdy.Contains(n.BaseMode)));
            return next[rng.Next(next.Count)];
        }

        /// <summary>
        /// 실제 참가 인원 n 명일 때 통과 인원. 인원이 다 차면 Qualify 그대로, 모자라면 같은 비율로 줄인다.
        /// 결승이 아니면 적어도 1명은 떨어지고 적어도 1명은 통과한다.
        /// </summary>
        public static int QualifyCount(Stage s, int n)
        {
            if (n <= 0) return 0;
            if (s.Final) return 1;
            int q = n >= s.Size ? s.Qualify : Mathf.RoundToInt(n * (float)s.Qualify / s.Size);
            return Mathf.Clamp(q, 1, Mathf.Max(1, n - 1));
        }

        /// <summary>쇼 방 코드 (게이트웨이 /s/코드/… , 대문자·숫자 5자)</summary>
        public static string NewShowCode(System.Random rng)
        {
            const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            var c = new char[5];
            for (int i = 0; i < c.Length; i++) c[i] = alphabet[rng.Next(alphabet.Length)];
            return new string(c);
        }

        /// <summary>
        /// 다음 단계 경로 틀을 채운다: "{code}" = 새 쇼 방 코드 (공개 1라운드 → 이 쇼만의 방), "{next}" = 고른 단계 ID, "{port}" = 그 단계 포트.
        /// 예: "/s/{code}/{next}" → "/s/K7QPA/show_color", ":{port}" → ":7795"
        /// </summary>
        public static string ResolveNext(string template, Stage next, System.Random rng)
        {
            if (string.IsNullOrEmpty(template)) return "";
            string r = template.Replace("{code}", NewShowCode(rng));
            if (next != null) r = r.Replace("{next}", next.Id).Replace("{port}", next.Port.ToString());
            return r;
        }

        /// <summary>단계 ID 목록 (게이트웨이·로컬 서버용)</summary>
        public static IEnumerable<string> Ids()
        {
            foreach (Stage s in Stages) yield return s.Id;
        }
    }
}
