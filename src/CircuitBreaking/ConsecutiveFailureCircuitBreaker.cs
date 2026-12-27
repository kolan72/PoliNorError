using System;
using System.Diagnostics;
using System.Threading;

namespace PoliNorError
{
	/// <summary>
	/// A circuit breaker that opens after a specified number of consecutive failures and, once the break
	/// duration elapses, admits a single trial attempt to decide whether the circuit closes again.
	/// </summary>
	/// <remarks>
	/// <para>
	/// While open, <see cref="TryEnter"/> denies attempts and reports the remaining wait time as
	/// <see cref="CircuitBreakerResult.RetryAfter"/>. After the break duration elapses the next entry is
	/// permitted as the trial and the circuit reports <see cref="CircuitBreakerState.HalfOpen"/>; concurrent
	/// entries are denied until the trial completes. A trial success closes the circuit and resets the
	/// failure count; a trial failure reopens it with a fresh break duration.
	/// </para>
	/// <para>
	/// <see cref="CircuitBreakerState.HalfOpen"/> is entered only from <see cref="CircuitBreakerState.Open"/>
	/// after the break duration elapses and is the single-trial state: all half-open entries are denied until
	/// a reported outcome, an abandonment (<see cref="ICircuitBreakerAbandonment.OnAbandoned"/>), or the trial
	/// timeout transitions it. The trial timeout is opt-in and disabled by default; because it can reap a trial
	/// that is still running, a late outcome of a reaped trial may be applied to a newer state.
	/// </para>
	/// </remarks>
	public sealed class ConsecutiveFailureCircuitBreaker : CircuitBreakerBase, ICircuitBreakerAbandonment
	{
		private readonly object _sync = new object();

		private readonly int _failureThreshold;
		private readonly long _breakDurationTicks;
		private readonly long _trialTimeoutTicks;
		private readonly Func<long> _timestampProvider;

		private CircuitBreakerState _state;
		private int _consecutiveFailures;
		private long _openUntil;
		private long _trialStartedAt;

		/// <summary>
		/// Initializes a new instance of the <see cref="ConsecutiveFailureCircuitBreaker"/> class.
		/// </summary>
		/// <param name="failureThreshold">The number of consecutive failures that trips the circuit; must be at least 1.</param>
		/// <param name="breakDuration">How long the circuit stays open after tripping; must not be negative.</param>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="failureThreshold"/> is less than 1 or <paramref name="breakDuration"/> is negative.</exception>
		public ConsecutiveFailureCircuitBreaker(int failureThreshold, TimeSpan breakDuration)
			: this(failureThreshold, breakDuration, null)
		{
		}

		/// <summary>
		/// Initializes a new instance of the <see cref="ConsecutiveFailureCircuitBreaker"/> class with a trial timeout.
		/// </summary>
		/// <param name="failureThreshold">The number of consecutive failures that trips the circuit; must be at least 1.</param>
		/// <param name="breakDuration">How long the circuit stays open after tripping; must not be negative.</param>
		/// <param name="trialTimeout">
		/// How long a half-open trial may run before it is reaped as a failure; must not be negative.
		/// <see cref="TimeSpan.Zero"/> (the default) disables the timeout.
		/// </param>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="failureThreshold"/> is less than 1, <paramref name="breakDuration"/> or <paramref name="trialTimeout"/> is negative.</exception>
		public ConsecutiveFailureCircuitBreaker(int failureThreshold, TimeSpan breakDuration, TimeSpan trialTimeout)
			: this(failureThreshold, breakDuration, null, trialTimeout)
		{
		}

		/// <summary>
		/// Initializes a new instance of the <see cref="ConsecutiveFailureCircuitBreaker"/> class with a custom timestamp provider.
		/// </summary>
		/// <param name="failureThreshold">The number of consecutive failures that trips the circuit; must be at least 1.</param>
		/// <param name="breakDuration">How long the circuit stays open after tripping; must not be negative.</param>
		/// <param name="timestampProvider">A function that returns the current timestamp in Stopwatch ticks, or null to use the default.</param>
		/// <param name="trialTimeout">How long a half-open trial may run before it is reaped as a failure; must not be negative. Zero (the default) disables the timeout.</param>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="failureThreshold"/> is less than 1, <paramref name="breakDuration"/> or <paramref name="trialTimeout"/> is negative.</exception>
		internal ConsecutiveFailureCircuitBreaker(int failureThreshold, TimeSpan breakDuration, Func<long> timestampProvider, TimeSpan trialTimeout = default)
		{
			if (failureThreshold < 1)
			{
				throw new ArgumentOutOfRangeException(nameof(failureThreshold), failureThreshold, $"{nameof(failureThreshold)} must be at least 1.");
			}
			if (breakDuration < TimeSpan.Zero)
			{
				throw new ArgumentOutOfRangeException(nameof(breakDuration), breakDuration, $"{nameof(breakDuration)} cannot be negative.");
			}
			if (trialTimeout < TimeSpan.Zero)
			{
				throw new ArgumentOutOfRangeException(nameof(trialTimeout), trialTimeout, $"{nameof(trialTimeout)} cannot be negative.");
			}

			_failureThreshold = failureThreshold;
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
		/// Reports that a permitted attempt completed successfully: resets the failure count and, when the
		/// attempt was the half-open trial, closes the circuit.
		/// </summary>
		public override void OnSuccess()
		{
			lock (_sync)
			{
				if (_state == CircuitBreakerState.Open)
				{
					return;
				}

				_consecutiveFailures = 0;

				if (_state == CircuitBreakerState.HalfOpen)
				{
					_state = CircuitBreakerState.Closed;
				}
			}
		}

		/// <summary>
		/// Reports that a permitted attempt failed: increments the consecutive failure count and trips the
		/// circuit when the threshold is reached; a failed half-open trial reopens the circuit with a fresh
		/// break duration.
		/// </summary>
		public override void OnFailure()
		{
			lock (_sync)
			{
				var now = _timestampProvider();

				if (_state == CircuitBreakerState.HalfOpen)
				{
					OpenCircuit(now);
					return;
				}

				if (_state == CircuitBreakerState.Open)
				{
					return;
				}

				_consecutiveFailures++;
				if (_consecutiveFailures >= _failureThreshold)
				{
					OpenCircuit(now);
				}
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

		private void OpenCircuit(long now)
		{
			_state = CircuitBreakerState.Open;
			_consecutiveFailures = 0;
			_openUntil = now > long.MaxValue - _breakDurationTicks ? long.MaxValue : now + _breakDurationTicks;
		}
	}
}
