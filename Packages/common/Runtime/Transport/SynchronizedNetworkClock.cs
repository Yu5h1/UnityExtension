// Tick counter that follows the host's clock across processes. The owner advances it once per fixed step; a
// transport feeds a client ping samples, and the client nudges toward the estimated host tick without going back.

using System;
using System.Diagnostics;

namespace Yu5h1Lib.Transport
{
    /// <summary>
    /// Shared-tick clock of a session. On the host it is the authoritative tick counter. A client calls
    /// <see cref="Follow"/>, stays at tick zero until <see cref="RequiredSamples"/> round trips have arrived, then
    /// advances one tick per <see cref="Advance"/>, two to catch up, or none to wait for a slower host.
    /// </summary>
    public sealed class SynchronizedNetworkClock : INetworkClock
    {
        /// <summary>Round trips kept; the one with the shortest delay gives the offset estimate.</summary>
        public const int SampleWindow = 16;
        public const int RequiredSamples = 4;
        /// <summary>Smoothed error in ticks beyond which one step is added or left out.</summary>
        public const float CorrectionThresholdTicks = 1f;
        /// <summary>Error in ticks that is closed at once when behind, or waited out when ahead.</summary>
        public const float SnapThresholdTicks = 30f;
        /// <summary>Share of the newest error taken into the smoothed one on each advance.</summary>
        public const float ErrorSmoothing = 0.1f;
        /// <summary>
        /// Disagreement beyond what the two round trips can explain that marks the earlier samples as stale, as
        /// after the host lost time.
        /// </summary>
        public const float StaleToleranceTicks = 2f;

        /// <summary>
        /// Advances in a row that come no faster than time goes by, after which the owner is taken not to make up what
        /// it owes. One such advance is ordinary: a frame is drawn between two bursts.
        /// </summary>
        private const int UnhurriedAdvances = 3;

        private readonly Func<double> _seconds;
        private readonly double[] _roundTrips = new double[SampleWindow];
        private readonly double[] _offsets = new double[SampleWindow];
        private int _nextSample;
        private int _sampleCount;
        private bool _synchronized;
        private double _offsetTicks;
        private double _offsetRoundTrip;
        private double _error;
        private double _advancedAt;
        /// <summary>Seconds of a host's stall that its owner has yet to make up.</summary>
        private double _behind;
        private int _unhurried;

        /// <param name="tickDeltaTime">Seconds per tick; every peer of a session uses the same value.</param>
        /// <param name="seconds">Monotonic local time source. Defaults to a process stopwatch.</param>
        public SynchronizedNetworkClock(float tickDeltaTime = 1f / 60f, Func<double> seconds = null)
        {
            if (tickDeltaTime <= 0f) throw new ArgumentOutOfRangeException(nameof(tickDeltaTime));
            TickDeltaTime = tickDeltaTime;
            if (seconds == null)
            {
                var stopwatch = Stopwatch.StartNew();
                seconds = () => stopwatch.Elapsed.TotalSeconds;
            }
            _seconds = seconds;
            _advancedAt = _seconds();
        }

        /// <summary>
        /// Gap between two advances of a host clock beyond which the host is taken to have stood still and jumps
        /// forward over the lost time. Of a gap no longer than <see cref="CatchUpSeconds"/> nothing is lost, whatever
        /// this says.
        /// </summary>
        public double StallThresholdSeconds { get; set; } = 0.5;
        /// <summary>
        /// Time the owner itself makes up with a burst of advances after a stall, such as the engine's maximum
        /// delta time; the jump leaves it out, and <see cref="DueTick"/> tells how far the burst goes.
        /// </summary>
        public double CatchUpSeconds { get; set; }
        /// <summary>Raised on a host that jumped forward, with the number of ticks it skipped.</summary>
        public event Action<uint> HostStalled;

        public uint Tick { get; private set; }
        /// <summary>
        /// The tick a host reaches once its owner has made up its stall, or <see cref="Tick"/> when nothing is owed.
        /// It is known from the first advance after the stall on.
        /// </summary>
        public uint DueTick => Tick + (uint)(_behind / TickDeltaTime + 0.01);
        public float TickDeltaTime { get; }
        /// <summary>Local time used to stamp pings.</summary>
        public double Seconds => _seconds();
        public bool FollowsHost { get; private set; }
        /// <summary>True on a host, and on a client once enough round trips have arrived.</summary>
        public bool IsSynchronized => !FollowsHost || _synchronized;
        /// <summary>The host tick this client estimates for the current local time.</summary>
        public double EstimatedHostTick => FollowsHost ? _offsetTicks + _seconds() / TickDeltaTime : PreciseTick;
        /// <summary>
        /// The tick plus the share of a step elapsed since the last advance, as a host reports it. While a stall is
        /// being made up it counts from <see cref="DueTick"/>: a client that was told less would wait for the host.
        /// </summary>
        public double PreciseTick => DueTick + Math.Min(1.0, Math.Max(0.0, (_seconds() - _advancedAt) / TickDeltaTime));

