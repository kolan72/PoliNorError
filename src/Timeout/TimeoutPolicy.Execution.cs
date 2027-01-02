using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	public sealed partial class TimeoutPolicy
	{
		// Per-call state shared between the race wrapper and finalization: it owns the linked
		// token source (caller token + CancelAfter(timeout)), the timed-out flag and the internal
		// marker exception. All of it is created per Handle/HandleAsync call, so a TimeoutPolicy
		// instance stays free of mutable state and is safe for concurrent calls.
		private sealed class TimeoutState
		{
			private readonly CancellationTokenSource _linkedCts;
			private int _disposed;
			// Volatile-backed: the race marks abandonment before the exception leaves the wrapper,
			// finalization reads it after Execute* returns.
			private int _abandoned;

			internal TimeoutState(CancellationToken callerToken, TimeSpan timeout)
			{
				CallerToken = callerToken;
				Timeout = timeout;
				_linkedCts = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
				_linkedCts.CancelAfter(timeout);
			}

			internal CancellationToken CallerToken { get; }

			internal TimeSpan Timeout { get; }

			internal CancellationToken LinkedToken => _linkedCts.Token;

			internal bool TimedOut { get; private set; }

			internal TimeoutRejectedExceptionInner Inner { get; private set; }

			internal bool Abandoned => Volatile.Read(ref _abandoned) != 0;

			// Cancels the linked token (so a token-honoring delegate observes the deadline),
			// records the timeout and creates the marker exception exactly once.
			internal TimeoutRejectedExceptionInner FailTimeout()
			{
				TimedOut = true;
				if (Inner is null)
				{
					Inner = new TimeoutRejectedExceptionInner(Timeout);
				}
				try
				{
					_linkedCts.Cancel();
				}
				catch (ObjectDisposedException)
				{
				}
				return Inner;
			}

			// The raced task did not complete before the decision point: observe its faults so a
			// late exception never becomes an UnobservedTaskException, and defer disposal of the
			// linked token source until the task completes - a late token registration must not
			// hit ObjectDisposedException. Dispose itself is idempotent.
			internal void Abandon(Task task)
			{
				Interlocked.Exchange(ref _abandoned, 1);
				task.ContinueWith(
					t => _ = t.Exception,
					CancellationToken.None,
					TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
					TaskScheduler.Default);
				task.ContinueWith(
					(_, state) => ((TimeoutState)state).Dispose(),
					this,
					CancellationToken.None,
					TaskContinuationOptions.ExecuteSynchronously,
					TaskScheduler.Default);
			}

			internal void Dispose()
			{
				if (Interlocked.Exchange(ref _disposed, 1) == 0)
				{
					_linkedCts.Dispose();
				}
			}
		}

		// An exception counts as deadline-caused only when this call's linked token is canceled
		// while the caller's token is not: caller cancellation always wins and must reach the
		// processor unchanged so it classifies the result as canceled.
		// Task.Wait(int, CancellationToken) only takes whole milliseconds; ValidateTimeout has
		// already bounded the value to (0, int.MaxValue].
		private static int ToWaitMilliseconds(TimeSpan timeout) => (int)timeout.TotalMilliseconds;

		private static bool IsDeadlineCausedCancellation(Exception ex, TimeoutState state)
			=> IsOperationCanceled(ex)
			   && state.LinkedToken.IsCancellationRequested
			   && !state.CallerToken.IsCancellationRequested;

		private static bool IsOperationCanceled(Exception ex)
		{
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

		private static async Task RunAsync(Func<CancellationToken, Task> target, TimeoutState state, bool configureAwait)
		{
			Task delegateTask;
			try
			{
				delegateTask = target(state.LinkedToken);
			}
			catch (Exception ex) when (IsDeadlineCausedCancellation(ex, state))
			{
				throw state.FailTimeout();
			}

			var delayCts = CancellationTokenSource.CreateLinkedTokenSource(state.CallerToken);
			try
			{
				var delayTask = Task.Delay(state.Timeout, delayCts.Token);
				await Task.WhenAny(delegateTask, delayTask).ConfigureAwait(configureAwait);

				if (delegateTask.IsCompleted)
				{
					// Race precedence: task completion wins over timer state. Release the delay
					// timer, then surface the delegate outcome unchanged - except for a
					// deadline-caused cancellation, which becomes this policy's timeout.
					try
					{
						delayCts.Cancel();
					}
					catch (ObjectDisposedException)
					{
					}
					try
					{
						await delegateTask.ConfigureAwait(configureAwait);
					}
					catch (Exception ex) when (IsDeadlineCausedCancellation(ex, state))
					{
						throw state.FailTimeout();
					}
					return;
				}

				if (state.CallerToken.IsCancellationRequested)
				{
					state.Abandon(delegateTask);
					throw new OperationCanceledException(state.CallerToken);
				}

				var timeoutError = state.FailTimeout();
				state.Abandon(delegateTask);
				throw timeoutError;
			}
			finally
			{
				delayCts.Dispose();
			}
		}

		private static async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> target, TimeoutState state, bool configureAwait)
		{
			Task<T> delegateTask;
			try
			{
				delegateTask = target(state.LinkedToken);
			}
			catch (Exception ex) when (IsDeadlineCausedCancellation(ex, state))
			{
				throw state.FailTimeout();
			}

			var delayCts = CancellationTokenSource.CreateLinkedTokenSource(state.CallerToken);
			try
			{
				var delayTask = Task.Delay(state.Timeout, delayCts.Token);
				await Task.WhenAny(delegateTask, delayTask).ConfigureAwait(configureAwait);

				if (delegateTask.IsCompleted)
				{
					try
					{
						delayCts.Cancel();
					}
					catch (ObjectDisposedException)
					{
					}
					try
					{
						return await delegateTask.ConfigureAwait(configureAwait);
					}
					catch (Exception ex) when (IsDeadlineCausedCancellation(ex, state))
					{
						throw state.FailTimeout();
					}
				}

				if (state.CallerToken.IsCancellationRequested)
				{
					state.Abandon(delegateTask);
					throw new OperationCanceledException(state.CallerToken);
				}

				var timeoutError = state.FailTimeout();
				state.Abandon(delegateTask);
				throw timeoutError;
			}
			finally
			{
				delayCts.Dispose();
			}
		}

		private static void RunSync(Action target, TimeoutState state)
		{
			// No token is passed to Task.Run: the delegate must start even when the deadline is
			// already close. The wait below bounds it. Task.Wait has no (TimeSpan, CancellationToken)
			// overload; the milliseconds value is validated to fit an int.
			var task = Task.Run(target);
			bool completed;
			try
			{
				completed = task.Wait(ToWaitMilliseconds(state.Timeout), state.CallerToken);
			}
			catch (OperationCanceledException)
			{
				// The caller canceled while waiting: rethrow unchanged so the processor
				// classifies the result as canceled. The task may still be running.
				state.Abandon(task);
				throw;
			}
			catch (AggregateException ae)
			{
				// Wait observed the task's exception; unwrap it so filters see the original type.
				var original = ae.InnerException ?? ae;
				if (IsDeadlineCausedCancellation(original, state))
				{
					throw state.FailTimeout();
				}
				ExceptionDispatchInfo.Capture(original).Throw();
				return;
			}

			if (!completed)
			{
				var timeoutError = state.FailTimeout();
				state.Abandon(task);
				throw timeoutError;
			}
		}

		private static T RunSync<T>(Func<T> target, TimeoutState state)
		{
			var task = Task.Run(target);
			bool completed;
			try
			{
				completed = task.Wait(ToWaitMilliseconds(state.Timeout), state.CallerToken);
			}
			catch (OperationCanceledException)
			{
				state.Abandon(task);
				throw;
			}
			catch (AggregateException ae)
			{
				var original = ae.InnerException ?? ae;
				if (IsDeadlineCausedCancellation(original, state))
				{
					throw state.FailTimeout();
				}
				ExceptionDispatchInfo.Capture(original).Throw();
				return default;
			}

			if (!completed)
			{
				var timeoutError = state.FailTimeout();
				state.Abandon(task);
				throw timeoutError;
			}
			return task.Result;
		}
	}
}
