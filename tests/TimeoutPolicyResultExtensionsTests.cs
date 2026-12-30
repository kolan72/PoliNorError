using NUnit.Framework;
using System;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class TimeoutPolicyResultExtensionsTests
	{
		private static PolicyResult GetTimeoutDeniedResult()
		{
			var clock = new FakeStopwatchClock();
			var policy = new TimeoutPolicy(BlockingWorkload.ShortTimeout, TimeSpan.FromSeconds(3), clock.Provider);
			using (var work = new BlockingWorkload())
			{
				policy.Handle(work.SyncAction);
			}
			return policy.Handle(() => { });
		}

		[Test]
		public void Should_Report_TimeoutOpen_And_RetryAfter_For_Gate_Denial()
		{
			var result = GetTimeoutDeniedResult();

			Assert.That(result.IsTimeoutOpen(), Is.True);
			Assert.That(result.IsExecutionDenied(), Is.True);
			Assert.That(result.GetTimeoutRetryAfter(), Is.EqualTo(TimeSpan.FromSeconds(3)));
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
			Assert.That(result.LastError, Is.TypeOf<TimeoutOpenException>());
		}

		[Test]
		public void Should_Not_Report_TimeoutOpen_For_Breach_Result()
		{
			var policy = new TimeoutPolicy(BlockingWorkload.ShortTimeout, TimeSpan.FromSeconds(3));
			PolicyResult result;
			using (var work = new BlockingWorkload())
			{
				result = policy.Handle(work.SyncAction);
			}

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsTimeoutOpen(), Is.False);
			Assert.That(result.GetTimeoutRetryAfter(), Is.Null);
		}

		[Test]
		public void Should_Not_Report_TimeoutOpen_For_Success()
		{
			var policy = new TimeoutPolicy(BlockingWorkload.LongTimeout, TimeSpan.FromSeconds(3));

			var result = policy.Handle(() => { });

			Assert.That(result.IsTimeoutOpen(), Is.False);
			Assert.That(result.GetTimeoutRetryAfter(), Is.Null);
		}

		[Test]
		public void Should_Not_Report_TimeoutOpen_For_RateLimit_Denial()
		{
			var policy = new RateLimitPolicy(new DelegateRateLimiter(() => RateLimitResult.Denied(TimeSpan.FromSeconds(1))));

			var result = policy.Handle(() => { });

			Assert.That(result.IsExecutionDenied(), Is.True);
			Assert.That(result.IsTimeoutOpen(), Is.False);
			Assert.That(result.GetTimeoutRetryAfter(), Is.Null);
		}

		[Test]
		public void Should_Not_Report_TimeoutOpen_For_CircuitBreaker_Denial()
		{
			var policy = new CircuitBreakerPolicy(FakeCircuitBreaker.Denied(TimeSpan.FromSeconds(1)));

			var result = policy.Handle(() => { });

			Assert.That(result.IsCircuitBreakerOpen(), Is.True);
			Assert.That(result.IsExecutionDenied(), Is.True);
			Assert.That(result.IsTimeoutOpen(), Is.False);
			Assert.That(result.GetTimeoutRetryAfter(), Is.Null);
		}

		[Test]
		public void Should_Be_Null_Safe()
		{
			PolicyResult result = null;

			Assert.That(result.IsTimeoutOpen(), Is.False);
			Assert.That(result.GetTimeoutRetryAfter(), Is.Null);
		}
	}
}
