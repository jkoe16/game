using System.Collections.Generic;

namespace PartyWorld.Modes
{
    /// <summary>처음 하는 미니게임을 그림 하나와 한 줄로 알려 준다 (읽는 데 3초). 자세한 규칙은 두 번째 판부터 나온다</summary>
    public static class ModeGuide
    {
        static readonly Dictionary<string, string> Lines = new Dictionary<string, string>
        {
            { "obstacle_race", "장애물을 피해 결승선까지 달려요!" },
            { "trap_race", "함정을 놓고, 그 길을 달려요!" },
            { "survival", "떨어지지 말고 끝까지 버텨요!" },
            { "racing", "트랙을 가장 빨리 돌아요!" },
            { "coop", "다 함께 빛나는 발판을 밟아요!" },
            { "party", "금화를 가장 많이 모아요!" },
            { "color_floor", "부르는 색 발판으로 달려요!" },
            { "memory_tiles", "색 자리를 기억했다가 찾아가요!" },
            { "ribbon_tag", "리본을 밀쳐서 뺏고 지켜요!" },
            { "team_ball", "공을 상대 골대에 넣어요!" },
            { "jump_club", "도는 막대를 뛰어넘어요!" },
            { "hill", "언덕 위 원 안에서 버텨요!" },
            { "meteor", "그림자가 보이면 피해요!" },
            { "hex_fall", "멈추면 떨어져요, 계속 움직여요!" },
            { "bomb_tag", "폭탄을 밀쳐서 넘겨요!" },
        };

        /// <summary>모르는 모드면 ""</summary>
        public static string Line(string modeId) => modeId != null && Lines.TryGetValue(modeId, out string s) ? s : "";
    }
}
