using System;
using System.Diagnostics;

namespace PoliNorError
{
	/// <summary>
	/// A time-based gate that opens for a fixed cooldown after <see cref="Open(TimeSpan)"/> is called and
	/// denies entries until the cooldown elapses. Safe for concurrent use.
	/// </summary>
	/// <remarks>
	/// The gate is driven by an injectable Stopwatch-tick timestamp provider so tests can advance time
	/// deterministically; the default provider is <see cref="Stopwatch.GetTimestamp"/>.
	/// </remarks>
	internal sealed class TimeoutGate
	{
		private readonly object _sync = new object();

		private readonly Func<long> _timestampProvider;

		private long _openUntil;

		/// <summary>
		/// Initializes a new instance of the <see cref="TimeoutGate"/> class.
		/// </summary>
		/// <param name="timestampProvider">A function that returns the current timestamp in Stopwatch ticks, or <see langword="null"/> to use the default.</param>
		public TimeoutGate(Func<long> timestampProvider = null)
		{
			_timestampProvider = timestampProvider ?? Stopwatch.GetTimestamp;
		}

		/// <summary>
		/// Attempts to enter the gate.
		/// </summary>
		/// <param name="retryAfter">When entry is denied, the time left until the gate permits an attempt again; <see langword="null"/> when entry is permitted or the wait time is unknown.</param>
		/// <returns><see langword="true"/> when the gate is closed and entry is permitted; <see langword="false"/> while the gate is open.</returns>
		public bool TryEnter(out TimeSpan? retryAfter)
		{
			lock (_sync)
			{
				var now = _timestampProvider();
				if (now < _openUntil)
				{
					retryAfter = CircuitBreakerTimestamps.ToTimeSpan(_openUntil - now);
					return false;
				}
				retryAfter = null;
				return true;
			}
		}

		/// <summary>
		/// Opens the gate for the given cooldown, extending an already-open gate so concurrent breaches do not close it early.
		/// </summary>
		/// <param name="openDuration">How long the gate stays open; must be greater than <see cref="TimeSpan.Zero"/>.</param>
		public void Open(TimeSpan openDuration)
		{
			var openUntil = _timestampProvider() + CircuitBreakerTimestamps.ToStopwatchTicks(openDuration);
			lock (_sync)
			{
				if (openUntil > _openUntil)
				{
					_openUntil = openUntil;
				}
			}
		}
	}
}
