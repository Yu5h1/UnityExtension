// Localhost UDP verification of the Unity Transport adapter, each host on a port the system assigns.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.TestTools;
using Yu5h1Lib.Transport;

namespace Yu5h1Lib.Transport.Tests
{
    public class UnityCommandTransportTests
    {
        private const float Dt = 1f / 60f;

        private sealed class End
        {
            public readonly SynchronizedNetworkClock Clock = new SynchronizedNetworkClock(Dt);
            public readonly UnityCommandTransport Transport;
            public readonly List<int> Connected = new List<int>();
            public readonly List<(int peer, TransportDisconnectReason reason)> Disconnected =
                new List<(int, TransportDisconnectReason)>();
            public readonly List<(int peer, TransportChannel channel, byte[] payload)> Messages =
                new List<(int, TransportChannel, byte[])>();
            public bool Polling = true;

            public End(UnityCommandTransportOptions options, Func<double> seconds = null)
            {
                if (seconds != null) Clock = new SynchronizedNetworkClock(Dt, seconds);
                Transport = new UnityCommandTransport(options, Clock);
                Transport.PeerConnected += Connected.Add;
                Transport.PeerDisconnected += (peer, reason) => Disconnected.Add((peer, reason));
                Transport.Received += (peer, channel, payload) => Messages.Add((peer, channel, payload));
            }
        }

        /// <summary>
        /// Stands between one client and a host on the loopback, losing or overtaking the first datagrams the host
        /// sends. The first one is its acceptance of the connection.
        /// </summary>
        private sealed class Relay : IDisposable
        {
            private readonly UdpClient _front = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            private readonly UdpClient _back = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            private readonly IPEndPoint _host;
            private readonly int _lost;
            private readonly bool _overtaken;
            private IPEndPoint _client;
            private byte[] _held;

            public Relay(int hostPort, int lost, bool overtaken)
            {
                _host = new IPEndPoint(IPAddress.Loopback, hostPort);
                _lost = lost;
                _overtaken = overtaken;
            }

            public ushort Port => (ushort)((IPEndPoint)_front.Client.LocalEndPoint).Port;

            /// <summary>Datagrams the host has sent so far.</summary>
            public int FromHost { get; private set; }

            public void Pump()
            {
                while (_front.Available > 0)
                {
                    var data = Receive(_front, out var sender);
                    if (data == null) continue;
                    _client = sender;
                    _back.Send(data, data.Length, _host);
                }
                while (_back.Available > 0)
                {
                    var data = Receive(_back, out _);
                    if (data == null) continue;
                    FromHost++;
                    if (FromHost <= _lost) continue;
                    if (_overtaken && FromHost == 1)
                    {
                        _held = data;
                        continue;
                    }
                    _front.Send(data, data.Length, _client);
                    if (_held == null) continue;
                    _front.Send(_held, _held.Length, _client);
                    _held = null;
                }
            }

            /// <summary>Forwards what the client has sent and not yet been relayed, losing the chosen datagrams.</summary>
            public int ForwardFromClient(Func<int, int, bool> keep)
            {
                var waiting = new List<byte[]>();
                while (_front.Available > 0)
                {
                    var data = Receive(_front, out _);
                    if (data != null) waiting.Add(data);
                }
                for (int i = 0; i < waiting.Count; i++)
                {
                    if (keep(i, waiting.Count)) _back.Send(waiting[i], waiting[i].Length, _host);
                }
                return waiting.Count;
            }

            private static byte[] Receive(UdpClient socket, out IPEndPoint sender)
            {
                sender = new IPEndPoint(IPAddress.Any, 0);
                try
                {
                    return socket.Receive(ref sender);
                }
                catch (SocketException)
                {
                    return null;
                }
            }

            public void Dispose()
            {
                _front.Dispose();
                _back.Dispose();
            }
        }

        private readonly List<End> _ends = new List<End>();
        private Relay _relay;
        private Stopwatch _stopwatch;
        private double _due;

