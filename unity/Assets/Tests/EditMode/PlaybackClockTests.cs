using System;
using System.Collections.Generic;
using NUnit.Framework;
using PartyWorld.Net;

namespace PartyWorld.Tests
{
    public class PlaybackClockTests
    {
        /// <summary>30Hz 스냅샷을 delayMs(순서 유지) 만큼 늦게 받으며 60fps 로 그린다. 반환 = 그릴 스냅샷이 없던 프레임 비율 (처음 5초 뒤부터)</summary>
        static float Starved(PlaybackClock clock, Func<int, double> delaySec, double seconds, bool everyOther = false)
        {
            var arrivals = new Queue<(int tick, double at)>();
            double last = 0;
            for (int tick = 0; tick < seconds * 60; tick += 2)
            {
                last = Math.Max(last, 100.0 + tick / 60.0 + delaySec(tick));
                arrivals.Enqueue((tick, last));
            }
            clock.Reset(0, 100.0 + delaySec(0));
            int newest = 0, frames = 0, starved = 0;
            float prev = clock.RenderTick;
            for (double t = 100.05; t < 100 + seconds; t += 1 / 60.0)
            {
                while (arrivals.Count > 0 && arrivals.Peek().at <= t)
                {
                    newest = arrivals.Dequeue().tick;
                    clock.OnSnapshot(newest, t, everyOther);
                }
                clock.Advance(t);
                Assert.GreaterOrEqual(clock.RenderTick, prev, "거꾸로 가지 않는다");
                prev = clock.RenderTick;
                if (t < 105) continue;
                frames++;
                if (clock.RenderTick > newest) starved++;
            }
            return starved / (float)frames;
        }

        [Test]
        public void SteadyNetworkKeepsTheShortDelay()
        {
            var clock = new PlaybackClock();
            Assert.AreEqual(0f, Starved(clock, _ => 0.05, 20));
            Assert.AreEqual(NetConfig.InterpDelayTicks, clock.TargetDelay, 0.01f);
            Assert.AreEqual(NetConfig.InterpDelayTicks, clock.ServerTick - clock.RenderTick, 0.6f);
        }

        [Test]
        public void JitteryNetworkBuffersMoreInsteadOfFreezing()
        {
            var clock = new PlaybackClock();
            var rng = new Random(4);
            // 1초쯤마다 150ms 막혔다가 몰려온다
            double hold = 0;
            float starved = Starved(clock, tick =>
            {
                hold = Math.Max(0, hold - 2 / 60.0);
                if (rng.NextDouble() < 0.04) hold = 0.15;
                return 0.04 + hold;
            }, 40);
            Assert.Greater(clock.TargetDelay, NetConfig.InterpDelayTicks + 3f);
            Assert.LessOrEqual(clock.TargetDelay, PlaybackClock.MaxDelayTicks);
            Assert.Less(starved, 0.02f, "거의 멈칫거리지 않는다");
        }

        [Test]
        public void DelayShrinksBackWhenTheNetworkCalmsDown()
        {
            var clock = new PlaybackClock();
            Starved(clock, tick => tick < 600 && tick % 60 < 10 ? 0.2 : 0.05, 40);
            Assert.AreEqual(NetConfig.InterpDelayTicks, clock.TargetDelay, 0.01f);
            Assert.AreEqual(NetConfig.InterpDelayTicks, clock.ServerTick - clock.RenderTick, 0.6f);
        }

        [Test]
        public void SlowerRouteIsFollowedWithoutJumping()
        {
            var clock = new PlaybackClock();
            Assert.Less(Starved(clock, tick => tick < 900 ? 0.03 : 0.13, 40), 0.02f);
            Assert.AreEqual(NetConfig.InterpDelayTicks, clock.TargetDelay, 0.01f, "늘 똑같이 늦으면 흔들림이 아니다");
        }

        [Test]
        public void LongPauseSnapsToNow()
        {
            var clock = new PlaybackClock();
            clock.Reset(0, 10);
            clock.OnSnapshot(2, 10.03, false);
            clock.OnSnapshot(602, 20.03, false);
            clock.Advance(20.03);
            Assert.AreEqual(602f, clock.ServerTick, 0.5f);
            Assert.AreEqual(602f - clock.TargetDelay, clock.RenderTick, 1.5f);
        }
    }
}
