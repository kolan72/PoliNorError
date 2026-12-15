using NUnit.Framework;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	internal class SimplePolicyCreateFailingOnErrorTests
	{
		[Test]
		public void Should_Fail_PolicyResult_When_Action_Throws_For_FailingOnError_Policy()
		{
			void throwingAction() => throw new InvalidOperationException();

			var result = SimplePolicy.CreateFailingOnError().Handle(throwingAction);

			AssertFailedByProcessedError(result);
		}

		[Test]
		public void Should_Fail_PolicyResult_When_Func_Throws_For_FailingOnError_Policy()
		{
			int throwingFunc() => throw new InvalidOperationException();

			var result = SimplePolicy.CreateFailingOnError().Handle(throwingFunc);

			AssertFailedByProcessedError(result);
			Assert.That(result.Result, Is.EqualTo(default(int)));
		}

		[Test]
		public async Task Should_Fail_PolicyResult_When_AsyncAction_Throws_For_FailingOnError_Policy()
		{
			async Task throwingFunc(CancellationToken _) { await Task.Delay(1); throw new InvalidOperationException(); }

			var result = await SimplePolicy.CreateFailingOnError().HandleAsync(throwingFunc);

			AssertFailedByProcessedError(result);
		}

		[Test]
		public async Task Should_Fail_PolicyResult_When_AsyncFunc_Throws_For_FailingOnError_Policy()
		{
			async Task<int> throwingFunc(CancellationToken _) { await Task.Delay(1); throw new InvalidOperationException(); }

			var result = await SimplePolicy.CreateFailingOnError().HandleAsync(throwingFunc);

			AssertFailedByProcessedError(result);
			Assert.That(result.Result, Is.EqualTo(default(int)));
		}

		[Test]
		public void Should_Keep_PolicyResult_Successful_When_Nothing_Throws_For_FailingOnError_Policy()
		{
			void action()
			{
				// Method intentionally left empty.
			}

			var result = SimplePolicy.CreateFailingOnError().Handle(action);

			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.NoError, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.None));
		}

		[Test]
		public async Task Should_Keep_AsyncPolicyResult_Successful_When_Nothing_Throws_For_FailingOnError_Policy()
		{
			async Task func(CancellationToken _) => await Task.Delay(1);

			var result = await SimplePolicy.CreateFailingOnError().HandleAsync(func);

			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.NoError, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.None));
		}

		[Test]
		public void Should_Run_ErrorProcessor_And_Fail_PolicyResult_For_FailingOnError_Policy()
		{
			var processedCount = 0;
			var policy = SimplePolicy.CreateFailingOnError()
						.WithErrorProcessorOf((Exception _, CancellationToken __) => processedCount++);

			var result = policy.Handle(() => throw new InvalidOperationException());

			Assert.That(processedCount, Is.EqualTo(1));
			AssertFailedByProcessedError(result);
		}

		[Test]
		public void Should_Not_Rethrow_And_Fail_PolicyResult_When_ErrorFilter_Is_Unsatisfied()
		{
			var processedCount = 0;
			var policy = SimplePolicy.CreateFailingOnError()
						.WithErrorProcessorOf((Exception _, CancellationToken __) => processedCount++)
						.ExcludeError<InvalidOperationException>();

			var result = policy.Handle(() => throw new InvalidOperationException());

			Assert.That(processedCount, Is.EqualTo(0));
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.ErrorFilterUnsatisfied, Is.True);
			Assert.That(result.Errors.Count(), Is.EqualTo(1));
			Assert.That(result.UnprocessedError, Is.TypeOf<InvalidOperationException>());
		}

		[Test]
		public async Task Should_Not_Rethrow_And_Fail_PolicyResult_When_ErrorFilter_Is_Unsatisfied_Async()
		{
			var processedCount = 0;
			var policy = SimplePolicy.CreateFailingOnError()
						.WithErrorProcessorOf((Exception _, CancellationToken __) => processedCount++)
						.ExcludeError<InvalidOperationException>();

			var result = await policy.HandleAsync(async _ => { await Task.Delay(1); throw new InvalidOperationException(); });

			Assert.That(processedCount, Is.EqualTo(0));
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.ErrorFilterUnsatisfied, Is.True);
			Assert.That(result.Errors.Count(), Is.EqualTo(1));
			Assert.That(result.UnprocessedError, Is.TypeOf<InvalidOperationException>());
		}

		[Test]
		public void Should_Use_SimplePolicy_As_Default_PolicyName_And_Support_WithPolicyName()
		{
			void throwingAction() => throw new InvalidOperationException();

			var defaultNameResult = SimplePolicy.CreateFailingOnError().Handle(throwingAction);
			var customNameResult = SimplePolicy.CreateFailingOnError().WithPolicyName("FailOnError").Handle(throwingAction);

			Assert.That(defaultNameResult.PolicyName, Is.EqualTo("SimplePolicy"));
			Assert.That(customNameResult.PolicyName, Is.EqualTo("FailOnError"));
		}

		[Test]
		public void Should_Fail_PolicyResult_With_DelegateIsNull_When_Delegate_Is_Null()
		{
			Action nullAction = null;

			var result = SimplePolicy.CreateFailingOnError().Handle(nullAction);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.DelegateIsNull));
		}

		[Test]
		public void Should_Continue_PolicyCollection_Chain_After_FailingOnError_Element()
		{
			var collection = PolicyCollection.Create()
								.WithPolicy(SimplePolicy.CreateFailingOnError())
								.WithPolicy(new SimplePolicy());

			var result = collection.HandleDelegate(() => throw new InvalidOperationException("boom"));

			Assert.That(result.PolicyDelegateResults.Count(), Is.EqualTo(2));
			Assert.That(result.PolicyDelegatesUnused, Is.Empty);
			Assert.That(result.PolicyDelegateResults.First().Result.IsFailed, Is.True);
		}

		[Test]
		public void Should_Stop_PolicyCollection_Chain_After_Default_SimplePolicy_Element()
		{
			var collection = PolicyCollection.Create()
								.WithPolicy(new SimplePolicy())
								.WithPolicy(new SimplePolicy());

			var result = collection.HandleDelegate(() => throw new InvalidOperationException("boom"));

			Assert.That(result.PolicyDelegateResults.Count(), Is.EqualTo(1));
			Assert.That(result.PolicyDelegatesUnused.Count(), Is.EqualTo(1));
			Assert.That(result.IsFailed, Is.False);
		}

		[Test]
		public void Should_Report_Collection_IsFailed_For_Single_FailingOnError_Element()
		{
			void throwingAction() => throw new InvalidOperationException("boom");

			var failingCollection = PolicyDelegateCollection.Create(SimplePolicy.CreateFailingOnError().ToPolicyDelegate(throwingAction));
			var defaultCollection = PolicyDelegateCollection.Create(new SimplePolicy().ToPolicyDelegate(throwingAction));

			var failingResult = failingCollection.HandleAll();
			var defaultResult = defaultCollection.HandleAll();

			Assert.That(failingResult.IsFailed, Is.True);
			Assert.That(failingResult.LastPolicyResult.IsFailed, Is.True);

			Assert.That(defaultResult.IsFailed, Is.False);
			Assert.That(defaultResult.LastPolicyResult.IsFailed, Is.False);
		}

		[Test]
		public void Should_Rethrow_UnprocessedError_To_Wrapper_When_InnerPolicy_Is_FailingOnError()
		{
			var outer = SimplePolicy.CreateFailingOnError().Then(new SimplePolicy());

			var result = outer.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(result.Errors.OfType<InvalidOperationException>().Any(), Is.True);
			Assert.That(result.WrappedPolicyResults, Is.Not.Null);
			Assert.That(result.WrappedPolicyResults.First().Result.IsFailed, Is.True);
		}

		[Test]
		public void Should_Not_Rethrow_To_Wrapper_When_InnerPolicy_Is_Default_SimplePolicy()
		{
			var outer = new SimplePolicy().Then(new SimplePolicy());

			var result = outer.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(result.Errors, Is.Empty);
			Assert.That(result.WrappedPolicyResults, Is.Not.Null);
			Assert.That(result.WrappedPolicyResults.First().Result.IsFailed, Is.False);
		}

		[Test]
		public void Should_Report_FailedPipelineResult_With_FailedPolicyResult_For_FailingOnError_Policy()
		{
			var pipeline = PipelineFuncBuilder
								.StartWith<int, int>(_ => throw new InvalidOperationException("boom"), SimplePolicy.CreateFailingOnError())
								.Build();

			var result = pipeline(1, CancellationToken.None);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedPolicyResult.IsFailed, Is.True);
			Assert.That(result.FailedPolicyResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
		}

		[Test]
		public void Should_Honor_ResultHandler_Failure_For_FailingOnError_Pipeline_WithoutException()
		{
			var policy = SimplePolicy.CreateFailingOnError()
							.SetPolicyResultFailedIf<int>(_ => true);

			var pipeline = PipelineFuncBuilder
							.StartWith<int, int>(i => i, policy)
							.Build();

			var result = pipeline(1, CancellationToken.None);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedPolicyResult.IsFailed, Is.True);
			Assert.That(result.FailedPolicyResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyResultHandlerFailed));
		}

		private static void AssertFailedByProcessedError(PolicyResult result)
		{
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsSuccess, Is.False);
			Assert.That(result.IsCanceled, Is.False);
			Assert.That(result.NoError, Is.False);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.Errors.Count(), Is.EqualTo(1));
			Assert.That(result.UnprocessedError, Is.TypeOf<InvalidOperationException>());
		}
	}
}
