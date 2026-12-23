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
	/// </remarks>
	public sealed class SlidingWindowCircuitBreaker : CircuitBreakerBase
	{
		private readonly object _sync = new object();

		private readonly long _windowDurationTicks;
		private readonly double _failureRatio;
		private readonly int _minimumThroughput;
		private readonly long _breakDurationTicks;
		private readonly Func<long> _timestampProvider;
		private readonly HalfOpenTrialGate _trialGate = new HalfOpenTrialGate();
		private readonly List<Outcome> _outcomes = new List<Outcome>();

		private CircuitBreakerState _state;
		private long _openUntil;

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
		/// Initializes a new instance of the <see cref="SlidingWindowCircuitBreaker"/> class with a custom timestamp provider.
		/// </summary>
		/// <param name="windowDuration">The length of the sliding window; must be greater than zero.</param>
		/// <param name="failureRatio">The failure ratio at or above which the circuit trips; must be in (0, 1].</param>
		/// <param name="minimumThroughput">The minimum number of recorded outcomes required to trip the circuit; must be at least 1.</param>
		/// <param name="breakDuration">How long the circuit stays open after tripping; must not be negative.</param>
		/// <param name="timestampProvider">A function that returns the current timestamp in Stopwatch ticks, or null to use the default.</param>
		/// <exception cref="ArgumentOutOfRangeException">One of the arguments is outside its valid range.</exception>
		internal SlidingWindowCircuitBreaker(
			TimeSpan windowDuration,
			double failureRatio,
			int minimumThroughput,
			TimeSpan breakDuration,
			Func<long> timestampProvider)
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

			_windowDurationTicks = CircuitBreakerTimestamps.ToStopwatchTicks(windowDuration);
			_failureRatio = failureRatio;
			_minimumThroughput = minimumThroughput;
			_breakDurationTicks = CircuitBreakerTimestamps.ToStopwatchTicks(breakDuration);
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
		/// or <see langword="null"/> while a trial is already in flight.
		/// </returns>
		/// <exception cref="OperationCanceledException"><paramref name="token"/> has been canceled.</exception>
		public override CircuitBreakerResult TryEnter(CancellationToken token = default)
		{
			token.ThrowIfCancellationRequested();

			lock (_sync)
			{
				var now = _timestampProvider();
				PruneOutcomes(now);

				switch (_state)
				{
					case CircuitBreakerState.Closed:
						return CircuitBreakerResult.Permitted;

					case CircuitBreakerState.Open:
						if (now >= _openUntil)
						{
							if (_trialGate.TryStartTrial())
							{
								_state = CircuitBreakerState.HalfOpen;
								return CircuitBreakerResult.Permitted;
							}
							return CircuitBreakerResult.Denied();
						}
						return CircuitBreakerResult.Denied(CircuitBreakerTimestamps.ToTimeSpan(_openUntil - now));

					case CircuitBreakerState.HalfOpen:
						return CircuitBreakerResult.Denied();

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
					_trialGate.CompleteTrial();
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
					_trialGate.CompleteTrial();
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

		private void RecordOutcome(long now, bool isFailure, bool evaluateTripCondition)
		{
			PruneOutcomes(now);
			_outcomes.Add(new Outcome(now, isFailure));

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

			var failures = 0;
			for (var i = 0; i < _outcomes.Count; i++)
			{
				if (_outcomes[i].IsFailure)
				{
					failures++;
				}
			}

			return failures / (double)_outcomes.Count >= _failureRatio;
		}

		private void PruneOutcomes(long now)
		{
			if (_outcomes.Count == 0)
			{
				return;
			}

			var cutoff = now - _windowDurationTicks;
			var expired = 0;
			while (expired < _outcomes.Count && _outcomes[expired].Timestamp <= cutoff)
			{
				expired++;
			}

			if (expired > 0)
			{
				_outcomes.RemoveRange(0, expired);
			}
		}

		private void OpenCircuit(long now)
		{
			_state = CircuitBreakerState.Open;
			_openUntil = now > long.MaxValue - _breakDurationTicks ? long.MaxValue : now + _breakDurationTicks;
		}
	}
}
