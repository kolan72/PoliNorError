using NUnit.Framework;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class TimeoutPolicyChainStopTests
	{
		private static readonly TimeSpan ShortTimeout = BlockingWorkload.ShortTimeout;
		private static readonly TimeSpan LongTimeout = BlockingWorkload.LongTimeout;
		private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(10);

		private static TimeoutPolicy CreatePolicyWithOpenGate()
		{
			var clock = new FakeStopwatchClock();
			var policy = new TimeoutPolicy(ShortTimeout, Cooldown, clock.Provider);
			using (var work = new BlockingWorkload())
			{
				policy.Handle(work.SyncAction);
			}
			return policy;
		}

		private static TimeoutPolicy CreatePermittedPolicy()
			=> new TimeoutPolicy(LongTimeout, Cooldown);

		[Test]
		public void Should_Stop_PolicyCollection_Chain_When_GateIsOpen()
		{
			bool ran = false;
			var collection = PolicyCollection.Create(CreatePolicyWithOpenGate(), new SimplePolicy());

			var result = collection.HandleDelegate(() => ran = true);

			Assert.That(ran, Is.False);
			Assert.That(result.PolicyDelegateResults.Count(), Is.EqualTo(1));
			Assert.That(result.PolicyDelegatesUnused.Count(), Is.EqualTo(1));
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.LastPolicyResult.IsTimeoutOpen(), Is.True);
			Assert.That(result.LastPolicyResultFailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
		}

		[Test]
		public async Task Should_Stop_PolicyCollection_Chain_Async_When_GateIsOpen()
		{
			bool ran = false;
			var collection = PolicyCollection.Create(CreatePolicyWithOpenGate(), new SimplePolicy());

			var result = await collection.HandleDelegateAsync(async ct =>
			{
				await Task.Yield();
				ran = true;
			});

			Assert.That(ran, Is.False);
			Assert.That(result.PolicyDelegateResults.Count(), Is.EqualTo(1));
			Assert.That(result.PolicyDelegatesUnused.Count(), Is.EqualTo(1));
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.LastPolicyResult.IsTimeoutOpen(), Is.True);
		}

		[Test]
		public void Should_Stop_PolicyCollection_Typed_Chain_When_GateIsOpen()
		{
			bool ran = false;
			var collection = PolicyCollection.Create(CreatePolicyWithOpenGate(), new SimplePolicy());

			var result = collection.HandleDelegate(() =>
			{
				ran = true;
				return 42;
			});

			Assert.That(ran, Is.False);
			Assert.That(result.PolicyDelegateResults.Count(), Is.EqualTo(1));
			Assert.That(result.PolicyDelegatesUnused.Count(), Is.EqualTo(1));
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.LastPolicyResult.IsTimeoutOpen(), Is.True);
			Assert.That(result.Result, Is.EqualTo(default(int)));
		}

		[Test]
		public void Should_Stop_PolicyDelegateCollection_Chain_When_GateIsOpen()
		{
			bool ran = false;
			Action action = () => ran = true;

			var collection = PolicyDelegateCollection.Create(
				CreatePolicyWithOpenGate().ToPolicyDelegate(action),
				new SimplePolicy().ToPolicyDelegate(action));

			var result = collection.HandleAll();

			Assert.That(ran, Is.False);
			Assert.That(result.PolicyDelegateResults.Count(), Is.EqualTo(1));
			Assert.That(result.PolicyDelegatesUnused.Count(), Is.EqualTo(1));
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.LastPolicyResultFailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
		}

		[Test]
		public async Task Should_Stop_PolicyDelegateCollection_Chain_Async_When_GateIsOpen()
		{
			bool ran = false;
			Func<CancellationToken, Task> func = async ct =>
			{
				await Task.Yield();
				ran = true;
			};

			var collection = PolicyDelegateCollection.Create(
				CreatePolicyWithOpenGate().ToPolicyDelegate(func),
				new SimplePolicy().ToPolicyDelegate(func));

			var result = await collection.HandleAllAsync();

			Assert.That(ran, Is.False);
			Assert.That(result.PolicyDelegateResults.Count(), Is.EqualTo(1));
			Assert.That(result.PolicyDelegatesUnused.Count(), Is.EqualTo(1));
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.LastPolicyResultFailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
		}

		[Test]
		public async Task Should_Stop_PolicyDelegateCollection_Typed_Chain_Async_When_GateIsOpen()
		{
			bool ran = false;
			Func<CancellationToken, Task<int>> func = async ct =>
			{
				await Task.Yield();
				ran = true;
				return 42;
			};

			var collection = PolicyDelegateCollection<int>.Create(
				CreatePolicyWithOpenGate().ToPolicyDelegate(func),
				new SimplePolicy().ToPolicyDelegate(func));

			var result = await collection.HandleAllAsync();

			Assert.That(ran, Is.False);
			Assert.That(result.PolicyDelegateResults.Count(), Is.EqualTo(1));
			Assert.That(result.PolicyDelegatesUnused.Count(), Is.EqualTo(1));
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.LastPolicyResultFailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
			Assert.That(result.Result, Is.EqualTo(default(int)));
		}

		[Test]
		public void Should_Handle_Delegate_And_Stop_After_Success_When_GatePermits()
		{
			bool ran = false;
			var collection = PolicyCollection.Create(CreatePermittedPolicy(), new SimplePolicy());

			var result = collection.HandleDelegate(() => ran = true);

			Assert.That(ran, Is.True);
			Assert.That(result.PolicyDelegateResults.Count(), Is.EqualTo(1));
			Assert.That(result.PolicyDelegatesUnused.Count(), Is.EqualTo(1));
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.IsSuccess, Is.True);
		}

		[Test]
		public void Should_Continue_Chain_On_Breach()
		{
			int calls = 0;
			var collection = PolicyCollection.Create(new TimeoutPolicy(ShortTimeout, Cooldown), new SimplePolicy());

			using (var work = new BlockingWorkload())
			{
				var result = collection.HandleDelegate(() =>
				{
					calls++;
					if (calls == 1)
					{
						work.SyncAction();
					}
				});

				Assert.That(calls, Is.EqualTo(2));
				Assert.That(result.PolicyDelegateResults.Count(), Is.EqualTo(2));
				Assert.That(result.PolicyDelegatesUnused, Is.Empty);

				var breachResult = result.PolicyDelegateResults.First().Result;
				Assert.That(breachResult.IsFailed, Is.True);
				Assert.That(breachResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
				Assert.That(breachResult.IsTimeoutOpen(), Is.False);
				Assert.That(breachResult.IsCanceled, Is.False);

				Assert.That(result.IsFailed, Is.False);
				Assert.That(result.IsSuccess, Is.True);
			}
		}

		[Test]
		public async Task Should_Continue_Chain_Async_On_Breach()
		{
			int calls = 0;
			Func<CancellationToken, Task> func = async ct =>
			{
				calls++;
				if (calls == 1)
				{
					await Task.Delay(500, ct);
				}
				await Task.Yield();
			};

			var collection = PolicyDelegateCollection.Create(
				new TimeoutPolicy(ShortTimeout, Cooldown).ToPolicyDelegate(func),
				new SimplePolicy().ToPolicyDelegate(func));

			var result = await collection.HandleAllAsync();

			Assert.That(calls, Is.EqualTo(2));
			Assert.That(result.PolicyDelegateResults.Count(), Is.EqualTo(2));
			Assert.That(result.PolicyDelegatesUnused, Is.Empty);
			Assert.That(result.PolicyDelegateResults.First().Result.IsFailed, Is.True);
			Assert.That(result.PolicyDelegateResults.First().Result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsFailed, Is.False);
		}

		[Test]
		public void Should_Stop_Wrapped_Collection_Chain_When_GateIsOpen()
		{
			bool ran = false;
			var collection = PolicyCollection.Create(CreatePolicyWithOpenGate(), new SimplePolicy());
			var outerPolicy = collection.Then(new SimplePolicy());

			var result = outerPolicy.Handle(() => ran = true);

			Assert.That(ran, Is.False);
			Assert.That(result.Errors.OfType<TimeoutOpenException>().Any(), Is.True);
		}

		[Test]
		public void Should_Continue_Chain_After_Handled_Error_When_GatePermits()
		{
			int calls = 0;
			var collection = PolicyCollection.Create(CreatePermittedPolicy(), new SimplePolicy());

			var result = collection.HandleDelegate(() =>
			{
				calls++;
				if (calls == 1)
					throw new InvalidOperationException("first attempt");
			});

			Assert.That(calls, Is.EqualTo(2));
			Assert.That(result.PolicyDelegateResults.Count(), Is.EqualTo(2));
			Assert.That(result.PolicyDelegatesUnused, Is.Empty);

			var gateResult = result.PolicyDelegateResults.First().Result;
			Assert.That(gateResult.IsFailed, Is.True);
			Assert.That(gateResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(gateResult.IsTimeoutOpen(), Is.False);
			Assert.That(gateResult.IsCanceled, Is.False);

			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.IsSuccess, Is.True);
		}

		[Test]
		public void Should_Stop_Chain_When_Delegate_Cancels_During_Gate_Handling()
		{
			using (var cts = new CancellationTokenSource())
			{
				var collection = PolicyCollection.Create(CreatePermittedPolicy(), new SimplePolicy());

				var result = collection.HandleDelegate(() =>
				{
					cts.Cancel();
					throw new InvalidOperationException("boom");
				}, cts.Token);

				Assert.That(result.PolicyDelegateResults.Count(), Is.EqualTo(1));
				Assert.That(result.PolicyDelegatesUnused.Count(), Is.EqualTo(1));
				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.PolicyDelegateResults.First().Result.IsCanceled, Is.True);
			}
		}
	}
}
