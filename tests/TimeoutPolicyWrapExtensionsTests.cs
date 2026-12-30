using NUnit.Framework;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class TimeoutPolicyWrapExtensionsTests
	{
		private static readonly TimeSpan ShortTimeout = BlockingWorkload.ShortTimeout;
		private static readonly TimeSpan LongTimeout = BlockingWorkload.LongTimeout;
		private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(10);

		[Test]
		public void Should_Execute_WrappedPolicy_And_RecordWrappedPolicyResult_When_Permitted()
		{
			bool ran = false;
			var wrapped = new SimplePolicy().WrapWithTimeout(LongTimeout, Cooldown);

			var result = wrapped.Handle(() => ran = true);

			Assert.That(wrapped, Is.InstanceOf<TimeoutPolicy>());
			Assert.That(ran, Is.True);
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.NoError, Is.True);
			Assert.That(result.WrappedPolicyResults, Is.Not.Null);
			Assert.That(result.WrappedPolicyResults.Count(), Is.EqualTo(1));
		}

		[Test]
		public void Should_NotExecute_WrappedDelegate_And_ReturnExecutionDenied_When_GateIsOpen()
		{
			var wrapped = new SimplePolicy().WrapWithTimeout(ShortTimeout, Cooldown);
			using (var work = new BlockingWorkload())
			{
				wrapped.Handle(work.SyncAction);
			}

			bool ran = false;
			var result = wrapped.Handle(() => ran = true);

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsTimeoutOpen(), Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
			Assert.That(result.LastError, Is.TypeOf<TimeoutOpenException>());
			Assert.That(result.WrappedPolicyResults, Is.Null);
		}

		[Test]
		public void Should_ThrowArgumentNullException_WithPolicyParameterName_When_IPolicyBasePolicyIsNull()
		{
			var ex = Assert.Throws<ArgumentNullException>(
				() => ((IPolicyBase)null).WrapWithTimeout(LongTimeout, Cooldown));

			Assert.That(ex.ParamName, Is.EqualTo("policy"));
		}

		[Test]
		public void Should_ThrowArgumentNullException_WithPolicyCollectionParameterName_When_PolicyCollectionIsNull()
		{
			var ex = Assert.Throws<ArgumentNullException>(
				() => ((PolicyCollection)null).WrapWithTimeout(LongTimeout, Cooldown));

			Assert.That(ex.ParamName, Is.EqualTo("policyCollection"));
		}

		[Test]
		public void Should_ThrowArgumentOutOfRangeException_When_Arguments_Are_Not_Positive()
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => new SimplePolicy().WrapWithTimeout(TimeSpan.Zero, Cooldown));
			Assert.Throws<ArgumentOutOfRangeException>(() => new SimplePolicy().WrapWithTimeout(LongTimeout, TimeSpan.Zero));
			Assert.Throws<ArgumentOutOfRangeException>(() => new SimplePolicy().WrapWithTimeout(LongTimeout, TimeSpan.FromMilliseconds(-1)));
			Assert.Throws<ArgumentOutOfRangeException>(() => PolicyCollection.Create(new SimplePolicy()).WrapWithTimeout(TimeSpan.Zero, Cooldown));
			Assert.Throws<ArgumentOutOfRangeException>(() => PolicyCollection.Create(new SimplePolicy()).WrapWithTimeout(LongTimeout, TimeSpan.Zero));
		}

		[Test]
		public void Should_Impose_OneBudget_ForWholeRetrySequence_When_Permitted()
		{
			int attempts = 0;
			var wrapped = new RetryPolicy(3).WithWait(TimeSpan.Zero).WrapWithTimeout(LongTimeout, Cooldown);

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
		}

		[Test]
		public void Should_Breach_And_NotRetry_When_RetryPolicyWrapped_And_Budget_Exceeded()
		{
			int attempts = 0;
			var wrapped = new RetryPolicy(3).WithWait(TimeSpan.Zero).WrapWithTimeout(ShortTimeout, Cooldown);

			using (var work = new BlockingWorkload())
			{
				var result = wrapped.Handle(() =>
				{
					attempts++;
					work.SyncAction();
				});

				Assert.That(attempts, Is.EqualTo(1));
				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.LastError, Is.TypeOf<TimeoutPolicyException>());
			}
		}

		[Test]
		public void Should_GateWholeCollection_Once_When_Permitted()
		{
			var collection = PolicyCollection.Create(
				new RetryPolicy(1).WithWait(TimeSpan.Zero),
				new RetryPolicy(1).WithWait(TimeSpan.Zero));
			var wrapped = collection.WrapWithTimeout(LongTimeout, Cooldown);

			var result = wrapped.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.WrappedPolicyResults, Is.Not.Null);
			Assert.That(result.WrappedPolicyResults.Count(), Is.EqualTo(2));
		}

		[Test]
		public void Should_NotExecute_Collection_When_GateIsOpen()
		{
			bool ran = false;
			var collection = PolicyCollection.Create(new SimplePolicy(), new SimplePolicy());
			var wrapped = collection.WrapWithTimeout(ShortTimeout, Cooldown);

			using (var work = new BlockingWorkload())
			{
				wrapped.Handle(work.SyncAction);
			}

			var result = wrapped.Handle(() => ran = true);

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsTimeoutOpen(), Is.True);
		}

		[TestCase(true)]
		[TestCase(false)]
		public void Should_UseCollectionAwareSemantics_For_PolicyCollectionAndIPolicyBaseReferences(bool useIPolicyBaseReference)
		{
			var collection = PolicyCollection.Create(
				new RetryPolicy(1).WithWait(TimeSpan.Zero),
				new RetryPolicy(1).WithWait(TimeSpan.Zero));

			TimeoutPolicy wrapped = useIPolicyBaseReference
				? ((IPolicyBase)collection).WrapWithTimeout(LongTimeout, Cooldown)
				: collection.WrapWithTimeout(LongTimeout, Cooldown);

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
			var wrapped = collection.WrapWithTimeout(
				LongTimeout,
				Cooldown,
				ThrowOnWrappedCollectionFailed.CollectionError);

			var result = wrapped.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.Errors.OfType<PolicyDelegateCollectionException>().Any(), Is.True);
			Assert.That(((PolicyDelegateCollectionException)result.Errors.First()).InnerExceptions.Count(), Is.EqualTo(4));
		}

		[Test]
		public void Should_BeAccepted_As_TimeoutPolicy_By_PipelineFuncBuilder_And_ToPipelineFunc()
		{
			string func(int i) => i.ToString();
			var wrapped = new SimplePolicy().WrapWithTimeout(LongTimeout, Cooldown);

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
		public async Task Should_BeAccepted_As_TimeoutPolicy_By_AsyncPipelineFuncBuilder_And_ToPipelineFuncAsync()
		{
			Func<int, CancellationToken, Task<string>> func = (i, _) => Task.FromResult(i.ToString());
			var wrapped = new SimplePolicy().WrapWithTimeout(LongTimeout, Cooldown);

			var pipeline = AsyncPipelineFuncBuilder.StartWith(func, wrapped).Build();
			var pipelineResult = await pipeline(5, CancellationToken.None);

			Assert.That(pipelineResult.IsFailed, Is.False);
			Assert.That(pipelineResult.Result, Is.EqualTo("5"));

			var toPipelineFunc = func.ToPipelineFuncAsync(wrapped);
			var directResult = await toPipelineFunc(7, CancellationToken.None);

			Assert.That(directResult.IsFailed, Is.False);
			Assert.That(directResult.Result, Is.EqualTo("7"));
		}

		[Test]
		public async Task Should_Preserve_WrappedPolicyResults_When_AsyncParamHandlePermitted()
		{
			var wrapped = new SimplePolicy().WrapWithTimeout(LongTimeout, Cooldown);

			var result = await wrapped.HandleAsync(async (i, _) =>
			{
				await Task.Yield();
				return i.ToString();
			}, 42, false, CancellationToken.None);

			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.Result, Is.EqualTo("42"));
			Assert.That(result.WrappedPolicyResults, Is.Not.Null);
			Assert.That(result.WrappedPolicyResults.Count(), Is.EqualTo(1));
		}

		[Test]
		public async Task Should_NotCreate_WrappedPolicyResults_When_AsyncParamHandleDenied()
		{
			var wrapped = new SimplePolicy().WrapWithTimeout(ShortTimeout, Cooldown);
			using (var work = new BlockingWorkload())
			{
				await wrapped.HandleAsync(work.AsyncAction);
			}

			bool ran = false;
			var result = await wrapped.HandleAsync(async (i, _) =>
			{
				await Task.Yield();
				ran = true;
				return i.ToString();
			}, 42, false, CancellationToken.None);

			Assert.That(ran, Is.False);
			Assert.That(result.IsTimeoutOpen(), Is.True);
			Assert.That(result.WrappedPolicyResults, Is.Null);
		}

		[Test]
		public async Task Should_NotCreate_WrappedPolicyResults_When_AsyncParamHandleTokenPreCanceled()
		{
			var wrapped = new SimplePolicy().WrapWithTimeout(LongTimeout, Cooldown);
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
