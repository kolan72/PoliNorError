using NUnit.Framework;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class TimeoutPolicyAsyncTests
	{
		private static readonly TimeSpan ShortTimeout = BlockingWorkload.ShortTimeout;
		private static readonly TimeSpan LongTimeout = BlockingWorkload.LongTimeout;
		private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(10);

		[Test]
		public async Task Should_Succeed_Async_When_Within_Budget()
		{
			var policy = new TimeoutPolicy(LongTimeout, Cooldown);
			bool ran = false;

			var result = await policy.HandleAsync(async ct =>
			{
				await Task.Yield();
				ran = true;
			});

			Assert.That(ran, Is.True);
			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.NoError, Is.True);
			Assert.That(result.IsTimeoutOpen(), Is.False);
		}

		[Test]
		public async Task Should_Succeed_Generic_Async_When_Within_Budget()
		{
			var policy = new TimeoutPolicy(LongTimeout, Cooldown);

			var result = await policy.HandleAsync(async ct =>
			{
				await Task.Yield();
				return 42;
			});

			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.Result, Is.EqualTo(42));
		}

		[Test]
		public async Task Should_Open_Gate_After_Async_Breach_And_Deny_Next_Execution()
		{
			var policy = new TimeoutPolicy(ShortTimeout, Cooldown);
			PolicyResult breachResult;
			using (var work = new BlockingWorkload())
			{
				breachResult = await policy.HandleAsync(work.AsyncAction);
			}

			Assert.That(breachResult.IsFailed, Is.True);
			Assert.That(breachResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(breachResult.IsCanceled, Is.False);
			Assert.That(breachResult.LastError, Is.TypeOf<TimeoutPolicyException>());
			Assert.That(breachResult.Errors.OfType<TimeoutPolicyException>().Count(), Is.EqualTo(1));

			bool ran = false;
			var denied = policy.Handle(() => ran = true);

			Assert.That(ran, Is.False);
			Assert.That(denied.IsFailed, Is.True);
			Assert.That(denied.FailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
			Assert.That(denied.IsTimeoutOpen(), Is.True);
		}

		[Test]
		public async Task Should_Open_Gate_After_Async_Generic_Breach()
		{
			var policy = new TimeoutPolicy(ShortTimeout, Cooldown);
			PolicyResult<int> breachResult;
			using (var work = new BlockingWorkload())
			{
				breachResult = await policy.HandleAsync(work.AsyncFunc);
			}

			Assert.That(breachResult.IsFailed, Is.True);
			Assert.That(breachResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(breachResult.Result, Is.EqualTo(default(int)));
			Assert.That(breachResult.LastError, Is.TypeOf<TimeoutPolicyException>());

			var denied = await policy.HandleAsync(ct => Task.FromResult(42));
			Assert.That(denied.IsTimeoutOpen(), Is.True);
			Assert.That(denied.Result, Is.EqualTo(default(int)));
		}

		[Test]
		public async Task Should_Deny_Async_When_Gate_Is_Open()
		{
			var clock = new FakeStopwatchClock();
			var policy = new TimeoutPolicy(ShortTimeout, Cooldown, clock.Provider);
			using (var work = new BlockingWorkload())
			{
				await policy.HandleAsync(work.AsyncAction);
			}

			bool ran = false;
			var result = await policy.HandleAsync(async ct =>
			{
				await Task.Yield();
				ran = true;
			});

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
			Assert.That(result.IsTimeoutOpen(), Is.True);
			Assert.That(result.LastError, Is.TypeOf<TimeoutOpenException>());
		}

		[Test]
		public async Task Should_Return_DelegateIsNull_Async_When_Delegate_Is_Null()
		{
			var policy = new TimeoutPolicy(LongTimeout, Cooldown);

			var actionResult = await policy.HandleAsync((Func<CancellationToken, Task>)null);
			var funcResult = await policy.HandleAsync((Func<CancellationToken, Task<int>>)null);

			Assert.That(actionResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.DelegateIsNull));
			Assert.That(funcResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.DelegateIsNull));
		}

		[Test]
		public async Task Should_Return_CanceledEarly_Async_When_Token_PreCanceled()
		{
			var policy = new TimeoutPolicy(LongTimeout, Cooldown);
			using (var cts = new CancellationTokenSource())
			{
				cts.Cancel();
				bool ran = false;

				var actionResult = await policy.HandleAsync(async ct =>
				{
					await Task.Yield();
					ran = true;
				}, false, cts.Token);
				var funcResult = await policy.HandleAsync(async ct =>
				{
					await Task.Yield();
					return 42;
				}, false, cts.Token);

				Assert.That(ran, Is.False);
				Assert.That(actionResult.IsCanceled, Is.True);
				Assert.That(actionResult.NoError, Is.True);
				Assert.That(funcResult.IsCanceled, Is.True);
				Assert.That(funcResult.NoError, Is.True);
			}
		}

		[Test]
		public async Task Should_Cancel_Async_When_Token_Is_Canceled_MidFlight()
		{
			var policy = new TimeoutPolicy(LongTimeout, Cooldown);
			using (var cts = new CancellationTokenSource())
			{
				Func<CancellationToken, Task> func = async ct =>
				{
					cts.Cancel();
					await Task.Yield();
					ct.ThrowIfCancellationRequested();
				};

				var result = await policy.HandleAsync(func, false, cts.Token);

				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			}

			// Cancellation must not open the gate.
			bool ran = false;
			var next = await policy.HandleAsync(async ct =>
			{
				await Task.Yield();
				ran = true;
			});
			Assert.That(ran, Is.True);
			Assert.That(next.IsSuccess, Is.True);
		}

		[Test]
		public async Task Should_Handle_Delegate_Exception_Within_Budget_Async()
		{
			var policy = new TimeoutPolicy(LongTimeout, Cooldown);

			Func<CancellationToken, Task> func = ct =>
			{
				throw new InvalidOperationException("boom");
			};
			var result = await policy.HandleAsync(func);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.LastError, Is.TypeOf<InvalidOperationException>());
			Assert.That(result.IsTimeoutOpen(), Is.False);
		}

		[Test]
		public async Task Should_Not_Open_Gate_When_Async_Breach_Is_FilterExcluded()
		{
			var clock = new FakeStopwatchClock();
			var policy = new TimeoutPolicy(ShortTimeout, Cooldown, clock.Provider)
				.ExcludeError<TimeoutPolicyException>();

			PolicyResult result;
			using (var work = new BlockingWorkload())
			{
				result = await policy.HandleAsync(work.AsyncAction);
			}

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.ErrorFilterUnsatisfied, Is.True);
			Assert.That(result.LastError, Is.TypeOf<TimeoutPolicyException>());

			bool ran = false;
			var next = await policy.HandleAsync(async ct =>
			{
				await Task.Yield();
				ran = true;
			});
			Assert.That(ran, Is.True);
			Assert.That(next.IsSuccess, Is.True);
		}

		[Test]
		public async Task Should_Invoke_Async_Result_Handler_On_Breach()
		{
			var policy = new TimeoutPolicy(ShortTimeout, Cooldown);
			bool handlerRan = false;
			policy.AddPolicyResultHandler(async (PolicyResult _) =>
			{
				await Task.Yield();
				handlerRan = true;
			});

			using (var work = new BlockingWorkload())
			{
				await policy.HandleAsync(work.AsyncAction);
			}

			Assert.That(handlerRan, Is.True);
		}

		[Test]
		public async Task Should_Handle_TParam_T_Async_Success()
		{
			var policy = new TimeoutPolicy(LongTimeout, Cooldown);
			ProcessingErrorInfo captured = null;
			((ITimeoutPolicyProcessor)policy.PolicyProcessor)
				.WithTypedErrorProcessorOf<InvalidOperationException>((ex, info) => captured = info);

			Func<int, CancellationToken, Task<int>> func = async (p, ct) =>
			{
				await Task.Yield();
				return p * 2;
			};

			var result = await policy.HandleAsync(func, 21, CancellationToken.None);

			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.Result, Is.EqualTo(42));
			Assert.That(captured, Is.Null);
		}

		[Test]
		public async Task Should_Handle_TParam_T_Async_Breach_Opens_Gate_And_Denies_Next()
		{
			var policy = new TimeoutPolicy(ShortTimeout, Cooldown);

			PolicyResult<int> breach;
			using (var work = new BlockingWorkload())
			{
				breach = await policy.HandleAsync(work.AsyncFuncWithParam, 7, false, CancellationToken.None);
			}

			Assert.That(breach.IsFailed, Is.True);
			Assert.That(breach.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(breach.LastError, Is.TypeOf<TimeoutPolicyException>());

			bool ran = false;
			Func<int, CancellationToken, Task<int>> fast = async (p, ct) =>
			{
				await Task.Yield();
				ran = true;
				return p;
			};
			var denied = await policy.HandleAsync(fast, 7, CancellationToken.None);

			Assert.That(ran, Is.False);
			Assert.That(denied.IsFailed, Is.True);
			Assert.That(denied.IsTimeoutOpen(), Is.True);
			Assert.That(denied.Result, Is.EqualTo(default(int)));
		}

		[Test]
		public async Task Should_Handle_TParam_T_Async_Delegate_Exception_With_Param()
		{
			ProcessingErrorInfo captured = null;
			var policy = new TimeoutPolicy(LongTimeout, Cooldown);
			((ITimeoutPolicyProcessor)policy.PolicyProcessor)
				.WithTypedErrorProcessorOf<InvalidOperationException>((ex, info) => captured = info);

			Func<int, CancellationToken, Task<int>> func = async (p, ct) =>
			{
				await Task.Yield();
				throw new InvalidOperationException("boom");
			};

			var result = await policy.HandleAsync(func, 7, CancellationToken.None);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.LastError, Is.TypeOf<InvalidOperationException>());
			Assert.That(captured, Is.Not.Null);
			Assert.That(((ProcessingErrorInfo<int>)captured).Param, Is.EqualTo(7));
		}

		[Test]
		public async Task Should_Return_DelegateIsNull_When_TParam_T_Async_Func_Is_Null()
		{
			var policy = new TimeoutPolicy(LongTimeout, Cooldown);

			var result = await policy.HandleAsync<int, int>((Func<int, CancellationToken, Task<int>>)null, 7, CancellationToken.None);

			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.DelegateIsNull));
		}

		[Test]
		public async Task Should_Return_CanceledEarly_When_TParam_T_Async_Token_PreCanceled()
		{
			var policy = new TimeoutPolicy(LongTimeout, Cooldown);
			using (var cts = new CancellationTokenSource())
			{
				cts.Cancel();
				bool ran = false;
				Func<int, CancellationToken, Task<int>> func = async (p, ct) =>
				{
					await Task.Yield();
					ran = true;
					return p;
				};

				var result = await policy.HandleAsync(func, 7, cts.Token);

				Assert.That(ran, Is.False);
				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.NoError, Is.True);
				Assert.That(result.Result, Is.EqualTo(default(int)));
			}
		}
	}
}
