using NUnit.Framework;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class CircuitBreakerPolicyCompositionTests
	{
		[Test]
		public void Should_RetryOuter_FailFast_While_CircuitIsOpen_And_Burn_Attempts()
		{
			int attempts = 0;
			int delayFuncCalls = 0;
			Exception delayReceivedError = null;
			var breaker = new ConsecutiveFailureCircuitBreaker(1, TimeSpan.FromMilliseconds(200));
			breaker.OnFailure();

			var outerPolicy = new CircuitBreakerPolicy(breaker).Then(
				new RetryPolicy(3).WithWait((attempt, ex) =>
				{
					delayFuncCalls++;
					delayReceivedError = ex;
					return TimeSpan.FromMilliseconds(50);
				}));

			var result = outerPolicy.Handle(() => attempts++);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(attempts, Is.Zero);
			Assert.That(delayFuncCalls, Is.EqualTo(3));
			Assert.That(delayReceivedError, Is.TypeOf<CircuitBreakerOpenException>());
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));
		}

		[Test]
		public void Should_RetryOuter_Succeed_After_Circuit_HalfOpens_Via_Delay()
		{
			int attempts = 0;
			int delayFuncCalls = 0;
			Exception delayReceivedError = null;
			var breaker = new ConsecutiveFailureCircuitBreaker(1, TimeSpan.FromMilliseconds(50));
			breaker.OnFailure();

			var outerPolicy = new CircuitBreakerPolicy(breaker).Then(
				new RetryPolicy(5).WithWait((attempt, ex) =>
				{
					delayFuncCalls++;
					delayReceivedError = ex;
					return TimeSpan.FromMilliseconds(75);
				}));

			var result = outerPolicy.Handle(() => attempts++);

			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.IsSuccess, Is.True);
			Assert.That(attempts, Is.EqualTo(1));
			Assert.That(delayFuncCalls, Is.EqualTo(1));
			Assert.That(delayReceivedError, Is.TypeOf<CircuitBreakerOpenException>());
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Closed));
		}

		[Test]
		public void Should_Trip_ThresholdOfOne_On_AggregateFailure_When_BreakerIsOuterOfRetry()
		{
			int attempts = 0;
			var breaker = new ConsecutiveFailureCircuitBreaker(1, TimeSpan.FromMinutes(1));

			var outerPolicy = new RetryPolicy(2).WithWait(TimeSpan.Zero)
				.Then(new CircuitBreakerPolicy(breaker));

			var result = outerPolicy.Handle(() =>
			{
				attempts++;
				throw new InvalidOperationException("boom");
			});

			Assert.That(attempts, Is.EqualTo(3));
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));
		}

		[Test]
		public void Should_Record_Single_Success_When_RetryRecovers_BreakerIsOuterOfRetry()
		{
			int attempts = 0;
			var breaker = FakeCircuitBreaker.Permitted();

			var outerPolicy = new RetryPolicy(2).WithWait(TimeSpan.Zero)
				.Then(new CircuitBreakerPolicy(breaker));

			var result = outerPolicy.Handle(() =>
			{
				attempts++;
				if (attempts < 3)
				{
					throw new InvalidOperationException("boom");
				}
			});

			Assert.That(attempts, Is.EqualTo(3));
			Assert.That(result.IsFailed, Is.False);
			Assert.That(breaker.SuccessCount, Is.EqualTo(1));
			Assert.That(breaker.FailureCount, Is.Zero);
		}

		[Test]
		public void Should_GateOuter_NotExecuteInner_When_CircuitIsOpen()
		{
			var breaker = FakeCircuitBreaker.Denied(TimeSpan.FromSeconds(1));
			bool innerRan = false;

			var outerPolicy = new SimplePolicy().Then(new CircuitBreakerPolicy(breaker));

			var result = outerPolicy.Handle(() => innerRan = true);

			Assert.That(innerRan, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsCircuitBreakerOpen(), Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
			Assert.That(result.WrappedStatus, Is.EqualTo(WrappedPolicyStatus.None));
		}

		[Test]
		public void Should_GateOuterOverCollection_NotExecuteInner_When_CircuitIsOpen()
		{
			var breaker = FakeCircuitBreaker.Denied();
			bool innerRan = false;

			var collection = PolicyCollection.Create(new SimplePolicy());
			var outerPolicy = collection.Then(new CircuitBreakerPolicy(breaker));

			var result = outerPolicy.Handle(() => innerRan = true);

			Assert.That(innerRan, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsCircuitBreakerOpen(), Is.True);
		}

		[Test]
		public void Should_GateOuterOverCollection_ExecuteInner_When_Permitted()
		{
			var breaker = FakeCircuitBreaker.Permitted();
			bool innerRan = false;

			var collection = PolicyCollection.Create(new SimplePolicy());
			var outerPolicy = collection.Then(new CircuitBreakerPolicy(breaker));

			var result = outerPolicy.Handle(() => innerRan = true);

			Assert.That(innerRan, Is.True);
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.IsCircuitBreakerOpen(), Is.False);
		}

		[Test]
		public void Should_GateOuter_RecordWrappedPolicyResults_When_Permitted()
		{
			var breaker = FakeCircuitBreaker.Permitted();
			bool innerRan = false;

			var outerPolicy = new SimplePolicy().Then(new CircuitBreakerPolicy(breaker));

			var result = outerPolicy.Handle(() => innerRan = true);

			Assert.That(innerRan, Is.True);
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.NoError, Is.True);
			Assert.That(result.WrappedPolicyResults, Is.Not.Null);
			Assert.That(result.WrappedPolicyResults.Count(), Is.EqualTo(1));
			Assert.That(breaker.SuccessCount, Is.EqualTo(1));
		}

		[Test]
		public void Should_FallbackOuter_Serve_Fallback_When_CircuitIsOpen()
		{
			var breaker = FakeCircuitBreaker.Denied(TimeSpan.FromSeconds(5));
			bool innerRan = false;

			var outerPolicy = new CircuitBreakerPolicy(breaker)
				.Then(new FallbackPolicy().WithFallbackFunc(() => "fallback"));

			var result = outerPolicy.Handle(() =>
			{
				innerRan = true;
				return "value";
			});

			Assert.That(innerRan, Is.False);
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo("fallback"));
		}

		[Test]
		public async Task Should_RetryOuter_FailFast_While_CircuitIsOpen_Async()
		{
			int attempts = 0;
			int delayFuncCalls = 0;
			var breaker = new ConsecutiveFailureCircuitBreaker(1, TimeSpan.FromMilliseconds(200));
			breaker.OnFailure();

			var outerPolicy = new CircuitBreakerPolicy(breaker).Then(
				new RetryPolicy(2).WithWait((attempt, ex) =>
				{
					delayFuncCalls++;
					return TimeSpan.FromMilliseconds(50);
				}));

			async Task act(CancellationToken _)
			{
				attempts++;
				await Task.Yield();
			}

			var result = await outerPolicy.HandleAsync(act);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(attempts, Is.Zero);
			Assert.That(delayFuncCalls, Is.EqualTo(2));
		}

		[Test]
		public async Task Should_GateOuter_NotExecuteInner_Async_When_CircuitIsOpen()
		{
			var breaker = FakeCircuitBreaker.Denied();
			bool innerRan = false;

			var outerPolicy = new SimplePolicy().Then(new CircuitBreakerPolicy(breaker));

			async Task act(CancellationToken _)
			{
				innerRan = true;
				await Task.Yield();
			}

			var result = await outerPolicy.HandleAsync(act);

			Assert.That(innerRan, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsCircuitBreakerOpen(), Is.True);
		}

		[Test]
		public void Should_RetryOuter_Rerun_Delegate_When_CircuitHandled_Error()
		{
			int attempts = 0;
			var breaker = FakeCircuitBreaker.Permitted();
			var outerPolicy = new CircuitBreakerPolicy(breaker).Then(new RetryPolicy(2).WithWait(TimeSpan.Zero));

			var result = outerPolicy.Handle(() =>
			{
				attempts++;
				throw new InvalidOperationException("boom");
			});

			Assert.That(attempts, Is.EqualTo(3));
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(breaker.FailureCount, Is.EqualTo(3));
		}

		[Test]
		public void Should_Fail_GateOuter_When_Wrapped_Policy_Fails()
		{
			bool innerRan = false;
			var breaker = FakeCircuitBreaker.Permitted();
			var failingInner = new SimplePolicy().ExcludeError<InvalidOperationException>();
			var outerPolicy = failingInner.Then(new CircuitBreakerPolicy(breaker));

			var result = outerPolicy.Handle(() =>
			{
				innerRan = true;
				throw new InvalidOperationException("boom");
			});

			Assert.That(innerRan, Is.True);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsCircuitBreakerOpen(), Is.False);
			Assert.That(result.Errors.OfType<InvalidOperationException>().Any(), Is.True);
			Assert.That(result.WrappedPolicyResults, Is.Not.Null);
			Assert.That(result.WrappedPolicyResults.Count(), Is.EqualTo(1));
			Assert.That(result.WrappedPolicyResults.First().Result.IsFailed, Is.True);
			Assert.That(result.WrappedStatus, Is.EqualTo(WrappedPolicyStatus.Failed));
		}
	}
}
