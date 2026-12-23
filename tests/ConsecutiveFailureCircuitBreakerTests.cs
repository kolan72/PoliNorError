using NUnit.Framework;
using System;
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
			FakeStopwatchClock clock)
			=> new ConsecutiveFailureCircuitBreaker(failureThreshold, breakDuration, clock.Provider);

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
	}
}
