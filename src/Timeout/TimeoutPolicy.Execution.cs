using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	public sealed partial class TimeoutPolicy
	{
		private sealed class TimeoutState
		{
			private TimeoutRejectedException _exception;

			public PolicyResultFailedReason? SelectFailureReason(Exception ex)
			{
				return _exception != null && ReferenceEquals(ex, _exception)
					? PolicyResultFailedReason.Timeout
					: (PolicyResultFailedReason?)null;
			}

			public TimeoutRejectedException GetOrCreateException(TimeSpan timeout)
			{
				if (_exception == null)
				{
					_exception = new TimeoutRejectedException($"The operation did not complete within the configured timeout of {timeout}.", timeout);
				}
				return _exception;
			}
		}

		private sealed class TimeoutExecutionContext
		{
			private readonly CancellationTokenSource _linkedCts;
			private int _disposed;
			private int _handedOff;

			public TimeoutExecutionContext(CancellationToken callerToken, TimeSpan timeout)
			{
				_linkedCts = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
				_linkedCts.CancelAfter(timeout);
				State = new TimeoutState();
			}

			public TimeoutState State { get; }

			public CancellationToken DeadlineToken => _linkedCts.Token;

			public TimeoutRejectedException FailTimeout(TimeSpan timeout)
			{
				var exception = State.GetOrCreateException(timeout);
				try
				{
					_linkedCts.Cancel();
				}
				catch (ObjectDisposedException)
				{
				}
				return exception;
			}

			public void DisposeAfter(Task task)
			{
				if (task == null || task.IsCompleted)
				{
					Dispose();
					return;
				}

				if (Interlocked.Exchange(ref _handedOff, 1) == 0)
				{
					task.ContinueWith(
						_ => DisposeCore(),
						CancellationToken.None,
						TaskContinuationOptions.ExecuteSynchronously,
						TaskScheduler.Default);
				}
			}

			public void Dispose()
			{
				if (Interlocked.Exchange(ref _handedOff, 1) == 0)
				{
					DisposeCore();
				}
			}

			private void DisposeCore()
			{
				if (Interlocked.Exchange(ref _disposed, 1) == 0)
				{
					_linkedCts.Dispose();
				}
			}
		}

		private static TimeoutRejectedException FailTimeout(TimeoutExecutionContext context, TimeSpan timeout, Task abandonedTask)
		{
			var exception = context.FailTimeout(timeout);
			if (abandonedTask != null)
			{
				ObserveFault(abandonedTask);
				context.DisposeAfter(abandonedTask);
			}
			return exception;
		}

		private static void ObserveFault(Task task)
		{
			if (task == null)
			{
				return;
			}

			if (task.IsCompleted)
			{
				_ = task.Exception;
				return;
			}

			task.ContinueWith(
				t => { _ = t.Exception; },
				CancellationToken.None,
				TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
				TaskScheduler.Default);
		}

		private static bool IsDeadlineCancellation(Exception ex, TimeoutExecutionContext context, CancellationToken callerToken)
		{
			if (callerToken.IsCancellationRequested || !context.DeadlineToken.IsCancellationRequested)
			{
				return false;
			}

			if (ex is OperationCanceledException)
			{
				return true;
			}

			if (ex is AggregateException ae)
			{
				foreach (var inner in ae.InnerExceptions)
				{
					if (inner is OperationCanceledException)
					{
						return true;
					}
				}
			}

			return false;
		}

		private static Exception UnwrapAggregateException(AggregateException ae)
		{
			return ae.InnerExceptions.Count == 1 ? ae.InnerExceptions[0] : ae;
		}

		private static async Task RunWithTimeoutAsync(
			Func<CancellationToken, Task> target,
			TimeoutExecutionContext context,
			TimeSpan timeout,
			CancellationToken callerToken,
			bool configureAwait)
		{
			Task delegateTask;
			try
			{
				delegateTask = target(context.DeadlineToken);
			}
			catch (Exception ex) when (IsDeadlineCancellation(ex, context, callerToken))
			{
				throw FailTimeout(context, timeout, null);
			}

			if (delegateTask == null)
			{
				delegateTask = Task.FromException(new NullReferenceException("The delegate returned a null Task."));
			}

			using (var delayCts = CancellationTokenSource.CreateLinkedTokenSource(callerToken))
			{
				try
				{
					var delayTask = Task.Delay(timeout, delayCts.Token);
					var completed = await Task.WhenAny(delegateTask, delayTask).ConfigureAwait(configureAwait);

					if (delegateTask.IsCompleted || ReferenceEquals(completed, delegateTask))
					{
						delayCts.Cancel();
						try
						{
							await delegateTask.ConfigureAwait(configureAwait);
						}
						catch (Exception ex) when (IsDeadlineCancellation(ex, context, callerToken))
						{
							throw FailTimeout(context, timeout, delegateTask);
						}
						return;
					}

					if (callerToken.IsCancellationRequested)
					{
						ObserveFault(delegateTask);
						context.DisposeAfter(delegateTask);
						throw new OperationCanceledException(callerToken);
					}

					throw FailTimeout(context, timeout, delegateTask);
				}
				finally
				{
					delayCts.Cancel();
				}
			}
		}

		private static async Task<T> RunWithTimeoutAsync<T>(
			Func<CancellationToken, Task<T>> target,
			TimeoutExecutionContext context,
			TimeSpan timeout,
			CancellationToken callerToken,
			bool configureAwait)
		{
			T result = default;
			await RunWithTimeoutAsync(
				async ct => { result = await target(ct).ConfigureAwait(configureAwait); },
				context,
				timeout,
				callerToken,
				configureAwait).ConfigureAwait(configureAwait);
			return result;
		}

		private static void RunWithTimeout(
			Action target,
			TimeoutExecutionContext context,
			TimeSpan timeout,
			CancellationToken callerToken,
			bool translateDeadlineCancellation)
		{
			var task = Task.Run(target);
			try
			{
				if (!task.Wait((int)timeout.TotalMilliseconds, callerToken))
				{
					throw FailTimeout(context, timeout, task);
				}
			}
			catch (OperationCanceledException) when (callerToken.IsCancellationRequested)
			{
				ObserveFault(task);
				context.DisposeAfter(task);
				throw;
			}
			catch (AggregateException ae)
			{
				var inner = UnwrapAggregateException(ae);
				if (translateDeadlineCancellation && IsDeadlineCancellation(inner, context, callerToken))
				{
					throw FailTimeout(context, timeout, task);
				}
				ObserveFault(task);
				ExceptionDispatchInfo.Capture(inner).Throw();
				throw;
			}
		}

		private static T RunWithTimeout<T>(
			Func<T> target,
			TimeoutExecutionContext context,
			TimeSpan timeout,
			CancellationToken callerToken,
			bool translateDeadlineCancellation)
		{
			var task = Task.Run(target);
			try
			{
				if (!task.Wait((int)timeout.TotalMilliseconds, callerToken))
				{
					throw FailTimeout(context, timeout, task);
				}
				return task.Result;
			}
			catch (OperationCanceledException) when (callerToken.IsCancellationRequested)
			{
				ObserveFault(task);
				context.DisposeAfter(task);
				throw;
			}
			catch (AggregateException ae)
			{
				var inner = UnwrapAggregateException(ae);
				if (translateDeadlineCancellation && IsDeadlineCancellation(inner, context, callerToken))
				{
					throw FailTimeout(context, timeout, task);
				}
				ObserveFault(task);
				ExceptionDispatchInfo.Capture(inner).Throw();
				throw;
			}
		}
	}
}
