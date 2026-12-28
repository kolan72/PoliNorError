using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace PoliNorError
{
	/// <summary>
	/// A circuit breaker that trips when the failure ratio within a sliding time window reaches a threshold,
	/// provided enough outcomes were recorded to judge, and — like
	/// <see cref="ConsecutiveFailureCircuitBreaker"/> — admits a single trial attempt after the break duration elapses.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Both successes and failures are recorded with their timestamp and pruned to the window on every entry
	/// and outcome report. The circuit trips when <c>total &gt;= minimumThroughput &amp;&amp; failures / total &gt;= failureRatio</c>.
	/// </para>
	/// <para>
	/// While open, <see cref="TryEnter"/> denies attempts and reports the remaining wait time as
	/// <see cref="CircuitBreakerResult.RetryAfter"/>. After the break duration elapses the next entry is
	/// permitted as the trial and the circuit reports <see cref="CircuitBreakerState.HalfOpen"/>; concurrent
	/// entries are denied until the trial completes. A trial success closes the circuit; a trial failure
	/// reopens it with a fresh break duration.
	/// </para>
	/// <para>
	/// <see cref="CircuitBreakerState.HalfOpen"/> is entered only from <see cref="CircuitBreakerState.Open"/>
	/// after the break duration elapses and is the single-trial state: all half-open entries are denied until
	/// a reported outcome, an abandonment (<see cref="ICircuitBreakerAbandonment.OnAbandoned"/>), or the trial
	/// timeout transitions it. The trial timeout is opt-in and disabled by default; because it can reap a trial
	/// that is still running, a late outcome of a reaped trial may be applied to a newer state.
	/// </para>
	/// </remarks>
	public sealed class SlidingWindowCircuitBreaker : CircuitBreakerBase, ICircuitBreakerAbandonment
	{
		private const int MinPeakCountForTrim = 64;

		private readonly object _sync = new object();

		private readonly long _windowDurationTicks;
		private readonly double _failureRatio;
		private readonly int _minimumThroughput;
		private readonly long _breakDurationTicks;
		private readonly long _trialTimeoutTicks;
		private readonly Func<long> _timestampProvider;
		private Queue<Outcome> _outcomes = new Queue<Outcome>();

		private int _failureCount;
		private int _peakCount;
		private CircuitBreakerState _state;
		private long _openUntil;
		private long _trialStartedAt;

		private readonly struct Outcome
		{
			public Outcome(long timestamp, bool isFailure)
			{
				Timestamp = timestamp;
				IsFailure = isFailure;
			}

			public long Timestamp { get; }
			public bool IsFailure { get; }
		}

		/// <summary>
		/// Initializes a new instance of the <see cref="SlidingWindowCircuitBreaker"/> class.
		/// </summary>
		/// <param name="windowDuration">The length of the sliding window; must be greater than zero.</param>
		/// <param name="failureRatio">The failure ratio at or above which the circuit trips; must be in (0, 1].</param>
		/// <param name="minimumThroughput">The minimum number of recorded outcomes required to trip the circuit; must be at least 1.</param>
		/// <param name="breakDuration">How long the circuit stays open after tripping; must not be negative.</param>
		/// <exception cref="ArgumentOutOfRangeException">One of the arguments is outside its valid range.</exception>
		public SlidingWindowCircuitBreaker(TimeSpan windowDuration, double failureRatio, int minimumThroughput, TimeSpan breakDuration)
			: this(windowDuration, failureRatio, minimumThroughput, breakDuration, null)
		{
		}

		/// <summary>
		/// Initializes a new instance of the <see cref="SlidingWindowCircuitBreaker"/> class with a trial timeout.
		/// </summary>
		/// <param name="windowDuration">The length of the sliding window; must be greater than zero.</param>
		/// <param name="failureRatio">The failure ratio at or above which the circuit trips; must be in (0, 1].</param>
		/// <param name="minimumThroughput">The minimum number of recorded outcomes required to trip the circuit; must be at least 1.</param>
		/// <param name="breakDuration">How long the circuit stays open after tripping; must not be negative.</param>
		/// <param name="trialTimeout">
		/// How long a half-open trial may run before it is reaped as a failure; must not be negative.
		/// <see cref="TimeSpan.Zero"/> (the default) disables the timeout.
		/// </param>
		/// <exception cref="ArgumentOutOfRangeException">One of the arguments is outside its valid range.</exception>
		public SlidingWindowCircuitBreaker(TimeSpan windowDuration, double failureRatio, int minimumThroughput, TimeSpan breakDuration, TimeSpan trialTimeout)
			: this(windowDuration, failureRatio, minimumThroughput, breakDuration, null, trialTimeout)
		{
		}

		/// <summary>
		/// Initializes a new instance of the <see cref="SlidingWindowCircuitBreaker"/> class with a custom timestamp provider.
		/// </summary>
		/// <param name="windowDuration">The length of the sliding window; must be greater than zero.</param>
		/// <param name="failureRatio">The failure ratio at or above which the circuit trips; must be in (0, 1].</param>
		/// <param name="minimumThroughput">The minimum number of recorded outcomes required to trip the circuit; must be at least 1.</param>
		/// <param name="breakDuration">How long the circuit stays open after tripping; must not be negative.</param>
		/// <param name="timestampProvider">A function that returns the current timestamp in Stopwatch ticks, or null to use the default.</param>
		/// <param name="trialTimeout">How long a half-open trial may run before it is reaped as a failure; must not be negative. Zero (the default) disables the timeout.</param>
		/// <exception cref="ArgumentOutOfRangeException">One of the arguments is outside its valid range.</exception>
		internal SlidingWindowCircuitBreaker(
			TimeSpan windowDuration,
			double failureRatio,
			int minimumThroughput,
			TimeSpan breakDuration,
			Func<long> timestampProvider,
			TimeSpan trialTimeout = default)
		{
			if (windowDuration <= TimeSpan.Zero)
			{
				throw new ArgumentOutOfRangeException(nameof(windowDuration), windowDuration, $"{nameof(windowDuration)} must be greater than zero.");
			}
			if (double.IsNaN(failureRatio) || failureRatio <= 0 || failureRatio > 1)
			{
				throw new ArgumentOutOfRangeException(nameof(failureRatio), failureRatio, $"{nameof(failureRatio)} must be a number greater than 0 and less than or equal to 1.");
			}
			if (minimumThroughput < 1)
			{
				throw new ArgumentOutOfRangeException(nameof(minimumThroughput), minimumThroughput, $"{nameof(minimumThroughput)} must be at least 1.");
			}
			if (breakDuration < TimeSpan.Zero)
			{
				throw new ArgumentOutOfRangeException(nameof(breakDuration), breakDuration, $"{nameof(breakDuration)} cannot be negative.");
			}
			if (trialTimeout < TimeSpan.Zero)
			{
				throw new ArgumentOutOfRangeException(nameof(trialTimeout), trialTimeout, $"{nameof(trialTimeout)} cannot be negative.");
			}

			_windowDurationTicks = CircuitBreakerTimestamps.ToStopwatchTicks(windowDuration);
			_failureRatio = failureRatio;
			_minimumThroughput = minimumThroughput;
			_breakDurationTicks = CircuitBreakerTimestamps.ToStopwatchTicks(breakDuration);
			_trialTimeoutTicks = CircuitBreakerTimestamps.ToStopwatchTicks(trialTimeout);
			_timestampProvider = timestampProvider ?? Stopwatch.GetTimestamp;
			_state = CircuitBreakerState.Closed;
		}

		/// <summary>
		/// Gets the current state of the breaker.
		/// </summary>
		public CircuitBreakerState State
		{
			get
			{
				lock (_sync)
				{
					return _state;
				}
			}
		}

		/// <summary>
		/// Synchronously attempts to enter the circuit.
		/// </summary>
		/// <param name="token">A cancellation token to cancel the entry attempt.</param>
		/// <returns>
		/// A permitted <see cref="CircuitBreakerResult"/> while the circuit is closed, or on the first entry after
		/// the break duration elapses (the trial); otherwise a denied result whose
		/// <see cref="CircuitBreakerResult.RetryAfter"/> is the time left until the circuit may be retried,
		/// <see langword="null"/> while a trial is already in flight with no trial timeout configured, or the
		/// time left until the trial timeout while a trial is in flight with a trial timeout configured.
		/// </returns>
		/// <exception cref="OperationCanceledException"><paramref name="token"/> has been canceled, including cancellation that happened while waiting for the internal lock.</exception>
		public override CircuitBreakerResult TryEnter(CancellationToken token = default)
		{
			token.ThrowIfCancellationRequested();

			lock (_sync)
			{
				// Canceled while waiting for the lock: bail out before a trial slot can be claimed.
				token.ThrowIfCancellationRequested();

				var now = _timestampProvider();
				PruneOutcomes(now);

				switch (_state)
				{
					case CircuitBreakerState.Closed:
						return CircuitBreakerResult.Permitted;

					case CircuitBreakerState.Open:
						if (now >= _openUntil)
						{
							_state = CircuitBreakerState.HalfOpen;
							_trialStartedAt = now;
							return CircuitBreakerResult.Permitted;
						}
						return CircuitBreakerResult.Denied(CircuitBreakerTimestamps.ToTimeSpan(_openUntil - now));

					case CircuitBreakerState.HalfOpen:
						if (_trialTimeoutTicks > 0 && now - _trialStartedAt >= _trialTimeoutTicks)
						{
							// The trial ran too long: reap it as a failed trial with a fresh break duration.
							OpenCircuit(now);
							return CircuitBreakerResult.Denied(
								CircuitBreakerTimestamps.ToTimeSpan(_openUntil - now));
						}
						// Remaining trial time as RetryAfter when a timeout is configured; null otherwise.
						// Computed as timeout - elapsed (not start + timeout - now) to avoid overflow.
						return _trialTimeoutTicks > 0
							? CircuitBreakerResult.Denied(
								CircuitBreakerTimestamps.ToTimeSpan(_trialTimeoutTicks - (now - _trialStartedAt)))
							: CircuitBreakerResult.Denied();

					default:
						throw new InvalidOperationException($"Unknown {nameof(CircuitBreakerState)}: {_state}.");
				}
			}
		}

		/// <summary>
		/// Reports that a permitted attempt completed successfully: records the success in the window and,
		/// when the attempt was the half-open trial, closes the circuit.
		/// </summary>
		public override void OnSuccess()
		{
			lock (_sync)
			{
				var now = _timestampProvider();

				if (_state == CircuitBreakerState.HalfOpen)
				{
					_state = CircuitBreakerState.Closed;
					RecordOutcome(now, false, false);
					return;
				}

				if (_state == CircuitBreakerState.Open)
				{
					return;
				}

				RecordOutcome(now, false, true);
			}
		}

		/// <summary>
		/// Reports that a permitted attempt failed: records the failure in the window, evaluates the trip
		/// condition and — for a failed half-open trial — reopens the circuit with a fresh break duration.
		/// </summary>
		public override void OnFailure()
		{
			lock (_sync)
			{
				var now = _timestampProvider();

				if (_state == CircuitBreakerState.HalfOpen)
				{
					RecordOutcome(now, true, false);
					OpenCircuit(now);
					return;
				}

				if (_state == CircuitBreakerState.Open)
				{
					return;
				}

				RecordOutcome(now, true, true);
			}
		}

		/// <summary>
		/// Reports that a permitted attempt ended without a success or failure verdict (canceled, excluded by
		/// the error filter, or thrown out of the policy processor): while half-open, releases the trial slot
		/// back to <see cref="CircuitBreakerState.Open"/> so the next entry starts a fresh trial immediately;
		/// all other states are unaffected.
		/// </summary>
		public void OnAbandoned()
		{
			lock (_sync)
			{
				if (_state != CircuitBreakerState.HalfOpen)
				{
					return;
				}
				// Slot released with no verdict: _openUntil is not extended because it already elapsed
				// before HalfOpen was entered and never changes while HalfOpen, so the next entry
				// (now >= _openUntil) starts a new trial right away.
				_state = CircuitBreakerState.Open;
			}
		}

		private void RecordOutcome(long now, bool isFailure, bool evaluateTripCondition)
		{
			PruneOutcomes(now);
			_outcomes.Enqueue(new Outcome(now, isFailure));
			if (isFailure)
			{
				_failureCount++;
			}
			_peakCount = Math.Max(_peakCount, _outcomes.Count);

			if (evaluateTripCondition && IsTripConditionMet())
			{
				OpenCircuit(now);
			}
		}

		private bool IsTripConditionMet()
		{
			if (_outcomes.Count < _minimumThroughput)
			{
				return false;
			}

			return _failureCount / (double)_outcomes.Count >= _failureRatio;
		}

		private void PruneOutcomes(long now)
		{
			if (_outcomes.Count == 0)
			{
				return;
			}

			var cutoff = now - _windowDurationTicks;
			while (_outcomes.Count > 0 && _outcomes.Peek().Timestamp <= cutoff)
			{
				var outcome = _outcomes.Dequeue();
				if (outcome.IsFailure)
				{
					_failureCount--;
				}
			}

			TrimOutcomesIfNeeded();
		}

		private void TrimOutcomesIfNeeded()
		{
			if (_peakCount < MinPeakCountForTrim || _outcomes.Count > _peakCount / 4)
			{
				return;
			}

			var trimmed = new Queue<Outcome>(_outcomes.Count);
			while (_outcomes.Count > 0)
			{
				trimmed.Enqueue(_outcomes.Dequeue());
			}
			_outcomes = trimmed;
			_peakCount = trimmed.Count;
		}

		private void OpenCircuit(long now)
		{
			_state = CircuitBreakerState.Open;
			_openUntil = now > long.MaxValue - _breakDurationTicks ? long.MaxValue : now + _breakDurationTicks;
		}
	}
}
