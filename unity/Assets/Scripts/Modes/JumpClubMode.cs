namespace PartyWorld.Modes
{
    /// <summary>줄넘기 무대: 점점 빨라지는 두 막대를 점프로 넘으며 끝까지 버틴다. 막대는 맵(JumpClubMap)이 판 시작 틱으로 계산한다.</summary>
    public class JumpClubMode : LastStandingMode
    {
        public JumpClubMode() { RoundTicks = 80 * 60; }

        public override string ModeId => "jump_club";
        public override string Title => "줄넘기 무대";
        public override string RulesText => "빙글빙글 도는 막대를 점프로 넘어요! 점점 빨라지고, 두 막대가 겹치는 순간을 조심해요. 떨어지면 탈락!";
        public override string[] EventPool => new[] { "보호막 출발", BrawlEvent, ChaosRules.LowGravity, ChaosRules.BigHead };

        protected override void ModeTick()
        {
            int el = Tick - RoundStartTick;
            if (el == 20 * 60) Announce("더 빨라져요!");
            else if (el == 45 * 60) Announce("최고 속도! 끝까지 버텨요");
        }
    }
}
