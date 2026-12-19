namespace PartyWorld.Player
{
    public enum FaceState { Normal, Running, Hit, Stunned, Win }

    /// <summary>캐릭터 표정 고르기 (순수 함수): 우승 > 맞은 직후 > 기절 > 땅에서 달리기 > 보통</summary>
    public static class CharacterFace
    {
        /// <summary>넘어진 뒤 이만큼은 놀란 얼굴, 그다음 X 눈</summary>
        public const float HitSeconds = 0.35f;
        /// <summary>최고 속도 대비 이 비율 이상으로 달리면 집중한 얼굴</summary>
        public const float RunRatio = 0.8f;

        public static FaceState Choose(bool winning, bool stunned, float sinceKnock, float speedRatio, bool grounded)
        {
            if (winning) return FaceState.Win;
            if (stunned) return sinceKnock < HitSeconds ? FaceState.Hit : FaceState.Stunned;
            if (grounded && speedRatio >= RunRatio) return FaceState.Running;
            return FaceState.Normal;
        }
    }
}
