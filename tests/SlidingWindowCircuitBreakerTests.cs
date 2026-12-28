using NUnit.Framework;
using System;
using System.Diagnostics;
using System.Threading;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class SlidingWindowCircuitBreakerTests
	{
		private static SlidingWindowCircuitBreaker Breaker(
			TimeSpan windowDuration,
			double failureRatio,
			int minimumThroughput,
			TimeSpan breakDuration,
			FakeStopwatchClock clock,
			TimeSpan trialTimeout = default)
			=> new SlidingWindowCircuitBreaker(windowDuration, failureRatio, minimumThroughput, breakDuration, clock.Provider, trialTimeout);

		[Test]
		public void Should_BeClosed_And_Permitted_Initially()
		{
			var breaker = new SlidingWindowCircuitBreaker(TimeSpan.FromSeconds(10), 0.5, 4, TimeSpan.FromSeconds(1));

			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Closed));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);
		}

		[Test]
		public void Should_NotTrip_BelowMinimumThroughput()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(TimeSpan.FromSeconds(10), 1.0, 4, TimeSpan.FromSeconds(1), clock);

			breaker.OnFailure();
			breaker.OnFailure();
			breaker.OnFailure();

			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Closed));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);
		}

		[Test]
		public void Should_NotTrip_WhenFailureRatioIsBelowThreshold()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(TimeSpan.FromSeconds(10), 0.75, 4, TimeSpan.FromSeconds(1), clock);

			breaker.OnFailure();
			breaker.OnSuccess();
			breaker.OnSuccess();
			breaker.OnSuccess();

			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Closed));
		}

		[Test]
		public void Should_Trip_WhenRatioAndMinimumThroughputAreMet()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(TimeSpan.FromSeconds(10), 0.5, 4, TimeSpan.FromSeconds(1), clock);

			breaker.OnFailure();
			breaker.OnFailure();
			breaker.OnSuccess();

			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Closed));

			breaker.OnSuccess();

			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));
			Assert.That(breaker.TryEnter().RetryAfter, Is.EqualTo(TimeSpan.FromSeconds(1)));
		}

		[Test]
		public void Should_Trip_After_Enough_ConsecutiveFailures()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(TimeSpan.FromSeconds(10), 0.5, 4, TimeSpan.FromSeconds(1), clock);

			breaker.OnFailure();
			breaker.OnFailure();
			breaker.OnFailure();
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Closed));

			breaker.OnFailure();
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));
		}

		[Test]
		public void Should_Prune_Outcomes_OlderThan_Window()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(TimeSpan.FromSeconds(1), 1.0, 4, TimeSpan.FromSeconds(1), clock);

			breaker.OnFailure();
			breaker.OnFailure();
			breaker.OnFailure();

			clock.Advance(TimeSpan.FromSeconds(2));

			breaker.OnFailure();
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Closed));

			breaker.OnFailure();
			breaker.OnFailure();
			breaker.OnFailure();
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));
		}

		[Test]
		public void Should_Not_Count_Expired_Failures_Toward_Trip_Ratio()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(TimeSpan.FromSeconds(1), 1.0, 2, TimeSpan.FromSeconds(1), clock);

			breaker.OnFailure();

			clock.Advance(TimeSpan.FromSeconds(2));

			breaker.OnSuccess();
			breaker.OnFailure();

			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Closed));
		}

		[Test]
		public void Should_Not_Count_Expired_Successes_In_Trip_Denominator()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(TimeSpan.FromSeconds(1), 0.5, 1, TimeSpan.FromSeconds(1), clock);

			breaker.OnSuccess();
			breaker.OnSuccess();
			breaker.OnSuccess();

			clock.Advance(TimeSpan.FromSeconds(2));

			breaker.OnFailure();

			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));
		}

		[Test]
		public void Should_Prune_Outcome_At_Exact_Window_Boundary()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(TimeSpan.FromSeconds(1), 0.5, 2, TimeSpan.FromSeconds(1), clock);

			breaker.OnFailure();

			clock.Advance(TimeSpan.FromSeconds(1));

			breaker.OnSuccess();

			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Closed));
		}

		[Test]
		public void Should_Permit_Single_Trial_After_BreakDuration_Elapsed()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(TimeSpan.FromSeconds(10), 0.5, 1, TimeSpan.FromSeconds(1), clock);

			breaker.OnFailure();
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));

			clock.Advance(TimeSpan.FromMilliseconds(400));
			Assert.That(breaker.TryEnter().RetryAfter, Is.EqualTo(TimeSpan.FromMilliseconds(600)).Within(TimeSpan.FromMilliseconds(1)));

			clock.Advance(TimeSpan.FromMilliseconds(600));
			var trial = breaker.TryEnter();
			Assert.That(trial.IsPermitted, Is.True);
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.HalfOpen));

			var concurrent = breaker.TryEnter();
			Assert.That(concurrent.IsPermitted, Is.False);
			Assert.That(concurrent.RetryAfter, Is.Null);
		}

		[Test]
		public void Should_Close_After_Trial_Success()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(TimeSpan.FromSeconds(10), 0.5, 1, TimeSpan.FromSeconds(1), clock);

			breaker.OnFailure();
			clock.Advance(TimeSpan.FromSeconds(1));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.HalfOpen));

			breaker.OnSuccess();
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Closed));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);
		}

		[Test]
		public void Should_Reopen_With_Fresh_BreakDuration_After_Trial_Failure()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(TimeSpan.FromSeconds(10), 0.5, 1, TimeSpan.FromSeconds(1), clock);

			breaker.OnFailure();
			clock.Advance(TimeSpan.FromMilliseconds(700));
			Assert.That(breaker.TryEnter().IsPermitted, Is.False);

			clock.Advance(TimeSpan.FromMilliseconds(300));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);

			breaker.OnFailure();
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));
			Assert.That(breaker.TryEnter().RetryAfter, Is.EqualTo(TimeSpan.FromSeconds(1)));
		}

		[Test]
		public void Should_ThrowOperationCanceled_When_TokenIsCanceled()
		{
			var breaker = new SlidingWindowCircuitBreaker(TimeSpan.FromSeconds(10), 0.5, 4, TimeSpan.FromSeconds(1));

			using (var cts = new CancellationTokenSource())
			{
				cts.Cancel();
				Assert.Throws<OperationCanceledException>(() => breaker.TryEnter(cts.Token));
			}
		}

		[Test]
		public void Should_ThrowArgumentOutOfRange_When_WindowDurationIsNotPositive()
		{
			Assert.Throws<ArgumentOutOfRangeException>(
				() => new SlidingWindowCircuitBreaker(TimeSpan.Zero, 0.5, 4, TimeSpan.FromSeconds(1)));
			Assert.Throws<ArgumentOutOfRangeException>(
				() => new SlidingWindowCircuitBreaker(TimeSpan.FromMilliseconds(-1), 0.5, 4, TimeSpan.FromSeconds(1)));
		}

		[TestCase(0.0)]
		[TestCase(-0.5)]
		[TestCase(1.5)]
		[TestCase(double.NaN)]
		public void Should_ThrowArgumentOutOfRange_When_FailureRatioIsInvalid(double failureRatio)
		{
			Assert.Throws<ArgumentOutOfRangeException>(
				() => new SlidingWindowCircuitBreaker(TimeSpan.FromSeconds(10), failureRatio, 4, TimeSpan.FromSeconds(1)));
		}

		[TestCase(0)]
		[TestCase(-1)]
		public void Should_ThrowArgumentOutOfRange_When_MinimumThroughputIsLessThanOne(int minimumThroughput)
		{
			Assert.Throws<ArgumentOutOfRangeException>(
				() => new SlidingWindowCircuitBreaker(TimeSpan.FromSeconds(10), 0.5, minimumThroughput, TimeSpan.FromSeconds(1)));
		}

		[Test]
		public void Should_ThrowArgumentOutOfRange_When_BreakDurationIsNegative()
		{
			Assert.Throws<ArgumentOutOfRangeException>(
				() => new SlidingWindowCircuitBreaker(TimeSpan.FromSeconds(10), 0.5, 4, TimeSpan.FromMilliseconds(-1)));
		}

		[Test]
		public void Should_Accept_Boundary_FailureRatio_Of_One()
		{
			Assert.DoesNotThrow(() => new SlidingWindowCircuitBreaker(TimeSpan.FromSeconds(10), 1.0, 1, TimeSpan.FromSeconds(1)));
		}

		[Test]
		public void Should_Keep_Invariants_When_Mixed_Ops_Run_In_Parallel()
		{
			var breaker = new SlidingWindowCircuitBreaker(TimeSpan.FromMilliseconds(50), 0.5, 4, TimeSpan.FromMilliseconds(10));
			const int threadCount = 8;
			const int iterations = 2000;
			var errors = 0;

			using (var startSignal = new ManualResetEventSlim(false))
			{
				var threads = new Thread[threadCount];
				for (var i = 0; i < threadCount; i++)
				{
					var seed = i;
					threads[i] = new Thread(() =>
					{
						var random = new Random(seed);
						startSignal.Wait();
						for (var j = 0; j < iterations; j++)
						{
							try
							{
								if (random.Next(3) == 0)
								{
									breaker.TryEnter();
								}
								else if (random.Next(2) == 0)
								{
									breaker.OnSuccess();
								}
								else
								{
									breaker.OnFailure();
								}
							}
							catch (Exception)
							{
								Interlocked.Increment(ref errors);
							}
						}
					});
					threads[i].Start();
				}

				startSignal.Set();
				foreach (var thread in threads)
				{
					thread.Join();
				}
			}

			Assert.That(errors, Is.Zero);
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Closed)
				.Or.EqualTo(CircuitBreakerState.Open)
				.Or.EqualTo(CircuitBreakerState.HalfOpen));
		}

		[Test]
		public void Should_Release_Trial_And_Permitt_Fresh_Trial_When_OnAbandoned_Is_Reported()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(TimeSpan.FromSeconds(10), 1.0, 1, TimeSpan.FromSeconds(1), clock);

			breaker.OnFailure();
			clock.Advance(TimeSpan.FromSeconds(1));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.HalfOpen));

			breaker.OnAbandoned();

			// No verdict was reached and the break duration already elapsed: re-trial immediately.
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.HalfOpen));
		}

		[Test]
		public void Should_Leave_State_Unchanged_When_OnAbandoned_Is_Reported_Outside_HalfOpen()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(TimeSpan.FromSeconds(10), 1.0, 1, TimeSpan.FromSeconds(1), clock);

			breaker.OnAbandoned();
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Closed));

			breaker.OnFailure();
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));

			breaker.OnAbandoned();
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));
			Assert.That(breaker.TryEnter().IsPermitted, Is.False);
		}

		[Test]
		public void Should_Reap_Trial_After_TrialTimeout_Elapses()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(TimeSpan.FromSeconds(10), 1.0, 1, TimeSpan.FromSeconds(1), clock, TimeSpan.FromMilliseconds(500));

			breaker.OnFailure();
			clock.Advance(TimeSpan.FromSeconds(1));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.HalfOpen));

			// No outcome was reported before the trial timeout: the next entry reaps the trial.
			clock.Advance(TimeSpan.FromMilliseconds(500));
			var denied = breaker.TryEnter();
			Assert.That(denied.IsPermitted, Is.False);
			Assert.That(denied.RetryAfter, Is.EqualTo(TimeSpan.FromSeconds(1)));
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));

			clock.Advance(TimeSpan.FromSeconds(1));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);
		}

		[Test]
		public void Should_Report_Remaining_TrialTime_As_RetryAfter_While_TrialIsInProgress()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(TimeSpan.FromSeconds(10), 1.0, 1, TimeSpan.FromSeconds(1), clock, TimeSpan.FromMilliseconds(500));

			breaker.OnFailure();
			clock.Advance(TimeSpan.FromSeconds(1));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);

			clock.Advance(TimeSpan.FromMilliseconds(200));
			var denied = breaker.TryEnter();
			Assert.That(denied.IsPermitted, Is.False);
			Assert.That(denied.RetryAfter, Is.EqualTo(TimeSpan.FromMilliseconds(300)));
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.HalfOpen));
		}

		[Test]
		public void Should_Ignore_Late_Success_After_TrialWasReaped()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(TimeSpan.FromSeconds(10), 1.0, 1, TimeSpan.FromSeconds(1), clock, TimeSpan.FromMilliseconds(500));

			breaker.OnFailure();
			clock.Advance(TimeSpan.FromSeconds(1));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);

			clock.Advance(TimeSpan.FromMilliseconds(500));
			Assert.That(breaker.TryEnter().IsPermitted, Is.False);
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));

			breaker.OnSuccess();
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));
		}

		[Test]
		public void Should_Keep_Denying_Trial_Entry_When_TrialTimeout_Is_Disabled()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(TimeSpan.FromSeconds(10), 1.0, 1, TimeSpan.FromSeconds(1), clock);

			breaker.OnFailure();
			clock.Advance(TimeSpan.FromSeconds(1));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);

			clock.Advance(TimeSpan.FromHours(1));
			var denied = breaker.TryEnter();
			Assert.That(denied.IsPermitted, Is.False);
			Assert.That(denied.RetryAfter, Is.Null);
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.HalfOpen));
		}

		[Test]
		public void Should_ThrowArgumentOutOfRange_When_TrialTimeoutIsNegative()
		{
			Assert.Throws<ArgumentOutOfRangeException>(
				() => new SlidingWindowCircuitBreaker(TimeSpan.FromSeconds(10), 0.5, 4, TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(-1)));
		}

		[Test]
		[NonParallelizable] // lock-contention test: coordinates two threads on the breaker's internal lock
		public void Should_Surface_CanceledEntry_Without_Claiming_Trial_When_TokenCanceled_While_Waiting_For_Lock()
		{
			// Thread A holds the breaker's lock inside TryEnter (blocked in the timestamp provider) while
			// thread B waits on the same lock with a token that is canceled before A releases it.
			// A's provider snapshot predates the break-duration deadline, so A is denied and claims nothing;
			// B must surface the cancellation instead of claiming the trial slot.
			var earlyTicks = 0L;
			var lateTicks = TimeSpan.FromSeconds(2).Ticks * Stopwatch.Frequency / TimeSpan.TicksPerSecond;
			var calls = 0;

			using (var aInsideProvider = new ManualResetEventSlim(false))
			using (var releaseA = new ManualResetEventSlim(false))
			{
				Func<long> provider = () =>
				{
					var call = Interlocked.Increment(ref calls);
					if (call == 2)
					{
						// Thread A: hold the lock until released, then report a pre-deadline timestamp.
						aInsideProvider.Set();
						releaseA.Wait();
						return earlyTicks;
					}
					return call == 1 ? earlyTicks : lateTicks;
				};

				var breaker = new SlidingWindowCircuitBreaker(TimeSpan.FromSeconds(10), 1.0, 1, TimeSpan.FromSeconds(1), provider);
				breaker.OnFailure();
				Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));

				Exception threadAFailure = null;
				Exception threadBFailure = null;

				using (var cts = new CancellationTokenSource())
				{
					var threadA = new Thread(() =>
					{
						try
						{
							breaker.TryEnter();
						}
						catch (Exception ex)
						{
							threadAFailure = ex;
						}
					});
					threadA.Start();

					Thread threadB = null;
					try
					{
						Assert.That(aInsideProvider.Wait(TimeSpan.FromSeconds(10)), Is.True,
							"thread A never reached the timestamp provider");

						threadB = new Thread(() =>
						{
							try
							{
								breaker.TryEnter(cts.Token);
							}
							catch (Exception ex)
							{
								threadBFailure = ex;
							}
						});
						threadB.Start();

						// Generous wait so thread B reaches the lock before the token is canceled.
						Thread.Sleep(TimeSpan.FromSeconds(1));
						cts.Cancel();
					}
					finally
					{
						releaseA.Set();
					}

					Assert.That(threadA.Join(TimeSpan.FromSeconds(10)), Is.True, "thread A did not finish");
					Assert.That(threadB.Join(TimeSpan.FromSeconds(10)), Is.True, "thread B did not finish");
				}

				Assert.That(threadAFailure, Is.Null);
				Assert.That(threadBFailure, Is.InstanceOf<OperationCanceledException>());
				Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open),
					"the canceled entry must not claim the trial slot");

				// The break duration already elapsed, so a fresh entry starts the trial.
				Assert.That(breaker.TryEnter().IsPermitted, Is.True);
			}
		}
	}
}
