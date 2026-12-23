using NUnit.Framework;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class CircuitBreakerPipelineTests
	{
		[Test]
		public void Should_Not_Fail_CircuitBreakerPolicy_When_Permitted()
		{
			string func(int i) => i.ToString();

			var permittedResult = PipelineFuncBuilder
				.StartWith((Func<int, string>)func, new CircuitBreakerPolicy(FakeCircuitBreaker.Permitted()))
				.Build()(1, CancellationToken.None);

			Assert.That(permittedResult.IsFailed, Is.False);
			Assert.That(permittedResult.Result, Is.EqualTo("1"));
			Assert.That(permittedResult.FailedPolicyResult?.FailedReason, Is.Not.EqualTo(PolicyResultFailedReason.UnsupportedPolicy));

			var toPipelineFunc = ((Func<int, string>)func).ToPipelineFunc(new CircuitBreakerPolicy(FakeCircuitBreaker.Permitted()));
			var directResult = toPipelineFunc(2, CancellationToken.None);

			Assert.That(directResult.IsFailed, Is.False);
			Assert.That(directResult.Result, Is.EqualTo("2"));
		}

		[Test]
		public void Should_Return_Failure_And_NotExecute_NextStep_When_CircuitBreakerPolicy_IsOpen()
		{
			// Arrange
			var secondStepExecuted = false;
			int func(int i) => i;
			var policy = new CircuitBreakerPolicy(FakeCircuitBreaker.Denied(TimeSpan.FromSeconds(3)));
			var pipeline = PipelineFuncBuilder
							.StartWith((Func<int, int>)func, policy)
							.AddFunc(x =>
							{
								secondStepExecuted = true;
								return x.ToString();
							})
							.Build();

			// Act
			var result = pipeline(1, CancellationToken.None);

			// Assert
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedPolicyResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
			Assert.That(result.FailedPolicyResult.IsCircuitBreakerOpen(), Is.True);
			Assert.That(result.FailedPolicyResult.GetCircuitBreakerRetryAfter(), Is.EqualTo(TimeSpan.FromSeconds(3)));
			Assert.That(result.IsCanceled, Is.False);
			Assert.That(result.Result, Is.EqualTo(default(string)));
			Assert.That(secondStepExecuted, Is.False);
		}

		[Test]
		public async Task Should_Not_Fail_CircuitBreakerPolicy_Async_When_Permitted()
		{
			Func<int, CancellationToken, Task<string>> func = (i, _) => Task.FromResult(i.ToString());

			var pipeline = AsyncPipelineFuncBuilder
				.StartWith(func, new CircuitBreakerPolicy(FakeCircuitBreaker.Permitted()))
				.AddFunc(async (x, _) =>
				{
					await Task.Delay(1);
					return x;
				})
				.Build();

			var result = await pipeline(1, CancellationToken.None);

			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo("1"));

			var toPipelineFunc = func.ToPipelineFuncAsync(new CircuitBreakerPolicy(FakeCircuitBreaker.Permitted()));
			var directResult = await toPipelineFunc(2, CancellationToken.None);

			Assert.That(directResult.IsFailed, Is.False);
			Assert.That(directResult.Result, Is.EqualTo("2"));
		}

		[Test]
		public async Task Should_Return_FailedResult_And_NotExecuteSteps_When_CircuitBreakerPolicy_IsOpen_Async()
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
			var policy = new CircuitBreakerPolicy(FakeCircuitBreaker.Denied());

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
			Assert.That(result.FailedPolicyResult.IsCircuitBreakerOpen(), Is.True);
			Assert.That(firstStepExecuted, Is.False);
			Assert.That(secondStepExecuted, Is.False);
		}
	}
}
