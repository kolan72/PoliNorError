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
		private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(60);
		private static readonly TimeSpan GenerousTimeout = TimeSpan.FromSeconds(10);

		private static void AssertNoInnerMarker(PolicyResult result)
		{
			Assert.That(result.Errors.OfType<TimeoutRejectedExceptionInner>(), Is.Empty);
			Assert.That(result.LastError, Is.Not.InstanceOf<TimeoutRejectedExceptionInner>());
			Assert.That(result.UnprocessedError, Is.Not.InstanceOf<TimeoutRejectedExceptionInner>());
			foreach (var catchBlockError in result.CatchBlockErrors)
			{
				Assert.That(catchBlockError.ProcessingException, Is.Not.InstanceOf<TimeoutRejectedExceptionInner>());
			}
		}

		private static void AssertTimeoutResultShape(PolicyResult result, TimeSpan expectedTimeout, string expectedPolicyName = "TimeoutPolicy")
		{
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.Timeout));
			Assert.That(result.IsTimeoutRejected(), Is.True);
			Assert.That(result.ErrorFilterUnsatisfied, Is.False);
			Assert.That(result.IsCanceled, Is.False);
			Assert.That(result.PolicyCanceledError, Is.Null);
			Assert.That(result.NoError, Is.False);
			Assert.That(result.PolicyName, Is.EqualTo(expectedPolicyName));

			Assert.That(result.LastError, Is.TypeOf<TimeoutRejectedException>());
			Assert.That(result.UnprocessedError, Is.TypeOf<TimeoutRejectedException>());
			Assert.That(result.Errors.Count(), Is.EqualTo(1));
			Assert.That(result.Errors.Single(), Is.TypeOf<TimeoutRejectedException>());
			Assert.That(((TimeoutRejectedException)result.LastError).Timeout, Is.EqualTo(expectedTimeout));
			AssertNoInnerMarker(result);
		}

		[TestCase(false)]
		[TestCase(true)]
		public async Task Should_Timeout_Async_When_Delegate_Honors_Deadline_Token(bool configureAwait)
		{
			var policy = new TimeoutPolicy(ShortTimeout);

			var result = await policy.HandleAsync(
				async ct => await Task.Delay(System.Threading.Timeout.Infinite, ct),
				configureAwait);

			AssertTimeoutResultShape(result, ShortTimeout);
		}

		[TestCase(false)]
		[TestCase(true)]
		public async Task Should_Timeout_Async_When_Delegate_Ignores_Deadline_Token(bool configureAwait)
		{
			var policy = new TimeoutPolicy(ShortTimeout);

			var result = await policy.HandleAsync(
				async _ => await Task.Delay(TimeSpan.FromSeconds(5)),
				configureAwait);

			AssertTimeoutResultShape(result, ShortTimeout);
		}

		[TestCase(false)]
		[TestCase(true)]
		public async Task Should_Timeout_Async_Generic_And_Leave_Result_At_Default(bool configureAwait)
		{
			var policy = new TimeoutPolicy(ShortTimeout);

			var result = await policy.HandleAsync<int>(async ct =>
			{
				await Task.Delay(System.Threading.Timeout.Infinite, ct);
				return 42;
			}, configureAwait);

			AssertTimeoutResultShape(result, ShortTimeout);
			Assert.That(result.Result, Is.EqualTo(default(int)));
		}

		[Test]
		public async Task Should_Timeout_Async_When_Delegate_Ignores_Deadline_Token_Generic()
		{
			var policy = new TimeoutPolicy(ShortTimeout);

			var result = await policy.HandleAsync(
				async _ =>
				{
					await Task.Delay(TimeSpan.FromSeconds(5));
					return 42;
				});

			AssertTimeoutResultShape(result, ShortTimeout);
			Assert.That(result.Result, Is.EqualTo(default(int)));
		}

		[Test]
		public async Task Should_Return_Success_When_Async_Delegate_Completes_Before_Deadline()
		{
			CancellationToken capturedToken = default(CancellationToken);
			var policy = new TimeoutPolicy(GenerousTimeout);

			var result = await policy.HandleAsync(async ct =>
			{
				capturedToken = ct;
				await Task.Delay(10);
				return 42;
			});

			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.Result, Is.EqualTo(42));
			Assert.That(result.Errors, Is.Empty);
			Assert.That(result.IsTimeoutRejected(), Is.False);
			Assert.That(result.FailedReason, Is.Not.EqualTo(PolicyResultFailedReason.Timeout));
			// The success path must not cancel the delegate's (linked) token.
			Assert.That(capturedToken.IsCancellationRequested, Is.False);
		}

		[Test]
		public void Should_Return_Success_When_Sync_Func_Completes_Before_Deadline()
		{
			var policy = new TimeoutPolicy(GenerousTimeout);

			var result = policy.Handle(() => 42);

			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.Result, Is.EqualTo(42));
			Assert.That(result.Errors, Is.Empty);
			Assert.That(result.IsTimeoutRejected(), Is.False);
		}

		[Test]
		public void Should_Return_CanceledEarly_And_NotRun_Delegate_When_Token_PreCanceled_Sync()
		{
			bool ran = false;
			var policy = new TimeoutPolicy(ShortTimeout);

			using (var cts = new CancellationTokenSource())
			{
				cts.Cancel();
				var result = policy.Handle(() => ran = true, cts.Token);

				Assert.That(ran, Is.False);
				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.IsTimeoutRejected(), Is.False);
				Assert.That(result.FailedReason, Is.Not.EqualTo(PolicyResultFailedReason.Timeout));
				Assert.That(result.Errors, Is.Empty);
			}
		}

		[Test]
		public async Task Should_Return_CanceledEarly_And_NotRun_Delegate_When_Token_PreCanceled_Async()
		{
			bool ran = false;
			var policy = new TimeoutPolicy(ShortTimeout);

			using (var cts = new CancellationTokenSource())
			{
				cts.Cancel();
				var result = await policy.HandleAsync(_ =>
				{
					ran = true;
					return Task.CompletedTask;
				}, token: cts.Token);

				Assert.That(ran, Is.False);
				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.IsTimeoutRejected(), Is.False);
				Assert.That(result.FailedReason, Is.Not.EqualTo(PolicyResultFailedReason.Timeout));
				Assert.That(result.Errors, Is.Empty);
			}
		}

		[Test]
		public async Task Should_Return_Canceled_With_PolicyCanceledError_When_Token_Canceled_During_Handling()
		{
			var policy = new TimeoutPolicy(GenerousTimeout);

			using (var cts = new CancellationTokenSource())
			{
				var result = await policy.HandleAsync(async ct =>
				{
					cts.Cancel();
					await Task.Delay(System.Threading.Timeout.Infinite, ct);
				}, token: cts.Token);

				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.PolicyCanceledError, Is.Not.Null);
				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.IsTimeoutRejected(), Is.False);
				Assert.That(result.FailedReason, Is.Not.EqualTo(PolicyResultFailedReason.Timeout));
				Assert.That(result.Errors.OfType<TimeoutRejectedException>(), Is.Empty);
				AssertNoInnerMarker(result);
			}
		}

		[Test]
		public async Task Should_Return_Canceled_When_Token_Canceled_While_Delegate_Ignores_It()
		{
			var policy = new TimeoutPolicy(GenerousTimeout);

			using (var cts = new CancellationTokenSource())
			{
				cts.CancelAfter(50);
				var result = await policy.HandleAsync(_ => Task.Delay(TimeSpan.FromSeconds(5)), token: cts.Token);

				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.IsTimeoutRejected(), Is.False);
				Assert.That(result.FailedReason, Is.Not.EqualTo(PolicyResultFailedReason.Timeout));
				Assert.That(result.Errors.OfType<TimeoutRejectedException>(), Is.Empty);
			}
		}

		[Test]
		public async Task Should_Report_Caller_Cancellation_Over_Timeout_When_Both_Come_Close()
		{
			var policy = new TimeoutPolicy(TimeSpan.FromMilliseconds(3000));

			using (var cts = new CancellationTokenSource())
			{
				var result = await policy.HandleAsync(async ct =>
				{
					await Task.Delay(100);
					cts.Cancel();
					await Task.Delay(System.Threading.Timeout.Infinite, ct);
				}, token: cts.Token);

				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.IsTimeoutRejected(), Is.False);
				Assert.That(result.FailedReason, Is.Not.EqualTo(PolicyResultFailedReason.Timeout));
				AssertNoInnerMarker(result);
			}
		}

		[Test]
		public void Should_Preserve_Delegate_Exception_Semantics_When_Not_Timeout()
		{
			int processed = 0;
			var bulk = new BulkErrorProcessor().WithErrorProcessorOf((Exception ex, ProcessingErrorInfo pi) => processed++);
			var policy = new TimeoutPolicy(GenerousTimeout, bulk);

			var result = policy.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(processed, Is.EqualTo(1));
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsTimeoutRejected(), Is.False);
			Assert.That(result.Errors.Single(), Is.TypeOf<InvalidOperationException>());
		}

		[Test]
		public void Should_Keep_ErrorFilter_Semantics_When_Delegate_Throws_Before_Deadline()
		{
			var excluded = new TimeoutPolicy(GenerousTimeout).ExcludeError<InvalidOperationException>();
			var excludedResult = excluded.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(excludedResult.IsFailed, Is.True);
			Assert.That(excludedResult.ErrorFilterUnsatisfied, Is.True);
			Assert.That(excludedResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(excludedResult.IsTimeoutRejected(), Is.False);
			Assert.That(excludedResult.Errors.Single(), Is.TypeOf<InvalidOperationException>());

			var included = new TimeoutPolicy(GenerousTimeout).IncludeError<ArgumentException>();
			var includedResult = included.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(includedResult.IsFailed, Is.True);
			Assert.That(includedResult.ErrorFilterUnsatisfied, Is.True);
			Assert.That(includedResult.IsTimeoutRejected(), Is.False);
		}

		[Test]
		public async Task Should_Report_Timeout_Even_When_Include_Error_Filter_Is_Configured()
		{
			var policy = new TimeoutPolicy(ShortTimeout).IncludeError<ArgumentException>();

			var result = await policy.HandleAsync(_ => Task.Delay(TimeSpan.FromSeconds(5)));

			AssertTimeoutResultShape(result, ShortTimeout);
		}

		[Test]
		public void Should_Treat_Public_TimeoutRejectedException_From_Delegate_As_Ordinary_Exception()
		{
			int processed = 0;
			var bulk = new BulkErrorProcessor().WithErrorProcessorOf((Exception ex, ProcessingErrorInfo pi) => processed++);
			var policy = new TimeoutPolicy(GenerousTimeout, bulk);

			var result = policy.Handle(() => throw new TimeoutRejectedException(TimeSpan.FromSeconds(1)));

			Assert.That(processed, Is.EqualTo(1));
			Assert.That(result.IsTimeoutRejected(), Is.False);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.Errors.Single(), Is.TypeOf<TimeoutRejectedException>());
		}

		[Test]
		public async Task Should_Not_Invoke_Error_Processors_But_Invoke_Result_Handler_On_Timeout()
		{
			int processed = 0;
			var bulk = new BulkErrorProcessor().WithErrorProcessorOf((Exception ex, ProcessingErrorInfo pi) => processed++);
			var policy = new TimeoutPolicy(ShortTimeout, bulk);

			PolicyResult handledResult = null;
			policy.AddPolicyResultHandler(pr => handledResult = pr);

			var result = await policy.HandleAsync(_ => Task.Delay(TimeSpan.FromSeconds(5)));

			Assert.That(result.IsTimeoutRejected(), Is.True);
			Assert.That(processed, Is.Zero);
			Assert.That(handledResult, Is.Not.Null);
			Assert.That(handledResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.Timeout));
			Assert.That(handledResult.IsTimeoutRejected(), Is.True);
			Assert.That(handledResult.LastError, Is.TypeOf<TimeoutRejectedException>());
			AssertNoInnerMarker(handledResult);
		}

		[Test]
		public void Should_Return_NoDelegateResult_When_Delegate_Is_Null()
		{
			var policy = new TimeoutPolicy(ShortTimeout);

			var result = policy.Handle((Action)null);

			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.DelegateIsNull));
			Assert.That(result.IsTimeoutRejected(), Is.False);
		}

		[Test]
		public async Task Should_Return_NoDelegateResult_When_Async_Delegate_Is_Null()
		{
			var policy = new TimeoutPolicy(ShortTimeout);

			var result = await policy.HandleAsync((Func<CancellationToken, Task>)null);

			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.DelegateIsNull));
			Assert.That(result.IsTimeoutRejected(), Is.False);
		}

		[TestCase(0)]
		[TestCase(-1)]
		[TestCase(int.MinValue)]
		public void Should_Throw_On_Invalid_Timeout(int milliseconds)
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => new TimeoutPolicy(TimeSpan.FromMilliseconds(milliseconds)));
		}

		[Test]
		public void Should_Throw_On_Infinite_Timeout()
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => new TimeoutPolicy(System.Threading.Timeout.InfiniteTimeSpan));
		}

		[Test]
		public void Should_Throw_When_Timeout_Exceeds_Int32_Max_Milliseconds()
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => new TimeoutPolicy(TimeSpan.FromMilliseconds((double)int.MaxValue + 1)));
		}

		[Test]
		public void Should_Timeout_Sync_Action_And_Offload_The_Delegate()
		{
			bool ran = false;
			var policy = new TimeoutPolicy(ShortTimeout);

			var result = policy.Handle(() =>
			{
				ran = true;
				Thread.Sleep(500);
			});

			Assert.That(ran, Is.True);
			AssertTimeoutResultShape(result, ShortTimeout);
		}

		[Test]
		public void Should_Timeout_Sync_Func_And_Leave_Result_At_Default()
		{
			var policy = new TimeoutPolicy(ShortTimeout);

			var result = policy.Handle(() =>
			{
				Thread.Sleep(500);
				return 42;
			});

			Assert.That(result.Result, Is.EqualTo(default(int)));
			AssertTimeoutResultShape(result, ShortTimeout);
		}

		[Test]
		public void Should_Timeout_Sync_TParam_Overloads()
		{
			var policy = new TimeoutPolicy(ShortTimeout);

			var actionResult = policy.Handle((int p) => Thread.Sleep(500), 1);
			Assert.That(actionResult.IsTimeoutRejected(), Is.True);
			AssertNoInnerMarker(actionResult);

			var funcResult = policy.Handle((int p) =>
			{
				Thread.Sleep(500);
				return p;
			}, 42);
			Assert.That(funcResult.IsTimeoutRejected(), Is.True);
			Assert.That(funcResult.Result, Is.EqualTo(default(int)));
			AssertNoInnerMarker(funcResult);
		}

		[Test]
		public async Task Should_Timeout_Async_TParam_Overloads()
		{
			var policy = new TimeoutPolicy(ShortTimeout);

			var actionResult = await policy.HandleAsync(
				(int p, CancellationToken ct) => Task.Delay(TimeSpan.FromSeconds(5)), 1, false, default(CancellationToken));
			Assert.That(actionResult.IsTimeoutRejected(), Is.True);
			AssertNoInnerMarker(actionResult);

			var actionWithTokenResult = await policy.HandleAsync(
				(int p, CancellationToken ct) => Task.Delay(TimeSpan.FromSeconds(5)), 1, default(CancellationToken));
			Assert.That(actionWithTokenResult.IsTimeoutRejected(), Is.True);
			AssertNoInnerMarker(actionWithTokenResult);

			var funcResult = await policy.HandleAsync(
				async (int p, CancellationToken ct) =>
				{
					await Task.Delay(TimeSpan.FromSeconds(5));
					return p;
				}, 42, false, default(CancellationToken));
			Assert.That(funcResult.IsTimeoutRejected(), Is.True);
			Assert.That(funcResult.Result, Is.EqualTo(default(int)));
			AssertNoInnerMarker(funcResult);
		}

		[Test]
		public void Should_Surface_Delegate_Fault_With_Original_Type_On_Sync_Path()
		{
			var policy = new TimeoutPolicy(GenerousTimeout);

			var result = policy.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(result.Errors.Single(), Is.TypeOf<InvalidOperationException>());
			Assert.That(result.Errors.Single().Message, Is.EqualTo("boom"));
			Assert.That(result.IsTimeoutRejected(), Is.False);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
		}

		[Test]
		public void Should_Not_Raise_UnobservedTaskException_When_Abandoned_Delegate_Faults_Later()
		{
			var started = new TaskCompletionSource<object>();
			UnobservedTaskExceptionEventArgs unobservedArgs = null;

			EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) => unobservedArgs = e;
			TaskScheduler.UnobservedTaskException += handler;
			try
			{
				var policy = new TimeoutPolicy(ShortTimeout);
				var result = policy.Handle(() =>
				{
					started.SetResult(null);
					Thread.Sleep(200);
					throw new InvalidOperationException("late boom");
				});

				Assert.That(result.IsTimeoutRejected(), Is.True);
				started.Task.Wait(TimeSpan.FromSeconds(5));
				Thread.Sleep(400);

				GC.Collect();
				GC.WaitForPendingFinalizers();
				GC.Collect();

				Assert.That(unobservedArgs, Is.Null);
			}
			finally
			{
				TaskScheduler.UnobservedTaskException -= handler;
			}
		}
	}
}
