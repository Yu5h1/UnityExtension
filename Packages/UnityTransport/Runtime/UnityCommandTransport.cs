// ICommandTransport over Unity Transport: direct IP and port, a fragmented unreliable channel, an ordered reliable
// channel chunked here, version and player-count admission, and the pings that synchronize the session clock.

using System;
using System.Collections.Generic;
using System.IO;
using Unity.Collections;
using Unity.Networking.Transport;
using Unity.Networking.Transport.Error;
using Unity.Networking.Transport.Utilities;
using UnityEngine;

namespace Yu5h1Lib.Transport
{
    public sealed class UnityCommandTransportOptions
    {
        /// <param name="protocolVersion">Version of the caller's wire format; a host admits only its own.</param>
        public UnityCommandTransportOptions(ushort protocolVersion)
        {
            ProtocolVersion = protocolVersion;
        }

        public ushort ProtocolVersion { get; }
        /// <summary>IPv4 address a host listens on; the default accepts every interface.</summary>
        public string ListenAddress { get; set; } = "0.0.0.0";
        /// <summary>Players admitted besides the host.</summary>
        public int MaxClients { get; set; } = 1;
        public int ConnectAttemptMilliseconds { get; set; } = 1000;
        public int ConnectAttempts { get; set; } = 5;
        public int HeartbeatMilliseconds { get; set; } = 500;
        /// <summary>Silence after which the other side is reported as <see cref="TransportDisconnectReason.ConnectionTimedOut"/>.</summary>
        public int DisconnectTimeoutMilliseconds { get; set; } = 5000;
        /// <summary>Largest payload <see cref="ICommandTransport.Send"/> accepts.</summary>
        public int MaxMessageSize { get; set; } = 64 * 1024;
        /// <summary>Longest a connection may hold a seat on a host before finishing the handshake.</summary>
        public int HandshakeTimeoutMilliseconds { get; set; } = 5000;
        /// <summary>
        /// Most reliable data that may wait for one peer's acknowledgements; a peer exceeding it is disconnected.
        /// </summary>
        public int MaxReliableBacklogBytes { get; set; } = 256 * 1024;
    }

    /// <summary>
    /// A peer is announced by <see cref="PeerConnected"/> once it is admitted and, on a client, once the clock has
    /// synchronized. <see cref="Poll"/> drives all traffic, so both sides have to keep calling it.
    /// </summary>
    public sealed class UnityCommandTransport : ICommandTransport, IDisposable
    {
        private enum Frame : byte
        {
            Data,
            Welcome,
            Reject,
            Ready,
            Ping,
            Pong,
            Leaving
        }

        private sealed class Peer
        {
            public int Id;
            public NetworkConnection Connection;
            public bool Announced;
            public bool Rejected;
            public double RejectedAt;
            public double AcceptedAt;
            public int BacklogBytes;
            public bool Overflowed;
            public int ChunkSize;
            public bool Oversized;
            public readonly Queue<byte[]> Backlog = new Queue<byte[]>();
            public readonly MemoryStream Assembly = new MemoryStream();
        }

        private const uint Magic = 0x35594354;
        private const int ConnectPayloadSize = sizeof(uint) + sizeof(ushort);
        private const int MaxPacketPayload = 1200;
        private const double RejectLingerSeconds = 1.0;
        private const double SyncPingSeconds = 0.02;
        private const double PingSeconds = 0.25;
        private const double RelistenSeconds = 1.0;
        private const int LeavingCopies = 3;

        private static readonly List<UnityCommandTransport> Live = new List<UnityCommandTransport>();

        private readonly UnityCommandTransportOptions _options;
        private readonly SynchronizedNetworkClock _clock;
        private readonly List<Peer> _peers = new List<Peer>();
        private NetworkDriver _driver;
        private NetworkPipeline _reliable;
        private NetworkPipeline _unreliable;
        private bool _welcomed;
        private double _nextPingAt;
        private NetworkEndpoint _listenEndpoint;
        private bool _socketWorn;
        private bool _awaitingPort;
        private double _relistenAt;

        public UnityCommandTransport(UnityCommandTransportOptions options, SynchronizedNetworkClock clock)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        }

        /// <summary>Endpoints in this process holding a socket, or waiting to get a host's port back.</summary>
        public static int LiveCount => Live.Count;

        public bool IsHost { get; private set; }
        /// <summary>
        /// A host is connected while it listens. It is not while something else holds its port after a socket renewal;
        /// <see cref="Poll"/> then keeps trying to listen again.
        /// </summary>
        public bool IsConnected => _driver.IsCreated && (IsHost || (_peers.Count > 0 && _peers[0].Announced));
        /// <summary>Port this endpoint is bound to; a host started on port zero reads the assigned one here.</summary>
        public ushort LocalPort => _driver.IsCreated ? _driver.GetLocalEndpoint().Port : (ushort)0;

