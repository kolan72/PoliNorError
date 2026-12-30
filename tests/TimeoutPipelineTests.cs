using NUnit.Framework;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class TimeoutPipelineTests
	{
		private static readonly TimeSpan ShortTimeout = BlockingWorkload.ShortTimeout;
		private static readonly TimeSpan LongTimeout = BlockingWorkload.LongTimeout;
		private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(10);

		private static TimeoutPolicy CreatePermittedPolicy()
			=> new TimeoutPolicy(LongTimeout, Cooldown);

		private static TimeoutPolicy CreatePolicyWithOpenGate()
		{
			var clock = new FakeStopwatchClock();
			var policy = new TimeoutPolicy(ShortTimeout, TimeSpan.FromSeconds(3), clock.Provider);
			using (var work = new BlockingWorkload())
			{
				policy.Handle(work.SyncAction);
			}
			return policy;
		}

		[Test]
		public void Should_Not_Fail_TimeoutPolicy_When_Permitted()
		{
			string func(int i) => i.ToString();

			var permittedResult = PipelineFuncBuilder
				.StartWith((Func<int, string>)func, CreatePermittedPolicy())
				.Build()(1, CancellationToken.None);

			Assert.That(permittedResult.IsFailed, Is.False);
			Assert.That(permittedResult.Result, Is.EqualTo("1"));
			Assert.That(permittedResult.FailedPolicyResult?.FailedReason, Is.Not.EqualTo(PolicyResultFailedReason.UnsupportedPolicy));

			var toPipelineFunc = ((Func<int, string>)func).ToPipelineFunc(CreatePermittedPolicy());
			var directResult = toPipelineFunc(2, CancellationToken.None);

			Assert.That(directResult.IsFailed, Is.False);
			Assert.That(directResult.Result, Is.EqualTo("2"));
		}

		[Test]
		public void Should_Return_Failure_And_NotExecute_NextStep_When_TimeoutPolicy_GateIsOpen()
		{
			var secondStepExecuted = false;
			int func(int i) => i;
			var policy = CreatePolicyWithOpenGate();
			var pipeline = PipelineFuncBuilder
							.StartWith((Func<int, int>)func, policy)
							.AddFunc(x =>
							{
								secondStepExecuted = true;
								return x.ToString();
							})
							.Build();

			var result = pipeline(1, CancellationToken.None);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedPolicyResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
			Assert.That(result.FailedPolicyResult.IsTimeoutOpen(), Is.True);
			Assert.That(result.FailedPolicyResult.GetTimeoutRetryAfter(), Is.EqualTo(TimeSpan.FromSeconds(3)));
			Assert.That(result.IsCanceled, Is.False);
			Assert.That(result.Result, Is.EqualTo(default(string)));
			Assert.That(secondStepExecuted, Is.False);
		}

		[Test]
		public void Should_Return_Failure_And_NotExecute_NextStep_When_TimeoutPolicy_Breaches()
		{
			var secondStepExecuted = false;
			using (var work = new BlockingWorkload())
			{
				int func(int i)
				{
					work.SyncAction();
					return i;
				}

				var pipeline = PipelineFuncBuilder
								.StartWith((Func<int, int>)func, new TimeoutPolicy(ShortTimeout, Cooldown))
								.AddFunc(x =>
								{
									secondStepExecuted = true;
									return x.ToString();
								})
								.Build();

				var result = pipeline(1, CancellationToken.None);

				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.IsCanceled, Is.False);
				Assert.That(result.FailedPolicyResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
				Assert.That(result.FailedPolicyResult.LastError, Is.TypeOf<TimeoutPolicyException>());
				Assert.That(result.FailedPolicyResult.IsTimeoutOpen(), Is.False);
				Assert.That(secondStepExecuted, Is.False);
			}
		}

		[Test]
		public async Task Should_Not_Fail_TimeoutPolicy_Async_When_Permitted()
		{
			Func<int, CancellationToken, Task<string>> func = (i, _) => Task.FromResult(i.ToString());

			var pipeline = AsyncPipelineFuncBuilder
				.StartWith(func, CreatePermittedPolicy())
				.AddFunc(async (x, _) =>
				{
					await Task.Delay(1);
					return x;
				})
				.Build();

			var result = await pipeline(1, CancellationToken.None);

			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo("1"));

			var toPipelineFunc = func.ToPipelineFuncAsync(CreatePermittedPolicy());
			var directResult = await toPipelineFunc(2, CancellationToken.None);

			Assert.That(directResult.IsFailed, Is.False);
			Assert.That(directResult.Result, Is.EqualTo("2"));
		}

		[Test]
		public async Task Should_Return_FailedResult_And_NotExecuteSteps_When_TimeoutPolicy_GateIsOpen_Async()
		{
			bool firstStepExecuted = false;
			bool secondStepExecuted = false;
			async Task<int> func(int x, CancellationToken _)
			{
				await Task.Delay(1);
				firstStepExecuted = true;
				return x;
			}
			var policy = CreatePolicyWithOpenGate();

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

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsCanceled, Is.False);
			Assert.That(result.FailedPolicyResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
			Assert.That(result.FailedPolicyResult.IsTimeoutOpen(), Is.True);
			Assert.That(firstStepExecuted, Is.False);
			Assert.That(secondStepExecuted, Is.False);
		}

		[Test]
		public async Task Should_Return_FailedResult_And_NotExecuteSteps_When_TimeoutPolicy_Breaches_Async()
		{
			bool secondStepExecuted = false;
			using (var work = new BlockingWorkload())
			{
				async Task<int> func(int x, CancellationToken ct)
				{
					await work.AsyncAction(ct);
					return x;
				}

				var pipeline = AsyncPipelineFuncBuilder
					.StartWith((Func<int, CancellationToken, Task<int>>)func, new TimeoutPolicy(ShortTimeout, Cooldown))
					.AddFunc(async (x, _) =>
					{
						await Task.Delay(1);
						secondStepExecuted = true;
						return x.ToString();
					})
					.Build();

				var result = await pipeline(1, CancellationToken.None);

				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.FailedPolicyResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
				Assert.That(result.FailedPolicyResult.LastError, Is.TypeOf<TimeoutPolicyException>());
				Assert.That(secondStepExecuted, Is.False);
			}
		}
	}
}
