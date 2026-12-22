// Memory loopback between a host endpoint and client endpoints in one process, with seeded latency, jitter,
// loss, duplication and reordering on the unreliable channel. Delivery is timed in clock ticks.

using System;
using System.Collections.Generic;

namespace Yu5h1Lib.Transport
{
    /// <summary>
    /// Degradation applied to each message. Latency is one way; the reliable channel only receives the latency and
    /// stays in send order even when the latency is lowered while messages are in flight.
    /// </summary>
    public struct NetworkConditions
    {
        public int LatencyTicks;
        public int JitterTicks;
        public float LossRate;
        public float DuplicateRate;
        public float ReorderRate;
        public int ReorderDelayTicks;
    }

    public sealed class InProcessDualWorldTransport
    {
        private sealed class Packet
        {
            public Endpoint Target;
            public int FromPeer;
            public TransportChannel Channel;
            public byte[] Payload;
            public uint DueTick;
            public long Order;
        }

        private readonly INetworkClock _clock;
        private readonly Random _random;
        private readonly List<Packet> _queue = new List<Packet>();
        private readonly List<Endpoint> _clients = new List<Endpoint>();
        private Endpoint _host;
        private long _order;

        public InProcessDualWorldTransport(INetworkClock clock, int seed = 0)
        {
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _random = new Random(seed);
        }

        public NetworkConditions Conditions { get; set; }

        /// <summary>Ticks of silence after <see cref="SeverLink"/> before peers report a timeout.</summary>
        public int TimeoutTicks { get; set; } = 120;

        public int DroppedCount { get; private set; }
        public int DuplicatedCount { get; private set; }

        public ICommandTransport CreateEndpoint() => new Endpoint(this);

        /// <summary>Stops all delivery, as a killed process or unplugged cable would.</summary>
        public void SeverLink()
        {
            _queue.Clear();
            foreach (var client in _clients)
            {
                client.SeveredAt = _clock.Tick;
            }
        }

        private void Enqueue(Endpoint target, int fromPeer, TransportChannel channel, byte[] payload)
        {
            var conditions = Conditions;
            int delay = conditions.LatencyTicks;
            int copies = 1;

            if (channel == TransportChannel.Unreliable)
            {
                if (_random.NextDouble() < conditions.LossRate)
                {
                    DroppedCount++;
                    return;
                }
                if (conditions.JitterTicks > 0) delay += _random.Next(-conditions.JitterTicks, conditions.JitterTicks + 1);
                if (_random.NextDouble() < conditions.ReorderRate) delay += Math.Max(1, conditions.ReorderDelayTicks);
                if (_random.NextDouble() < conditions.DuplicateRate)
                {
                    copies = 2;
                    DuplicatedCount++;
                }
            }

            uint due = _clock.Tick + (uint)Math.Max(0, delay);
            if (channel == TransportChannel.ReliableControl)
            {
                if (target.ReliableDue.TryGetValue(fromPeer, out uint earliest) && due < earliest) due = earliest;
                target.ReliableDue[fromPeer] = due;
            }

            for (int i = 0; i < copies; i++)
            {
                _queue.Add(new Packet
                {
                    Target = target,
                    FromPeer = fromPeer,
                    Channel = channel,
                    Payload = (byte[])payload.Clone(),
                    DueTick = due,
                    Order = _order++
                });
            }
        }

        private sealed class Endpoint : ICommandTransport
        {
            private readonly InProcessDualWorldTransport _network;
            private int _peerId = -1;
            private bool _announced;

            public Endpoint(InProcessDualWorldTransport network)
            {
                _network = network;
            }

            public uint? SeveredAt;
            public readonly Dictionary<int, uint> ReliableDue = new Dictionary<int, uint>();
            public bool IsHost { get; private set; }
            public bool IsConnected { get; private set; }

            public event Action<int> PeerConnected;
            public event Action<int, TransportDisconnectReason> PeerDisconnected;
            public event Action<int, TransportChannel, byte[]> Received;

