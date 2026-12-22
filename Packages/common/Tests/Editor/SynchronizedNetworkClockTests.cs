using System;
using NUnit.Framework;
using Yu5h1Lib.Transport;

namespace Yu5h1Lib.Tests
{
    public class SynchronizedNetworkClockTests
    {
        private const float Dt = 1f / 60f;

        private sealed class World
        {
            public double Seconds = 100;
            public double HostStartTick = 9000;
            public double HostRate = 60;
            public readonly SynchronizedNetworkClock Client;
            private readonly Random _random = new Random(5);
            private int _steps;

            public World()
            {
                Client = new SynchronizedNetworkClock(Dt, () => Seconds);
                Client.Follow();
            }

            public double HostTick => HostStartTick + (Seconds - 100) * HostRate;

            public void Step()
            {
                Seconds += Dt;
                if (_steps++ % 15 == 0 || !Client.IsSynchronized)
                {
                    double up = 0.005 + _random.NextDouble() * 0.035;
                    double down = 0.005 + _random.NextDouble() * 0.035;
                    Client.AddSample(Seconds - up - down, HostTick - down * HostRate, Seconds);
                }
                Client.Advance();
            }
        }

        [TestCase(0.0)]
        [TestCase(0.334)]
        public void AClientNeitherStopsNorGoesBackAfterItsHostStoodStill(double catchUpSeconds)
        {
            double seconds = 100;
            var host = new SynchronizedNetworkClock(Dt, () => seconds) { CatchUpSeconds = catchUpSeconds };
            var client = new SynchronizedNetworkClock(Dt, () => seconds);
            client.Follow();
            uint skipped = 0;
            host.HostStalled += ticks => skipped += ticks;
            int stood = 0;

            void Step(bool hostRuns)
            {
                seconds += Dt;
                if (hostRuns)
                {
                    host.Advance();
                    client.AddSample(seconds - 0.02, host.PreciseTick - 0.01 / Dt, seconds);
                }
                uint before = client.Tick;
                client.Advance();
                Assert.GreaterOrEqual(client.Tick, before, "A client clock never goes back.");
                if (hostRuns && client.IsSynchronized && client.Tick == before) stood++;
            }

            for (int i = 0; i < 200; i++) Step(true);
            stood = 0;
            for (int i = 0; i < 270; i++) Step(false);
            Step(true);
            // The engine makes up part of a long frame with further fixed steps in the same instant.
            for (int i = 1; i < (int)(catchUpSeconds / Dt); i++) host.Advance();
            for (int i = 0; i < 300; i++) Step(true);

            Assert.Less(stood, 10, "Steps the client stood still after the host resumed.");
            Assert.AreEqual(host.Tick, client.Tick, 3.0);
            Assert.Greater(skipped, 200u);
        }

        [Test]
        public void AHostClockCountsItsOwnAdvances()
        {
            var clock = new SynchronizedNetworkClock(Dt);
            for (int i = 0; i < 5; i++) clock.Advance();

            Assert.AreEqual(5u, clock.Tick);
            Assert.IsTrue(clock.IsSynchronized);
        }

        [Test]
        public void AClientStaysAtZeroUntilEnoughRoundTripsArrive()
        {
            double seconds = 1;
            var clock = new SynchronizedNetworkClock(Dt, () => seconds);
            clock.Follow();
            for (int i = 1; i < SynchronizedNetworkClock.RequiredSamples; i++)
            {
                clock.AddSample(seconds - 0.02, 500, seconds);
                clock.Advance();
                Assert.AreEqual(0u, clock.Tick);
            }

            clock.AddSample(seconds - 0.02, 500, seconds);

            Assert.IsTrue(clock.IsSynchronized);
            Assert.AreEqual(500.0, clock.Tick, 1.0);
        }

        [Test]
        public void TheClientFollowsAnOffsetDriftingHostThroughJitterWithoutGoingBack()
        {
            var world = new World { HostRate = 60.1 };
            uint previous = 0;
            double worst = 0;
            for (int i = 0; i < 3600; i++)
            {
                world.Step();
                uint tick = world.Client.Tick;
                Assert.GreaterOrEqual(tick, previous, "The clock never goes back.");
                if (i > 120)
                {
                    Assert.LessOrEqual(tick - previous, 2u, "Corrections add at most one tick to a step.");
                    worst = Math.Max(worst, Math.Abs(tick - world.HostTick));
                }
                previous = tick;
            }

            Assert.LessOrEqual(worst, 3.0);
        }

        [Test]
        public void AHostThatStallsIsWaitedForAndOneThatJumpsIsCaughtAtOnce()
        {
            var world = new World();
            for (int i = 0; i < 600; i++) world.Step();

            world.HostStartTick -= 120;
            uint held = world.Client.Tick;
            for (int i = 0; i < 30; i++) world.Step();
            Assert.AreEqual(world.HostTick, world.Client.EstimatedHostTick, 3.0, "Samples from before the stall are dropped.");
            Assert.IsTrue(world.Client.IsSynchronized);
            for (int i = 0; i < 2000; i++)
            {
                world.Step();
                Assert.GreaterOrEqual(world.Client.Tick, held);
            }
            Assert.AreEqual(world.HostTick, world.Client.Tick, 3.0);

            world.HostStartTick += 600;
            for (int i = 0; i < 400; i++) world.Step();
            Assert.AreEqual(world.HostTick, world.Client.Tick, 3.0);
        }

        [Test]
        public void FollowingAgainForgetsTheEarlierSession()
        {
            var world = new World();
            for (int i = 0; i < 100; i++) world.Step();

            world.Client.Follow();

            Assert.AreEqual(0u, world.Client.Tick);
            Assert.IsFalse(world.Client.IsSynchronized);
        }
    }
}
