using System.Linq;
using NUnit.Framework;
using PartyWorld.Game;

namespace PartyWorld.Tests
{
    /// <summary>봇 실력: 한 판 안에서는 잘함·보통·서툼이 고르게, 판마다 누가 잘하는지 바뀐다</summary>
    public class BotSkillTests
    {
        static BotBrain[] Bots(int n, int seed = 7)
        {
            var rng = new System.Random(seed);
            return Enumerable.Range(0, n).Select(i => new BotBrain(i, rng)).ToArray();
        }

        [Test]
        public void EachRoundHasAStrongAMiddleAndAWeakBot()
        {
            BotBrain[] bots = Bots(3);
            foreach (int start in new[] { 100, 101, 102, 5000 })
            {
                foreach (BotBrain b in bots) b.StartRound(start);
                float[] s = bots.Select(b => b.Skill).OrderBy(v => v).ToArray();
                Assert.Less(s[0], 0.4f, $"판 {start}: 서툰 봇");
                Assert.That(s[1], Is.InRange(0.4f, 0.7f), $"판 {start}: 보통 봇");
                Assert.Greater(s[2], 0.7f, $"판 {start}: 잘하는 봇");
            }
        }

        [Test]
        public void TheStrongestBotChangesBetweenRounds()
        {
            BotBrain[] bots = Bots(3);
            var best = new System.Collections.Generic.HashSet<int>();
            for (int start = 1000; start < 1003; start++)
            {
                foreach (BotBrain b in bots) b.StartRound(start);
                best.Add(bots.OrderByDescending(b => b.Skill).First().Id);
            }
            Assert.AreEqual(3, best.Count, "세 판이면 세 봇이 한 번씩 가장 잘한다");
        }
    }
}