        /// <summary>Makes this the clock of a client, discarding any earlier session's ticks and samples.</summary>
        public void Follow()
        {
            Reset();
            FollowsHost = true;
        }

        /// <summary>Returns to a fresh host clock at tick zero.</summary>
        public void Reset()
        {
            FollowsHost = false;
            Tick = 0;
            _nextSample = 0;
            _sampleCount = 0;
            _synchronized = false;
            _offsetTicks = 0;
            _offsetRoundTrip = 0;
            _error = 0;
            _behind = 0;
            _unhurried = 0;
            _advancedAt = _seconds();
        }

        /// <summary>Call once per fixed step.</summary>
        public void Advance()
        {
            double now = _seconds();
            double gap = now - _advancedAt;
            _advancedAt = now;
            if (!FollowsHost)
            {
                if (Tick > 0) CountStall(gap);
                Tick++;
                return;
            }
            if (!IsSynchronized) return;

            double estimate = EstimatedHostTick;
            double error = estimate - (Tick + 1.0);
            if (error >= SnapThresholdTicks)
            {
                Tick = (uint)estimate;
                _error = 0;
                return;
            }
            if (error <= -SnapThresholdTicks)
            {
                _error = 0;
                return;
            }

            _error += (error - _error) * ErrorSmoothing;
            if (_error > CorrectionThresholdTicks)
            {
                Tick += 2;
                _error -= 1;
            }
            else if (_error < -CorrectionThresholdTicks)
            {
                _error += 1;
            }
            else
            {
                Tick++;
            }
        }

        /// <summary>
        /// Notes what the owner owes after a gap, and what it pays with each advance. Gaps of less than two ticks are the
        /// ordinary unevenness of frames and owe nothing.
        /// </summary>
        private void CountStall(double gap)
        {
            if (_behind < TickDeltaTime && gap < 2.0 * TickDeltaTime)
            {
                _behind = 0;
                _unhurried = 0;
                return;
            }

            double due = _behind + gap;
            if (gap > StallThresholdSeconds) due -= SkipLostTime(due);
            _behind = Math.Max(0.0, Math.Min(due, CatchUpSeconds) - TickDeltaTime);

            bool hurried = gap < 0.9 * TickDeltaTime || gap >= 2.0 * TickDeltaTime;
            _unhurried = hurried ? 0 : _unhurried + 1;
            if (_unhurried >= UnhurriedAdvances) _behind = 0;
        }

        /// <summary>
        /// Moves the host over the time it stood still and does not make up, so that clients, which kept counting, need
        /// not wait for it. Returns the seconds it left out.
        /// </summary>
        private double SkipLostTime(double due)
        {
            double missed = Math.Floor((due - Math.Max(CatchUpSeconds, TickDeltaTime)) / TickDeltaTime);
            if (missed < 1) return 0.0;
            Tick += (uint)missed;
            HostStalled?.Invoke((uint)missed);
            return missed * TickDeltaTime;
        }

        /// <summary>
        /// Feeds one round trip: when the ping left and when its answer arrived in local <see cref="Seconds"/>, and
        /// the host's <see cref="PreciseTick"/> in between.
        /// </summary>
        public void AddSample(double sentAt, double hostTick, double receivedAt)
        {
            if (!FollowsHost || !(receivedAt >= sentAt) || double.IsInfinity(sentAt) || !(hostTick >= 0) ||
                double.IsInfinity(hostTick)) return;

            double roundTrip = receivedAt - sentAt;
            double offset = hostTick + (roundTrip * 0.5 - receivedAt) / TickDeltaTime;
            double uncertainty = (roundTrip + _offsetRoundTrip) * 0.5 / TickDeltaTime + StaleToleranceTicks;
            if (_sampleCount > 0 && Math.Abs(offset - _offsetTicks) > uncertainty)
            {
                _sampleCount = 0;
                _nextSample = 0;
            }
            _roundTrips[_nextSample] = roundTrip;
            _offsets[_nextSample] = offset;
            _nextSample = (_nextSample + 1) % SampleWindow;
            if (_sampleCount < SampleWindow) _sampleCount++;

            int best = 0;
            for (int i = 1; i < _sampleCount; i++)
            {
                if (_roundTrips[i] < _roundTrips[best]) best = i;
            }
            _offsetTicks = _offsets[best];
            _offsetRoundTrip = _roundTrips[best];

            if (!_synchronized && _sampleCount >= RequiredSamples)
            {
                _synchronized = true;
                Tick = (uint)Math.Max(0.0, EstimatedHostTick);
            }
        }
    }
}
