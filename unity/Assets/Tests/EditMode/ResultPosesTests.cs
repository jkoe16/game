using System.Collections.Generic;
using NUnit.Framework;
using PartyWorld.Game;

namespace PartyWorld.Tests
{
    /// <summary>결과 화면에서 응원 포즈를 할 사람 (win 이 true 인 줄의 peer_id)</summary>
    public class ResultPosesTests
    {
        static Dictionary<string, object> State(string phase, params Dictionary<string, object>[] rows)
        {
            var st = new Dictionary<string, object> { { "phase", phase } };
            if (rows.Length > 0) st["results"] = new List<object>(rows);
            return st;
        }

        static Dictionary<string, object> Row(params object[] kv)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            return d;
        }

        [Test]
        public void WinnersOnlyInResultsPhase()
        {
            Assert.IsEmpty(ResultPoses.Winners(State("playing", Row("peer_id", 1L, "win", true))));
        }

        [Test]
        public void PicksRowsWithWinTrue()
        {
            HashSet<long> w = ResultPoses.Winners(State("results", Row("peer_id", 1L, "win", true), Row("peer_id", 2L, "win", false), Row("peer_id", 3L, "win", true)));
            CollectionAssert.AreEquivalent(new[] { 1L, 3L }, w);
        }

        [Test]
        public void IgnoresRowsWithoutWinOrPeerId()
        {
            Assert.IsEmpty(ResultPoses.Winners(State("results", Row("peer_id", 2L), Row("win", true), Row("peer_id", 4L, "win", "yes"))));
        }

        [Test]
        public void EmptyWhenResultsMissingOrStateNull()
        {
            Assert.IsEmpty(ResultPoses.Winners(State("results")));
            Assert.IsEmpty(ResultPoses.Winners(null));
        }
    }
}