        public event Action<int> PeerConnected;
        public event Action<int, TransportDisconnectReason> PeerDisconnected;
        public event Action<int, TransportChannel, byte[]> Received;

        /// <summary>Releases the sockets and native memory of every endpoint in this process.</summary>
        public static void ShutdownAll()
        {
            for (int i = Live.Count - 1; i >= 0; i--)
            {
                Live[i].Shutdown();
            }
        }

        public void StartHost(ushort port)
        {
            if (!NetworkEndpoint.TryParse(_options.ListenAddress, port, out var endpoint, NetworkFamily.Ipv4))
                throw new ArgumentException($"'{_options.ListenAddress}' is not an IPv4 address.");

            Open();
            IsHost = true;
            if (_clock.FollowsHost) _clock.Reset();
            if (!Listen(endpoint))
            {
                Close();
                throw new InvalidOperationException($"Cannot listen on {_options.ListenAddress}:{port}.");
            }
            endpoint.Port = LocalPort;
            _listenEndpoint = endpoint;
        }

        public void Connect(string address, ushort port)
        {
            if (!NetworkEndpoint.TryParse(address, port, out var endpoint, NetworkFamily.Ipv4))
                throw new ArgumentException($"'{address}' is not an IPv4 address.", nameof(address));

            Open();
            IsHost = false;
            _clock.Follow();
            if (!Listen(endpoint.IsLoopback ? NetworkEndpoint.LoopbackIpv4 : NetworkEndpoint.AnyIpv4))
            {
                Close();
                throw new InvalidOperationException("Cannot open a socket.");
            }

            var payload = new NativeArray<byte>(ConnectPayloadSize, Allocator.Temp);
            var bytes = new byte[ConnectPayloadSize];
            BitConverter.GetBytes(Magic).CopyTo(bytes, 0);
            BitConverter.GetBytes(_options.ProtocolVersion).CopyTo(bytes, sizeof(uint));
            payload.CopyFrom(bytes);
            _peers.Add(new Peer { Id = TransportPeer.HostPeerId, Connection = _driver.Connect(endpoint, payload) });
            payload.Dispose();
        }

        public void Send(int peerId, TransportChannel channel, byte[] payload)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            if (payload.Length > _options.MaxMessageSize)
                throw new ArgumentException($"{payload.Length} bytes exceeds the limit of {_options.MaxMessageSize}.", nameof(payload));
            if (!_driver.IsCreated) return;

            var peer = _peers.Find(p => p.Id == peerId && p.Announced);
            if (peer == null || peer.Overflowed) return;

