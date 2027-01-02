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
		private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(60);

		private sealed class SyncDelegateGate : IDisposable
		{
			private readonly ManualResetEventSlim _release = new ManualResetEventSlim(false);
			private readonly CountdownEvent _completed;

			public SyncDelegateGate(int expectedBlocks = 1)
			{
				_completed = new CountdownEvent(expectedBlocks);
			}

			public void BlockUntilReleased()
			{
				try
				{
					_release.Wait(TimeSpan.FromSeconds(10));
				}
				finally
				{
					_completed.Signal();
				}
			}

			public void ReleaseAndWait()
			{
				_release.Set();
				Assert.That(_completed.Wait(TimeSpan.FromSeconds(5)), Is.True,
					"Abandoned delegate did not finish after release.");
			}

			public void Dispose()
			{
				_release.Set();
				_completed.Dispose();
				_release.Dispose();
			}
		}

		private static TimeSpan GenerousTimeout() => TimeSpan.FromSeconds(10);

		[Test]
		public void Should_OuterRetry_ReRun_Delegate_And_Receive_Public_TimeoutRejectedException_When_Inner_TimesOut()
		{
			int attempts = 0;
			var outer = new TimeoutPolicy(ShortTimeout)
				.Then(new RetryPolicy(1).WithWait(TimeSpan.Zero));

			using (var gate = new SyncDelegateGate(2))
			{
				var result = outer.Handle(() =>
				{
					Interlocked.Increment(ref attempts);
					gate.BlockUntilReleased();
				});

				gate.ReleaseAndWait();

				Assert.That(attempts, Is.EqualTo(2));
				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
				Assert.That(result.IsTimeoutRejected(), Is.False);
				Assert.That(result.Errors.OfType<TimeoutRejectedException>().Count(), Is.EqualTo(2));
				Assert.That(result.Errors.OfType<TimeoutRejectedExceptionInner>(), Is.Empty);
			}
		}

		[Test]
		public void Should_OuterFallback_Run_When_Inner_Times_Out()
		{
			bool fallbackRan = false;
			var outer = new TimeoutPolicy(ShortTimeout)
				.Then(new FallbackPolicy().WithFallbackAction(() => fallbackRan = true));

			using (var gate = new SyncDelegateGate())
			{
				var result = outer.Handle(() => gate.BlockUntilReleased());
				gate.ReleaseAndWait();

				Assert.That(fallbackRan, Is.True);
				Assert.That(result.IsTimeoutRejected(), Is.False);
				Assert.That(result.IsFailed, Is.False);
				Assert.That(result.Errors.OfType<TimeoutRejectedException>().Count(), Is.EqualTo(1));
				Assert.That(result.Errors.OfType<TimeoutRejectedExceptionInner>(), Is.Empty);
			}
		}

		[Test]
		public async Task Should_LinkedToken_Cancel_InnerRetry_When_Timeout_Is_Outer_Async()
		{
			int attempts = 0;
			var outer = new RetryPolicy(5)
				.WithWait(TimeSpan.Zero)
				.Then(new TimeoutPolicy(ShortTimeout));

			var result = await outer.HandleAsync(async ct =>
			{
				attempts++;
				await Task.Delay(System.Threading.Timeout.Infinite, ct);
			});

			Assert.That(result.IsTimeoutRejected(), Is.True);
			// The deadline token reached the inner retry, so it classified the cancellation
			// instead of retrying.
			Assert.That(attempts, Is.EqualTo(1));
			Assert.That(result.Errors.Count(), Is.EqualTo(1));
			Assert.That(result.Errors.Single(), Is.TypeOf<TimeoutRejectedException>());
			Assert.That(result.Errors.OfType<TimeoutRejectedExceptionInner>(), Is.Empty);
		}

		[Test]
		public void Should_Timeout_With_InnerRetry_As_Outer_Sync()
		{
			int attempts = 0;
			var outer = new RetryPolicy(5)
				.WithWait(TimeSpan.Zero)
				.Then(new TimeoutPolicy(ShortTimeout));

			using (var gate = new SyncDelegateGate())
			{
				var result = outer.Handle(() =>
				{
					Interlocked.Increment(ref attempts);
					gate.BlockUntilReleased();
				});

				gate.ReleaseAndWait();

				Assert.That(result.IsTimeoutRejected(), Is.True);
				Assert.That(attempts, Is.EqualTo(1));
			}
		}

		[Test]
		public async Task Should_Continue_Sequential_Chain_After_Timeout()
		{
			int calls = 0;
			var firstCallStarted = new ManualResetEventSlim(false);
			var collection = PolicyCollection.Create(new TimeoutPolicy(ShortTimeout), new SimplePolicy());

			using (var gate = new SyncDelegateGate())
			using (firstCallStarted)
			{
				var handleTask = Task.Run(() => collection.HandleDelegate(() =>
				{
					if (Interlocked.Increment(ref calls) == 1)
					{
						firstCallStarted.Set();
						gate.BlockUntilReleased();
					}
				}));

				Assert.That(firstCallStarted.Wait(TimeSpan.FromSeconds(5)), Is.True,
					"The timed-out delegate did not start.");

				var result = await handleTask;
				gate.ReleaseAndWait();

				Assert.That(calls, Is.EqualTo(2));
				Assert.That(result.PolicyDelegateResults.Count(), Is.EqualTo(2));
				Assert.That(result.PolicyDelegatesUnused, Is.Empty);

				var timeoutResult = result.PolicyDelegateResults.First().Result;
				Assert.That(timeoutResult.IsTimeoutRejected(), Is.True);
			}
		}

		[Test]
		public async Task Should_Continue_Sequential_Chain_After_Timeout_Async()
		{
			int calls = 0;
			Func<CancellationToken, Task> func = async ct =>
			{
				calls++;
				await Task.Delay(300, ct);
			};

			var collection = PolicyDelegateCollection.Create(
				new TimeoutPolicy(ShortTimeout).ToPolicyDelegate(func),
				new SimplePolicy().ToPolicyDelegate(func));

			var result = await collection.HandleAllAsync();

			Assert.That(calls, Is.EqualTo(2));
			Assert.That(result.PolicyDelegateResults.Count(), Is.EqualTo(2));
			Assert.That(result.PolicyDelegatesUnused, Is.Empty);
			Assert.That(result.PolicyDelegateResults.First().Result.IsTimeoutRejected(), Is.True);
		}

		[Test]
		public void Should_Fail_Pipeline_Step_With_Timeout_Sync()
		{
			using (var gate = new SyncDelegateGate())
			{
				Func<int, string> func = i =>
				{
					gate.BlockUntilReleased();
					return i.ToString();
				};

				var pipeline = PipelineFuncBuilder.StartWith(func, new TimeoutPolicy(ShortTimeout)).Build();
				var result = pipeline(42, CancellationToken.None);
				gate.ReleaseAndWait();

				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.Result, Is.EqualTo(default(string)));
				Assert.That(result.FailedPolicyResult.IsTimeoutRejected(), Is.True);
			}
		}

		[Test]
		public async Task Should_Fail_Pipeline_Step_With_Timeout_Async()
		{
			Func<int, CancellationToken, Task<string>> func = async (i, ct) =>
			{
				await Task.Delay(300, ct);
				return i.ToString();
			};

			var pipeline = AsyncPipelineFuncBuilder.StartWith(func, new TimeoutPolicy(ShortTimeout)).Build();
			var result = await pipeline(42, CancellationToken.None);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.Result, Is.EqualTo(default(string)));
			Assert.That(result.FailedPolicyResult.IsTimeoutRejected(), Is.True);
		}

		[Test]
		public async Task Should_Not_Misclassify_Nested_Timeout_As_Its_Own_When_Outer_Deadline_Did_Not_Fire()
		{
			// Inner = short deadline, outer = generous deadline: the inner timeout surfaces to the
			// outer policy as an ordinary public TimeoutRejectedException, not as the outer's own Timeout.
			var outer = new TimeoutPolicy(ShortTimeout)
				.Then(new TimeoutPolicy(TimeSpan.FromSeconds(10)));

			var result = await outer.HandleAsync(_ => Task.Delay(TimeSpan.FromSeconds(5)));

			Assert.That(result.IsTimeoutRejected(), Is.False);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.Errors.OfType<TimeoutRejectedException>().Count(), Is.EqualTo(1));
			Assert.That(result.Errors.OfType<TimeoutRejectedExceptionInner>(), Is.Empty);
		}

		[Test]
		public void Should_Propagate_PolicyName_To_Result()
		{
			var defaultNamed = new TimeoutPolicy(TimeSpan.FromSeconds(1));
			Assert.That(defaultNamed.PolicyName, Is.EqualTo("TimeoutPolicy"));

			var named = new TimeoutPolicy(ShortTimeout).WithPolicyName("Deadline");
			using (var gate = new SyncDelegateGate())
			{
				var result = named.Handle(() => gate.BlockUntilReleased());
				gate.ReleaseAndWait();

				Assert.That(result.PolicyName, Is.EqualTo("Deadline"));
				Assert.That(result.IsTimeoutRejected(), Is.True);
			}
		}

		[Test]
		public async Task Should_Record_Wrapped_Policy_Results_When_Timeout_Is_Outer_And_Delegate_Succeeds()
		{
			bool innerRan = false;
			var outer = new SimplePolicy().Then(new TimeoutPolicy(GenerousTimeout()));

			var result = await outer.HandleAsync(_ =>
			{
				innerRan = true;
				return Task.CompletedTask;
			});

			Assert.That(innerRan, Is.True);
			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.IsTimeoutRejected(), Is.False);
			Assert.That(result.WrappedPolicyResults, Is.Not.Null);
			Assert.That(result.WrappedPolicyResults.Count(), Is.EqualTo(1));
		}

		[Test]
		public async Task Should_Snapshot_WrappedPolicyResults_When_Outer_Timeout_Abandons_Inner_Policy()
		{
			var innerFinished = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
			var inner = new SimplePolicy();
			var outer = inner.Then(new TimeoutPolicy(ShortTimeout));

			var result = await outer.HandleAsync(async _ =>
			{
				await Task.Delay(300);
				innerFinished.TrySetResult(null);
			});

			Assert.That(result.IsTimeoutRejected(), Is.True);
			var snapshot = result.WrappedPolicyResults.ToList();
			var countAtReturn = snapshot.Count;

			Assert.That(innerFinished.Task.Wait(TimeSpan.FromSeconds(5)), Is.True);
			await Task.Delay(200);

			Assert.That(result.WrappedPolicyResults.ToList().Count, Is.EqualTo(countAtReturn));
			Assert.DoesNotThrow(() =>
			{
				foreach (var wrapped in result.WrappedPolicyResults)
				{
					_ = wrapped;
				}
			});
		}
	}
}