            public void StartHost(ushort port)
            {
                if (_network._host != null) throw new InvalidOperationException("A host is already running.");
                IsHost = true;
                IsConnected = true;
                _peerId = TransportPeer.HostPeerId;
                _network._host = this;
            }

            public void Connect(string address, ushort port)
            {
                if (_network._host == null) throw new InvalidOperationException("No host to connect to.");
                _network._clients.Add(this);
                _peerId = _network._clients.Count;
                IsConnected = true;
            }

            public void Send(int peerId, TransportChannel channel, byte[] payload)
            {
                if (!IsConnected || SeveredAt.HasValue) return;
                Endpoint target = IsHost ? _network.Client(peerId) : _network._host;
                if (target == null || !target.IsConnected || target.SeveredAt.HasValue) return;
                _network.Enqueue(target, _peerId, channel, payload);
            }

            public void Broadcast(TransportChannel channel, byte[] payload)
            {
                if (!IsHost)
                {
                    Send(TransportPeer.HostPeerId, channel, payload);
                    return;
                }
                for (int i = 0; i < _network._clients.Count; i++)
                {
                    Send(i + 1, channel, payload);
                }
            }

            public void Poll()
            {
                if (!IsConnected) return;
                AnnouncePeers();
                if (CheckTimeout()) return;

                uint now = _network._clock.Tick;
                var due = _network._queue.FindAll(p => p.Target == this && p.DueTick <= now);
                due.Sort((a, b) => a.DueTick != b.DueTick ? a.DueTick.CompareTo(b.DueTick) : a.Order.CompareTo(b.Order));
                foreach (var packet in due)
                {
                    _network._queue.Remove(packet);
                    Received?.Invoke(packet.FromPeer, packet.Channel, packet.Payload);
                }
            }

            private void AnnouncePeers()
            {
                if (IsHost || _announced) return;
                _announced = true;
                PeerConnected?.Invoke(TransportPeer.HostPeerId);
                _network._host.PeerConnected?.Invoke(_peerId);
            }

            private bool CheckTimeout()
            {
                uint now = _network._clock.Tick;
                if (IsHost)
                {
                    for (int i = 0; i < _network._clients.Count; i++)
                    {
                        var client = _network._clients[i];
                        if (client.IsConnected && client.SeveredAt.HasValue && now - client.SeveredAt.Value >= _network.TimeoutTicks)
                        {
                            client.ReportTimeout();
                            PeerDisconnected?.Invoke(i + 1, TransportDisconnectReason.ConnectionTimedOut);
                        }
                    }
                    return false;
                }

                if (SeveredAt.HasValue && now - SeveredAt.Value >= _network.TimeoutTicks)
                {
                    ReportTimeout();
                    return true;
                }
                return false;
            }

            private void ReportTimeout()
            {
                if (!IsConnected) return;
                IsConnected = false;
                PeerDisconnected?.Invoke(TransportPeer.HostPeerId, TransportDisconnectReason.ConnectionTimedOut);
            }

            public void Shutdown()
            {
                if (!IsConnected) return;
                IsConnected = false;
                _network._queue.RemoveAll(p => p.Target == this);

                if (IsHost)
                {
                    foreach (var client in _network._clients)
                    {
                        if (!client.IsConnected || client.SeveredAt.HasValue) continue;
                        client.IsConnected = false;
                        client.PeerDisconnected?.Invoke(TransportPeer.HostPeerId, TransportDisconnectReason.HostLeftGracefully);
                    }
                    _network._host = null;
                }
                else
                {
                    _network._host?.PeerDisconnected?.Invoke(_peerId, TransportDisconnectReason.LocalShutdown);
                }
            }
        }

        private Endpoint Client(int peerId) => peerId >= 1 && peerId <= _clients.Count ? _clients[peerId - 1] : null;
    }
}
