using NUnit.Framework;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class TimeoutPolicyTests
	{
		[Test]
		public async Task Should_Return_Success_When_Async_Delegate_Completes_Before_Timeout()
		{
			var policy = new TimeoutPolicy(TimeSpan.FromSeconds(5));

			bool ran = false;
			var result = await policy.HandleAsync(async ct =>
			{
				await Task.Delay(1, ct);
				ran = true;
			});

			Assert.That(ran, Is.True);
			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.NoError, Is.True);
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.IsTimeoutRejected(), Is.False);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.None));
		}

		[Test]
		public async Task Should_Return_Timeout_Failure_When_Async_Delegate_Observes_Token()
		{
			var timeout = TimeSpan.FromMilliseconds(100);
			int errorProcessorCalls = 0;
			bool handlerRan = false;

			var policy = new TimeoutPolicy(timeout);
			policy.WithErrorProcessorOf(_ => errorProcessorCalls++);
			policy.AddPolicyResultHandler(r => handlerRan = r.IsTimeoutRejected());

			var result = await policy.HandleAsync(async ct => await Task.Delay(TimeSpan.FromSeconds(10), ct));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.Timeout));
			Assert.That(result.IsTimeoutRejected(), Is.True);
			Assert.That(result.GetTimeout(), Is.EqualTo(timeout));
			Assert.That(result.ErrorFilterUnsatisfied, Is.False);
			Assert.That(result.IsCanceled, Is.False);
			Assert.That(result.NoError, Is.False);
			Assert.That(result.PolicyCanceledError, Is.Null);
			Assert.That(result.CriticalError, Is.Null);
			Assert.That(result.PolicyName, Is.EqualTo("TimeoutPolicy"));
			Assert.That(result.LastError, Is.TypeOf<TimeoutRejectedException>());
			Assert.That(result.UnprocessedError, Is.TypeOf<TimeoutRejectedException>());
			Assert.That(((TimeoutRejectedException)result.UnprocessedError).Timeout, Is.EqualTo(timeout));
			Assert.That(result.Errors.OfType<TimeoutRejectedException>().Any(), Is.True);
			Assert.That(errorProcessorCalls, Is.EqualTo(0));
			Assert.That(handlerRan, Is.True);
		}

		[Test]
		public async Task Should_Return_Timeout_Failure_When_Async_Delegate_Ignores_Token()
		{
			var tcs = new TaskCompletionSource<bool>();
			var policy = new TimeoutPolicy(TimeSpan.FromMilliseconds(100));

			var result = await policy.HandleAsync(_ => tcs.Task);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.Timeout));
			Assert.That(result.IsTimeoutRejected(), Is.True);
			Assert.That(result.UnprocessedError, Is.TypeOf<TimeoutRejectedException>());

			tcs.TrySetResult(true);
		}

		[Test]
		public async Task Should_Return_Default_Result_When_Generic_Async_Delegate_Times_Out()
		{
			var policy = new TimeoutPolicy(TimeSpan.FromMilliseconds(100));

			var result = await policy.HandleAsync<int>(async ct =>
			{
				await Task.Delay(TimeSpan.FromSeconds(10), ct);
				return 42;
			});

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.Timeout));
			Assert.That(result.IsTimeoutRejected(), Is.True);
			Assert.That(result.Result, Is.EqualTo(default(int)));
		}

		[Test]
		public async Task Should_Return_Canceled_Result_When_Caller_Token_Canceled_During_Async_Execution()
		{
			using (var cts = new CancellationTokenSource())
			{
				var policy = new TimeoutPolicy(TimeSpan.FromSeconds(5));
				cts.CancelAfter(50);

				var result = await policy.HandleAsync(async ct => await Task.Delay(TimeSpan.FromSeconds(10), ct), token: cts.Token);

				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.FailedReason, Is.Not.EqualTo(PolicyResultFailedReason.Timeout));
				Assert.That(result.IsTimeoutRejected(), Is.False);
				Assert.That(result.PolicyCanceledError, Is.Not.Null);
				Assert.That(result.Errors.OfType<TimeoutRejectedException>().Any(), Is.False);
			}
		}

		[Test]
		public async Task Should_Return_CanceledEarly_When_Token_PreCanceled()
		{
			using (var cts = new CancellationTokenSource())
			{
				cts.Cancel();
				bool ran = false;
				var policy = new TimeoutPolicy(TimeSpan.FromSeconds(5));

				var result = await policy.HandleAsync(_ =>
				{
					ran = true;
					return Task.CompletedTask;
				}, token: cts.Token);

				Assert.That(ran, Is.False);
				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.NoError, Is.True);
				Assert.That(result.IsFailed, Is.False);
				Assert.That(result.FailedReason, Is.Not.EqualTo(PolicyResultFailedReason.Timeout));
			}
		}

		[Test]
		public async Task Should_Fail_With_PolicyProcessorFailed_When_Delegate_Throws_And_Error_Processor_Runs()
		{
			int errorProcessorCalls = 0;
			var policy = new TimeoutPolicy(TimeSpan.FromSeconds(5));
			policy.WithErrorProcessorOf(_ => errorProcessorCalls++);

			var result = await policy.HandleAsync(_ => Task.FromException(new InvalidOperationException("boom")));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.ErrorFilterUnsatisfied, Is.False);
			Assert.That(result.IsTimeoutRejected(), Is.False);
			Assert.That(result.LastError, Is.TypeOf<InvalidOperationException>());
			Assert.That(result.UnprocessedError, Is.TypeOf<InvalidOperationException>());
			Assert.That(errorProcessorCalls, Is.EqualTo(1));
		}

		[Test]
		public async Task Should_Set_ErrorFilterUnsatisfied_When_Delegate_Exception_Is_Excluded()
		{
			var policy = new TimeoutPolicy(TimeSpan.FromSeconds(5)).ExcludeError<InvalidOperationException>();

			var result = await policy.HandleAsync(_ => Task.FromException(new InvalidOperationException("boom")));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.ErrorFilterUnsatisfied, Is.True);
			Assert.That(result.IsTimeoutRejected(), Is.False);
			Assert.That(result.Errors.OfType<InvalidOperationException>().Any(), Is.True);
		}

		[Test]
		public async Task Should_Not_Treat_Delegate_Thrown_TimeoutRejectedException_As_Policy_Timeout()
		{
			var thrown = new TimeoutRejectedException(TimeSpan.FromMilliseconds(1));
			int errorProcessorCalls = 0;
			var policy = new TimeoutPolicy(TimeSpan.FromSeconds(5));
			policy.WithErrorProcessorOf(_ => errorProcessorCalls++);

			var result = await policy.HandleAsync(_ => Task.FromException(thrown));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsTimeoutRejected(), Is.False);
			Assert.That(result.LastError, Is.SameAs(thrown));
			Assert.That(errorProcessorCalls, Is.EqualTo(1));
		}

		[Test]
		public async Task Should_Return_DelegateIsNull_When_Delegates_Are_Null()
		{
			var policy = new TimeoutPolicy(TimeSpan.FromSeconds(1));

			var asyncResult = await policy.HandleAsync((Func<CancellationToken, Task>)null);
			var syncResult = policy.Handle((Action)null);

			Assert.That(asyncResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.DelegateIsNull));
			Assert.That(syncResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.DelegateIsNull));
		}

		[Test]
		public void Should_Validate_Timeout()
		{
			var invalidTimeouts = new[]
			{
				TimeSpan.Zero,
				TimeSpan.FromMilliseconds(-1),
				TimeSpan.FromMilliseconds(-100),
				TimeSpan.FromSeconds(int.MaxValue)
			};

			foreach (var timeout in invalidTimeouts)
			{
				Assert.Throws<ArgumentOutOfRangeException>(() => new TimeoutPolicy(timeout));
			}
		}

		[Test]
		public void Should_Timeout_Sync_Action_That_Does_Not_Complete()
		{
			using (var started = new ManualResetEventSlim(false))
			using (var release = new ManualResetEventSlim(false))
			using (var finished = new ManualResetEventSlim(false))
			{
				var policy = new TimeoutPolicy(TimeSpan.FromMilliseconds(100));

				var result = policy.Handle(() =>
				{
					started.Set();
					release.Wait(TimeSpan.FromSeconds(10));
					finished.Set();
				});

				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.Timeout));
				Assert.That(result.IsTimeoutRejected(), Is.True);
				Assert.That(result.ErrorFilterUnsatisfied, Is.False);
				Assert.That(started.Wait(TimeSpan.FromSeconds(2)), Is.True);

				release.Set();
				Assert.That(finished.Wait(TimeSpan.FromSeconds(2)), Is.True);
			}
		}

		[Test]
		public void Should_Timeout_Sync_Func_And_Return_Default_Result()
		{
			using (var release = new ManualResetEventSlim(false))
			using (var finished = new ManualResetEventSlim(false))
			{
				var policy = new TimeoutPolicy(TimeSpan.FromMilliseconds(100));

				var result = policy.Handle(() =>
				{
					release.Wait(TimeSpan.FromSeconds(10));
					finished.Set();
					return 42;
				});

				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.Timeout));
				Assert.That(result.IsTimeoutRejected(), Is.True);
				Assert.That(result.Result, Is.EqualTo(default(int)));

				release.Set();
				Assert.That(finished.Wait(TimeSpan.FromSeconds(2)), Is.True);
			}
		}

		[Test]
		public void Should_Complete_Sync_Delegate_Before_Timeout()
		{
			var policy = new TimeoutPolicy(TimeSpan.FromSeconds(5));
			bool ran = false;

			var result = policy.Handle(() => ran = true);

			Assert.That(ran, Is.True);
			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.NoError, Is.True);
			Assert.That(result.IsTimeoutRejected(), Is.False);
		}

		[Test]
		public void Should_Unwrap_Sync_Delegate_Exception_For_Error_Processors()
		{
			int errorProcessorCalls = 0;
			var policy = new TimeoutPolicy(TimeSpan.FromSeconds(5));
			policy.WithErrorProcessorOf(_ => errorProcessorCalls++);

			var result = policy.Handle(() => { throw new InvalidOperationException("sync"); });

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsTimeoutRejected(), Is.False);
			Assert.That(result.LastError, Is.TypeOf<InvalidOperationException>());
			Assert.That(errorProcessorCalls, Is.EqualTo(1));
		}

		[Test]
		public void Should_Cancel_Sync_Action_When_Caller_Token_Canceled()
		{
			using (var cts = new CancellationTokenSource())
			using (var started = new ManualResetEventSlim(false))
			using (var release = new ManualResetEventSlim(false))
			using (var finished = new ManualResetEventSlim(false))
			{
				var policy = new TimeoutPolicy(TimeSpan.FromSeconds(5));
				cts.CancelAfter(50);

				var result = policy.Handle(() =>
				{
					started.Set();
					release.Wait(TimeSpan.FromSeconds(10));
					finished.Set();
				}, cts.Token);

				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.FailedReason, Is.Not.EqualTo(PolicyResultFailedReason.Timeout));
				Assert.That(result.IsTimeoutRejected(), Is.False);
				Assert.That(result.PolicyCanceledError, Is.Not.Null);
				Assert.That(started.Wait(TimeSpan.FromSeconds(2)), Is.True);

				release.Set();
				Assert.That(finished.Wait(TimeSpan.FromSeconds(2)), Is.True);
			}
		}

		[Test]
		public void Should_Execute_Sync_Generic_Overloads()
		{
			var policy = new TimeoutPolicy(TimeSpan.FromSeconds(5));
			bool actionParamRan = false;

			var funcResult = policy.Handle(() => 42);
			var funcParamResult = policy.Handle<int, int>(x => x + 1, 41);
			var actionParamResult = policy.Handle<int>(_ => actionParamRan = true, 1);
			var errorContextFuncResult = policy.Handle<int, int>(() => 7, 3);

			Assert.That(funcResult.Result, Is.EqualTo(42));
			Assert.That(funcParamResult.Result, Is.EqualTo(42));
			Assert.That(actionParamRan, Is.True);
			Assert.That(actionParamResult.IsSuccess, Is.True);
			Assert.That(errorContextFuncResult.Result, Is.EqualTo(7));
			Assert.That(errorContextFuncResult.IsSuccess, Is.True);
		}

		[Test]
		public async Task Should_Execute_Async_Generic_Overloads()
		{
			var policy = new TimeoutPolicy(TimeSpan.FromSeconds(5));
			bool actionParamRan = false;

			var funcResult = await policy.HandleAsync(async ct =>
			{
				await Task.Yield();
				return 42;
			});

			var funcParamResult = await policy.HandleAsync<int, int>(async (x, ct) =>
			{
				await Task.Yield();
				return x + 1;
			}, 41, CancellationToken.None);

			var actionParamResult = await policy.HandleAsync<int>(async (x, ct) =>
			{
				await Task.Yield();
				actionParamRan = true;
			}, 1, CancellationToken.None);

			var errorContextFuncResult = await policy.HandleAsync<int, int>(async ct =>
			{
				await Task.Yield();
				return 7;
			}, 3, CancellationToken.None);

			Assert.That(funcResult.Result, Is.EqualTo(42));
			Assert.That(funcParamResult.Result, Is.EqualTo(42));
			Assert.That(actionParamRan, Is.True);
			Assert.That(actionParamResult.IsSuccess, Is.True);
			Assert.That(errorContextFuncResult.Result, Is.EqualTo(7));
		}
	}
}
