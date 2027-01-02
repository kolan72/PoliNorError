using System;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	public sealed partial class TimeoutPolicy
	{
		// Per-call state shared between the race wrapper and finalization: it owns the linked
		// token source (caller token), the deadline timer, the timed-out flag and the internal
		// marker exception. All of it is created per Handle/HandleAsync call, so a TimeoutPolicy
		// instance stays free of mutable state and is safe for concurrent calls.
		private sealed class TimeoutState
		{
			private readonly CancellationTokenSource _linkedCts;
			private readonly CancellationTokenSource _timerCts;
			private readonly CancellationToken _linkedToken;
			private readonly Stopwatch _stopwatch;
			private readonly Task _timeoutTask;
			private int _timedOut;
			private int _disposed;
			// Volatile-backed: the race marks abandonment before the exception leaves the wrapper,
			// finalization reads it after Execute* returns.
			private int _abandoned;

			internal TimeoutState(CancellationToken callerToken, TimeSpan timeout)
			{
				CallerToken = callerToken;
				Timeout = timeout;
				_linkedCts = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
				_linkedToken = _linkedCts.Token;
				_timerCts = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
				_stopwatch = Stopwatch.StartNew();
				_timeoutTask = RunTimeoutTaskAsync();
			}

			internal CancellationToken CallerToken { get; }

			internal TimeSpan Timeout { get; }

			// Cached in the constructor so reads after Dispose cannot throw ObjectDisposedException.
			internal CancellationToken LinkedToken => _linkedToken;

			internal bool TimedOut => Volatile.Read(ref _timedOut) != 0;

			internal bool Abandoned => Volatile.Read(ref _abandoned) != 0;

			internal Task TimeoutTask => _timeoutTask;

			internal bool IsDeadlineExpired => _timeoutTask.IsCompleted || GetRemainingTimeout() <= TimeSpan.Zero;

			internal TimeSpan GetRemainingTimeout()
			{
				var remaining = Timeout - _stopwatch.Elapsed;
				return remaining < TimeSpan.Zero ? TimeSpan.Zero : remaining;
			}

			private async Task RunTimeoutTaskAsync()
			{
				try
				{
					await Task.Delay(Timeout, _timerCts.Token).ConfigureAwait(false);
				}
				catch (OperationCanceledException)
				{
					// Caller cancellation or Dispose canceled the timer: never treat it as a timeout.
					return;
				}
				catch (ObjectDisposedException)
				{
					return;
				}
				SafeCancelLinked();
			}

			// Cancels the linked token (so a token-honoring delegate observes the deadline),
			// records the timeout and creates the marker exception.
			internal TimeoutRejectedExceptionInner FailTimeout()
			{
				Interlocked.Exchange(ref _timedOut, 1);
				SafeCancelLinked();
				return new TimeoutRejectedExceptionInner(Timeout);
			}

			private void SafeCancelLinked()
			{
				try
				{
					_linkedCts.Cancel();
				}
				catch (ObjectDisposedException)
				{
				}
				catch (AggregateException)
				{
				}
				catch (Exception)
				{
					// A user cancellation callback threw: never let it escape or fault the timer task.
				}
			}

			// The raced task did not complete before the decision point: observe its faults so a
			// late exception never becomes an UnobservedTaskException, and defer disposal of the
			// linked token source until the task completes - a late token registration must not
			// hit ObjectDisposedException. Dispose itself is idempotent.
			internal void Abandon(Task task)
			{
				if (task is null)
				{
					return;
				}
				if (Interlocked.Exchange(ref _abandoned, 1) != 0)
				{
					return;
				}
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
				if (Interlocked.Exchange(ref _disposed, 1) != 0)
				{
					return;
				}
				CancelTimer();
				_timerCts.Dispose();
				_linkedCts.Dispose();
			}

			private void CancelTimer()
			{
				try
				{
					_timerCts.Cancel();
				}
				catch (ObjectDisposedException)
				{
				}
				catch (AggregateException)
				{
				}
				catch (Exception)
				{
				}
			}
		}

		// An exception counts as deadline-caused only when this call's linked token is canceled
		// while the caller's token is not: caller cancellation always wins and must reach the
		// processor unchanged so it classifies the result as canceled.
		// Task.Wait(int, CancellationToken) only takes whole milliseconds; ValidateTimeout has
		// already bounded the value to (0, int.MaxValue]. Ceiling keeps sub-millisecond deadlines
		// positive instead of truncating them to 0.
		internal static int ToWaitMilliseconds(TimeSpan timeout) => (int)Math.Ceiling(timeout.TotalMilliseconds);

		private static bool IsDeadlineCausedCancellation(Exception ex, TimeoutState state)
		{
			var linkedToken = state.LinkedToken;
			if (!linkedToken.IsCancellationRequested || state.CallerToken.IsCancellationRequested)
			{
				return false;
			}
			return ContainsDeadlineCausedOperationCanceledException(ex, linkedToken);
		}

		private static bool ContainsDeadlineCausedOperationCanceledException(Exception ex, CancellationToken linkedToken)
		{
			if (ex is AggregateException ae)
			{
				foreach (var inner in ae.InnerExceptions)
				{
					if (ContainsDeadlineCausedOperationCanceledException(inner, linkedToken))
					{
						return true;
					}
				}
				return false;
			}
			if (ex is OperationCanceledException oce)
			{
				var token = oce.CancellationToken;
				// Legacy 'new OperationCanceledException()' carries a non-cancelable token and is
				// accepted; an explicit token must be this call's linked token.
				return !token.CanBeCanceled || token.Equals(linkedToken);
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

			if (delegateTask is null)
			{
				throw new InvalidOperationException("The delegate returned a null task.");
			}

			// The delegate's synchronous prefix may have blocked past the deadline: never accept
			// its result once the deadline has expired. Caller cancellation takes precedence.
			if (state.CallerToken.IsCancellationRequested)
			{
				state.Abandon(delegateTask);
				throw new OperationCanceledException(state.CallerToken);
			}
			if (state.IsDeadlineExpired)
			{
				var deadlineError = state.FailTimeout();
				state.Abandon(delegateTask);
				throw deadlineError;
			}

			await Task.WhenAny(delegateTask, state.TimeoutTask).ConfigureAwait(configureAwait);

			if (delegateTask.IsCompleted)
			{
				// Race precedence: task completion wins over timer state. Surface the delegate
				// outcome unchanged - except for a deadline-caused cancellation, which becomes
				// this policy's timeout.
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

			if (delegateTask is null)
			{
				throw new InvalidOperationException("The delegate returned a null task.");
			}

			if (state.CallerToken.IsCancellationRequested)
			{
				state.Abandon(delegateTask);
				throw new OperationCanceledException(state.CallerToken);
			}
			if (state.IsDeadlineExpired)
			{
				var deadlineError = state.FailTimeout();
				state.Abandon(delegateTask);
				throw deadlineError;
			}

			await Task.WhenAny(delegateTask, state.TimeoutTask).ConfigureAwait(configureAwait);

			if (delegateTask.IsCompleted)
			{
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

		private static void RunSync(Action target, TimeoutState state)
		{
			// No token is passed to Task.Run: the delegate must start even when the deadline is
			// already close. The wait below bounds it. Task.Wait has no (TimeSpan, CancellationToken)
			// overload; the milliseconds value is validated to fit an int.
			var task = Task.Run(target);
			var remaining = state.GetRemainingTimeout();
			if (remaining <= TimeSpan.Zero)
			{
				if (state.CallerToken.IsCancellationRequested)
				{
					state.Abandon(task);
					throw new OperationCanceledException(state.CallerToken);
				}
				var deadlineError = state.FailTimeout();
				state.Abandon(task);
				throw deadlineError;
			}

			bool completed;
			try
			{
				completed = task.Wait(ToWaitMilliseconds(remaining), state.CallerToken);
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
				// Wait observed the task's exception; unwrap a single inner exception so filters
				// see the original type, but preserve all inner exceptions of a multi-fault.
				if (IsDeadlineCausedCancellation(ae, state))
				{
					throw state.FailTimeout();
				}
				var original = ae.InnerExceptions.Count == 1 ? ae.InnerExceptions[0] : (Exception)ae;
				ExceptionDispatchInfo.Capture(original).Throw();
				return;
			}

			if (!completed)
			{
				if (state.CallerToken.IsCancellationRequested)
				{
					state.Abandon(task);
					throw new OperationCanceledException(state.CallerToken);
				}
				var timeoutError = state.FailTimeout();
				state.Abandon(task);
				throw timeoutError;
			}
		}

		private static T RunSync<T>(Func<T> target, TimeoutState state)
		{
			var task = Task.Run(target);
			var remaining = state.GetRemainingTimeout();
			if (remaining <= TimeSpan.Zero)
			{
				if (state.CallerToken.IsCancellationRequested)
				{
					state.Abandon(task);
					throw new OperationCanceledException(state.CallerToken);
				}
				var deadlineError = state.FailTimeout();
				state.Abandon(task);
				throw deadlineError;
			}

			bool completed;
			try
			{
				completed = task.Wait(ToWaitMilliseconds(remaining), state.CallerToken);
			}
			catch (OperationCanceledException)
			{
				state.Abandon(task);
				throw;
			}
			catch (AggregateException ae)
			{
				if (IsDeadlineCausedCancellation(ae, state))
				{
					throw state.FailTimeout();
				}
				var original = ae.InnerExceptions.Count == 1 ? ae.InnerExceptions[0] : (Exception)ae;
				ExceptionDispatchInfo.Capture(original).Throw();
				return default;
			}

			if (!completed)
			{
				if (state.CallerToken.IsCancellationRequested)
				{
					state.Abandon(task);
					throw new OperationCanceledException(state.CallerToken);
				}
				var timeoutError = state.FailTimeout();
				state.Abandon(task);
				throw timeoutError;
			}
			return task.Result;
		}
	}
}
