using System;
using System.Collections.Generic;

namespace PartyWorld.Auth
{
    /// <summary>
    /// 칭호: 플레이 기록(stats)으로 얻는 꾸미기 보상. 능력치와는 상관없다.
    /// 고른 칭호는 기기에 저장하고 입장할 때 보내며, 자격은 서버가 기록으로 확인한다. 번호로 가리키므로 새 칭호는 뒤에만 추가.
    /// </summary>
    public static class Titles
    {
        public sealed class Title
        {
            public string Name, How;
            public Func<Dictionary<string, object>, bool> Earned;
        }

        static Title T(string name, string how, Func<Dictionary<string, object>, bool> earned) => new Title { Name = name, How = how, Earned = earned };

        static long N(Dictionary<string, object> s, string key) => MiniJson.Long(s, key);

        static long Plays(Dictionary<string, object> s, params string[] modes)
        {
            long n = 0;
            foreach (string m in modes) n += N(s, "plays_" + m);
            return n;
        }

        public static readonly Title[] All =
        {
            T("", "", s => true), // 0 = 칭호 없음
            T("새싹 파티원", "첫 판을 해 보기", s => N(s, "matches") >= 1),
            T("파티 단골", "30판 하기", s => N(s, "matches") >= 30),
            T("파티 박사", "150판 하기", s => N(s, "matches") >= 150),
            T("첫 승리", "1번 이기기", s => N(s, "wins") >= 1),
            T("승리 요정", "20번 이기기", s => N(s, "wins") >= 20),
            T("우승 제조기", "100번 이기기", s => N(s, "wins") >= 100),
            T("질주 본능", "레이스 20판 하기", s => Plays(s, "obstacle_race", "racing", "trap_race") >= 20),
            T("버티기 달인", "버티기 게임 30판 하기", s => Plays(s, "survival", "jump_club", "meteor", "hex_fall", "color_floor") >= 30),
            T("보물 사냥꾼", "보물 수집 15판 하기", s => Plays(s, "party") >= 15),
            T("공놀이 스타", "팀 공놀이 15판 하기", s => Plays(s, "team_ball") >= 15),
            T("믿음직한 친구", "협동 미션 15판 하기", s => Plays(s, "coop") >= 15),
            T("함정 장인", "함정 놓기 레이스 15판 하기", s => Plays(s, "trap_race") >= 15),
            T("쇼의 주인공", "파티 쇼 1번 우승하기", s => N(s, "wins_show") >= 1),
            T("쇼 챔피언", "파티 쇼 10번 우승하기", s => N(s, "wins_show") >= 10),
            T("별빛 탐험가", "레벨 10 되기", s => Progression.LevelForXp(N(s, "xp")) >= 10),
        };

        public static string Name(int id) => id > 0 && id < All.Length ? All[id].Name : "";

        /// <summary>얻지 못한 칭호나 모르는 번호면 0 (없음)</summary>
        public static int Allowed(int id, Dictionary<string, object> stats) =>
            id > 0 && id < All.Length && stats != null && All[id].Earned(stats) ? id : 0;

        /// <summary>지금 고를 수 있는 번호들 (0 = 없음 포함)</summary>
        public static List<int> EarnedIds(Dictionary<string, object> stats)
        {
            var list = new List<int>();
            for (int i = 0; i < All.Length; i++)
                if (i == 0 || (stats != null && All[i].Earned(stats))) list.Add(i);
            return list;
        }
    }
}
