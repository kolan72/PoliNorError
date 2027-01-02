using NUnit.Framework;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class PipelineFuncExtensionsAsyncTests
	{
		[Test]
		public async Task Should_BindAsync_Return_Success_When_Both_Functions_Succeed()
		{
			// Arrange
			Func<int, CancellationToken, Task<PipelineResult<string>>> func1 = async (input, _) =>
			{
				await Task.Delay(1);
				var policyResult = PolicyResult<string>.ForSync();
				policyResult.SetResult(input.ToString());
				return PipelineResult<string>.Success(policyResult);
			};

			async Task<PipelineResult<bool>> Func2(string __, CancellationToken _)
			{
				await Task.Delay(1);
				var policyResult = PolicyResult<bool>.ForSync();
				policyResult.SetResult(true);
				return PipelineResult<bool>.Success(policyResult);
			}

			var boundFunc = func1.BindAsync(Func2);

			// Act
			var result = await boundFunc(42, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.True);
		}

		[Test]
		public async Task Should_BindAsync_Not_Execute_Second_Function_When_First_Function_Fails()
		{
			// Arrange
			var secondFuncExecuted = false;

			Func<int, CancellationToken, Task<PipelineResult<string>>> func1 = async (__, _) =>
			{
				await Task.Delay(1);
				var policyResult = PolicyResult.ForSync();
				policyResult.SetFailedInner();
				return PipelineResult<string>.Failure(policyResult);
			};

			async Task<PipelineResult<bool>> Func2(string __, CancellationToken _)
			{
				await Task.Delay(1);
				secondFuncExecuted = true;
				var policyResult = PolicyResult<bool>.ForSync();
				policyResult.SetResult(true);
				return PipelineResult<bool>.Success(policyResult);
			}

			var boundFunc = func1.BindAsync(Func2);

			// Act
			var result = await boundFunc(42, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.True);
			Assert.That(secondFuncExecuted, Is.False);
		}

		[Test]
		public async Task Should_BindAsync_Return_Failure_When_Second_Function_Fails()
		{
			// Arrange
			Func<int, CancellationToken, Task<PipelineResult<string>>> func1 = async (__, _) =>
			{
				await Task.Delay(1);
				var policyResult = PolicyResult<string>.ForSync();
				policyResult.SetResult("success");
				return PipelineResult<string>.Success(policyResult);
			};

			async Task<PipelineResult<bool>> Func2(string __, CancellationToken _)
			{
				await Task.Delay(1);
				var policyResult = PolicyResult.ForSync();
				policyResult.SetFailedInner();
				return PipelineResult<bool>.Failure(policyResult);
			}

			var boundFunc = func1.BindAsync(Func2);

			// Act
			var result = await boundFunc(42, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.Result, Is.EqualTo(default(bool)));
		}

		[Test]
		public async Task Should_ToPipelineFuncAsync_Support_SimplePolicy()
		{
			// Arrange
			Func<int, CancellationToken, Task<string>> func = async (i, _) =>
			{
				await Task.Delay(1);
				return i.ToString();
			};

			// Act
			var pipelineFunc = func.ToPipelineFuncAsync(new SimplePolicy());
			var result = await pipelineFunc(1, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo("1"));
		}

		[Test]
		public async Task Should_ToPipelineFuncAsync_Support_RetryPolicy()
		{
			// Arrange
			int callCount = 0;
			Func<int, CancellationToken, Task<string>> func = async (i, _) =>
			{
				await Task.Delay(1);
				callCount++;
				if (callCount < 2)
				{
					throw new InvalidOperationException("Transient failure");
				}
				return i.ToString();
			};

			// Act
			var pipelineFunc = func.ToPipelineFuncAsync(new RetryPolicy(2));
			var result = await pipelineFunc(1, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo("1"));
			Assert.That(callCount, Is.EqualTo(2));
		}

		[Test]
		public async Task Should_ToPipelineFuncAsync_Support_FallbackPolicy()
		{
			// Arrange
			Func<int, CancellationToken, Task<int>> func = async (_, __) =>
			{
				await Task.Delay(1);
				throw new InvalidOperationException("Main failed");
			};
			var policy = new FallbackPolicy().WithAsyncFallbackFunc<int>(() => Task.FromResult(99));

			// Act
			var pipelineFunc = func.ToPipelineFuncAsync(policy);
			var result = await pipelineFunc(1, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo(99));
		}

		[Test]
		public async Task Should_ToPipelineFuncAsync_Support_RateLimitPolicy_When_Permitted()
		{
			// Arrange
			Func<int, CancellationToken, Task<string>> func = async (i, _) =>
			{
				await Task.Delay(1);
				return i.ToString();
			};
			var policy = new RateLimitPolicy(new DelegateRateLimiter(() => RateLimitResult.Permitted));

			// Act
			var pipelineFunc = func.ToPipelineFuncAsync(policy);
			var result = await pipelineFunc(1, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo("1"));
		}

		[Test]
		public async Task Should_ToPipelineFuncAsync_Return_Failure_For_RateLimitPolicy_When_Denied()
		{
			// Arrange
			bool executed = false;
			Func<int, CancellationToken, Task<string>> func = async (i, _) =>
			{
				await Task.Delay(1);
				executed = true;
				return i.ToString();
			};
			var policy = new RateLimitPolicy(new DelegateRateLimiter(() => RateLimitResult.Denied()));

			// Act
			var pipelineFunc = func.ToPipelineFuncAsync(policy);
			var result = await pipelineFunc(1, CancellationToken.None);

			// Assert
			Assert.That(executed, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsCanceled, Is.False);
			Assert.That(result.Result, Is.EqualTo(default(string)));
			Assert.That(result.FailedPolicyResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
			Assert.That(result.FailedPolicyResult.IsExecutionDenied(), Is.True);
		}

		[Test]
		public async Task Should_Invoke_OnError_With_StepInput_Param_On_RateLimitedAsyncStep_Exception()
		{
			// Arrange
			ProcessingErrorInfo<int> capturedInfo = null;
			Func<int, CancellationToken, Task<string>> func = async (_, __) =>
			{
				await Task.Delay(1);
				throw new InvalidOperationException("boom");
			};

			var pipeline = AsyncPipelineFuncBuilder
							.StartWith(func, new RateLimitPolicy(new DelegateRateLimiter(() => RateLimitResult.Permitted)))
							.OnError((_, pi) => capturedInfo = pi)
							.Build();

			// Act
			var result = await pipeline(7, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.True);
			Assert.That(capturedInfo, Is.Not.Null);
			Assert.That(capturedInfo.Param, Is.EqualTo(7));
		}

		[Test]
		public async Task Should_NotInvoke_OnError_When_RateLimitPolicy_Rejects_Async()
		{
			// Arrange
			var onErrorInvoked = false;
			Func<int, CancellationToken, Task<string>> func = (i, _) => Task.FromResult(i.ToString());
			var pipeline = AsyncPipelineFuncBuilder
							.StartWith(func, new RateLimitPolicy(new DelegateRateLimiter(() => RateLimitResult.Denied())))
							.OnError((_, __) => onErrorInvoked = true)
							.Build();

			// Act
			var result = await pipeline(7, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedPolicyResult.IsExecutionDenied(), Is.True);
			Assert.That(onErrorInvoked, Is.False);
		}

		[Test]
		public async Task Should_ToPipelineFuncAsync_Return_Failure_For_PolicyCollection()
		{
			// Arrange
			Func<int, CancellationToken, Task<string>> func = async (i, _) =>
			{
				await Task.Delay(1);
				return i.ToString();
			};

			// Act
			var pipelineFunc = func.ToPipelineFuncAsync(PolicyCollection.Create(new SimplePolicy()));
			var result = await pipelineFunc(1, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsCanceled, Is.False);
			Assert.That(result.FailedPolicyResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.UnsupportedPolicy));

			var error = result.FailedPolicyResult.LastError;
			Assert.That(error, Is.TypeOf<NotSupportedException>());
			Assert.That(error.Message, Does.Contain("Async pipelines support only RetryPolicy, FallbackPolicy, SimplePolicy, RateLimitPolicy, CircuitBreakerPolicy and TimeoutPolicy."));
			Assert.That(error.Message, Does.Contain("Got: PolicyCollection."));
		}

		[Test]
		public async Task Should_ToPipelineFuncAsync_Return_Failure_For_Null_Policy()
		{
			// Arrange
			Func<int, CancellationToken, Task<string>> func = async (i, _) =>
			{
				await Task.Delay(1);
				return i.ToString();
			};

			// Act
			var pipelineFunc = func.ToPipelineFuncAsync(null);
			var result = await pipelineFunc(1, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsCanceled, Is.False);
			Assert.That(result.FailedPolicyResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.UnsupportedPolicy));

			var error = result.FailedPolicyResult.LastError;
			Assert.That(error, Is.TypeOf<NotSupportedException>());
			Assert.That(error.Message, Does.Contain("Async pipelines support only RetryPolicy, FallbackPolicy, SimplePolicy, RateLimitPolicy, CircuitBreakerPolicy and TimeoutPolicy."));
			Assert.That(error.Message, Does.Contain("Got: null."));
		}

		[Test]
		public async Task Should_ToPipelineFuncAsync_Reuse_NotSupportedException_Across_Invocations()
		{
			// Arrange
			Func<int, CancellationToken, Task<string>> func = async (i, _) =>
			{
				await Task.Delay(1);
				return i.ToString();
			};
			var pipelineFunc = func.ToPipelineFuncAsync(PolicyCollection.Create(new SimplePolicy()));

			// Act
			var firstResult = await pipelineFunc(1, CancellationToken.None);
			var secondResult = await pipelineFunc(2, CancellationToken.None);

			// Assert
			Assert.That(firstResult.FailedPolicyResult.LastError, Is.SameAs(secondResult.FailedPolicyResult.LastError));
			Assert.That(firstResult.FailedPolicyResult, Is.Not.SameAs(secondResult.FailedPolicyResult));
		}

		[Test]
		public async Task Should_ToPipelineFuncAsync_Return_Failure_When_SimplePolicy_ResultHandler_SetsFailed()
		{
			// Arrange
			Func<int, CancellationToken, Task<int>> func = async (i, _) =>
			{
				await Task.Delay(1);
				return -i;
			};
			var policy = new SimplePolicy().SetPolicyResultFailedIf<int>(pr => pr.Result < 0);

			// Act
			var pipelineFunc = func.ToPipelineFuncAsync(policy);
			var result = await pipelineFunc(5, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsCanceled, Is.False);
			Assert.That(result.FailedPolicyResult.IsFailed, Is.True);
			Assert.That(result.FailedPolicyResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyResultHandlerFailed));
			Assert.That(((PolicyResult<int>)result.FailedPolicyResult).Result, Is.EqualTo(-5));
		}

		[Test]
		public async Task Should_ToPipelineFuncAsync_Return_Success_When_SimplePolicy_ResultHandler_FailurePredicate_Is_Not_Matched()
		{
			// Arrange
			Func<int, CancellationToken, Task<int>> func = async (i, _) =>
			{
				await Task.Delay(1);
				return i;
			};
			var policy = new SimplePolicy().SetPolicyResultFailedIf<int>(_ => false);

			// Act
			var pipelineFunc = func.ToPipelineFuncAsync(policy);
			var result = await pipelineFunc(1, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo(1));
		}

		[Test]
		public async Task Should_ToPipelineFuncAsync_Map_Canceled_PolicyResult_To_Canceled_PipelineResult()
		{
			// Arrange
			Func<int, CancellationToken, Task<int>> func = async (i, _) =>
			{
				await Task.Delay(1);
				return i;
			};
			var policy = new SimplePolicy().AddPolicyResultHandler<int>(pr => pr.SetFailedAndCanceled(new OperationCanceledException()));

			// Act
			var pipelineFunc = func.ToPipelineFuncAsync(policy);
			var result = await pipelineFunc(1, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsCanceled, Is.True);
			Assert.That(result.FailedPolicyResult.IsCanceled, Is.True);
		}

		[Test]
		public async Task Should_ToPipelineFuncAsync_Still_Return_Failure_When_Default_SimplePolicy_Handles_Exception()
		{
			// Arrange
			Func<int, CancellationToken, Task<int>> func = async (_, __) =>
			{
				await Task.Delay(1);
				throw new InvalidOperationException("boom");
			};

			// Act
			var pipelineFunc = func.ToPipelineFuncAsync(new SimplePolicy());
			var result = await pipelineFunc(1, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedPolicyResult.NoError, Is.False);
		}

		[Test]
		public async Task Should_ToPipelineFuncAsync_ResultHandler_Failure_Stop_Subsequent_Steps()
		{
			// Arrange
			bool secondStepExecuted = false;
			async Task<int> func(int i, CancellationToken _)
			{
				await Task.Delay(1);
				return i;
			}
			var policy = new SimplePolicy().SetPolicyResultFailedIf<int>(_ => true);

			// Act
			var pipeline = AsyncPipelineFuncBuilder
				.StartWith((Func<int, CancellationToken, Task<int>>)func, policy)
				.AddFunc(async (x, _) =>
				{
					await Task.Delay(1);
					secondStepExecuted = true;
					return x.ToString();
				})
				.Build();

			var result = await pipeline(1, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.True);
			Assert.That(secondStepExecuted, Is.False);
		}
	}
}
