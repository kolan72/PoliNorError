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
		private static readonly TimeSpan ShortTimeout = BlockingWorkload.ShortTimeout;
		private static readonly TimeSpan LongTimeout = BlockingWorkload.LongTimeout;
		private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(10);

		[Test]
		public void Should_TimeoutOuter_Impose_One_Budget_On_Whole_Retry_Sequence()
		{
			int attempts = 0;
			var clock = new FakeStopwatchClock();
			var outerPolicy = new RetryPolicy(2).WithWait(TimeSpan.Zero)
				.Then(new TimeoutPolicy(ShortTimeout, TimeSpan.FromMinutes(1), clock.Provider));

			using (var work = new BlockingWorkload())
			{
				var result = outerPolicy.Handle(() =>
				{
					attempts++;
					work.SyncAction();
				});

				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.LastError, Is.TypeOf<TimeoutPolicyException>());
				Assert.That(attempts, Is.EqualTo(1));
				Assert.That(outerPolicy.Handle(() => { }).IsTimeoutOpen(), Is.True);
			}
		}

		[Test]
		public void Should_TimeoutOuter_See_Retry_Recovery_As_Success()
		{
			int attempts = 0;
			var outerPolicy = new RetryPolicy(2).WithWait(TimeSpan.Zero)
				.Then(new TimeoutPolicy(LongTimeout, Cooldown));

			var result = outerPolicy.Handle(() =>
			{
				attempts++;
				if (attempts < 3)
				{
					throw new InvalidOperationException("boom");
				}
			});

			Assert.That(attempts, Is.EqualTo(3));
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.IsSuccess, Is.True);

			bool ran = false;
			var next = outerPolicy.Handle(() => ran = true);
			Assert.That(ran, Is.True);
			Assert.That(next.IsSuccess, Is.True);
		}

		[Test]
		public void Should_RetryOuter_Stop_When_TimeoutOpenException_Is_Excluded()
		{
			int attempts = 0;
			var timeoutPolicy = new TimeoutPolicy(ShortTimeout, Cooldown);
			var outerPolicy = timeoutPolicy.Then(new RetryPolicy(5).WithWait(TimeSpan.Zero).ExcludeError<TimeoutOpenException>());

			using (var work = new BlockingWorkload())
			{
				var result = outerPolicy.Handle(() =>
				{
					attempts++;
					work.SyncAction();
				});

				Assert.That(attempts, Is.EqualTo(1));
				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.ErrorFilterUnsatisfied, Is.True);
				Assert.That(result.LastError, Is.TypeOf<TimeoutOpenException>());
			}
		}

		[Test]
		public void Should_RetryOuter_Burn_Attempts_While_Gate_Is_Open()
		{
			int attempts = 0;
			int delayCalls = 0;
			Exception delayReceivedError = null;
			var timeoutPolicy = new TimeoutPolicy(ShortTimeout, Cooldown);
			var outerPolicy = timeoutPolicy.Then(new RetryPolicy(2).WithWait((attempt, ex) =>
			{
				delayCalls++;
				delayReceivedError = ex;
				return TimeSpan.Zero;
			}));

			using (var work = new BlockingWorkload())
			{
				var result = outerPolicy.Handle(() =>
				{
					attempts++;
					work.SyncAction();
				});

				Assert.That(attempts, Is.EqualTo(1));
				Assert.That(delayCalls, Is.EqualTo(2));
				Assert.That(delayReceivedError, Is.TypeOf<TimeoutOpenException>());
				Assert.That(result.IsFailed, Is.True);
			}
		}

		[Test]
		public void Should_FallbackOuter_Serve_Fallback_When_Timeout_Breach()
		{
			bool ran = false;
			var outerPolicy = new TimeoutPolicy(ShortTimeout, Cooldown)
				.Then(new FallbackPolicy().WithFallbackFunc(() => "fallback"));

			PolicyResult<string> result;
			using (var work = new BlockingWorkload())
			{
				result = outerPolicy.Handle(() =>
				{
					ran = true;
					work.SyncAction();
					return "value";
				});
			}

			Assert.That(ran, Is.True);
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo("fallback"));
		}

		[Test]
		public void Should_FallbackOuter_Serve_Fallback_When_Gate_Is_Open()
		{
			var clock = new FakeStopwatchClock();
			var timeoutPolicy = new TimeoutPolicy(ShortTimeout, Cooldown, clock.Provider);
			using (var work = new BlockingWorkload())
			{
				timeoutPolicy.Handle(work.SyncAction);
			}

			bool ran = false;
			var outerPolicy = timeoutPolicy.Then(new FallbackPolicy().WithFallbackFunc(() => "fallback"));
			var result = outerPolicy.Handle(() =>
			{
				ran = true;
				return "value";
			});

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo("fallback"));
		}

		[Test]
		public void Should_FallbackInner_Be_Covered_By_TimeoutOuter_Budget()
		{
			var timeoutPolicy = new TimeoutPolicy(ShortTimeout, Cooldown);
			var outerPolicy = new FallbackPolicy().WithFallbackFunc(() => "fallback").Then(timeoutPolicy);

			PolicyResult<string> result;
			using (var work = new BlockingWorkload())
			{
				result = outerPolicy.Handle(() =>
				{
					work.SyncAction();
					return "value";
				});
			}

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.LastError, Is.TypeOf<TimeoutPolicyException>());
			Assert.That(result.Result, Is.EqualTo(default(string)));
		}

		[Test]
		public void Should_FallbackInner_Serve_Fallback_Within_TimeoutOuter_Budget()
		{
			var timeoutPolicy = new TimeoutPolicy(LongTimeout, Cooldown);
			var outerPolicy = new FallbackPolicy().WithFallbackFunc(() => "fallback").Then(timeoutPolicy);

			var result = outerPolicy.Handle<string>(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo("fallback"));
		}

		[Test]
		public void Should_TimeoutOuter_GateWholeCollection_Once()
		{
			int calls = 0;
			var collection = PolicyCollection.Create(new SimplePolicy(), new SimplePolicy());
			var outerPolicy = collection.Then(new TimeoutPolicy(ShortTimeout, Cooldown));

			using (var work = new BlockingWorkload())
			{
				var result = outerPolicy.Handle(() =>
				{
					calls++;
					work.SyncAction();
				});

				Assert.That(calls, Is.EqualTo(1));
				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.LastError, Is.TypeOf<TimeoutPolicyException>());
				Assert.That(result.WrappedPolicyResults, Is.Empty);
			}
		}

		[Test]
		public async Task Should_TimeoutOuter_Impose_One_Budget_On_Whole_Retry_Sequence_Async()
		{
			int attempts = 0;
			var outerPolicy = new RetryPolicy(2).WithWait(TimeSpan.Zero)
				.Then(new TimeoutPolicy(ShortTimeout, TimeSpan.FromMinutes(1)));

			using (var work = new BlockingWorkload())
			{
				Func<CancellationToken, Task> func = async ct =>
				{
					attempts++;
					await work.AsyncAction(ct);
				};

				var result = await outerPolicy.HandleAsync(func);

				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.LastError, Is.TypeOf<TimeoutPolicyException>());
				Assert.That(attempts, Is.EqualTo(1));
			}
		}

		[Test]
		public async Task Should_FallbackOuter_Serve_Fallback_When_Timeout_Breach_Async()
		{
			bool ran = false;
			var outerPolicy = new TimeoutPolicy(ShortTimeout, Cooldown)
				.Then(new FallbackPolicy().WithFallbackFunc(() => "fallback"));

			PolicyResult<string> result;
			using (var work = new BlockingWorkload())
			{
				Func<CancellationToken, Task<string>> func = async ct =>
				{
					ran = true;
					await work.AsyncAction(ct);
					return "value";
				};
				result = await outerPolicy.HandleAsync(func);
			}

			Assert.That(ran, Is.True);
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Result, Is.EqualTo("fallback"));
		}
	}
}