        [SetUp]
        public void SetUp()
        {
            _stopwatch = Stopwatch.StartNew();
            _due = 0;
        }

        [TearDown]
        public void TearDown()
        {
            UnityCommandTransport.ShutdownAll();
            _ends.Clear();
            _relay?.Dispose();
            _relay = null;
        }

        private static UnityCommandTransportOptions Options(ushort version = 1, int disconnectTimeout = 5000) =>
            new UnityCommandTransportOptions(version)
            {
                ListenAddress = "127.0.0.1",
                DisconnectTimeoutMilliseconds = disconnectTimeout,
                HeartbeatMilliseconds = Math.Min(500, disconnectTimeout / 4)
            };

        private End Host(UnityCommandTransportOptions options = null, ushort port = 0)
        {
            var end = new End(options ?? Options());
            end.Transport.StartHost(port);
            _ends.Add(end);
            return end;
        }

        private End Join(End host, UnityCommandTransportOptions options = null)
        {
            var end = new End(options ?? Options());
            end.Transport.Connect("127.0.0.1", host.Transport.LocalPort);
            _ends.Add(end);
            return end;
        }

        private void Step()
        {
            while (_due <= _stopwatch.Elapsed.TotalSeconds)
            {
                foreach (var end in _ends)
                {
                    if (end.Polling) end.Clock.Advance();
                }
                _due += Dt;
            }
            _relay?.Pump();
            foreach (var end in _ends.ToArray())
            {
                if (end.Polling) end.Transport.Poll();
            }
            _relay?.Pump();
            Thread.Sleep(2);
        }

        /// <summary>Closes the socket as a killed process does: nothing is said to the other side.</summary>
        private void Vanish(End end)
        {
            typeof(UnityCommandTransport).GetMethod("Close", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(end.Transport, null);
            _ends.Remove(end);
        }

        private bool Until(Func<bool> condition, double seconds = 5)
        {
            double deadline = _stopwatch.Elapsed.TotalSeconds + seconds;
            while (!condition())
            {
                if (_stopwatch.Elapsed.TotalSeconds > deadline) return false;
                Step();
            }
            return true;
        }

        private void Run(double seconds) => Until(() => false, seconds);

        private (End host, End client) Pair(UnityCommandTransportOptions hostOptions = null, UnityCommandTransportOptions clientOptions = null)
        {
            var host = Host(hostOptions);
            var client = Join(host, clientOptions);
            Assert.IsTrue(Until(() => host.Connected.Count == 1 && client.Connected.Count == 1), "Both sides announce the peer.");
            return (host, client);
        }

        private static byte[] Pattern(int length, int seed)
        {
            var bytes = new byte[length];
            new Random(seed).NextBytes(bytes);
            return bytes;
        }

        [Test]
        public void AClientJoinsByAddressAndBothChannelsCarryBothWays()
        {
            var (host, client) = Pair();
            Assert.AreEqual(1, host.Connected[0]);
            Assert.AreEqual(TransportPeer.HostPeerId, client.Connected[0]);
            Assert.IsTrue(client.Transport.IsConnected);

            foreach (var channel in new[] { TransportChannel.ReliableControl, TransportChannel.Unreliable })
            {
                client.Transport.Send(TransportPeer.HostPeerId, channel, new byte[] { 1, 2, 3 });
                host.Transport.Broadcast(channel, new byte[] { 4, 5 });
                Assert.IsTrue(Until(() => host.Messages.Count == 1 && client.Messages.Count == 1), channel.ToString());

                Assert.AreEqual((1, channel), (host.Messages[0].peer, host.Messages[0].channel));
                CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, host.Messages[0].payload);
                Assert.AreEqual((TransportPeer.HostPeerId, channel), (client.Messages[0].peer, client.Messages[0].channel));
                CollectionAssert.AreEqual(new byte[] { 4, 5 }, client.Messages[0].payload);
                host.Messages.Clear();
                client.Messages.Clear();
            }
        }

