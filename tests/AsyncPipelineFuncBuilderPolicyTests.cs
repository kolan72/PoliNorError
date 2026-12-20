using NUnit.Framework;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class AsyncPipelineFuncBuilderPolicyTests
	{
		[Test]
		public async Task Should_StartWithRetry_RetryAsyncFailuresAndSucceed()
		{
			// Arrange
			int callCount = 0;
			async Task<int> func(string s, CancellationToken _)
			{
				await Task.Delay(1);
				callCount++;
				if (callCount < 3)
				{
					throw new InvalidOperationException("Simulated failure");
				}
				return s.Length;
			}

			// Act
			var pipeline = AsyncPipelineFuncBuilder
				.StartWithRetry((Func<string, CancellationToken, Task<int>>)func, retryCount: 5)
				.Build();

			var result = await pipeline("test", CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo(4));
			Assert.That(callCount, Is.EqualTo(3));
		}

		[Test]
		public async Task Should_StartWithInfiniteRetry_RetryUntilSuccess()
		{
			// Arrange
			int callCount = 0;
			async Task<int> func(string s, CancellationToken _)
			{
				await Task.Delay(1);
				callCount++;
				if (callCount < 5)
				{
					throw new InvalidOperationException($"Attempt {callCount} failed");
				}
				return s.Length;
			}

			// Act
			var pipeline = AsyncPipelineFuncBuilder
				.StartWithInfiniteRetry((Func<string, CancellationToken, Task<int>>)func)
				.Build();

			var result = await pipeline("test", CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo(4));
			Assert.That(callCount, Is.EqualTo(5));
		}

		[Test]
		public async Task Should_StartWithFallback_UseAsyncFallback_WhenMainFunctionFails()
		{
			// Arrange
			int fallbackCallCount = 0;

			// Act
			var pipeline = AsyncPipelineFuncBuilder
				.StartWithFallback((Func<string, CancellationToken, Task<int>>)Func1, async () =>
				{
					await Task.Delay(1);
					fallbackCallCount++;
					return 42;
				})
				.Build();

			var result = await pipeline("test", CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo(42));
			Assert.That(fallbackCallCount, Is.EqualTo(1));
		}

		[Test]
		public async Task Should_StartWithFallback_WithCancellationToken_PassNotCanceledTokenToFallback()
		{
			// Arrange
			bool tokenWasCanceled = true;

			using (var cts = new CancellationTokenSource())
			{
				// Act
				var pipeline = AsyncPipelineFuncBuilder
					.StartWithFallback((Func<string, CancellationToken, Task<int>>)Func1, async ct =>
					{
						await Task.Delay(1);
						tokenWasCanceled = ct.IsCancellationRequested;
						return 555;
					})
					.Build();

				var result = await pipeline("test", cts.Token);

				// Assert
				Assert.That(result.IsFailed, Is.False);
				Assert.That(result.Result, Is.EqualTo(555));
				Assert.That(tokenWasCanceled, Is.False);
			}
		}

		[Test]
		public async Task Should_AddFuncWithRetry_RetryOnFailure()
		{
			// Arrange
			int callCount = 0;
			async Task<string> func0(int i, CancellationToken _)
			{
				await Task.Delay(1);
				return i.ToString();
			}
			async Task<int> func1(string s, CancellationToken _)
			{
				await Task.Delay(1);
				callCount++;
				if (callCount < 2)
				{
					throw new InvalidOperationException("Simulated failure");
				}
				return s.Length;
			}

			// Act
			var pipeline = AsyncPipelineFuncBuilder
				.StartWith((Func<int, CancellationToken, Task<string>>)func0)
				.AddFuncWithRetry(func1, 5)
				.Build();

			var result = await pipeline(10, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo(2));
			Assert.That(callCount, Is.EqualTo(2));
		}

		[Test]
		public async Task Should_AddFuncWithRetry_WithRetryDelay_RetryTransientFailures()
		{
			// Arrange
			int callCount = 0;
			async Task<int> func0(int i, CancellationToken _)
			{
				await Task.Delay(1);
				return i + 1;
			}
			async Task<int> func1(int i, CancellationToken _)
			{
				await Task.Delay(1);
				callCount++;
				if (callCount < 3)
				{
					throw new InvalidOperationException("Transient failure");
				}
				return i * 2;
			}

			// Act
			var pipeline = AsyncPipelineFuncBuilder
				.StartWith((Func<int, CancellationToken, Task<int>>)func0)
				.AddFuncWithRetry(func1, retryCount: 3, retryDelay: ConstantRetryDelay.Create(TimeSpan.Zero))
				.Build();

			var result = await pipeline(4, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo(10));
			Assert.That(callCount, Is.EqualTo(3));
		}

		[Test]
		public async Task Should_AddFuncWithInfiniteRetry_RetryUntilSuccess()
		{
			// Arrange
			int callCount = 0;
			async Task<int> func0(int i, CancellationToken _)
			{
				await Task.Delay(1);
				return i;
			}
			async Task<int> func1(int i, CancellationToken _)
			{
				await Task.Delay(1);
				callCount++;
				if (callCount < 4)
				{
					throw new InvalidOperationException("Retry me");
				}
				return i * 2;
			}

			// Act
			var pipeline = AsyncPipelineFuncBuilder
				.StartWith((Func<int, CancellationToken, Task<int>>)func0)
				.AddFuncWithInfiniteRetry(func1)
				.Build();

			var result = await pipeline(5, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo(10));
			Assert.That(callCount, Is.EqualTo(4));
		}

		[Test]
		public async Task Should_AddFuncWithFallback_UseAsyncFallback_OnLaterStep()
		{
			// Arrange
			async Task<string> func0(int i, CancellationToken _)
			{
				await Task.Delay(1);
				return i.ToString();
			}
			async Task<int> func1(string _, CancellationToken __)
			{
				await Task.Delay(1);
				throw new InvalidOperationException("Always fails");
			}

			// Act
			var pipeline = AsyncPipelineFuncBuilder
				.StartWith((Func<int, CancellationToken, Task<string>>)func0)
				.AddFuncWithFallback(func1, () => Task.FromResult(42))
				.Build();

			var result = await pipeline(1, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo(42));
		}

		[Test]
		public async Task Should_AddFuncWithFallback_WithCancellationToken_ReceiveCallerToken()
		{
			// Arrange
			CancellationToken capturedToken = default;
			async Task<string> func0(int i, CancellationToken _)
			{
				await Task.Delay(1);
				return i.ToString();
			}

			using (var cts = new CancellationTokenSource())
			{
				// Act
				var pipeline = AsyncPipelineFuncBuilder
					.StartWith((Func<int, CancellationToken, Task<string>>)func0)
					.AddFuncWithFallback(Func1, async ct =>
					{
						await Task.Delay(1);
						capturedToken = ct;
						return 100;
					})
					.Build();

				var result = await pipeline(1, cts.Token);

				// Assert
				Assert.That(result.IsFailed, Is.False);
				Assert.That(result.Result, Is.EqualTo(100));
				Assert.That(capturedToken, Is.EqualTo(cts.Token));
			}
		}

		private static async Task<int> Func1(string _, CancellationToken __)
		{
			await Task.Delay(1);
			throw new InvalidOperationException("Main failed");
		}

		[Test]
		public async Task Should_StartWith_FallbackPolicyConfiguredWithAsyncFallbackFunc_UseAsyncFallback()
		{
			// Arrange
			var policy = new FallbackPolicy().WithAsyncFallbackFunc(() => Task.FromResult(42));

			// Act
			var pipeline = AsyncPipelineFuncBuilder.StartWith((Func<string, CancellationToken, Task<int>>)Func1, policy).Build();
			var result = await pipeline("test", CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo(42));
		}

		[Test]
		public async Task Should_PassCancellationToken_ToStepDelegates()
		{
			// Arrange
			CancellationToken capturedToken1 = default;
			CancellationToken capturedToken2 = default;

			using (var cts = new CancellationTokenSource())
			{
				async Task<int> func1(int x, CancellationToken ct)
				{
					await Task.Delay(1);
					capturedToken1 = ct;
					return x + 1;
				}
				async Task<int> func2(int x, CancellationToken ct)
				{
					await Task.Delay(1);
					capturedToken2 = ct;
					return x * 2;
				}

				// Act
				var pipeline = AsyncPipelineFuncBuilder
					.StartWith((Func<int, CancellationToken, Task<int>>)func1)
					.AddFunc(func2)
					.Build();

				var result = await pipeline(1, cts.Token);

				// Assert
				Assert.That(result.IsFailed, Is.False);
				Assert.That(result.Result, Is.EqualTo(4));
				Assert.That(capturedToken1, Is.EqualTo(cts.Token));
				Assert.That(capturedToken2, Is.EqualTo(cts.Token));
			}
		}
	}
}
