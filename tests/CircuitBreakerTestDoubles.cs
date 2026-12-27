using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	/// <summary>
	/// A configurable <see cref="ICircuitBreaker"/> test double that counts entries and recorded outcomes,
	/// including abandonment reports for outcomes that carry no verdict.
	/// </summary>
	internal sealed class FakeCircuitBreaker : ICircuitBreaker, ICircuitBreakerAbandonment
	{
		private readonly Func<CancellationToken, CircuitBreakerResult> _tryEnter;
		private readonly Func<CancellationToken, Task<CircuitBreakerResult>> _tryEnterAsync;

		public FakeCircuitBreaker(
			Func<CancellationToken, CircuitBreakerResult> tryEnter = null,
			Func<CancellationToken, Task<CircuitBreakerResult>> tryEnterAsync = null)
		{
			_tryEnter = tryEnter;
			_tryEnterAsync = tryEnterAsync;
		}

		public FakeCircuitBreaker(Func<CircuitBreakerResult> tryEnter)
			: this(tryEnter != null ? (Func<CancellationToken, CircuitBreakerResult>)(_ => tryEnter()) : null)
		{
		}

		public int EnterCount { get; private set; }
		public int SuccessCount { get; private set; }
		public int FailureCount { get; private set; }
		public int AbandonedCount { get; private set; }

		public static FakeCircuitBreaker Permitted()
			=> new FakeCircuitBreaker(() => CircuitBreakerResult.Permitted);

		public static FakeCircuitBreaker Denied(TimeSpan? retryAfter = null)
			=> new FakeCircuitBreaker(() => CircuitBreakerResult.Denied(retryAfter));

		public CircuitBreakerResult TryEnter(CancellationToken token = default)
		{
			token.ThrowIfCancellationRequested();
			EnterCount++;
			return _tryEnter != null ? _tryEnter(token) : CircuitBreakerResult.Permitted;
		}

		public Task<CircuitBreakerResult> TryEnterAsync(CancellationToken token = default)
		{
			token.ThrowIfCancellationRequested();
			EnterCount++;
			if (_tryEnterAsync != null)
			{
				return _tryEnterAsync(token);
			}
			return Task.FromResult(_tryEnter != null ? _tryEnter(token) : CircuitBreakerResult.Permitted);
		}

		public void OnSuccess() => SuccessCount++;

		public void OnFailure() => FailureCount++;

		public void OnAbandoned() => AbandonedCount++;
	}

	/// <summary>
	/// A manually advanced Stopwatch-timestamp source for circuit breaker tests.
	/// </summary>
	internal sealed class FakeStopwatchClock
	{
		private long _now;

		public Func<long> Provider => () => _now;

		public void Advance(TimeSpan by) => _now += by.Ticks * Stopwatch.Frequency / TimeSpan.TicksPerSecond;

		/// <summary>
		/// Converts Stopwatch ticks to a TimeSpan with the same rounding the breakers use.
		/// </summary>
		public static TimeSpan ToTimeSpan(long stopwatchTicks)
			=> TimeSpan.FromTicks((long)Math.Ceiling(stopwatchTicks * (double)TimeSpan.TicksPerSecond / Stopwatch.Frequency));
	}
}
