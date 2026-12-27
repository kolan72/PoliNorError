using NUnit.Framework;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class ConsecutiveFailureCircuitBreakerTests
	{
		private static ConsecutiveFailureCircuitBreaker Breaker(
			int failureThreshold,
			TimeSpan breakDuration,
			FakeStopwatchClock clock,
			TimeSpan trialTimeout = default)
			=> new ConsecutiveFailureCircuitBreaker(failureThreshold, breakDuration, clock.Provider, trialTimeout);

		[Test]
		public void Should_BeClosed_And_Permitted_Initially()
		{
			var breaker = new ConsecutiveFailureCircuitBreaker(3, TimeSpan.FromSeconds(1));

			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Closed));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);
		}

		[Test]
		public void Should_Open_After_Threshold_ConsecutiveFailures()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(3, TimeSpan.FromSeconds(1), clock);

			breaker.OnFailure();
			breaker.OnFailure();
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Closed));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);

			breaker.OnFailure();
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));

			var denied = breaker.TryEnter();
			Assert.That(denied.IsPermitted, Is.False);
			Assert.That(denied.RetryAfter, Is.EqualTo(TimeSpan.FromSeconds(1)));
		}

		[Test]
		public void Should_Report_RetryAfter_Counting_Down()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(1, TimeSpan.FromSeconds(1), clock);

			breaker.OnFailure();

			Assert.That(breaker.TryEnter().RetryAfter, Is.EqualTo(TimeSpan.FromSeconds(1)));

			clock.Advance(TimeSpan.FromMilliseconds(400));
			Assert.That(breaker.TryEnter().RetryAfter, Is.EqualTo(TimeSpan.FromMilliseconds(600)).Within(TimeSpan.FromMilliseconds(1)));

			clock.Advance(TimeSpan.FromMilliseconds(600));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);
		}

		[Test]
		public void Should_Permit_Single_Trial_After_BreakDuration_Elapsed()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(1, TimeSpan.FromSeconds(1), clock);

			breaker.OnFailure();
			clock.Advance(TimeSpan.FromSeconds(1));
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));

			var trial = breaker.TryEnter();
			Assert.That(trial.IsPermitted, Is.True);
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.HalfOpen));

			var concurrent = breaker.TryEnter();
			Assert.That(concurrent.IsPermitted, Is.False);
			Assert.That(concurrent.RetryAfter, Is.Null);
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.HalfOpen));
		}

		[Test]
		public void Should_Close_And_Reset_Count_After_Trial_Success()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(3, TimeSpan.FromSeconds(1), clock);

			breaker.OnFailure();
			breaker.OnFailure();
			breaker.OnFailure();
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));

			clock.Advance(TimeSpan.FromSeconds(1));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.HalfOpen));

			breaker.OnSuccess();
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Closed));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);

			breaker.OnFailure();
			breaker.OnFailure();
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Closed));
		}

		[Test]
		public void Should_Reopen_With_Fresh_BreakDuration_After_Trial_Failure()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(1, TimeSpan.FromSeconds(1), clock);

			breaker.OnFailure();
			clock.Advance(TimeSpan.FromSeconds(1));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);

			breaker.OnFailure();
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));
			Assert.That(breaker.TryEnter().RetryAfter, Is.EqualTo(TimeSpan.FromSeconds(1)));
		}

		[Test]
		public void Should_Reset_FailureCount_On_Success()
		{
			var clock = new FakeStopwatchClock();
			var breaker = Breaker(3, TimeSpan.FromSeconds(1), clock);

			breaker.OnFailure();
			breaker.OnFailure();
			breaker.OnSuccess();
			breaker.OnFailure();
			breaker.OnFailure();

			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Closed));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);
		}

		[Test]
		public void Should_ThrowOperationCanceled_When_TokenIsCanceled()
		{
			var breaker = new ConsecutiveFailureCircuitBreaker(1, TimeSpan.FromSeconds(1));

			using (var cts = new CancellationTokenSource())
			{
				cts.Cancel();
				Assert.Throws<OperationCanceledException>(() => breaker.TryEnter(cts.Token));
			}
		}

		[Test]
		public async Task Should_Use_Synchronous_Entry_Via_TryEnterAsync()
		{
			var breaker = new ConsecutiveFailureCircuitBreaker(1, TimeSpan.FromSeconds(1));

			var result = await breaker.TryEnterAsync();

			Assert.That(result.IsPermitted, Is.True);
		}

		[TestCase(0)]
		[TestCase(-1)]
		public void Should_ThrowArgumentOutOfRange_When_FailureThresholdIsLessThanOne(int failureThreshold)
		{
			Assert.Throws<ArgumentOutOfRangeException>(
				() => new ConsecutiveFailureCircuitBreaker(failureThreshold, TimeSpan.FromSeconds(1)));
		}

		[Test]
		public void Should_ThrowArgumentOutOfRange_When_BreakDurationIsNegative()
		{
			Assert.Throws<ArgumentOutOfRangeException>(
				() => new ConsecutiveFailureCircuitBreaker(1, TimeSpan.FromMilliseconds(-1)));
		}

		[Test]
		public void Should_Allow_Zero_BreakDuration()
		{
			var breaker = new ConsecutiveFailureCircuitBreaker(1, TimeSpan.Zero);

			Assert.DoesNotThrow(() => new ConsecutiveFailureCircuitBreaker(1, TimeSpan.Zero));
			breaker.OnFailure();
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));
		}

		[Test]
		public void Should_Keep_Invariants_When_Mixed_Ops_Run_In_Parallel()
		{
			var breaker = new ConsecutiveFailureCircuitBreaker(5, TimeSpan.FromMilliseconds(10));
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
			var breaker = Breaker(1, TimeSpan.FromSeconds(1), clock);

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
			var breaker = Breaker(1, TimeSpan.FromSeconds(1), clock);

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
			var breaker = Breaker(1, TimeSpan.FromSeconds(1), clock, TimeSpan.FromMilliseconds(500));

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
			var breaker = Breaker(1, TimeSpan.FromSeconds(1), clock, TimeSpan.FromMilliseconds(500));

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
			var breaker = Breaker(1, TimeSpan.FromSeconds(1), clock, TimeSpan.FromMilliseconds(500));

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
			var breaker = Breaker(1, TimeSpan.FromSeconds(1), clock);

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
				() => new ConsecutiveFailureCircuitBreaker(1, TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(-1)));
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

				var breaker = new ConsecutiveFailureCircuitBreaker(1, TimeSpan.FromSeconds(1), provider);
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