        [Test]
        public void MessagesLargerThanAPacketArriveWholeOnBothChannels()
        {
            var (host, client) = Pair();
            var large = Pattern(40000, 1);

            host.Transport.Send(1, TransportChannel.ReliableControl, large);
            Assert.IsTrue(Until(() => client.Messages.Count == 1));
            CollectionAssert.AreEqual(large, client.Messages[0].payload);

            host.Transport.Send(1, TransportChannel.Unreliable, large);
            Assert.IsTrue(Until(() => client.Messages.Count == 2));
            Assert.AreEqual(TransportChannel.Unreliable, client.Messages[1].channel);
            CollectionAssert.AreEqual(large, client.Messages[1].payload);

            Assert.Throws<ArgumentException>(() => host.Transport.Send(1, TransportChannel.ReliableControl, new byte[70000]));
        }

        [Test]
        public void ReliableMessagesBeyondTheSendWindowAllArriveInOrder()
        {
            var (host, client) = Pair();

            for (int i = 0; i < 300; i++)
            {
                var payload = Pattern(i % 7 == 0 ? 5000 : 40, i);
                BitConverter.GetBytes(i).CopyTo(payload, 0);
                client.Transport.Send(TransportPeer.HostPeerId, TransportChannel.ReliableControl, payload);
            }

            Assert.IsTrue(Until(() => host.Messages.Count == 300, 20), $"{host.Messages.Count} of 300 arrived.");
            CollectionAssert.AreEqual(Enumerable.Range(0, 300), host.Messages.Select(m => BitConverter.ToInt32(m.payload, 0)));
            Assert.IsTrue(host.Messages.All(m => m.payload.Length == (BitConverter.ToInt32(m.payload, 0) % 7 == 0 ? 5000 : 40)));
        }

        [Test]
        public void APeerThatNeverFinishesTheHandshakeLosesItsSeat()
        {
            var options = Options();
            options.HandshakeTimeoutMilliseconds = 500;
            var host = Host(options);

            // A clock frozen at zero takes one sample and never synchronizes, so Ready is never sent.
            var squatter = new End(Options(), () => 0.0);
            squatter.Transport.Connect("127.0.0.1", host.Transport.LocalPort);
            _ends.Add(squatter);
            Run(1.5);
            Assert.IsEmpty(host.Connected);

            var client = Join(host);
            Assert.IsTrue(Until(() => client.Connected.Count == 1 && host.Connected.Count == 1),
                $"The seat is free: {string.Join(",", client.Disconnected)}");
            Assert.IsEmpty(host.Disconnected, "A peer that was never announced leaves without an event.");
        }

        [Test]
        public void APeerThatStopsAcknowledgingIsDroppedInsteadOfQueuedForever()
        {
            var options = Options(disconnectTimeout: 30000);
            options.MaxReliableBacklogBytes = 256 * 1024;
            var (host, client) = Pair(options, Options(disconnectTimeout: 30000));

            client.Polling = false;
            for (int i = 0; i < 100; i++)
            {
                host.Transport.Send(1, TransportChannel.ReliableControl, Pattern(16 * 1024, i));
            }
            Assert.IsEmpty(host.Disconnected, "Events are raised from Poll only.");

            Assert.IsTrue(Until(() => host.Disconnected.Count == 1), "The peer is dropped.");
            Assert.AreEqual((1, TransportDisconnectReason.ConnectionTimedOut), host.Disconnected[0]);
        }

        [Test]
        public void AClientKeepsCountingAfterItsHostStoodStill()
        {
            var (host, client) = Pair();
            Run(1.0);

            host.Polling = false;
            Run(2.0);
            host.Polling = true;
            Run(0.1);
            uint resumedAt = client.Clock.Tick;
            Run(1.0);

            Assert.Greater(client.Clock.Tick - resumedAt, 45u, "The client does not wait out the stall.");
            Assert.AreEqual((double)host.Clock.Tick, client.Clock.Tick, 6.0);
        }

