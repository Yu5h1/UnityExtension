// Vendor-neutral transport and shared-clock contracts. Game rules depend on these; a networking package is
// wrapped by an adapter that implements them.

using System;

namespace Yu5h1Lib.Transport
{
    public enum TransportChannel
    {
        /// <summary>Delivered once and in order.</summary>
        ReliableControl,
        /// <summary>May be lost, duplicated or reordered; the consumer filters by its own sequence.</summary>
        Unreliable
    }

    public enum TransportDisconnectReason
    {
        LocalShutdown,
        HostLeftGracefully,
        ConnectionTimedOut,
        /// <summary>The host runs a different protocol version and refused the connection.</summary>
        VersionMismatch,
        /// <summary>The host already has all the players it admits.</summary>
        HostFull
    }

    /// <summary>
    /// Peer-addressed byte transport. A client sees the host as <see cref="HostPeerId"/>; the host numbers
    /// clients from 1. Events are raised from <see cref="Poll"/> only.
    /// </summary>
    public interface ICommandTransport
    {
        bool IsHost { get; }
        bool IsConnected { get; }

        void StartHost(ushort port);
        void Connect(string address, ushort port);
        void Send(int peerId, TransportChannel channel, byte[] payload);
        void Broadcast(TransportChannel channel, byte[] payload);
        void Poll();
        void Shutdown();

        event Action<int> PeerConnected;
        event Action<int, TransportDisconnectReason> PeerDisconnected;
        event Action<int, TransportChannel, byte[]> Received;
    }

    /// <summary>
    /// Fixed-tick clock shared by every peer of a session.
    /// </summary>
    public interface INetworkClock
    {
        uint Tick { get; }
        float TickDeltaTime { get; }
    }

    public static class TransportPeer
    {
        public const int HostPeerId = 0;
    }

    /// <summary>
    /// Clock advanced by its owner, for single-process sessions and deterministic tests.
    /// </summary>
    public sealed class ManualNetworkClock : INetworkClock
    {
        public ManualNetworkClock(float tickDeltaTime = 1f / 60f)
        {
            if (tickDeltaTime <= 0f) throw new ArgumentOutOfRangeException(nameof(tickDeltaTime));
            TickDeltaTime = tickDeltaTime;
        }

        public uint Tick { get; private set; }
        public float TickDeltaTime { get; }

        public void Advance() => Tick++;
    }
}
