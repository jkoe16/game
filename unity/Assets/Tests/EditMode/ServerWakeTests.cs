using System.Threading.Tasks;
using NUnit.Framework;
using PartyWorld.Auth;
using PartyWorld.Net;

namespace PartyWorld.Tests
{
    /// <summary>잠든 클라우드 서버 깨우기 (네트워크 없이, 가짜 시계)</summary>
    public class ServerWakeTests
    {
        const string Cloud = "wss://a.example/";
        float _now;
        int _calls;
        int _okAfter;

        ServerWake Make(int okAfter)
        {
            _now = 0f;
            _calls = 0;
            _okAfter = okAfter;
            return new ServerWake(
                url =>
                {
                    Assert.AreEqual("https://a.example/healthz", url);
                    _now += 15f; // 시간 초과까지 기다린 것으로 친다
                    return Task.FromResult(new HttpResult { Code = ++_calls > _okAfter ? 200 : 0 });
                },
                sec => { _now += sec; return Task.CompletedTask; },
                () => _now);
        }

        [Test]
        public void RetriesUntilServerAnswers()
        {
            ServerWake w = Make(3);
            Assert.IsTrue(w.Ensure(Cloud).Result);
            Assert.AreEqual(4, _calls);
            Assert.AreEqual(ServerWake.State.Ready, w.Status);
            Assert.IsTrue(w.Ensure(Cloud).Result);
            Assert.AreEqual(4, _calls, "방금 확인했으면 다시 묻지 않음");
            _now += 700f;
            Assert.IsTrue(w.Ensure(Cloud).Result);
            Assert.AreEqual(5, _calls, "오래 지났으면 다시 확인");
        }

        [Test]
        public void GivesUpWhenServerNeverAnswers()
        {
            ServerWake w = Make(1000);
            Assert.IsFalse(w.Ensure(Cloud).Result);
            Assert.AreEqual(ServerWake.State.Failed, w.Status);
            Assert.GreaterOrEqual(_now, ServerWake.GiveUpSec);
        }

        [Test]
        public void LanServerNeedsNoWaking()
        {
            ServerWake w = Make(0);
            Assert.IsTrue(w.Ensure("ws://192.168.0.5:7777/").Result);
            Assert.AreEqual(0, _calls);
            Assert.AreEqual(ServerWake.State.Idle, w.Status);
        }
    }
}
