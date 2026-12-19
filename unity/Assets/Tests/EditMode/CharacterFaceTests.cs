using NUnit.Framework;
using PartyWorld.Player;

namespace PartyWorld.Tests
{
    /// <summary>캐릭터 얼굴 표정 고르기: 우승 > 맞은 직후 > 기절 > 달리기 > 보통</summary>
    public class CharacterFaceTests
    {
        [Test] public void NormalWhenStandingStill() => Assert.AreEqual(FaceState.Normal, CharacterFace.Choose(false, false, 9f, 0f, true));
        [Test] public void RunningWhenFastOnTheGround() => Assert.AreEqual(FaceState.Running, CharacterFace.Choose(false, false, 9f, CharacterFace.RunRatio, true));
        [Test] public void RunningNeedsGround() => Assert.AreEqual(FaceState.Normal, CharacterFace.Choose(false, false, 9f, 1f, false));
        [Test] public void HitRightAfterTheKnock() => Assert.AreEqual(FaceState.Hit, CharacterFace.Choose(false, true, 0.1f, 1f, false));
        [Test] public void StunnedAfterTheHitMoment() => Assert.AreEqual(FaceState.Stunned, CharacterFace.Choose(false, true, CharacterFace.HitSeconds, 0f, true));
        [Test] public void WinBeatsStunned() => Assert.AreEqual(FaceState.Win, CharacterFace.Choose(true, true, 0f, 0f, true));
        [Test] public void WinWhileRunning() => Assert.AreEqual(FaceState.Win, CharacterFace.Choose(true, false, 9f, 1f, true));
    }
}
