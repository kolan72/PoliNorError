using NUnit.Framework;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class RateLimitPolicyWrapExtensionsTests
	{
		private static DelegateRateLimiter PermittedLimiter(Action onAcquire = null)
			=> new DelegateRateLimiter(() =>
			{
				onAcquire?.Invoke();
				return RateLimitResult.Permitted;
			});

		[Test]
		public void Should_Execute_WrappedPolicy_And_RecordWrappedPolicyResult_When_Permitted()
		{
			int acquired = 0;
			bool ran = false;
			var wrapped = new SimplePolicy().WrapWithRateLimit(PermittedLimiter(() => acquired++));

			var result = wrapped.Handle(() => ran = true);

			Assert.That(wrapped, Is.InstanceOf<RateLimitPolicy>());
			Assert.That(ran, Is.True);
			Assert.That(acquired, Is.EqualTo(1));
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.NoError, Is.True);
			Assert.That(result.WrappedPolicyResults, Is.Not.Null);
			Assert.That(result.WrappedPolicyResults.Count(), Is.EqualTo(1));
		}

		[Test]
		public void Should_NotExecute_WrappedDelegate_And_ReturnExecutionDenied_When_Denied()
		{
			var retryAfter = TimeSpan.FromMilliseconds(250);
			var limiter = new DelegateRateLimiter(() => RateLimitResult.Denied(retryAfter));
			bool ran = false;

			var result = new SimplePolicy().WrapWithRateLimit(limiter).Handle(() => ran = true);

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsExecutionDenied(), Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
			Assert.That(result.GetRetryAfter(), Is.EqualTo(retryAfter));
			Assert.That(result.LastError, Is.TypeOf<RateLimitException>());
			Assert.That(((RateLimitException)result.LastError).RetryAfter, Is.EqualTo(retryAfter));
		}

		[Test]
		public void Should_ThrowArgumentNullException_WithPolicyParameterName_When_IPolicyBasePolicyIsNull()
		{
			var ex = Assert.Throws<ArgumentNullException>(
				() => ((IPolicyBase)null).WrapWithRateLimit(PermittedLimiter()));

			Assert.That(ex.ParamName, Is.EqualTo("policy"));
		}

		[Test]
		public void Should_ThrowArgumentNullException_WithLimiterParameterName_When_LimiterIsNull_ForIPolicyBase()
		{
			var ex = Assert.Throws<ArgumentNullException>(
				() => new SimplePolicy().WrapWithRateLimit((IRateLimiter)null));

			Assert.That(ex.ParamName, Is.EqualTo("limiter"));
		}

		[Test]
		public void Should_ThrowArgumentNullException_WithPolicyCollectionParameterName_When_PolicyCollectionIsNull()
		{
			var ex = Assert.Throws<ArgumentNullException>(
				() => ((PolicyCollection)null).WrapWithRateLimit(PermittedLimiter()));

			Assert.That(ex.ParamName, Is.EqualTo("policyCollection"));
		}

		[Test]
		public void Should_ThrowArgumentNullException_WithLimiterParameterName_When_LimiterIsNull_ForPolicyCollection()
		{
			var ex = Assert.Throws<ArgumentNullException>(
				() => PolicyCollection.Create().WrapWithRateLimit((IRateLimiter)null));

			Assert.That(ex.ParamName, Is.EqualTo("limiter"));
		}

		[Test]
		public void Should_AcquireOnePermit_ForWholeRetrySequence_When_Permitted()
		{
			int acquired = 0;
			int attempts = 0;
			var wrapped = new RetryPolicy(3).WithWait(TimeSpan.Zero)
				.WrapWithRateLimit(PermittedLimiter(() => acquired++));

			var result = wrapped.Handle(() =>
			{
				attempts++;
				if (attempts < 3)
				{
					throw new InvalidOperationException("boom");
				}
			});

			Assert.That(result.IsFailed, Is.False);
			Assert.That(attempts, Is.EqualTo(3));
			Assert.That(acquired, Is.EqualTo(1));
		}

		[Test]
		public void Should_NotRetry_And_AcquireOnePermit_When_RetryPolicyWrappedAndDenied()
		{
			int acquired = 0;
			int attempts = 0;
			var limiter = new DelegateRateLimiter(() =>
			{
				acquired++;
				return RateLimitResult.Denied();
			});
			var wrapped = new RetryPolicy(3).WithWait(TimeSpan.Zero).WrapWithRateLimit(limiter);

			var result = wrapped.Handle(() => attempts++);

			Assert.That(attempts, Is.Zero);
			Assert.That(acquired, Is.EqualTo(1));
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsExecutionDenied(), Is.True);
		}

		[Test]
		public void Should_GateWholeCollection_Once_When_Permitted()
		{
			int acquired = 0;
			var collection = PolicyCollection.Create(
				new RetryPolicy(1).WithWait(TimeSpan.Zero),
				new RetryPolicy(1).WithWait(TimeSpan.Zero));
			var wrapped = collection.WrapWithRateLimit(PermittedLimiter(() => acquired++));

			var result = wrapped.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(acquired, Is.EqualTo(1));
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.WrappedPolicyResults, Is.Not.Null);
			Assert.That(result.WrappedPolicyResults.Count(), Is.EqualTo(2));
		}

		[Test]
		public void Should_GateWholeCollection_Once_And_NotExecute_When_Denied()
		{
			int acquired = 0;
			bool ran = false;
			var limiter = new DelegateRateLimiter(() =>
			{
				acquired++;
				return RateLimitResult.Denied();
			});
			var collection = PolicyCollection.Create(new SimplePolicy(), new SimplePolicy());

			var result = collection.WrapWithRateLimit(limiter).Handle(() => ran = true);

			Assert.That(ran, Is.False);
			Assert.That(acquired, Is.EqualTo(1));
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsExecutionDenied(), Is.True);
		}

		[TestCase(true)]
		[TestCase(false)]
		public void Should_UseCollectionAwareSemantics_For_PolicyCollectionAndIPolicyBaseReferences(bool useIPolicyBaseReference)
		{
			var collection = PolicyCollection.Create(
				new RetryPolicy(1).WithWait(TimeSpan.Zero),
				new RetryPolicy(1).WithWait(TimeSpan.Zero));
			var limiter = PermittedLimiter();

			RateLimitPolicy wrapped = useIPolicyBaseReference
				? ((IPolicyBase)collection).WrapWithRateLimit(limiter)
				: collection.WrapWithRateLimit(limiter);

			var result = wrapped.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.WrappedPolicyResults, Is.Not.Null);
			Assert.That(result.WrappedPolicyResults.Count(), Is.EqualTo(2));
		}

		[Test]
		public void Should_Honor_ThrowOnWrappedCollectionFailed_CollectionError()
		{
			var collection = PolicyCollection.Create(
				new RetryPolicy(1).WithWait(TimeSpan.Zero),
				new RetryPolicy(1).WithWait(TimeSpan.Zero));
			var wrapped = collection.WrapWithRateLimit(
				PermittedLimiter(),
				ThrowOnWrappedCollectionFailed.CollectionError);

			var result = wrapped.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.Errors.OfType<PolicyDelegateCollectionException>().Any(), Is.True);
			Assert.That(((PolicyDelegateCollectionException)result.Errors.First()).InnerExceptions.Count(), Is.EqualTo(4));
		}

		[Test]
		public void Should_SurfaceLastError_ByDefault_For_CollectionWrap()
		{
			var collection = PolicyCollection.Create(
				new RetryPolicy(1).WithWait(TimeSpan.Zero),
				new RetryPolicy(1).WithWait(TimeSpan.Zero));

			var result = collection.WrapWithRateLimit(PermittedLimiter())
				.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.Errors.OfType<PolicyDelegateCollectionException>().Any(), Is.False);
			Assert.That(result.Errors.OfType<InvalidOperationException>().Any(), Is.True);
		}

		[Test]
		public void Should_BeAccepted_As_RateLimitPolicy_By_PipelineFuncBuilder_And_ToPipelineFunc()
		{
			string func(int i) => i.ToString();
			var wrapped = new SimplePolicy().WrapWithRateLimit(PermittedLimiter());

			var pipeline = PipelineFuncBuilder.StartWith((Func<int, string>)func, wrapped).Build();
			var pipelineResult = pipeline(5, CancellationToken.None);

			Assert.That(pipelineResult.IsFailed, Is.False);
			Assert.That(pipelineResult.Result, Is.EqualTo("5"));

			var toPipelineFunc = ((Func<int, string>)func).ToPipelineFunc(wrapped);
			var directResult = toPipelineFunc(7, CancellationToken.None);

			Assert.That(directResult.IsFailed, Is.False);
			Assert.That(directResult.Result, Is.EqualTo("7"));
		}

		[Test]
		public async Task Should_BeAccepted_As_RateLimitPolicy_By_AsyncPipelineFuncBuilder_And_ToPipelineFuncAsync()
		{
			Func<int, CancellationToken, Task<string>> func = (i, _) => Task.FromResult(i.ToString());
			int acquired = 0;
			var wrapped = new SimplePolicy().WrapWithRateLimit(PermittedLimiter(() => acquired++));

			var pipeline = AsyncPipelineFuncBuilder.StartWith(func, wrapped).Build();
			var pipelineResult = await pipeline(5, CancellationToken.None);

			Assert.That(pipelineResult.IsFailed, Is.False);
			Assert.That(pipelineResult.Result, Is.EqualTo("5"));
			Assert.That(acquired, Is.EqualTo(1));

			var toPipelineFunc = func.ToPipelineFuncAsync(wrapped);
			var directResult = await toPipelineFunc(7, CancellationToken.None);

			Assert.That(directResult.IsFailed, Is.False);
			Assert.That(directResult.Result, Is.EqualTo("7"));
			Assert.That(acquired, Is.EqualTo(2));
		}
	}
}
