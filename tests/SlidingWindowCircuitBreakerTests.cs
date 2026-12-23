using NUnit.Framework;
using System;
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
			FakeStopwatchClock clock)
			=> new SlidingWindowCircuitBreaker(windowDuration, failureRatio, minimumThroughput, breakDuration, clock.Provider);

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
	}
}
