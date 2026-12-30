using NUnit.Framework;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class TimeoutPolicyProcessorTests
	{
		private static readonly TimeSpan ShortTimeout = BlockingWorkload.ShortTimeout;
		private static readonly TimeSpan LongTimeout = BlockingWorkload.LongTimeout;

		[Test]
		public void Should_Throw_When_Timeout_Is_Not_Positive(
			[Values(0, -1)] int milliseconds)
		{
			var timeout = TimeSpan.FromMilliseconds(milliseconds);

			Assert.Throws<ArgumentOutOfRangeException>(() => new TimeoutPolicyProcessor(timeout));
			Assert.Throws<ArgumentOutOfRangeException>(() => new TimeoutPolicyProcessor(timeout, new BulkErrorProcessor()));
			Assert.Throws<ArgumentOutOfRangeException>(() => TimeoutPolicyProcessor.CreateDefault(timeout));
			Assert.Throws<ArgumentOutOfRangeException>(() => TimeoutPolicyProcessor.CreateFailingOnError(timeout));
		}

		[Test]
		public void Should_Succeed_When_Sync_Action_Completes_Within_Budget()
		{
			var processor = TimeoutPolicyProcessor.CreateDefault(LongTimeout);
			bool ran = false;

			var result = processor.Execute(() => ran = true);

			Assert.That(ran, Is.True);
			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.NoError, Is.True);
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.Errors, Is.Empty);
		}

		[Test]
		public void Should_Succeed_When_Sync_Func_Completes_Within_Budget()
		{
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);

			var result = processor.Execute(() => 42);

			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.NoError, Is.True);
			Assert.That(result.Result, Is.EqualTo(42));
		}

		[Test]
		public async Task Should_Succeed_When_Async_Action_Completes_Within_Budget()
		{
			var processor = TimeoutPolicyProcessor.CreateDefault(LongTimeout);
			bool ran = false;

			var result = await processor.ExecuteAsync(async _ =>
			{
				await Task.Yield();
				ran = true;
			});

			Assert.That(ran, Is.True);
			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.NoError, Is.True);
		}

		[Test]
		public async Task Should_Succeed_When_Async_Func_Completes_Within_Budget()
		{
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);

			var result = await processor.ExecuteAsync(async _ =>
			{
				await Task.Yield();
				return 42;
			});

			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.NoError, Is.True);
			Assert.That(result.Result, Is.EqualTo(42));
		}

		[Test]
		public void Should_Return_DelegateIsNull_When_Action_Is_Null()
		{
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);

			var result = processor.Execute((Action)null);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.DelegateIsNull));
			Assert.That(result.LastError, Is.TypeOf<NoDelegateException>());
		}

		[Test]
		public void Should_Return_DelegateIsNull_When_Func_Is_Null()
		{
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);

			var result = processor.Execute((Func<int>)null);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.DelegateIsNull));
			Assert.That(result.LastError, Is.TypeOf<NoDelegateException>());
		}

		[Test]
		public async Task Should_Return_DelegateIsNull_When_Async_Delegates_Are_Null()
		{
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);

			var actionResult = await processor.ExecuteAsync((Func<CancellationToken, Task>)null);
			var funcResult = await processor.ExecuteAsync((Func<CancellationToken, Task<int>>)null);

			Assert.That(actionResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.DelegateIsNull));
			Assert.That(funcResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.DelegateIsNull));
		}

		[Test]
		public void Should_Return_CanceledEarly_When_Token_PreCanceled()
		{
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);
			using (var cts = new CancellationTokenSource())
			{
				cts.Cancel();
				bool ran = false;

				var actionResult = processor.Execute(() => ran = true, cts.Token);
				var funcResult = processor.Execute(() => 42, cts.Token);

				Assert.That(ran, Is.False);
				Assert.That(actionResult.IsCanceled, Is.True);
				Assert.That(actionResult.NoError, Is.True);
				Assert.That(funcResult.IsCanceled, Is.True);
				Assert.That(funcResult.NoError, Is.True);
			}
		}

		[Test]
		public async Task Should_Return_CanceledEarly_When_Token_PreCanceled_Async()
		{
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);
			using (var cts = new CancellationTokenSource())
			{
				cts.Cancel();
				bool ran = false;

				var actionResult = await processor.ExecuteAsync(async _ =>
				{
					await Task.Yield();
					ran = true;
				}, false, cts.Token);
				var funcResult = await processor.ExecuteAsync(async _ =>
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
		public void Should_Fail_With_TimeoutPolicyException_When_Sync_Action_Exceeds_Budget()
		{
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(ShortTimeout);
			using (var work = new BlockingWorkload())
			{
				var result = processor.Execute(work.SyncAction);

				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
				Assert.That(result.IsCanceled, Is.False);
				Assert.That(result.NoError, Is.False);
				Assert.That(result.ErrorFilterUnsatisfied, Is.False);
				Assert.That(result.LastError, Is.TypeOf<TimeoutPolicyException>());
				Assert.That(result.Errors.Count(), Is.EqualTo(1));
				Assert.That(result.Errors.First(), Is.TypeOf<TimeoutPolicyException>());
			}
		}

		[Test]
		public void Should_Fail_With_TimeoutPolicyException_When_Sync_Func_Exceeds_Budget()
		{
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(ShortTimeout);
			using (var work = new BlockingWorkload())
			{
				var result = processor.Execute(work.SyncFunc);

				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
				Assert.That(result.Result, Is.EqualTo(default(int)));
				Assert.That(result.LastError, Is.TypeOf<TimeoutPolicyException>());
			}
		}

		[Test]
		public async Task Should_Fail_With_TimeoutPolicyException_When_Async_Action_Exceeds_Budget()
		{
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(ShortTimeout);
			using (var work = new BlockingWorkload())
			{
				var result = await processor.ExecuteAsync(work.AsyncAction);

				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
				Assert.That(result.IsCanceled, Is.False);
				Assert.That(result.LastError, Is.TypeOf<TimeoutPolicyException>());
				Assert.That(result.Errors.OfType<TimeoutPolicyException>().Count(), Is.EqualTo(1));
			}
		}

		[Test]
		public async Task Should_Fail_With_TimeoutPolicyException_When_Async_Func_Exceeds_Budget()
		{
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(ShortTimeout);
			using (var work = new BlockingWorkload())
			{
				var result = await processor.ExecuteAsync(work.AsyncFunc);

				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
				Assert.That(result.Result, Is.EqualTo(default(int)));
				Assert.That(result.LastError, Is.TypeOf<TimeoutPolicyException>());
			}
		}

		[Test]
		public void Should_Record_Breach_Without_Failing_When_Default_Processor()
		{
			var processor = TimeoutPolicyProcessor.CreateDefault(ShortTimeout);
			using (var work = new BlockingWorkload())
			{
				var result = processor.Execute(work.SyncAction);

				Assert.That(result.IsFailed, Is.False);
				Assert.That(result.IsCanceled, Is.False);
				Assert.That(result.IsPolicySuccess, Is.True);
				Assert.That(result.NoError, Is.False);
				Assert.That(result.LastError, Is.TypeOf<TimeoutPolicyException>());
			}
		}

		[Test]
		public void Should_Record_Delegate_Exception_Within_Budget()
		{
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);

			var result = processor.Execute(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsCanceled, Is.False);
			Assert.That(result.ErrorFilterUnsatisfied, Is.False);
			Assert.That(result.LastError, Is.TypeOf<InvalidOperationException>());
			Assert.That(result.LastError.Message, Is.EqualTo("boom"));
			Assert.That(result.Errors.Count(), Is.EqualTo(1));
		}

		[Test]
		public void Should_Record_Delegate_Exception_Within_Budget_For_Generic_Delegate()
		{
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);

			var result = processor.Execute<int>(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.Result, Is.EqualTo(default(int)));
			Assert.That(result.LastError, Is.TypeOf<InvalidOperationException>());
		}

		[Test]
		public async Task Should_Record_Delegate_Exception_Within_Budget_Async()
		{
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);

			Func<CancellationToken, Task> func = _ => throw new InvalidOperationException("boom");
			var result = await processor.ExecuteAsync(func);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.LastError, Is.TypeOf<InvalidOperationException>());
		}

		[Test]
		public void Should_Record_Delegate_Exception_Within_Budget_Without_Failing_When_Default_Processor()
		{
			var processor = TimeoutPolicyProcessor.CreateDefault(LongTimeout);

			var result = processor.Execute(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.NoError, Is.False);
			Assert.That(result.LastError, Is.TypeOf<InvalidOperationException>());
		}

		[Test]
		public void Should_Mark_ErrorFilterUnsatisfied_When_Delegate_Exception_Is_Excluded()
		{
			int processedCount = 0;
			var bulk = new BulkErrorProcessor().WithErrorProcessorOf((Exception _) => processedCount++);
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout, bulk);
			processor.ExcludeError<InvalidOperationException>();

			var exception = new InvalidOperationException("excluded");
			var result = processor.Execute(() => throw exception);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.ErrorFilterUnsatisfied, Is.True);
			Assert.That(result.LastError, Is.SameAs(exception));
			Assert.That(processedCount, Is.Zero);
		}

		[Test]
		public void Should_Mark_ErrorFilterUnsatisfied_When_Breach_Is_Excluded()
		{
			int processedCount = 0;
			var bulk = new BulkErrorProcessor().WithErrorProcessorOf((Exception _) => processedCount++);
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(ShortTimeout, bulk);
			processor.ExcludeError<TimeoutPolicyException>();

			using (var work = new BlockingWorkload())
			{
				var result = processor.Execute(work.SyncAction);

				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
				Assert.That(result.ErrorFilterUnsatisfied, Is.True);
				Assert.That(result.LastError, Is.TypeOf<TimeoutPolicyException>());
				Assert.That(processedCount, Is.Zero);
			}
		}

		[Test]
		public async Task Should_Mark_ErrorFilterUnsatisfied_When_Breach_Is_Excluded_Async()
		{
			int processedCount = 0;
			var bulk = new BulkErrorProcessor().WithErrorProcessorOf((Exception _) => processedCount++);
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(ShortTimeout, bulk);
			processor.ExcludeError<TimeoutPolicyException>();

			using (var work = new BlockingWorkload())
			{
				var result = await processor.ExecuteAsync(work.AsyncAction);

				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.ErrorFilterUnsatisfied, Is.True);
				Assert.That(result.LastError, Is.TypeOf<TimeoutPolicyException>());
				Assert.That(processedCount, Is.Zero);
			}
		}

		[Test]
		public void Should_Run_Error_Processors_On_Breach()
		{
			Exception processed = null;
			var bulk = new BulkErrorProcessor().WithErrorProcessorOf((Exception ex) => processed = ex);
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(ShortTimeout, bulk);

			using (var work = new BlockingWorkload())
			{
				var result = processor.Execute(work.SyncAction);

				Assert.That(processed, Is.TypeOf<TimeoutPolicyException>());
				Assert.That(processed, Is.SameAs(result.LastError));
			}
		}

		[Test]
		public async Task Should_Run_Error_Processors_On_Breach_Async()
		{
			Exception processed = null;
			var bulk = new BulkErrorProcessor().WithErrorProcessorOf((Exception ex) => processed = ex);
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(ShortTimeout, bulk);

			using (var work = new BlockingWorkload())
			{
				var result = await processor.ExecuteAsync(work.AsyncFunc);

				Assert.That(processed, Is.TypeOf<TimeoutPolicyException>());
				Assert.That(processed, Is.SameAs(result.LastError));
			}
		}

		[Test]
		public void Should_Run_Error_Processors_On_Delegate_Exception()
		{
			Exception processed = null;
			var bulk = new BulkErrorProcessor().WithErrorProcessorOf((Exception ex) => processed = ex);
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout, bulk);

			var result = processor.Execute(() => throw new InvalidOperationException("boom"));

			Assert.That(processed, Is.TypeOf<InvalidOperationException>());
			Assert.That(processed, Is.SameAs(result.LastError));
		}

		[Test]
		public void Should_Cancel_When_Token_Is_Canceled_MidFlight()
		{
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);
			using (var cts = new CancellationTokenSource())
			{
				var result = processor.Execute(() =>
				{
					cts.Cancel();
					throw new OperationCanceledException(cts.Token);
				}, cts.Token);

				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
				Assert.That(result.PolicyCanceledError, Is.Not.Null);
				Assert.That(result.LastError, Is.Null);
			}
		}

		[Test]
		public async Task Should_Cancel_When_Token_Is_Canceled_MidFlight_Async()
		{
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);
			using (var cts = new CancellationTokenSource())
			{
				Func<CancellationToken, Task> func = async ct =>
				{
					cts.Cancel();
					await Task.Yield();
					ct.ThrowIfCancellationRequested();
				};

				var result = await processor.ExecuteAsync(func, false, cts.Token);

				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			}
		}

		[Test]
		public void Should_Prefer_Cancellation_Over_Breach_When_Token_Canceled_At_Deadline()
		{
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(ShortTimeout);
			using (var cts = new CancellationTokenSource())
			using (var work = new BlockingWorkload())
			{
				Action action = () =>
				{
					cts.Cancel();
					work.SyncAction();
				};

				var result = processor.Execute(action, cts.Token);

				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
				Assert.That(result.Errors.OfType<TimeoutPolicyException>().Any(), Is.False);
			}
		}

		[Test]
		public async Task Should_Prefer_Cancellation_Over_Breach_When_Token_Canceled_At_Deadline_Async()
		{
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(ShortTimeout);
			using (var cts = new CancellationTokenSource())
			using (var work = new BlockingWorkload())
			{
				Func<CancellationToken, Task> func = async ct =>
				{
					cts.Cancel();
					await work.AsyncAction(ct);
				};

				var result = await processor.ExecuteAsync(func, false, cts.Token);

				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.Errors.OfType<TimeoutPolicyException>().Any(), Is.False);
			}
		}

		[Test]
		public void Should_Provide_Param_To_Error_Context_Processor_On_TParam_Overloads()
		{
			ProcessingErrorInfo<int> captured = null;
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout)
				.WithErrorContextProcessorOf<int>((ex, info) => captured = info);

			var actionResult = processor.Execute<int>(_ => throw new InvalidOperationException("boom"), 7);
			Assert.That(actionResult.IsFailed, Is.True);
			Assert.That(captured, Is.Not.Null);
			Assert.That(captured.Param, Is.EqualTo(7));

			captured = null;
			var funcResult = processor.Execute<int, int>(_ => throw new InvalidOperationException("boom"), 9);
			Assert.That(funcResult.IsFailed, Is.True);
			Assert.That(captured, Is.Not.Null);
			Assert.That(captured.Param, Is.EqualTo(9));
		}

		[Test]
		public async Task Should_Provide_Param_To_Error_Context_Processor_On_Async_TParam_Overloads()
		{
			ProcessingErrorInfo<int> captured = null;
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout)
				.WithErrorContextProcessorOf<int>((ex, info) => captured = info);

			var actionResult = await processor.ExecuteAsync<int>(async (_, ct) =>
			{
				await Task.Yield();
				throw new InvalidOperationException("boom");
			}, 7, false, default);
			Assert.That(actionResult.IsFailed, Is.True);
			Assert.That(captured, Is.Not.Null);
			Assert.That(captured.Param, Is.EqualTo(7));

			captured = null;
			var funcResult = await processor.ExecuteAsync<int, int>(async (_, ct) =>
			{
				await Task.Yield();
				throw new InvalidOperationException("boom");
			}, 9, false, default);
			Assert.That(funcResult.IsFailed, Is.True);
			Assert.That(captured, Is.Not.Null);
			Assert.That(captured.Param, Is.EqualTo(9));
		}

		[Test]
		public void Should_Provide_Context_To_Error_Context_Processor_On_TErrorContext_Overloads()
		{
			ProcessingErrorInfo<string> captured = null;
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout)
				.WithErrorContextProcessorOf<string>((ex, info) => captured = info);

			var actionResult = processor.Execute<string>(() => throw new InvalidOperationException("boom"), "ctx");
			Assert.That(actionResult.IsFailed, Is.True);
			Assert.That(captured, Is.Not.Null);
			Assert.That(captured.Param, Is.EqualTo("ctx"));

			captured = null;
			var funcResult = processor.Execute<string, int>(() => throw new InvalidOperationException("boom"), "ctx2");
			Assert.That(funcResult.IsFailed, Is.True);
			Assert.That(captured, Is.Not.Null);
			Assert.That(captured.Param, Is.EqualTo("ctx2"));
		}

		[Test]
		public async Task Should_ExecuteAsync_With_Token_Extension_Overload()
		{
			var processor = TimeoutPolicyProcessor.CreateDefault(LongTimeout);

			var actionResult = await processor.ExecuteAsync(async _ =>
			{
				await Task.Yield();
				throw new InvalidOperationException("boom");
			}, CancellationToken.None);
			var funcResult = await processor.ExecuteAsync(async _ =>
			{
				await Task.Yield();
				return 42;
			}, CancellationToken.None);

			Assert.That(actionResult.IsFailed, Is.False);
			Assert.That(actionResult.LastError, Is.TypeOf<InvalidOperationException>());
			Assert.That(funcResult.IsSuccess, Is.True);
			Assert.That(funcResult.Result, Is.EqualTo(42));
		}

		[Test]
		public void Should_Use_ConfigureAwaitTrue_Async()
		{
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);

			var result = processor.ExecuteAsync(async _ =>
			{
				await Task.Yield();
				throw new InvalidOperationException("boom");
			}, true, default).GetAwaiter().GetResult();

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.LastError, Is.TypeOf<InvalidOperationException>());
		}

		[Test]
		public void Should_Observe_Abandoned_Task_Exception()
		{
			bool unobservedRaised = false;
			EventHandler<UnobservedTaskExceptionEventArgs> handler = (s, e) =>
			{
				unobservedRaised = true;
				e.SetObserved();
			};
			TaskScheduler.UnobservedTaskException += handler;
			try
			{
				var processor = TimeoutPolicyProcessor.CreateFailingOnError(ShortTimeout);
				using (var work = new BlockingWorkload())
				{
					Action action = () =>
					{
						work.SyncAction();
						throw new InvalidOperationException("late");
					};

					var result = processor.Execute(action);
					Assert.That(result.LastError, Is.TypeOf<TimeoutPolicyException>());
				}

				Thread.Sleep(100);
				GC.Collect();
				GC.WaitForPendingFinalizers();
				GC.Collect();

				Assert.That(unobservedRaised, Is.False);
			}
			finally
			{
				TaskScheduler.UnobservedTaskException -= handler;
			}
		}
	}
}
