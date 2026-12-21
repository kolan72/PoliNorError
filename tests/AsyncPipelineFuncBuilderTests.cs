using NUnit.Framework;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class AsyncPipelineFuncBuilderTests
	{
		[Test]
		public async Task Should_StartWith_BuildDelegateAndReturnSuccessfulResult()
		{
			// Arrange
			async Task<int> func(int x, CancellationToken _)
			{
				await Task.Delay(1);
				return x + 5;
			}

			// Act
			var pipeline = AsyncPipelineFuncBuilder.StartWith((Func<int, CancellationToken, Task<int>>)func).Build();
			var result = await pipeline(7, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo(12));
		}

		[Test]
		public async Task Should_AddFunc_ComposePipelineAndTransformOutput()
		{
			// Arrange
			async Task<int> func1(int x, CancellationToken _)
			{
				await Task.Delay(1);
				return x + 2;
			}

			// Act
			var pipeline = AsyncPipelineFuncBuilder
				.StartWith((Func<int, CancellationToken, Task<int>>)func1)
				.AddFunc(async (x, _) =>
				{
					await Task.Delay(1);
					return x * 3;
				})
				.Build();

			var result = await pipeline(4, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo(18));
		}

		[Test]
		public async Task Should_AddFunc_NotExecuteNextFunc_WhenPreviousStepFails()
		{
			// Arrange
			var expected = new InvalidOperationException("boom");
			var nextCalled = false;

			// Act
			var pipeline = AsyncPipelineFuncBuilder
				.StartWith((int _1, CancellationToken __) => AsyncFunc(_1, __, expected))
				.AddFunc(async (x, _) =>
				{
					await Task.Delay(1);
					nextCalled = true;
					return x * 2;
				})
				.Build();

			var result = await pipeline(10, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.True);
			Assert.That(nextCalled, Is.False);
		}

		[Test]
		public async Task Should_Build_ReturnFuncOfTInCancellationTokenTaskPipelineResult()
		{
			// Arrange
			async Task<string> func(int x, CancellationToken _)
			{
				await Task.Delay(1);
				return x.ToString();
			}

			// Act
			Func<int, CancellationToken, Task<PipelineResult<string>>> pipeline = AsyncPipelineFuncBuilder
				.StartWith((Func<int, CancellationToken, Task<string>>)func)
				.Build();

			var result = await pipeline(5, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo("5"));
		}

		[Test]
		public async Task Should_OnError_SyncProcessor_ReceiveExceptionAndTypedInfo()
		{
			// Arrange
			var expected = new InvalidOperationException("sync-failure");
			Exception receivedException = null;
			ProcessingErrorInfo<int> receivedInfo = null;

			async Task<int> func(int _, CancellationToken __)
			{
				await Task.Delay(1);
				throw expected;
			}

			// Act
			var pipeline = AsyncPipelineFuncBuilder
				.StartWith((Func<int, CancellationToken, Task<int>>)func)
				.OnError((ex, info) =>
				{
					receivedException = ex;
					receivedInfo = info;
				})
				.Build();

			var result = await pipeline(1, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.True);
			Assert.That(receivedException, Is.SameAs(expected));
			Assert.That(receivedInfo, Is.Not.Null);
			Assert.That(receivedInfo.Param, Is.EqualTo(1));
		}

		[Test]
		public async Task Should_OnError_AsyncProcessor_ReceiveExceptionAndTypedInfo()
		{
			// Arrange
			var expected = new InvalidOperationException("async-failure");
			Exception receivedException = null;
			ProcessingErrorInfo<string> receivedInfo = null;

			async Task<int> func(string _, CancellationToken __)
			{
				await Task.Delay(1);
				throw expected;
			}

			// Act
			var pipeline = AsyncPipelineFuncBuilder
				.StartWith((Func<string, CancellationToken, Task<int>>)func)
				.OnError(async (ex, info) =>
				{
					await Task.Delay(1);
					receivedException = ex;
					receivedInfo = info;
				})
				.Build();

			var result = await pipeline("input", CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.True);
			Assert.That(receivedException, Is.SameAs(expected));
			Assert.That(receivedInfo, Is.Not.Null);
			Assert.That(receivedInfo.Param, Is.EqualTo("input"));
		}

		[Test]
		public async Task Should_OnError_WithCancellationToken_ReceiveTokenAndTypedInfo()
		{
			// Arrange
			var expected = new InvalidOperationException("token-failure");
			CancellationToken receivedToken = default;
			ProcessingErrorInfo<int> receivedInfo = null;

			async Task<int> func(int _, CancellationToken __)
			{
				await Task.Delay(1);
				throw expected;
			}

			using (var cts = new CancellationTokenSource())
			{
				var pipeline = AsyncPipelineFuncBuilder
					.StartWith((Func<int, CancellationToken, Task<int>>)func)
					.OnError((Exception _, ProcessingErrorInfo<int> info, CancellationToken token) =>
					{
						receivedInfo = info;
						receivedToken = token;
					})
					.Build();

				// Act
				var result = await pipeline(42, cts.Token);

				// Assert
				Assert.That(result.IsFailed, Is.True);
				Assert.That(receivedInfo, Is.Not.Null);
				Assert.That(receivedInfo.Param, Is.EqualTo(42));
				Assert.That(receivedToken, Is.EqualTo(cts.Token));
			}
		}

		[Test]
		public async Task Should_OnError_AsyncWithCancellationToken_ReceiveTokenAndTypedInfo()
		{
			// Arrange
			var expected = new InvalidOperationException("async-token-failure");
			CancellationToken receivedToken = default;
			ProcessingErrorInfo<int> receivedInfo = null;

			async Task<int> func(int _, CancellationToken __)
			{
				await Task.Delay(1);
				throw expected;
			}

			using (var cts = new CancellationTokenSource())
			{
				var pipeline = AsyncPipelineFuncBuilder
					.StartWith((Func<int, CancellationToken, Task<int>>)func)
					.OnError(async (Exception _, ProcessingErrorInfo<int> info, CancellationToken token) =>
					{
						await Task.Delay(1);
						receivedInfo = info;
						receivedToken = token;
					})
					.Build();

				// Act
				var result = await pipeline(7, cts.Token);

				// Assert
				Assert.That(result.IsFailed, Is.True);
				Assert.That(receivedInfo, Is.Not.Null);
				Assert.That(receivedInfo.Param, Is.EqualTo(7));
				Assert.That(receivedToken, Is.EqualTo(cts.Token));
			}
		}

		[Test]
		public async Task Should_StartWith_ApplyPolicyName_WhenProvided()
		{
			// Act
			var pipeline = AsyncPipelineFuncBuilder.StartWith((Func<int, CancellationToken, Task<int>>)AsyncFunc, "MyAsyncPolicy").Build();
			var result = await pipeline(1, CancellationToken.None);

			// Assert
			Assert.That(result.SucceededPolicyResult.PolicyName, Is.EqualTo("MyAsyncPolicy"));
		}

		private static async Task<int> AsyncFunc(int x, CancellationToken _)
		{
			await Task.Delay(1);
			return x;
		}

#pragma warning disable S1172 // Unused method parameters should be removed
		private static async Task<int> AsyncFunc(int _, CancellationToken __, InvalidOperationException expected)
#pragma warning restore S1172 // Unused method parameters should be removed
		{
			await Task.Delay(1);
			throw expected;
		}

		[Test]
		public async Task Should_StartWith_DefaultToSimplePolicy_WhenPolicyIsNull()
		{
			// Arrange
			async Task<int> func(int x, CancellationToken _)
			{
				await Task.Delay(1);
				return x * 2;
			}

			// Act
			var pipeline = AsyncPipelineFuncBuilder.StartWith((Func<int, CancellationToken, Task<int>>)func, policy: null).Build();
			var result = await pipeline(3, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo(6));
			Assert.That(result.SucceededPolicyResult.PolicyName, Is.EqualTo("SimplePolicy"));
		}

		[Test]
		public async Task Should_ConfigureErrorProcessors_InvokeConfiguredProcessor_WhenExceptionOccurs()
		{
			// Arrange
			var expected = new InvalidOperationException("fail");
			int callCount = 0;
			int capturedParam = -1;

			// Act
			var pipeline = AsyncPipelineFuncBuilder
				.StartWith((int _, CancellationToken __) => AsyncFunc(_, __, expected))
				.ConfigureErrorProcessors(cep => cep.Add((ex, pi) =>
				{
					callCount++;
					capturedParam = pi.Param;
					Assert.That(ex, Is.SameAs(expected));
				}))
				.Build();

			var result = await pipeline(10, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.True);
			Assert.That(callCount, Is.EqualTo(1));
			Assert.That(capturedParam, Is.EqualTo(10));
		}

		[Test]
		public async Task Should_NotExecuteNextStep_When_SimplePolicy_ResultHandler_SetsFailed()
		{
			// Arrange
			bool secondStepExecuted = false;

			var policy = new SimplePolicy().SetPolicyResultFailedIf<int>(_ => true);

			// Act
			var pipeline = AsyncPipelineFuncBuilder
				.StartWith((Func<int, CancellationToken, Task<int>>)AsyncFunc, policy)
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

		[Test]
		public async Task Should_ExecuteSteps_When_RateLimitPolicy_Used_And_Permitted()
		{
			// Arrange
			bool firstStepExecuted = false;
			bool secondStepExecuted = false;
			async Task<int> func(int x, CancellationToken _)
			{
				await Task.Delay(1);
				firstStepExecuted = true;
				return x;
			}
			var policy = new RateLimitPolicy(new DelegateRateLimiter(() => RateLimitResult.Permitted));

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
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo("1"));
			Assert.That(firstStepExecuted, Is.True);
			Assert.That(secondStepExecuted, Is.True);
		}

		[Test]
		public async Task Should_Return_FailedResult_And_NotExecuteSteps_When_RateLimitPolicy_Denied()
		{
			// Arrange
			bool firstStepExecuted = false;
			bool secondStepExecuted = false;
			async Task<int> func(int x, CancellationToken _)
			{
				await Task.Delay(1);
				firstStepExecuted = true;
				return x;
			}
			var policy = new RateLimitPolicy(new DelegateRateLimiter(() => RateLimitResult.Denied()));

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
			Assert.That(result.IsCanceled, Is.False);
			Assert.That(result.FailedPolicyResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
			Assert.That(result.FailedPolicyResult.IsExecutionDenied(), Is.True);
			Assert.That(firstStepExecuted, Is.False);
			Assert.That(secondStepExecuted, Is.False);
		}
	}
}