        [Test]
        public void AnotherProtocolVersionIsRefusedWithThatReason()
        {
            var host = Host(Options(version: 2));
            var client = Join(host, Options(version: 1));

            Assert.IsTrue(Until(() => client.Disconnected.Count == 1));
            Run(0.3);

            Assert.AreEqual((TransportPeer.HostPeerId, TransportDisconnectReason.VersionMismatch), client.Disconnected[0]);
            Assert.IsEmpty(client.Connected);
            Assert.IsEmpty(host.Connected);
            Assert.IsEmpty(host.Disconnected);
            Assert.IsFalse(client.Transport.IsConnected);
        }

        [Test]
        public void AThirdPlayerIsRefusedAndTheSeatFreesWhenTheSecondLeaves()
        {
            var (host, client) = Pair();

            var third = Join(host);
            Assert.IsTrue(Until(() => third.Disconnected.Count == 1));
            Assert.AreEqual(TransportDisconnectReason.HostFull, third.Disconnected[0].reason);
            Assert.AreEqual(1, host.Connected.Count);

            client.Transport.Shutdown();
            Assert.IsTrue(Until(() => host.Disconnected.Count == 1));
            Assert.AreEqual((1, TransportDisconnectReason.LocalShutdown), host.Disconnected[0]);
            Assert.IsEmpty(client.Disconnected, "Leaving raises nothing on the side that left.");

            var next = Join(host);
            Assert.IsTrue(Until(() => next.Connected.Count == 1 && host.Connected.Count == 2));
            Assert.AreEqual(1, host.Connected[1]);
        }

        /// <summary>
        /// A newcomer's request and the previous player's departure can reach the host in one update. While the
        /// leaver's traffic is still unanswered Unity Transport then breaks the new connection as well, so the
        /// newcomer may have to try again, and logs an exception from its own send job. A player who vanished while
        /// the host stalled still counts until the host has waited out the timeout after reading what they had sent.
        /// </summary>
        [TestCase(0.0, 0, 0.0, false, TestName = "SeatIsFree_ArrivalAtOnce")]
        [TestCase(0.0, 5, 0.0, false, TestName = "SeatIsFree_ArrivalFiveMillisecondsLater")]
        [TestCase(0.5, 0, 0.0, false, TestName = "SeatIsFree_ArrivalAfterASettledPlayerLeaves")]
        [TestCase(0.0, 0, 1.0, false, TestName = "SeatIsFree_LeftAndArrivedWhileTheHostStalled")]
        [TestCase(0.5, 0, 1.0, false, TestName = "SeatIsFree_SettledLeftAndArrivedWhileTheHostStalled")]
        [TestCase(0.5, 0, 0.0, true, TestName = "SeatIsFree_ArrivalAfterATimeout")]
        [TestCase(0.5, 0, 1.0, true, TestName = "SeatIsFree_TimedOutAndArrivedWhileTheHostStalled")]
        public void APlayerArrivingAsAnotherLeavesFindsTheSeatFree(double settle, int delay, double stall, bool vanishes)
        {
            LogAssert.ignoreFailingMessages = !vanishes;
            var (host, client) = Pair(Options(disconnectTimeout: vanishes ? 500 : 5000));
            if (settle > 0) Run(settle);
            if (vanishes)
            {
                Vanish(client);
                if (stall <= 0) Assert.IsTrue(Until(() => host.Disconnected.Count == 1), "The host times the player out.");
            }
            else
            {
                client.Transport.Shutdown();
                _ends.Remove(client);
            }
            if (delay > 0) Thread.Sleep(delay);
            host.Polling = false;
            var next = Join(host);
            next.Transport.Poll();
            Thread.Sleep(20);
            if (stall > 0) Run(stall);
            host.Polling = true;

            Assert.IsTrue(Until(() => next.Connected.Count == 1 || next.Disconnected.Count == 1), "The newcomer is answered.");
            if (next.Connected.Count == 0)
            {
                var told = vanishes ? TransportDisconnectReason.HostFull : TransportDisconnectReason.ConnectionTimedOut;
                Assert.AreEqual((TransportPeer.HostPeerId, told), next.Disconnected[0]);
                Assert.IsTrue(Until(() => host.Disconnected.Count == 1), "The host lets the first player go.");
                next = Join(host);
            }
            Assert.IsTrue(Until(() => next.Connected.Count == 1 && host.Connected.Count == 2),
                $"The newcomer joins: {string.Join(",", next.Disconnected)}");
            Run(1.0);

            Assert.AreEqual(1, host.Connected[1]);
            Assert.AreEqual(1, host.Disconnected.Count, "The host is told exactly once that the first player left.");
            Assert.AreEqual(1, host.Disconnected[0].peer);
        }

