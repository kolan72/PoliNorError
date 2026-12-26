using NUnit.Framework;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class CircuitBreakerPolicyWrapExtensionsTests
	{
		private static FakeCircuitBreaker PermittedBreaker(Action onEnter = null)
			=> new FakeCircuitBreaker(() =>
			{
				onEnter?.Invoke();
				return CircuitBreakerResult.Permitted;
			});

		[Test]
		public void Should_Execute_WrappedPolicy_And_RecordWrappedPolicyResult_When_Permitted()
		{
			int entered = 0;
			bool ran = false;
			var wrapped = new SimplePolicy().WrapWithCircuitBreaker(PermittedBreaker(() => entered++));

			var result = wrapped.Handle(() => ran = true);

			Assert.That(wrapped, Is.InstanceOf<CircuitBreakerPolicy>());
			Assert.That(ran, Is.True);
			Assert.That(entered, Is.EqualTo(1));
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.NoError, Is.True);
			Assert.That(result.WrappedPolicyResults, Is.Not.Null);
			Assert.That(result.WrappedPolicyResults.Count(), Is.EqualTo(1));
		}

		[Test]
		public void Should_NotExecute_WrappedDelegate_And_ReturnExecutionDenied_When_CircuitIsOpen()
		{
			var retryAfter = TimeSpan.FromMilliseconds(250);
			var breaker = FakeCircuitBreaker.Denied(retryAfter);
			bool ran = false;

			var result = new SimplePolicy().WrapWithCircuitBreaker(breaker).Handle(() => ran = true);

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsCircuitBreakerOpen(), Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
			Assert.That(result.GetCircuitBreakerRetryAfter(), Is.EqualTo(retryAfter));
			Assert.That(result.LastError, Is.TypeOf<CircuitBreakerOpenException>());
			Assert.That(((CircuitBreakerOpenException)result.LastError).RetryAfter, Is.EqualTo(retryAfter));
		}

		[Test]
		public void Should_ThrowArgumentNullException_WithPolicyParameterName_When_IPolicyBasePolicyIsNull()
		{
			var ex = Assert.Throws<ArgumentNullException>(
				() => ((IPolicyBase)null).WrapWithCircuitBreaker(PermittedBreaker()));

			Assert.That(ex.ParamName, Is.EqualTo("policy"));
		}

		[Test]
		public void Should_ThrowArgumentNullException_WithBreakerParameterName_When_BreakerIsNull_ForIPolicyBase()
		{
			var ex = Assert.Throws<ArgumentNullException>(
				() => new SimplePolicy().WrapWithCircuitBreaker((ICircuitBreaker)null));

			Assert.That(ex.ParamName, Is.EqualTo("breaker"));
		}

		[Test]
		public void Should_ThrowArgumentNullException_WithPolicyCollectionParameterName_When_PolicyCollectionIsNull()
		{
			var ex = Assert.Throws<ArgumentNullException>(
				() => ((PolicyCollection)null).WrapWithCircuitBreaker(PermittedBreaker()));

			Assert.That(ex.ParamName, Is.EqualTo("policyCollection"));
		}

		[Test]
		public void Should_ThrowArgumentNullException_WithBreakerParameterName_When_BreakerIsNull_ForPolicyCollection()
		{
			var ex = Assert.Throws<ArgumentNullException>(
				() => PolicyCollection.Create().WrapWithCircuitBreaker((ICircuitBreaker)null));

			Assert.That(ex.ParamName, Is.EqualTo("breaker"));
		}

		[Test]
		public void Should_EnterOnce_ForWholeRetrySequence_When_Permitted()
		{
			int entered = 0;
			int attempts = 0;
			var wrapped = new RetryPolicy(3).WithWait(TimeSpan.Zero)
				.WrapWithCircuitBreaker(PermittedBreaker(() => entered++));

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
			Assert.That(entered, Is.EqualTo(1));
		}

		[Test]
		public void Should_NotRetry_And_EnterOnce_When_RetryPolicyWrappedAndCircuitIsOpen()
		{
			int entered = 0;
			int attempts = 0;
			var breaker = new FakeCircuitBreaker(() =>
			{
				entered++;
				return CircuitBreakerResult.Denied();
			});
			var wrapped = new RetryPolicy(3).WithWait(TimeSpan.Zero).WrapWithCircuitBreaker(breaker);

			var result = wrapped.Handle(() => attempts++);

			Assert.That(attempts, Is.Zero);
			Assert.That(entered, Is.EqualTo(1));
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsCircuitBreakerOpen(), Is.True);
		}

		[Test]
		public void Should_GateWholeCollection_Once_When_Permitted()
		{
			int entered = 0;
			var collection = PolicyCollection.Create(
				new RetryPolicy(1).WithWait(TimeSpan.Zero),
				new RetryPolicy(1).WithWait(TimeSpan.Zero));
			var wrapped = collection.WrapWithCircuitBreaker(PermittedBreaker(() => entered++));

			var result = wrapped.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(entered, Is.EqualTo(1));
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.WrappedPolicyResults, Is.Not.Null);
			Assert.That(result.WrappedPolicyResults.Count(), Is.EqualTo(2));
		}

		[Test]
		public void Should_GateWholeCollection_Once_And_NotExecute_When_CircuitIsOpen()
		{
			int entered = 0;
			bool ran = false;
			var breaker = new FakeCircuitBreaker(() =>
			{
				entered++;
				return CircuitBreakerResult.Denied();
			});
			var collection = PolicyCollection.Create(new SimplePolicy(), new SimplePolicy());

			var result = collection.WrapWithCircuitBreaker(breaker).Handle(() => ran = true);

			Assert.That(ran, Is.False);
			Assert.That(entered, Is.EqualTo(1));
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsCircuitBreakerOpen(), Is.True);
		}

		[TestCase(true)]
		[TestCase(false)]
		public void Should_UseCollectionAwareSemantics_For_PolicyCollectionAndIPolicyBaseReferences(bool useIPolicyBaseReference)
		{
			var collection = PolicyCollection.Create(
				new RetryPolicy(1).WithWait(TimeSpan.Zero),
				new RetryPolicy(1).WithWait(TimeSpan.Zero));
			var breaker = PermittedBreaker();

			CircuitBreakerPolicy wrapped = useIPolicyBaseReference
				? ((IPolicyBase)collection).WrapWithCircuitBreaker(breaker)
				: collection.WrapWithCircuitBreaker(breaker);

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
			var wrapped = collection.WrapWithCircuitBreaker(
				PermittedBreaker(),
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

			var result = collection.WrapWithCircuitBreaker(PermittedBreaker())
				.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.Errors.OfType<PolicyDelegateCollectionException>().Any(), Is.False);
			Assert.That(result.Errors.OfType<InvalidOperationException>().Any(), Is.True);
		}

		[Test]
		public void Should_BeAccepted_As_CircuitBreakerPolicy_By_PipelineFuncBuilder_And_ToPipelineFunc()
		{
			string func(int i) => i.ToString();
			var wrapped = new SimplePolicy().WrapWithCircuitBreaker(PermittedBreaker());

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
		public async Task Should_BeAccepted_As_CircuitBreakerPolicy_By_AsyncPipelineFuncBuilder_And_ToPipelineFuncAsync()
		{
			Func<int, CancellationToken, Task<string>> func = (i, _) => Task.FromResult(i.ToString());
			int entered = 0;
			var wrapped = new SimplePolicy().WrapWithCircuitBreaker(PermittedBreaker(() => entered++));

			var pipeline = AsyncPipelineFuncBuilder.StartWith(func, wrapped).Build();
			var pipelineResult = await pipeline(5, CancellationToken.None);

			Assert.That(pipelineResult.IsFailed, Is.False);
			Assert.That(pipelineResult.Result, Is.EqualTo("5"));
			Assert.That(entered, Is.EqualTo(1));

			var toPipelineFunc = func.ToPipelineFuncAsync(wrapped);
			var directResult = await toPipelineFunc(7, CancellationToken.None);

			Assert.That(directResult.IsFailed, Is.False);
			Assert.That(directResult.Result, Is.EqualTo("7"));
			Assert.That(entered, Is.EqualTo(2));
		}

		[Test]
		public async Task Should_Preserve_WrappedPolicyResults_When_AsyncParamHandlePermitted()
		{
			int entered = 0;
			var breaker = PermittedBreaker(() => entered++);
			var wrapped = new SimplePolicy().WrapWithCircuitBreaker(breaker);

			var result = await wrapped.HandleAsync(async (i, _) =>
			{
				await Task.Yield();
				return i.ToString();
			}, 42, false, CancellationToken.None);

			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.Result, Is.EqualTo("42"));
			Assert.That(result.WrappedPolicyResults, Is.Not.Null);
			Assert.That(result.WrappedPolicyResults.Count(), Is.EqualTo(1));
			Assert.That(entered, Is.EqualTo(1));
			Assert.That(breaker.SuccessCount, Is.EqualTo(1));
		}

		[Test]
		public async Task Should_NotCreate_WrappedPolicyResults_When_AsyncParamHandleDenied()
		{
			var wrapped = new SimplePolicy().WrapWithCircuitBreaker(FakeCircuitBreaker.Denied(TimeSpan.FromSeconds(1)));
			bool ran = false;

			var result = await wrapped.HandleAsync(async (i, _) =>
			{
				await Task.Yield();
				ran = true;
				return i.ToString();
			}, 42, false, CancellationToken.None);

			Assert.That(ran, Is.False);
			Assert.That(result.IsCircuitBreakerOpen(), Is.True);
			Assert.That(result.WrappedPolicyResults, Is.Null);
		}

		[Test]
		public async Task Should_NotCreate_WrappedPolicyResults_When_AsyncParamHandleTokenPreCanceled()
		{
			var wrapped = new SimplePolicy().WrapWithCircuitBreaker(PermittedBreaker());
			using (var cts = new CancellationTokenSource())
			{
				cts.Cancel();
				bool ran = false;

				var result = await wrapped.HandleAsync(async (i, _) =>
				{
					await Task.Yield();
					ran = true;
					return i.ToString();
				}, 42, false, cts.Token);

				Assert.That(ran, Is.False);
				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.WrappedPolicyResults, Is.Null);
			}
		}
	}
}
