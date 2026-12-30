using System;
using System.Diagnostics;

namespace PoliNorError
{
	/// <summary>
	/// A rate limiter that allows a fixed number of permits per fixed time window.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The first window starts when the limiter is created. When the active window expires, the next window starts
	/// at the first acquisition attempt after expiry, not at the previous window start plus the window length.
	/// Windows therefore do not stay aligned to a fixed grid or wall clock, and boundaries can drift over time
	/// when traffic is sparse around boundaries.
	/// </para>
	/// <para>
	/// If several window lengths elapse while the limiter is idle, they collapse into a single rotation and the new
	/// window starts at the timestamp of that first acquisition attempt. At most <c>permitLimit</c> permits are
	/// granted per window, and a window is never shorter than the configured window length.
	/// </para>
	/// <para>
	/// <see cref="RateLimitResult.RetryAfter"/> is computed from the active window's actual start, so it reports
	/// the real time remaining until that window ends (never more than the window length, and shorter when the
	/// window was re-anchored).
	/// </para>
	/// </remarks>
	public sealed class FixedWindowRateLimiter : RateLimiterBase
	{
		private readonly int _permitLimit;
		private readonly long _windowDurationTicks;
		private readonly Func<long> _timestampProvider;

		private long _windowStart;
		private int _permitCount;

		/// <summary>
		/// Initializes a new instance of the <see cref="FixedWindowRateLimiter"/> class.
		/// </summary>
		/// <param name="permitLimit">The maximum number of permits granted per window; must be greater than zero.</param>
		/// <param name="window">The length of the window; must be greater than zero. This is the minimum time between window starts, not a wall-clock alignment guarantee.</param>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="permitLimit"/> or <paramref name="window"/> is not positive.</exception>
		/// <remarks>The first window starts at construction.</remarks>
		public FixedWindowRateLimiter(int permitLimit, TimeSpan window)
			: this(permitLimit, window, null)
		{
		}

		/// <summary>
		/// Initializes a new instance of the <see cref="FixedWindowRateLimiter"/> class with a custom timestamp provider.
		/// </summary>
		/// <param name="permitLimit">The maximum number of permits granted per window; must be greater than zero.</param>
		/// <param name="window">The length of the window; must be greater than zero. This is the minimum time between window starts, not a wall-clock alignment guarantee.</param>
		/// <param name="timestampProvider">A function that returns the current timestamp in Stopwatch ticks, or null to use the default.</param>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="permitLimit"/> or <paramref name="window"/> is not positive.</exception>
		/// <remarks>The first window starts at construction, using the timestamp returned by <paramref name="timestampProvider"/> at that moment.</remarks>
		internal FixedWindowRateLimiter(int permitLimit, TimeSpan window, Func<long> timestampProvider)
		{
			if (permitLimit <= 0)
			{
				throw new ArgumentOutOfRangeException(nameof(permitLimit), permitLimit, $"{nameof(permitLimit)} must be greater than zero.");
			}
			if (window <= TimeSpan.Zero)
			{
				throw new ArgumentOutOfRangeException(nameof(window), window, $"{nameof(window)} must be greater than zero.");
			}

			_permitLimit = permitLimit;
			_windowDurationTicks = (long)(window.TotalSeconds * Stopwatch.Frequency);
			_timestampProvider = timestampProvider ?? Stopwatch.GetTimestamp;
			_windowStart = _timestampProvider();
		}

		/// <summary>
		/// Attempts to acquire one permit within the current window while holding the internal lock.
		/// </summary>
		/// <returns>
		/// A permitted <see cref="RateLimitResult"/> when a permit is available, otherwise a denied result whose
		/// <see cref="RateLimitResult.RetryAfter"/> is the time left until the window ends.
		/// </returns>
		protected override RateLimitResult TryAcquireCore()
		{
			var now = _timestampProvider();
			RotateWindowIfNeeded(now);

			if (_permitCount < _permitLimit)
			{
				_permitCount++;
				return RateLimitResult.Permitted;
			}

			return RateLimitResult.Denied(GetRetryAfter(now));
		}

		private void RotateWindowIfNeeded(long now)
		{
			var elapsed = now - _windowStart;
			
			// Handle backward time jumps: treat as if window just started
			if (elapsed < 0)
			{
				_windowStart = now;
				return;
			}
			
			if (elapsed >= _windowDurationTicks)
			{
				_windowStart = now;
				_permitCount = 0;
			}
		}

		private TimeSpan GetRetryAfter(long now)
		{
			var stopwatchTicksUntilWindowEnd = _windowStart + _windowDurationTicks - now;
			
			// Should not happen in normal operation, but be defensive
			if (stopwatchTicksUntilWindowEnd <= 0)
			{
				return TimeSpan.Zero;
			}
			
			// Convert Stopwatch ticks to TimeSpan ticks and use ceiling to avoid under-promising the wait time
			var timeSpanTicks = stopwatchTicksUntilWindowEnd * (double)TimeSpan.TicksPerSecond / Stopwatch.Frequency;
			return TimeSpan.FromTicks((long)Math.Ceiling(timeSpanTicks));
		}
	}
}