        [TestCase(true, TestName = "ALeaversSeatIsFreedWhenTheTransportsNoticeIsLost")]
        [TestCase(false, TestName = "ALeaversSeatIsFreedWhenOnlyTheTransportsNoticeArrives")]
        public void ALeaverFreesItsSeatThoughPartOfTheGoodbyeIsLost(bool loseTheLast)
        {
            var host = Host();
            _relay = new Relay(host.Transport.LocalPort, 0, false);
            var client = new End(Options());
            client.Transport.Connect("127.0.0.1", _relay.Port);
            _ends.Add(client);
            Assert.IsTrue(Until(() => host.Connected.Count == 1 && client.Connected.Count == 1), "Both sides announce the peer.");
            Run(0.3);

            _relay.Pump();
            client.Transport.Shutdown();
            _ends.Remove(client);
            Thread.Sleep(50);
            int sent = _relay.ForwardFromClient((index, count) => loseTheLast ? index < count - 1 : index == count - 1);

            Assert.GreaterOrEqual(sent, 2, "The leaver says goodbye more than once.");
            Assert.IsTrue(Until(() => host.Disconnected.Count == 1, 1), "The seat is freed without waiting for a timeout.");
            Assert.AreEqual((1, TransportDisconnectReason.LocalShutdown), host.Disconnected[0]);
            Run(0.3);
            Assert.AreEqual(1, host.Disconnected.Count, "The host is told once.");
        }

        [TestCase(0, true, TestName = "JoinsWhenTheWelcomeOvertakesTheAcceptance")]
        [TestCase(1, false, TestName = "JoinsWhenTheAcceptanceIsLost")]
        [TestCase(2, false, TestName = "JoinsWhenTheAcceptanceAndTheWelcomeAreLost")]
        public void AClientThatHearsTheHostBeforeItsAcceptanceStillJoins(int lost, bool overtaken)
        {
            var discarded = 0;
            UnityEngine.Application.LogCallback count = (message, stack, type) =>
            {
                if (message.Contains("had not been accepted yet")) discarded++;
            };
            UnityEngine.Application.logMessageReceived += count;
            try
            {
                var host = Host();
                _relay = new Relay(host.Transport.LocalPort, lost, overtaken);
                var client = new End(Options());
                client.Transport.Connect("127.0.0.1", _relay.Port);
                _ends.Add(client);

                Assert.IsTrue(Until(() => host.Connected.Count == 1 && client.Connected.Count == 1), "Both sides announce the peer.");
                CollectionAssert.IsEmpty(client.Disconnected);
                Assert.Greater(_relay.FromHost, lost + 1);

                var down = Pattern(20000, 1);
                var up = Pattern(20000, 2);
                host.Transport.Send(1, TransportChannel.ReliableControl, down);
                client.Transport.Send(TransportPeer.HostPeerId, TransportChannel.ReliableControl, up);
                Assert.IsTrue(Until(() => host.Messages.Count == 1 && client.Messages.Count == 1), "Both directions arrive.");
                CollectionAssert.AreEqual(down, client.Messages[0].payload);
                CollectionAssert.AreEqual(up, host.Messages[0].payload);
                Assert.AreEqual(0, discarded);

                host.Transport.Shutdown();
                Assert.IsTrue(Until(() => client.Disconnected.Count == 1), "The departure is heard.");
                Assert.AreEqual(TransportDisconnectReason.HostLeftGracefully, client.Disconnected[0].reason);
            }
            finally
            {
                UnityEngine.Application.logMessageReceived -= count;
            }
        }

