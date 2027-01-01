using NUnit.Framework;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class TimeoutPolicyCompositionTests
	{
		[Test]
		public async Task Should_Continue_PolicyCollection_Chain_After_Timeout()
		{
			int attempts = 0;
			var collection = PolicyCollection.Create(new TimeoutPolicy(TimeSpan.FromMilliseconds(100)), new SimplePolicy());

			var result = await collection.HandleDelegateAsync(async ct =>
			{
				attempts++;
				if (attempts == 1)
				{
					await Task.Delay(TimeSpan.FromSeconds(10), ct);
				}
			});

			Assert.That(attempts, Is.EqualTo(2));
			Assert.That(result.PolicyDelegateResults.Count(), Is.EqualTo(2));
			Assert.That(result.PolicyDelegateResults.First().Result.IsTimeoutRejected(), Is.True);
			Assert.That(result.LastPolicyResult.IsFailed, Is.False);
			Assert.That(result.IsFailed, Is.False);
		}

		[Test]
		public void Should_Continue_PolicyCollection_Chain_After_Timeout_Sync()
		{
			using (var release = new ManualResetEventSlim(false))
			using (var finished = new ManualResetEventSlim(false))
			{
				int attempts = 0;
				var collection = PolicyCollection.Create(new TimeoutPolicy(TimeSpan.FromMilliseconds(100)), new SimplePolicy());

				var result = collection.HandleDelegate(() =>
				{
					attempts++;
					if (attempts == 1)
					{
						release.Wait(TimeSpan.FromSeconds(10));
						finished.Set();
					}
				});

				Assert.That(attempts, Is.EqualTo(2));
				Assert.That(result.PolicyDelegateResults.Count(), Is.EqualTo(2));
				Assert.That(result.PolicyDelegateResults.First().Result.IsTimeoutRejected(), Is.True);
				Assert.That(result.LastPolicyResult.IsFailed, Is.False);

				release.Set();
				Assert.That(finished.Wait(TimeSpan.FromSeconds(2)), Is.True);
			}
		}

		[Test]
		public async Task Should_Rethrow_TimeoutRejectedException_To_Outer_Policy()
		{
			bool outerSawTimeout = false;
			var outer = new SimplePolicy();
			outer.WithErrorProcessorOf(ex => outerSawTimeout = ex is TimeoutRejectedException);
			var policy = outer.WrapPolicy(new TimeoutPolicy(TimeSpan.FromMilliseconds(100)));

			var result = await policy.HandleAsync(async ct => await Task.Delay(TimeSpan.FromSeconds(10), ct));

			Assert.That(outerSawTimeout, Is.True);
			Assert.That(result.LastError, Is.TypeOf<TimeoutRejectedException>());
			Assert.That(result.Errors.OfType<TimeoutRejectedException>().Any(), Is.True);
		}

		[Test]
		public async Task Should_Outer_Timeout_Cancel_Inner_RetryPolicy_And_Report_Timeout()
		{
			int attempts = 0;
			var inner = new RetryPolicy(3);
			var policy = inner.Then(new TimeoutPolicy(TimeSpan.FromMilliseconds(100)));

			var result = await policy.HandleAsync(async ct =>
			{
				attempts++;
				await Task.Delay(TimeSpan.FromSeconds(10), ct);
			});

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.Timeout));
			Assert.That(result.IsTimeoutRejected(), Is.True);
			Assert.That(attempts, Is.EqualTo(1));
			Assert.That(result.UnprocessedError, Is.TypeOf<TimeoutRejectedException>());
		}

		[Test]
		public async Task Should_Not_Treat_Inner_Timeout_As_Outer_Policy_Timeout_When_Outer_Deadline_Does_Not_Fire()
		{
			int errorProcessorCalls = 0;
			var inner = new TimeoutPolicy(TimeSpan.FromMilliseconds(100));
			var outer = new TimeoutPolicy(TimeSpan.FromSeconds(5));
			var policy = inner.Then(outer);
			policy.WithErrorProcessorOf(ex =>
			{
				if (ex is TimeoutRejectedException)
				{
					errorProcessorCalls++;
				}
			});

			var result = await policy.HandleAsync(async ct => await Task.Delay(TimeSpan.FromSeconds(10), ct));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsTimeoutRejected(), Is.False);
			Assert.That(result.LastError, Is.TypeOf<TimeoutRejectedException>());
			Assert.That(errorProcessorCalls, Is.EqualTo(1));
		}

		[Test]
		public async Task Should_Support_TimeoutPolicy_In_Async_Pipeline()
		{
			Func<int, CancellationToken, Task<int>> func = async (i, ct) =>
			{
				await Task.Delay(TimeSpan.FromSeconds(10), ct);
				return i;
			};

			var pipeline = AsyncPipelineFuncBuilder
				.StartWith(func, new TimeoutPolicy(TimeSpan.FromMilliseconds(100)))
				.Build();

			var result = await pipeline(1, CancellationToken.None);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedPolicyResult.IsTimeoutRejected(), Is.True);
			Assert.That(result.Result, Is.EqualTo(default(int)));
		}

		[Test]
		public void Should_Support_TimeoutPolicy_In_Sync_Pipeline()
		{
			using (var release = new ManualResetEventSlim(false))
			using (var finished = new ManualResetEventSlim(false))
			{
				Func<int, int> func = i =>
				{
					release.Wait(TimeSpan.FromSeconds(10));
					finished.Set();
					return i;
				};

				var pipeline = func.ToPipelineFunc(new TimeoutPolicy(TimeSpan.FromMilliseconds(100)));
				var result = pipeline(1, CancellationToken.None);

				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.FailedPolicyResult.IsTimeoutRejected(), Is.True);
				Assert.That(result.Result, Is.EqualTo(default(int)));

				release.Set();
				Assert.That(finished.Wait(TimeSpan.FromSeconds(2)), Is.True);
			}
		}
	}
}
