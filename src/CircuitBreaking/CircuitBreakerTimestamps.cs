using System;
using System.Diagnostics;

namespace PoliNorError
{
	/// <summary>
	/// Converts between <see cref="Stopwatch"/> timestamps and <see cref="TimeSpan"/> durations for circuit breakers.
	/// </summary>
	internal static class CircuitBreakerTimestamps
	{
		/// <summary>
		/// Converts a duration to Stopwatch ticks, saturating at <see cref="long.MaxValue"/> instead of overflowing.
		/// </summary>
		internal static long ToStopwatchTicks(TimeSpan duration)
		{
			var ticks = duration.TotalSeconds * Stopwatch.Frequency;
			if (ticks >= long.MaxValue)
			{
				return long.MaxValue;
			}
			return (long)ticks;
		}

		/// <summary>
		/// Converts a Stopwatch-tick duration to a <see cref="TimeSpan"/>, guarding against unrepresentable values.
		/// </summary>
		internal static TimeSpan ToTimeSpan(long stopwatchTicks)
		{
			// A very long duration can produce an infinite or unrepresentable delay.
			// Check before converting to long so an unchecked conversion cannot create a bogus delay.
			if (stopwatchTicks <= 0)
			{
				return TimeSpan.Zero;
			}

			var ticks = stopwatchTicks * (double)TimeSpan.TicksPerSecond / Stopwatch.Frequency;
			if (double.IsNaN(ticks) || double.IsInfinity(ticks) || ticks >= TimeSpan.MaxValue.Ticks)
			{
				return TimeSpan.MaxValue;
			}

			// Ceiling to avoid under-promising the wait time.
			return TimeSpan.FromTicks((long)Math.Ceiling(ticks));
		}
	}
}