        [TestCase((ushort)2, TransportDisconnectReason.VersionMismatch, TestName = "IsToldOfTheVersionWhenTheRefusalOvertakesTheAcceptance")]
        [TestCase((ushort)1, TransportDisconnectReason.HostFull, TestName = "IsToldTheHostIsFullWhenTheRefusalOvertakesTheAcceptance")]
        public void ARefusalThatOvertakesTheAcceptanceKeepsItsReason(ushort version, TransportDisconnectReason reason)
        {
            var host = Host();
            if (reason == TransportDisconnectReason.HostFull)
            {
                Join(host);
                Assert.IsTrue(Until(() => host.Connected.Count == 1), "The seat is taken.");
            }
            _relay = new Relay(host.Transport.LocalPort, 0, true);
            var client = new End(Options(version));
            client.Transport.Connect("127.0.0.1", _relay.Port);
            _ends.Add(client);

            Assert.IsTrue(Until(() => client.Disconnected.Count == 1), "The refusal arrives.");
            Assert.AreEqual(reason, client.Disconnected[0].reason);
        }

        /// <summary>A client listens to keep its own connection, and for nobody else's.</summary>
        [Test]
        public void SomeoneConnectingToAClientIsTurnedAway()
        {
            var (host, client) = Pair();
            var stranger = new End(Options());
            stranger.Transport.Connect("127.0.0.1", client.Transport.LocalPort);
            _ends.Add(stranger);

            Assert.IsTrue(Until(() => stranger.Disconnected.Count == 1), "The stranger is turned away.");
            CollectionAssert.IsEmpty(stranger.Connected);
            Run(0.2);
            Assert.AreEqual(1, client.Connected.Count);
            CollectionAssert.IsEmpty(client.Disconnected);
            CollectionAssert.IsEmpty(client.Messages);
            Assert.AreEqual(1, host.Connected.Count);
            CollectionAssert.IsEmpty(host.Disconnected);
        }

        /// <summary>
        /// The host seats new connections after reading the events, and Unity Transport discards data from a
        /// connection that is not seated yet. A newcomer sends nothing until the host has welcomed it.
        /// </summary>
        [Test]
        public void AHostThatStalledLosesNothingFromANewcomer()
        {
            var discarded = 0;
            UnityEngine.Application.LogCallback count = (message, stack, type) =>
            {
                if (message.Contains("had not been accepted yet")) discarded++;
            };
            UnityEngine.Application.logMessageReceived += count;
            try
            {
                var host = Host();
                host.Polling = false;
                var client = Join(host);
                client.Transport.PeerConnected += peer =>
                {
                    for (int i = 0; i < 3; i++) client.Transport.Send(peer, TransportChannel.ReliableControl, Pattern(8, i));
                };
                for (int i = 0; i < 3; i++) client.Transport.Send(TransportPeer.HostPeerId, TransportChannel.ReliableControl, Pattern(8, 9));
                Run(1.0);
                host.Polling = true;

                Assert.IsTrue(Until(() => host.Messages.Count >= 3), "What the newcomer sends on joining arrives.");
                Run(0.5);

                Assert.AreEqual(3, host.Messages.Count);
                for (int i = 0; i < 3; i++) CollectionAssert.AreEqual(Pattern(8, i), host.Messages[i].payload);
                Assert.AreEqual(0, discarded);
            }
            finally
            {
                UnityEngine.Application.logMessageReceived -= count;
            }
        }