            if (channel == TransportChannel.ReliableControl)
            {
                EnqueueChunks(peer, payload);
                Drain(peer);
                // The disconnection is left to Poll, which is where events are raised.
                peer.Overflowed = peer.BacklogBytes > _options.MaxReliableBacklogBytes;
            }
            else
            {
                var frame = new byte[payload.Length + 1];
                frame[0] = (byte)Frame.Data;
                Buffer.BlockCopy(payload, 0, frame, 1, payload.Length);
                TrySend(peer.Connection, _unreliable, frame);
            }
            _driver.ScheduleFlushSend().Complete();
        }

        public void Broadcast(TransportChannel channel, byte[] payload)
        {
            for (int i = 0; i < _peers.Count; i++)
            {
                if (_peers[i].Announced) Send(_peers[i].Id, channel, payload);
            }
        }

        public void Poll()
        {
            if (!_driver.IsCreated)
            {
                if (_awaitingPort && _clock.Seconds >= _relistenAt) Relisten();
                return;
            }
            _driver.ScheduleUpdate().Complete();
            if (!IsHost) ClaimOwnConnection();

            while (_driver.IsCreated)
            {
                var type = _driver.PopEvent(out var connection, out var reader, out var pipeline);
                if (type == NetworkEvent.Type.Empty) break;

                var peer = _peers.Find(p => p.Connection == connection);
                if (peer == null) continue;
                if (type == NetworkEvent.Type.Data) HandleData(peer, reader, pipeline);
                else if (type == NetworkEvent.Type.Disconnect) HandleDisconnect(peer, (DisconnectReason)reader.ReadByte());
            }
            if (!_driver.IsCreated) return;
            DropPeersClosedWithoutAnEvent();
            if (!_driver.IsCreated) return;
            if (IsHost) AcceptConnections();

            double now = _clock.Seconds;
            for (int i = _peers.Count - 1; i >= 0; i--)
            {
                var peer = _peers[i];
                if (peer.Rejected && now - peer.RejectedAt >= RejectLingerSeconds)
                {
                    _driver.Disconnect(peer.Connection);
                    _peers.RemoveAt(i);
                    _socketWorn = IsHost;
                    continue;
                }
                if (peer.Overflowed)
                {
                    _driver.Disconnect(peer.Connection);
                    HandleDisconnect(peer, DisconnectReason.Timeout);
                    if (!_driver.IsCreated) return;
                    continue;
                }
                if (IsHost && !peer.Announced && !peer.Rejected &&
                    now - peer.AcceptedAt >= _options.HandshakeTimeoutMilliseconds * 0.001)
                {
                    Reject(peer, TransportDisconnectReason.ConnectionTimedOut);
                    continue;
                }
                Drain(peer);
            }
            if (!IsHost && _welcomed && now >= _nextPingAt) SendPing(now);
            _driver.ScheduleFlushSend().Complete();
            if (_socketWorn && _peers.Count == 0) RenewHostSocket();
        }

        /// <summary>
        /// Leaves the session: the other side is told it was deliberate. Raises no events on this endpoint.
        /// </summary>
        public void Shutdown()
        {
            if (_awaitingPort)
            {
                _awaitingPort = false;
                Live.Remove(this);
            }
            if (!_driver.IsCreated) return;
            SayLeaving();
            foreach (var peer in _peers)
            {
                _driver.Disconnect(peer.Connection);
            }
            _driver.ScheduleUpdate().Complete();
            Close();
        }

        public void Dispose() => Shutdown();

        /// <summary>
        /// Tells every admitted peer of a deliberate departure several times at once: Unity Transport sends its own
        /// disconnect notice only once, and losing it would leave the seat taken until the timeout.
        /// </summary>
        private void SayLeaving()
        {
            var frame = new[] { (byte)Frame.Leaving };
            foreach (var peer in _peers)
            {
                if (!peer.Announced || peer.Rejected) continue;
                for (int i = 0; i < LeavingCopies; i++) TrySend(peer.Connection, NetworkPipeline.Null, frame);
            }
            _driver.ScheduleFlushSend().Complete();
        }

        private void Open()
        {
            if (_driver.IsCreated) throw new InvalidOperationException("The transport is already running.");

            var settings = new NetworkSettings(Allocator.Temp);
            settings.WithNetworkConfigParameters(
                connectTimeoutMS: _options.ConnectAttemptMilliseconds,
                maxConnectAttempts: _options.ConnectAttempts,
                disconnectTimeoutMS: _options.DisconnectTimeoutMilliseconds,
                heartbeatTimeoutMS: _options.HeartbeatMilliseconds);
            settings.WithReliableStageParameters(windowSize: 64);
            settings.WithFragmentationStageParameters(payloadCapacity: _options.MaxMessageSize + 16);

            _driver = NetworkDriver.Create(settings);
            _reliable = _driver.CreatePipeline(typeof(ReliableSequencedPipelineStage));
            _unreliable = _driver.CreatePipeline(typeof(FragmentationPipelineStage));
            _awaitingPort = false;
            if (!Live.Contains(this)) Live.Add(this);
        }

        private void Close()
        {
            _driver.Dispose();
            _peers.Clear();
            _welcomed = false;
            _nextPingAt = 0;
            _socketWorn = false;
            Live.Remove(this);
        }

        private bool Listen(NetworkEndpoint endpoint) => _driver.Bind(endpoint) == 0 && _driver.Listen() == 0;

        /// <summary>
        /// Replaces the host's socket, keeping its port. Unity Transport never takes back the buffer of a failed
        /// receive, and Windows fails one for every datagram sent to a port that has closed, so each departed player
        /// costs buffers until the host hears nobody. Only a new socket has them all again, and swapping it goes
        /// unnoticed while nobody is connected.
        /// </summary>
        private void RenewHostSocket()
        {
            _driver.ScheduleUpdate().Complete();
            Close();
            if (!Relisten())
                Debug.LogError($"Cannot listen on port {_listenEndpoint.Port} again; nobody can join until it is free.");
        }

        private bool Relisten()
        {
            Open();
            if (Listen(_listenEndpoint)) return true;
            Close();
            _awaitingPort = true;
            _relistenAt = _clock.Seconds + RelistenSeconds;
            Live.Add(this);
            return false;
        }

        /// <summary>
        /// Unity Transport 6.6.0 takes a connection that hears anything before the host's acceptance, lost or
        /// overtaken on the way, for one that came in from outside: it holds its data back, and a driver that is not
        /// listening closes it in the next update. A client therefore listens too, and accepting its own connection
        /// releases the data. Runs before the events are read. Anyone else who reaches this socket is turned away.
        /// </summary>
        private void ClaimOwnConnection()
        {
            NetworkConnection connection;
            while ((connection = _driver.Accept()) != default)
            {
                if (_peers.Count == 0 || connection != _peers[0].Connection) _driver.Disconnect(connection);
            }
        }

        /// <summary>
        /// Unity Transport can close a connection without raising a disconnect event when a player arrives in the
        /// same update as another leaves: the host would hold the leaver's seat for good, and the newcomer would wait
        /// forever. Runs after the events and before new connections are seated. Why the connection closed is unknown
        /// by then, so it is reported as timed out.
        /// </summary>
        private void DropPeersClosedWithoutAnEvent()
        {
            while (_driver.IsCreated &&
                   _peers.Find(p => _driver.GetConnectionState(p.Connection) == NetworkConnection.State.Disconnected) is Peer gone)
            {
                HandleDisconnect(gone, DisconnectReason.Timeout);
            }
        }

        private void AcceptConnections()
        {
            NetworkConnection connection;
            while ((connection = _driver.Accept(out var payload)) != default)
            {
                var peer = new Peer { Connection = connection, AcceptedAt = _clock.Seconds };
                _peers.Add(peer);

                if (!TryReadVersion(payload, out ushort version) || version != _options.ProtocolVersion)
                {
                    Reject(peer, TransportDisconnectReason.VersionMismatch);
                    continue;
                }
                int id = FreePeerId();
                if (id > _options.MaxClients)
                {
                    Reject(peer, TransportDisconnectReason.HostFull);
                    continue;
                }
                peer.Id = id;
                SendControl(peer, Frame.Welcome);
            }
        }

        private static bool TryReadVersion(NativeArray<byte> payload, out ushort version)
        {
            version = 0;
            if (!payload.IsCreated || payload.Length != ConnectPayloadSize) return false;
            var bytes = payload.ToArray();
            if (BitConverter.ToUInt32(bytes, 0) != Magic) return false;
            version = BitConverter.ToUInt16(bytes, sizeof(uint));
            return true;
        }

        private int FreePeerId()
        {
            int id = 1;
            while (_peers.Exists(p => p.Id == id)) id++;
            return id;
        }

        private void Reject(Peer peer, TransportDisconnectReason reason)
        {
            peer.Id = -1;
            peer.Rejected = true;
            peer.RejectedAt = _clock.Seconds;
            SendControl(peer, Frame.Reject, (byte)reason);
        }

        private void SendControl(Peer peer, Frame frame, byte argument = 0)
        {
            Enqueue(peer, new[] { (byte)frame, argument });
            Drain(peer);
        }

        private void EnqueueChunks(Peer peer, byte[] payload)
        {
            if (peer.ChunkSize == 0)
            {
                int capacity = _driver.GetMaxSupportedPayloadSize(peer.Connection, _reliable);
                peer.ChunkSize = Math.Min(capacity, MaxPacketPayload) - 2;
            }

            int offset = 0;
            do
            {
                int length = Math.Min(peer.ChunkSize, payload.Length - offset);
                var frame = new byte[length + 2];
                frame[0] = (byte)Frame.Data;
                frame[1] = (byte)(offset + length == payload.Length ? 1 : 0);
                Buffer.BlockCopy(payload, offset, frame, 2, length);
                Enqueue(peer, frame);
                offset += length;
            }
            while (offset < payload.Length);
        }

        private static void Enqueue(Peer peer, byte[] frame)
        {
            peer.Backlog.Enqueue(frame);
            peer.BacklogBytes += frame.Length;
        }

        private void Drain(Peer peer)
        {
            while (peer.Backlog.Count > 0 && TrySend(peer.Connection, _reliable, peer.Backlog.Peek()))
            {
                peer.BacklogBytes -= peer.Backlog.Dequeue().Length;
            }
        }

        private bool TrySend(NetworkConnection connection, NetworkPipeline pipeline, byte[] frame)
        {
            if (_driver.BeginSend(pipeline, connection, out var writer, frame.Length) != 0) return false;
            var native = new NativeArray<byte>(frame, Allocator.Temp);
            writer.WriteBytes(native);
            native.Dispose();
            return _driver.EndSend(writer) >= 0;
        }

        private void SendPing(double now)
        {
            _nextPingAt = now + (_clock.IsSynchronized ? PingSeconds : SyncPingSeconds);
            var frame = new byte[1 + sizeof(double)];
            frame[0] = (byte)Frame.Ping;
            BitConverter.GetBytes(now).CopyTo(frame, 1);
            TrySend(_peers[0].Connection, NetworkPipeline.Null, frame);
        }

        private void HandleData(Peer peer, DataStreamReader reader, NetworkPipeline pipeline)
        {
            if (reader.Length == 0 || peer.Rejected) return;
            var bytes = new byte[reader.Length];
            var native = new NativeArray<byte>(reader.Length, Allocator.Temp);
            reader.ReadBytes(native);
            native.CopyTo(bytes);
            native.Dispose();

            switch ((Frame)bytes[0])
            {
                case Frame.Data:
                    if (!peer.Announced) return;
                    if (pipeline == _reliable) Assemble(peer, bytes);
                    else Received?.Invoke(peer.Id, TransportChannel.Unreliable, Slice(bytes, 1));
                    break;
                case Frame.Welcome:
                    if (IsHost) return;
                    _welcomed = true;
                    break;
                case Frame.Leaving:
                    if (!peer.Announced) return;
                    _driver.Disconnect(peer.Connection);
                    HandleDisconnect(peer, DisconnectReason.ClosedByRemote);
                    break;
                case Frame.Reject:
                    if (IsHost || bytes.Length < 2) return;
                    Leave((TransportDisconnectReason)bytes[1]);
                    break;
                case Frame.Ready:
                    if (!IsHost || peer.Announced) return;
                    peer.Announced = true;
                    PeerConnected?.Invoke(peer.Id);
                    break;
                case Frame.Ping:
                    if (!IsHost || bytes.Length != 1 + sizeof(double)) return;
                    var pong = new byte[1 + 2 * sizeof(double)];
                    pong[0] = (byte)Frame.Pong;
                    Buffer.BlockCopy(bytes, 1, pong, 1, sizeof(double));
                    BitConverter.GetBytes(_clock.PreciseTick).CopyTo(pong, 1 + sizeof(double));
                    TrySend(peer.Connection, NetworkPipeline.Null, pong);
                    break;
                case Frame.Pong:
                    if (IsHost || bytes.Length != 1 + 2 * sizeof(double)) return;
                    _clock.AddSample(
                        BitConverter.ToDouble(bytes, 1),
                        BitConverter.ToDouble(bytes, 1 + sizeof(double)),
                        _clock.Seconds);
                    if (peer.Announced || !_clock.IsSynchronized) return;
                    peer.Announced = true;
                    SendControl(peer, Frame.Ready);
                    PeerConnected?.Invoke(peer.Id);
                    break;
            }
        }

        private void Assemble(Peer peer, byte[] frame)
        {
            if (frame.Length < 2) return;
            peer.Oversized |= peer.Assembly.Length + frame.Length - 2 > _options.MaxMessageSize;
            if (peer.Oversized) peer.Assembly.SetLength(0);
            else peer.Assembly.Write(frame, 2, frame.Length - 2);
            if (frame[1] == 0) return;
            if (peer.Oversized)
            {
                peer.Oversized = false;
                return;
            }

            var payload = peer.Assembly.ToArray();
            peer.Assembly.SetLength(0);
            Received?.Invoke(peer.Id, TransportChannel.ReliableControl, payload);
        }

        private static byte[] Slice(byte[] bytes, int start)
        {
            var slice = new byte[bytes.Length - start];
            Buffer.BlockCopy(bytes, start, slice, 0, slice.Length);
            return slice;
        }

        private void HandleDisconnect(Peer peer, DisconnectReason reason)
        {
            bool byRemote = reason == DisconnectReason.ClosedByRemote;
            if (!IsHost)
            {
                Close();
                PeerDisconnected?.Invoke(TransportPeer.HostPeerId, byRemote
                    ? TransportDisconnectReason.HostLeftGracefully
                    : TransportDisconnectReason.ConnectionTimedOut);
                return;
            }

            _peers.Remove(peer);
            _socketWorn = true;
            if (!peer.Announced) return;
            PeerDisconnected?.Invoke(peer.Id, byRemote
                ? TransportDisconnectReason.LocalShutdown
                : TransportDisconnectReason.ConnectionTimedOut);
        }

        private void Leave(TransportDisconnectReason reason)
        {
            Shutdown();
            PeerDisconnected?.Invoke(TransportPeer.HostPeerId, reason);
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void HookEditor()
        {
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += ShutdownAll;
            UnityEditor.EditorApplication.playModeStateChanged += state =>
            {
                if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode) ShutdownAll();
            };
        }
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void HookQuit()
        {
            Application.quitting -= ShutdownAll;
            Application.quitting += ShutdownAll;
        }
    }
}
