using NUnit.Framework;
using PartyWorld.Game;

namespace PartyWorld.Tests
{
    /// <summary>초대 링크로 들어오면 로그인이 끝난 뒤 그 방에 한 번 바로 들어간다</summary>
    public class InviteJoinTests
    {
        [Test]
        public void JoinWaitsUntilTheLoginStepIsNoLongerBusy()
        {
            var invite = new InviteJoin("F3K3");
            invite.ReachedMenu(); // 자동 로그인 도중 (아직 바쁨)
            Assert.IsFalse(invite.TakeJoin(busy: true), "바쁜 동안 들어가면 입장 요청이 버려진다");
            Assert.IsTrue(invite.TakeJoin(busy: false), "바쁨이 풀리면 들어가야 한다");
        }

        [Test]
        public void JoinsOnlyOnce()
        {
            var invite = new InviteJoin("F3K3");
            invite.ReachedMenu();
            Assert.IsTrue(invite.TakeJoin(false));
            Assert.IsFalse(invite.Pending);
            invite.ReachedMenu(); // 방에서 나와 메뉴로 돌아와도
            Assert.IsFalse(invite.TakeJoin(false), "다시 들어가지 않는다");
        }

        [Test]
        public void NothingBeforeTheMenuOrWithoutAnInvite()
        {
            var invite = new InviteJoin("F3K3");
            Assert.IsTrue(invite.Pending);
            Assert.IsFalse(invite.TakeJoin(false), "로그인 전에는 들어가지 않는다");

            var none = new InviteJoin("");
            Assert.IsFalse(none.Pending);
            none.ReachedMenu();
            Assert.IsFalse(none.TakeJoin(false));
        }
    }
}