        /// <summary>Each datagram to a closed port costs Unity Transport one of its 512 receive buffers on Windows.</summary>
        [Test]
        public void AHostStaysReachableWhenPlayersVanishWithoutLeaving()
        {
            var host = Host(Options(disconnectTimeout: 6000));
            ushort port = host.Transport.LocalPort;
            for (int round = 1; round <= 3; round++)
            {
                var player = Join(host, Options(disconnectTimeout: 6000));
                Assert.IsTrue(Until(() => player.Connected.Count == 1 && host.Connected.Count == round), $"Player {round} joins.");
                Vanish(player);

                for (int i = 0; i < 300; i++)
                {
                    host.Transport.Send(1, TransportChannel.Unreliable, new byte[16]);
                    Step();
                }
                Assert.IsTrue(Until(() => host.Disconnected.Count == round, 10), $"Player {round} times out.");
                Assert.AreEqual((1, TransportDisconnectReason.ConnectionTimedOut), host.Disconnected[round - 1]);
            }

            var last = Join(host);
            Assert.IsTrue(Until(() => last.Connected.Count == 1 && host.Connected.Count == 4), "The next player joins.");
            Assert.AreEqual(port, host.Transport.LocalPort);
        }

        [Test]
        public void ShuttingDownAHostThatWaitsForItsPortStopsTheWaiting()
        {
            var host = Host();
            ushort port = host.Transport.LocalPort;
            LogAssert.ignoreFailingMessages = true;
            const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(UnityCommandTransport).GetMethod("Close", hidden).Invoke(host.Transport, null);
            using (var other = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
            {
                other.ExclusiveAddressUse = true;
                other.Bind(new IPEndPoint(IPAddress.Loopback, port));
                Assert.IsFalse((bool)typeof(UnityCommandTransport).GetMethod("Relisten", hidden).Invoke(host.Transport, null));
                Assert.IsFalse(host.Transport.IsConnected);
                Assert.AreEqual(1, UnityCommandTransport.LiveCount);
                host.Transport.Shutdown();
            }

            Run(1.5);
            Assert.IsFalse(host.Transport.IsConnected);
            Assert.AreEqual(0, UnityCommandTransport.LiveCount);
        }

        [Test]
        public void APlayerLeavingDoesNotDisturbAnotherStillConnected()
        {
            var hostOptions = Options();
            hostOptions.MaxClients = 2;
            var (host, first) = Pair(hostOptions);
            var second = Join(host);
            Assert.IsTrue(Until(() => second.Connected.Count == 1 && host.Connected.Count == 2));

            first.Transport.Shutdown();
            Assert.IsTrue(Until(() => host.Disconnected.Count == 1));
            host.Transport.Send(2, TransportChannel.ReliableControl, new byte[] { 7 });

            Assert.IsTrue(Until(() => second.Messages.Count == 1));
            Assert.IsEmpty(second.Disconnected);
        }

        [Test]
        public void AHostThatLeavesIsReportedAsLeavingGracefully()
        {
            var (host, client) = Pair();

            host.Transport.Shutdown();

            Assert.IsTrue(Until(() => client.Disconnected.Count == 1));
            Assert.AreEqual((TransportPeer.HostPeerId, TransportDisconnectReason.HostLeftGracefully), client.Disconnected[0]);
        }

        [Test]
        public void ASilentHostAndASilentClientAreReportedAsTimedOut()
        {
            var (host, client) = Pair(Options(disconnectTimeout: 800), Options(disconnectTimeout: 800));

            host.Polling = false;
            Assert.IsTrue(Until(() => client.Disconnected.Count == 1));
            Assert.AreEqual(TransportDisconnectReason.ConnectionTimedOut, client.Disconnected[0].reason);
            host.Transport.Shutdown();

            var (secondHost, secondClient) = (Host(Options(disconnectTimeout: 800)), (End)null);
            secondClient = Join(secondHost, Options(disconnectTimeout: 800));
            Assert.IsTrue(Until(() => secondHost.Connected.Count == 1));
            secondClient.Polling = false;
            Assert.IsTrue(Until(() => secondHost.Disconnected.Count == 1));
            Assert.AreEqual(TransportDisconnectReason.ConnectionTimedOut, secondHost.Disconnected[0].reason);
        }

        [Test]
        public void AnAddressNobodyListensOnIsReportedAsTimedOut()
        {
            var host = Host();
            ushort port = host.Transport.LocalPort;
            host.Transport.Shutdown();

            var options = Options();
            options.ConnectAttemptMilliseconds = 100;
            options.ConnectAttempts = 3;
            var client = new End(options);
            client.Transport.Connect("127.0.0.1", port);
            _ends.Add(client);

            Assert.IsTrue(Until(() => client.Disconnected.Count == 1));
            Assert.AreEqual(TransportDisconnectReason.ConnectionTimedOut, client.Disconnected[0].reason);
            Assert.IsEmpty(client.Connected);
            Assert.Throws<ArgumentException>(() => client.Transport.Connect("not-an-address", port));
            Assert.Throws<ArgumentException>(() => client.Transport.Connect("::1", port));
        }

        [Test]
        public void ShuttingDownReleasesThePortAndEveryEndpoint()
        {
            var (host, client) = Pair();
            ushort port = host.Transport.LocalPort;
            Assert.AreEqual(2, UnityCommandTransport.LiveCount);

            UnityCommandTransport.ShutdownAll();
            Assert.AreEqual(0, UnityCommandTransport.LiveCount);
            Assert.IsFalse(host.Transport.IsConnected);
            _ends.Clear();

            var (again, rejoined) = (Host(null, port), (End)null);
            Assert.AreEqual(port, again.Transport.LocalPort);
            rejoined = Join(again);
            Assert.IsTrue(Until(() => rejoined.Connected.Count == 1));
        }

        [UnityTest]
        public IEnumerator AScriptReloadAndLeavingPlayModeReleaseThePort()
        {
            const string key = "Yu5h1Lib.Transport.Tests.Port";
            SessionState.SetInt(key, Host().Transport.LocalPort);

            EditorUtility.RequestScriptReload();
            yield return new WaitForDomainReload();
            var reloaded = new End(Options());
            reloaded.Transport.StartHost((ushort)SessionState.GetInt(key, 0));
            Assert.AreEqual(SessionState.GetInt(key, 0), reloaded.Transport.LocalPort, "The reload released the port.");
            reloaded.Transport.Shutdown();

            yield return new EnterPlayMode();
            var playing = new End(Options());
            playing.Transport.StartHost((ushort)SessionState.GetInt(key, 0));

            yield return new ExitPlayMode();
            Assert.AreEqual(0, UnityCommandTransport.LiveCount, "Leaving Play Mode released every endpoint.");
            var editing = new End(Options());
            editing.Transport.StartHost((ushort)SessionState.GetInt(key, 0));
            Assert.AreEqual(SessionState.GetInt(key, 0), editing.Transport.LocalPort);
            SessionState.EraseInt(key);
        }

        [Test]
        public void TheClientFindsTheHostTickAcrossALargeOffset()
        {
            var host = Host();
            for (int i = 0; i < 5000; i++) host.Clock.Advance();
            var client = Join(host);
            Assert.IsTrue(Until(() => client.Connected.Count == 1));
            Assert.Greater(client.Clock.Tick, 4900u, "The clock is already set when the peer is announced.");

            uint previous = client.Clock.Tick;
            double until = _stopwatch.Elapsed.TotalSeconds + 3;
            while (_stopwatch.Elapsed.TotalSeconds < until)
            {
                Step();
                Assert.GreaterOrEqual(client.Clock.Tick, previous);
                previous = client.Clock.Tick;
            }

            Assert.AreEqual((double)host.Clock.Tick, client.Clock.Tick, 3.0);
        }
    }
}
