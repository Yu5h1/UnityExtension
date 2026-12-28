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

        /// <summary>
        /// The owner makes a stall up in one burst, whose steps take some time themselves. From the first of them on the
        /// host answers with the tick it will be at once the burst is over.
        /// </summary>
        [TestCase(20, 0.0)]
        [TestCase(60, 0.0)]
        [TestCase(60, 0.004)]
        [TestCase(180, 0.004)]
        public void AHostThatMakesUpAStallAlreadyAnswersWithTheTickItWillEndAt(int stalled, double stepSeconds)
        {
            double seconds = 100;
            var host = new SynchronizedNetworkClock(Dt, () => seconds) { CatchUpSeconds = 1.0 };
            uint skipped = 0;
            host.HostStalled += ticks => skipped += ticks;
            for (int i = 0; i < 100; i++) Pass(Dt);
            double begun = seconds;
            uint before = host.Tick;
            Assert.AreEqual(before, host.DueTick);

            void Pass(double time)
            {
                seconds += time;
                host.Advance();
            }

            void AssertTold(string when) =>
                Assert.AreEqual(before + (seconds - begun) / Dt, host.PreciseTick, 1.1, when);

            Pass(stalled * (double)Dt);
            AssertTold("first step");
            int made = 1;
            while (host.DueTick > host.Tick)
            {
                Pass(stepSeconds);
                AssertTold($"step {++made}");
                Assert.Less(made, 200, "It ends.");
            }
            Assert.AreEqual(Math.Max(0, stalled - 60), skipped, 1.0);
            for (int i = 0; i < 20; i++) Pass(Dt);
            AssertTold("afterwards");
            Assert.AreEqual(host.Tick, host.DueTick);
        }

        [Test]
        public void AHostWhoseOwnerMakesNothingUpAfterAllForgetsWhatItOwed()
        {
            double seconds = 100;
            var host = new SynchronizedNetworkClock(Dt, () => seconds) { CatchUpSeconds = 1.0 };
            for (int i = 0; i < 100; i++)
            {
                seconds += Dt;
                host.Advance();
            }

            seconds += 0.5;
            for (int i = 0; i < 10; i++)
            {
                host.Advance();
                seconds += Dt;
            }

            Assert.AreEqual(host.Tick, host.DueTick);
            Assert.AreEqual(host.Tick + 1.0, host.PreciseTick, 0.01);
        }

        /// <summary>At thirty frames a second, one or two steps at a time, the host never counts as making anything up.</summary>
        [TestCase(1.0 / 30)]
        [TestCase(1.0 / 45)]
        [TestCase(1.0 / 144)]
        public void FramesThatComeEvenlyOweNothing(double frame)
        {
            double seconds = 100, simulated = 100;
            var host = new SynchronizedNetworkClock(0.02f, () => seconds) { CatchUpSeconds = 1.0 };
            for (int i = 0; i < 1000; i++)
            {
                seconds += frame;
                while (simulated + 0.02 <= seconds)
                {
                    simulated += 0.02;
                    host.Advance();
                    Assert.AreEqual(host.Tick, host.DueTick, $"frame {i}");
                }
            }
        }

        /// <summary>
        /// The host answers a waiting ping on the first step it makes up. The client goes on by one tick a step.
        /// </summary>
        [TestCase(24)]
        [TestCase(60)]
        [TestCase(180)]
        public void AClientRunsOnEvenlyWhileItsHostMakesUpAStall(int stalled)
        {
            double seconds = 100;
            var host = new SynchronizedNetworkClock(Dt, () => seconds) { CatchUpSeconds = 1.0 };
            var client = new SynchronizedNetworkClock(Dt, () => seconds);
            client.Follow();
            uint last = 0;

            void Client(double hostTick)
            {
                client.AddSample(seconds - 0.02, hostTick - 0.01 / Dt, seconds);
                client.Advance();
                if (last > 0) Assert.AreEqual(last + 1, client.Tick);
                if (client.IsSynchronized) last = client.Tick;
            }

            void Together()
            {
                seconds += Dt;
                host.Advance();
                Client(host.PreciseTick);
            }

            for (int i = 0; i < 100; i++) Together();
            for (int i = 0; i < stalled; i++)
            {
                seconds += Dt;
                client.Advance();
                Assert.AreEqual(++last, client.Tick);
            }
            host.Advance();
            double answered = host.PreciseTick;
            while (host.DueTick > host.Tick) host.Advance();
            client.AddSample(seconds - 0.02, answered - 0.01 / Dt, seconds);
            for (int i = 0; i < 100; i++) Together();
            Assert.AreEqual(host.Tick, client.Tick, 1.0);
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
