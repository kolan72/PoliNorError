using NUnit.Framework;
using System;
using System.Diagnostics;
using System.Linq;
using System.Linq.Expressions;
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

		private static void AssertNoInnerMarkerInExceptionGraph(Exception ex)
		{
			if (ex is null)
			{
				return;
			}
			Assert.That(ex, Is.Not.InstanceOf<TimeoutRejectedExceptionInner>());
			if (ex is AggregateException ae)
			{
				foreach (var inner in ae.InnerExceptions)
				{
					AssertNoInnerMarkerInExceptionGraph(inner);
				}
			}
			AssertNoInnerMarkerInExceptionGraph(ex.InnerException);
		}

		private static void AssertNoInnerMarkerAnywhere(PolicyResult result)
		{
			AssertNoInnerMarker(result);
			foreach (var error in result.Errors)
			{
				AssertNoInnerMarkerInExceptionGraph(error);
			}
			foreach (var catchBlockError in result.CatchBlockErrors)
			{
				AssertNoInnerMarkerInExceptionGraph(catchBlockError);
				AssertNoInnerMarkerInExceptionGraph(catchBlockError.ProcessingException);
			}
			AssertNoInnerMarkerInExceptionGraph(result.LastError);
			AssertNoInnerMarkerInExceptionGraph(result.UnprocessedError);
			AssertNoInnerMarkerInExceptionGraph(result.CriticalError);
		}

		private sealed class FilterRecorder
		{
			public int Calls { get; private set; }

			public bool Predicate(Exception ex)
			{
				Calls++;
				throw new InvalidOperationException("filter predicate boom");
			}
		}

		private sealed class SyncDelegateGate : IDisposable
		{
			private readonly ManualResetEventSlim _release = new ManualResetEventSlim(false);
			private readonly TaskCompletionSource<object> _completed =
				new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);

			public void BlockUntilReleased()
			{
				try
				{
					_release.Wait(TimeSpan.FromSeconds(10));
				}
				finally
				{
					_completed.TrySetResult(null);
				}
			}

			public void ReleaseAndWait()
			{
				_release.Set();
				Assert.That(_completed.Task.Wait(TimeSpan.FromSeconds(5)), Is.True,
					"Abandoned delegate did not finish after release.");
			}

			public void Dispose()
			{
				_release.Set();
				_release.Dispose();
			}
		}

		private static void WaitForDeadlineCancellation(CancellationToken token)
		{
			using (var gate = new ManualResetEventSlim(false))
			using (token.Register(() => gate.Set()))
			{
				Assert.That(gate.Wait(TimeSpan.FromSeconds(5)), Is.True,
					"Deadline token was not canceled in time.");
			}
		}

		private static void ForceGc()
		{
			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();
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

			using (var gate = new SyncDelegateGate())
			{
				var result = policy.Handle(() =>
				{
					ran = true;
					gate.BlockUntilReleased();
				});

				gate.ReleaseAndWait();

				Assert.That(ran, Is.True);
				AssertTimeoutResultShape(result, ShortTimeout);
			}
		}

		[Test]
		public void Should_Timeout_Sync_Func_And_Leave_Result_At_Default()
		{
			var policy = new TimeoutPolicy(ShortTimeout);

			using (var gate = new SyncDelegateGate())
			{
				var result = policy.Handle(() =>
				{
					gate.BlockUntilReleased();
					return 42;
				});

				gate.ReleaseAndWait();

				Assert.That(result.Result, Is.EqualTo(default(int)));
				AssertTimeoutResultShape(result, ShortTimeout);
			}
		}

		[Test]
		public void Should_Timeout_Sync_TParam_Overloads()
		{
			var policy = new TimeoutPolicy(ShortTimeout);

			using (var actionGate = new SyncDelegateGate())
			{
				var actionResult = policy.Handle((int p) => actionGate.BlockUntilReleased(), 1);
				actionGate.ReleaseAndWait();
				Assert.That(actionResult.IsTimeoutRejected(), Is.True);
				AssertNoInnerMarker(actionResult);
			}

			using (var funcGate = new SyncDelegateGate())
			{
				var funcResult = policy.Handle((int p) =>
				{
					funcGate.BlockUntilReleased();
					return p;
				}, 42);
				funcGate.ReleaseAndWait();
				Assert.That(funcResult.IsTimeoutRejected(), Is.True);
				Assert.That(funcResult.Result, Is.EqualTo(default(int)));
				AssertNoInnerMarker(funcResult);
			}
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
		public async Task Should_Not_Raise_UnobservedTaskException_When_Abandoned_Delegate_Faults_Later()
		{
			var started = new TaskCompletionSource<object>();
			var lateFaultGate = new SyncDelegateGate();
			UnobservedTaskExceptionEventArgs unobservedArgs = null;

			EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) => unobservedArgs = e;
			TaskScheduler.UnobservedTaskException += handler;
			try
			{
				var policy = new TimeoutPolicy(ShortTimeout);
				var result = policy.Handle(() =>
				{
					started.SetResult(null);
					lateFaultGate.BlockUntilReleased();
					throw new InvalidOperationException("late boom");
				});

				Assert.That(result.IsTimeoutRejected(), Is.True);
				Assert.That(started.Task.Wait(TimeSpan.FromSeconds(5)), Is.True);
				lateFaultGate.ReleaseAndWait();
				await Task.Delay(50);

				ForceGc();

				Assert.That(unobservedArgs, Is.Null);
			}
			finally
			{
				TaskScheduler.UnobservedTaskException -= handler;
				lateFaultGate.Dispose();
			}
		}

		[TestCase(false)]
		[TestCase(true)]
		public void Should_Report_Caller_Cancellation_Over_Timeout_On_Sync_Path(bool generic)
		{
			var started = new ManualResetEventSlim(false);
			var cancellationIssued = new ManualResetEventSlim(false);
			var delegateDone = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
			using (var cts = new CancellationTokenSource())
			{
				var policy = new TimeoutPolicy(TimeSpan.FromSeconds(5));
				var cancellationTask = Task.Run(() =>
				{
					if (started.Wait(TimeSpan.FromSeconds(5)))
					{
						cts.Cancel();
						cancellationIssued.Set();
					}
				});

				PolicyResult result;
				if (generic)
				{
					result = policy.Handle(() =>
					{
						started.Set();
						try
						{
							cancellationIssued.Wait(TimeSpan.FromSeconds(5));
							return 42;
						}
						finally
						{
							delegateDone.TrySetResult(null);
						}
					}, cts.Token);
				}
				else
				{
					result = policy.Handle(() =>
					{
						started.Set();
						try
						{
							cancellationIssued.Wait(TimeSpan.FromSeconds(5));
						}
						finally
						{
							delegateDone.TrySetResult(null);
						}
					}, cts.Token);
				}

				Assert.That(cancellationTask.Wait(TimeSpan.FromSeconds(5)), Is.True);
				Assert.That(delegateDone.Task.Wait(TimeSpan.FromSeconds(5)), Is.True);
				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.IsTimeoutRejected(), Is.False);
				Assert.That(result.FailedReason, Is.Not.EqualTo(PolicyResultFailedReason.Timeout));
				Assert.That(result.Errors.OfType<TimeoutRejectedException>(), Is.Empty);
				AssertNoInnerMarkerAnywhere(result);
			}
			started.Dispose();
			cancellationIssued.Dispose();
		}

		[Test]
		public async Task Should_Timeout_When_Async_Delegate_Blocks_Synchronously_Past_Deadline()
		{
			var policy = new TimeoutPolicy(ShortTimeout);

			var result = await policy.HandleAsync(ct =>
			{
				WaitForDeadlineCancellation(ct);
				return Task.CompletedTask;
			});

			AssertTimeoutResultShape(result, ShortTimeout);
			AssertNoInnerMarkerAnywhere(result);
		}

		[Test]
		public async Task Should_Timeout_When_Async_Generic_Delegate_Blocks_Synchronously_Then_Returns_Incomplete_Task()
		{
			var policy = new TimeoutPolicy(ShortTimeout);

			var result = await policy.HandleAsync<int>(ct =>
			{
				WaitForDeadlineCancellation(ct);
				return new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously).Task;
			});

			AssertTimeoutResultShape(result, ShortTimeout);
			Assert.That(result.Result, Is.EqualTo(default(int)));
			AssertNoInnerMarkerAnywhere(result);
		}

		[Test]
		public async Task Should_Return_Timeout_When_Deadline_Cancellation_Callback_Throws()
		{
			UnobservedTaskExceptionEventArgs unobservedArgs = null;
			EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) => unobservedArgs = e;
			TaskScheduler.UnobservedTaskException += handler;
			try
			{
				var policy = new TimeoutPolicy(ShortTimeout);

				var result = await policy.HandleAsync(async ct =>
				{
					ct.Register(() => throw new InvalidOperationException("callback boom"));
					await Task.Delay(System.Threading.Timeout.Infinite, ct);
				});

				AssertTimeoutResultShape(result, ShortTimeout);
				Assert.That(result.CatchBlockErrors, Is.Empty);
				Assert.That(result.CriticalError, Is.Null);
				AssertNoInnerMarkerAnywhere(result);

				await Task.Delay(50);
				ForceGc();
				Assert.That(unobservedArgs, Is.Null);
			}
			finally
			{
				TaskScheduler.UnobservedTaskException -= handler;
			}
		}

		[TestCase(false, true)]
		[TestCase(true, true)]
		[TestCase(false, false)]
		[TestCase(true, false)]
		public async Task Should_Hard_Exclude_Internal_Marker_Before_User_Filter_Predicates(bool useExclude, bool useExpressionFilter)
		{
			var recorder = new FilterRecorder();
			var policy = new TimeoutPolicy(ShortTimeout);
			if (useExpressionFilter)
			{
				Expression<Func<Exception, bool>> expression = ex => recorder.Predicate(ex);
				if (useExclude)
				{
					policy.ExcludeError(expression);
				}
				else
				{
					policy.IncludeError(expression);
				}
			}
			else
			{
				if (useExclude)
				{
					policy.ExcludeError<Exception>(ex => recorder.Predicate(ex));
				}
				else
				{
					policy.IncludeError<Exception>(ex => recorder.Predicate(ex));
				}
			}

			var result = await policy.HandleAsync(_ => Task.Delay(TimeSpan.FromSeconds(5)));

			AssertTimeoutResultShape(result, ShortTimeout);
			Assert.That(recorder.Calls, Is.Zero);
			Assert.That(result.CatchBlockErrors, Is.Empty);
			Assert.That(result.CriticalError, Is.Null);
			AssertNoInnerMarkerAnywhere(result);
		}

		[Test]
		public void Should_Ceiling_SubMillisecond_And_Fractional_Timeouts_To_Wait_Milliseconds()
		{
			Assert.That(TimeoutPolicy.ToWaitMilliseconds(TimeSpan.FromTicks(1)), Is.EqualTo(1));
			Assert.That(TimeoutPolicy.ToWaitMilliseconds(TimeSpan.FromMilliseconds(1)), Is.EqualTo(1));
			Assert.That(TimeoutPolicy.ToWaitMilliseconds(TimeSpan.FromTicks(TimeSpan.TicksPerMillisecond + 1)), Is.EqualTo(2));
			Assert.That(TimeoutPolicy.ToWaitMilliseconds(TimeSpan.FromMilliseconds(int.MaxValue)), Is.EqualTo(int.MaxValue));
		}

		[Test]
		public async Task Should_Treat_OperationCanceledException_With_Own_Token_As_Ordinary_Delegate_Exception()
		{
			var policy = new TimeoutPolicy(ShortTimeout);
			using (var ownCts = new CancellationTokenSource())
			{
				var delegateCompletion = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
				var result = await policy.HandleAsync(ct =>
				{
					ct.Register(() => delegateCompletion.TrySetException(
						new OperationCanceledException("own token", ownCts.Token)));
					return delegateCompletion.Task;
				});

				Assert.That(result.IsTimeoutRejected(), Is.False);
				Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
				Assert.That(result.Errors.Single(), Is.TypeOf<OperationCanceledException>());
				AssertNoInnerMarkerAnywhere(result);
			}
		}

		[Test]
		public void Should_Preserve_All_Inner_Exceptions_When_Sync_Delegate_Throws_AggregateException()
		{
			var policy = new TimeoutPolicy(GenerousTimeout);

			var result = policy.Handle(() =>
				throw new AggregateException(new InvalidOperationException("one"), new ArgumentException("two")));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsTimeoutRejected(), Is.False);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			var aggregate = result.Errors.Single() as AggregateException;
			Assert.That(aggregate, Is.Not.Null);
			Assert.That(aggregate.InnerExceptions.Count, Is.EqualTo(2));
			Assert.That(aggregate.InnerExceptions.OfType<InvalidOperationException>().Count(), Is.EqualTo(1));
			Assert.That(aggregate.InnerExceptions.OfType<ArgumentException>().Count(), Is.EqualTo(1));
		}

		[Test]
		public void Should_Classify_Cancellation_When_Sync_Delegate_Throws_AggregateException_With_Caller_Canceled_Token()
		{
			using (var cts = new CancellationTokenSource())
			{
				var policy = new TimeoutPolicy(GenerousTimeout);

				var result = policy.Handle(() =>
				{
					cts.Cancel();
					throw new AggregateException(new OperationCanceledException(cts.Token));
				}, cts.Token);

				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.IsTimeoutRejected(), Is.False);
				Assert.That(result.FailedReason, Is.Not.EqualTo(PolicyResultFailedReason.Timeout));
			}
		}

		[Test]
		public async Task Should_Not_Leave_Unobserved_Exceptions_Across_Disposal_Paths()
		{
			UnobservedTaskExceptionEventArgs unobservedArgs = null;
			EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) => unobservedArgs = e;
			TaskScheduler.UnobservedTaskException += handler;
			try
			{
				var generous = new TimeoutPolicy(GenerousTimeout);
				var success = await generous.HandleAsync(_ => Task.FromResult(42));
				Assert.That(success.IsSuccess, Is.True);

				var faulted = await generous.HandleAsync<int>(_ =>
				{
					throw new InvalidOperationException("boom");
				});
				Assert.That(faulted.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));

				using (var cts = new CancellationTokenSource())
				{
					cts.CancelAfter(20);
					var canceled = await generous.HandleAsync(async ct =>
						await Task.Delay(System.Threading.Timeout.Infinite, ct), token: cts.Token);
					Assert.That(canceled.IsCanceled, Is.True);
				}

				var shortPolicy = new TimeoutPolicy(ShortTimeout);
				var timeout = await shortPolicy.HandleAsync(async _ =>
				{
					await Task.Delay(150);
					throw new InvalidOperationException("late fault");
				});
				Assert.That(timeout.IsTimeoutRejected(), Is.True);

				await Task.Delay(300);
				ForceGc();
				Assert.That(unobservedArgs, Is.Null);
			}
			finally
			{
				TaskScheduler.UnobservedTaskException -= handler;
			}
		}

		[Test]
		public async Task Should_Isolate_State_Across_Concurrent_Async_Handles()
		{
			var policy = new TimeoutPolicy(TimeSpan.FromMilliseconds(100));
			var tasks = Enumerable.Range(0, 20).Select(i =>
			{
				if (i % 2 == 0)
				{
					return policy.HandleAsync<int>(_ => Task.FromResult(i));
				}
				return policy.HandleAsync<int>(async ct =>
				{
					await Task.Delay(500);
					return i;
				});
			}).ToArray();

			var results = await Task.WhenAll(tasks);
			for (int i = 0; i < results.Length; i++)
			{
				if (i % 2 == 0)
				{
					Assert.That(results[i].IsSuccess, Is.True, $"index {i}");
					Assert.That(results[i].Result, Is.EqualTo(i));
					Assert.That(results[i].IsTimeoutRejected(), Is.False);
				}
				else
				{
					Assert.That(results[i].IsTimeoutRejected(), Is.True, $"index {i}");
					Assert.That(results[i].Result, Is.EqualTo(default(int)));
					AssertNoInnerMarkerAnywhere(results[i]);
				}
			}
		}

		[Test]
		public async Task Should_Isolate_State_Across_Concurrent_Sync_Handles()
		{
			ThreadPool.GetMinThreads(out int minWorkerThreads, out int minCompletionPortThreads);
			ThreadPool.SetMinThreads(Math.Max(minWorkerThreads, 32), minCompletionPortThreads);
			try
			{
				var policy = new TimeoutPolicy(TimeSpan.FromMilliseconds(100));
				var release = new ManualResetEventSlim(false);
				var slowDelegatesFinished = new CountdownEvent(5);
				try
				{
					var tasks = Enumerable.Range(0, 10).Select(i => Task.Run(() => i % 2 == 0
						? policy.Handle<int>(() => i)
						: policy.Handle<int>(() =>
						{
							try
							{
								release.Wait(TimeSpan.FromSeconds(10));
								return i;
							}
							finally
							{
								slowDelegatesFinished.Signal();
							}
						}))).ToArray();

					var results = await Task.WhenAll(tasks);
					for (int i = 0; i < results.Length; i++)
					{
						if (i % 2 == 0)
						{
							Assert.That(results[i].IsSuccess, Is.True, $"index {i}");
							Assert.That(results[i].Result, Is.EqualTo(i));
							Assert.That(results[i].IsTimeoutRejected(), Is.False);
						}
						else
						{
							Assert.That(results[i].IsTimeoutRejected(), Is.True, $"index {i}");
							Assert.That(results[i].Result, Is.EqualTo(default(int)));
							AssertNoInnerMarkerAnywhere(results[i]);
						}
					}
				}
				finally
				{
					release.Set();
					slowDelegatesFinished.Wait(TimeSpan.FromSeconds(5));
					release.Dispose();
					slowDelegatesFinished.Dispose();
				}
			}
			finally
			{
				ThreadPool.SetMinThreads(minWorkerThreads, minCompletionPortThreads);
			}
		}

		[Test]
		public async Task Should_Start_One_Deadline_At_Handling_Start_For_Token_Honoring_And_Ignoring_Delegates()
		{
			var timeout = TimeSpan.FromMilliseconds(150);
			var policy = new TimeoutPolicy(timeout);

			var honoredCanceled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			var honoredWatch = Stopwatch.StartNew();
			var honoredResult = await policy.HandleAsync(async ct =>
			{
				using (ct.Register(() => honoredCanceled.TrySetResult(true)))
				{
					await Task.Delay(System.Threading.Timeout.Infinite, ct);
				}
			});
			honoredWatch.Stop();

			Assert.That(honoredResult.IsTimeoutRejected(), Is.True);
			Assert.That(honoredCanceled.Task.Wait(TimeSpan.FromSeconds(2)), Is.True);
			Assert.That(honoredWatch.Elapsed, Is.GreaterThanOrEqualTo(TimeSpan.FromMilliseconds(100)));
			Assert.That(honoredWatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)));

			var ignoringWatch = Stopwatch.StartNew();
			var ignoringResult = await policy.HandleAsync(_ => Task.Delay(TimeSpan.FromSeconds(5)));
			ignoringWatch.Stop();

			Assert.That(ignoringResult.IsTimeoutRejected(), Is.True);
			Assert.That(ignoringWatch.Elapsed, Is.GreaterThanOrEqualTo(TimeSpan.FromMilliseconds(100)));
			Assert.That(ignoringWatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)));
		}

		[Test]
		public async Task Should_Return_Failed_Result_When_Async_Delegate_Returns_Null_Task()
		{
			var policy = new TimeoutPolicy(GenerousTimeout);

			var result = await policy.HandleAsync(_ => null);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsTimeoutRejected(), Is.False);
			Assert.That(result.Errors.Single(), Is.TypeOf<InvalidOperationException>());
			Assert.That(result.Errors.Single().Message, Does.Contain("null task"));
		}

		[Test]
		public async Task Should_Return_Failed_Result_When_Generic_Async_Delegate_Returns_Null_Task()
		{
			var policy = new TimeoutPolicy(GenerousTimeout);

			var result = await policy.HandleAsync<int>(_ => null);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsTimeoutRejected(), Is.False);
			Assert.That(result.Result, Is.EqualTo(default(int)));
			Assert.That(result.Errors.Single(), Is.TypeOf<InvalidOperationException>());
			Assert.That(result.Errors.Single().Message, Does.Contain("null task"));
		}
	}
}
