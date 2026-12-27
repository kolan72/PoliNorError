using System;
using System.Collections.Generic;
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
		private readonly Action _onSuccess;
		private readonly Action _onFailure;
		private readonly Action _onAbandoned;

		public FakeCircuitBreaker(
			Func<CancellationToken, CircuitBreakerResult> tryEnter = null,
			Func<CancellationToken, Task<CircuitBreakerResult>> tryEnterAsync = null,
			Action onSuccess = null,
			Action onFailure = null,
			Action onAbandoned = null)
		{
			_tryEnter = tryEnter;
			_tryEnterAsync = tryEnterAsync;
			_onSuccess = onSuccess;
			_onFailure = onFailure;
			_onAbandoned = onAbandoned;
		}

		public FakeCircuitBreaker(
			Func<CircuitBreakerResult> tryEnter,
			Action onSuccess = null,
			Action onFailure = null,
			Action onAbandoned = null)
			: this(
				tryEnter != null ? (Func<CancellationToken, CircuitBreakerResult>)(_ => tryEnter()) : null,
				null,
				onSuccess,
				onFailure,
				onAbandoned)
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

		public void OnSuccess()
		{
			SuccessCount++;
			_onSuccess?.Invoke();
		}

		public void OnFailure()
		{
			FailureCount++;
			_onFailure?.Invoke();
		}

		public void OnAbandoned()
		{
			AbandonedCount++;
			_onAbandoned?.Invoke();
		}
	}

	/// <summary>
	/// An <see cref="IBulkErrorProcessor"/> whose processing method always throws, used to simulate a processor fault.
	/// </summary>
	internal sealed class ThrowingBulkErrorProcessor : IBulkErrorProcessor
	{
		private readonly Exception _exception;

		public ThrowingBulkErrorProcessor(Exception exception)
		{
			_exception = exception;
		}

		public void AddProcessor(IErrorProcessor errorProcessor)
		{
		}

		public BulkErrorProcessor.BulkProcessResult Process(Exception handlingError, ProcessingErrorContext errorContext = null, CancellationToken token = default)
			=> throw _exception;

		public Task<BulkErrorProcessor.BulkProcessResult> ProcessAsync(Exception handlingError, ProcessingErrorContext errorContext = null, bool configAwait = false, CancellationToken token = default)
			=> throw _exception;

		public IEnumerator<IErrorProcessor> GetEnumerator()
			=> new List<IErrorProcessor>().GetEnumerator();

		System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()
			=> GetEnumerator();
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
