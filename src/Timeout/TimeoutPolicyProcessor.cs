using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	/// <summary>
	/// A TimeoutPolicy processor that executes delegates with a deadline and records a
	/// <see cref="TimeoutPolicyException"/> when the budget is exceeded.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The deadline is enforced non-cooperatively. Synchronous delegates run on the thread pool via
	/// <see cref="Task.Run(Action, CancellationToken)"/> and are raced against a delay; asynchronous
	/// delegates are raced against <see cref="Task.Delay(TimeSpan, CancellationToken)"/>. When the deadline
	/// fires the delegate keeps running in the background and is abandoned (its exception is observed to
	/// avoid unobserved-exception termination).
	/// </para>
	/// <para>
	/// Error filters and error processors apply to the delegate's processed exceptions and to the synthetic
	/// <see cref="TimeoutPolicyException"/> of a breach. When the error filter excludes the breach, the result
	/// carries <see cref="PolicyResult.ErrorFilterUnsatisfied"/> equal to <see langword="true"/>.
	/// </para>
	/// </remarks>
	public sealed partial class TimeoutPolicyProcessor : PolicyProcessor, ITimeoutPolicyProcessor, ICanAddErrorFilter<TimeoutPolicyProcessor>
	{
		private readonly TimeSpan _timeout;

		private readonly EmptyErrorContext _emptyErrorContext;

		private bool _failedIfError;

		/// <summary>
		/// Initializes a new instance of the <see cref="TimeoutPolicyProcessor"/> class.
		/// </summary>
		/// <param name="timeout">The execution budget; must be greater than <see cref="TimeSpan.Zero"/>.</param>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is not greater than <see cref="TimeSpan.Zero"/>.</exception>
		public TimeoutPolicyProcessor(TimeSpan timeout) : this(timeout, null)
		{
		}

		/// <summary>
		/// Initializes a new instance of the <see cref="TimeoutPolicyProcessor"/> class with a custom error processor.
		/// </summary>
		/// <param name="timeout">The execution budget; must be greater than <see cref="TimeSpan.Zero"/>.</param>
		/// <param name="bulkErrorProcessor"><see cref="IBulkErrorProcessor"/></param>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is not greater than <see cref="TimeSpan.Zero"/>.</exception>
		public TimeoutPolicyProcessor(TimeSpan timeout, IBulkErrorProcessor bulkErrorProcessor) : base(bulkErrorProcessor)
		{
			if (timeout <= TimeSpan.Zero)
			{
				throw new ArgumentOutOfRangeException(nameof(timeout), timeout, $"{nameof(timeout)} must be greater than {nameof(TimeSpan.Zero)}.");
			}
			_timeout = timeout;
			_emptyErrorContext = EmptyErrorContext.DefaultSimple;
		}

		/// <summary>
		/// Creates and returns the <see cref="TimeoutPolicyProcessor"/> class, which represents the default implementation of the <see cref="ITimeoutPolicyProcessor"/> interface.
		/// </summary>
		/// <param name="timeout">The execution budget; must be greater than <see cref="TimeSpan.Zero"/>.</param>
		/// <returns></returns>
		public static ITimeoutPolicyProcessor CreateDefault(TimeSpan timeout) => new TimeoutPolicyProcessor(timeout);

		/// <summary>
		/// Creates and returns the <see cref="TimeoutPolicyProcessor"/> class, which represents the default implementation of the <see cref="ITimeoutPolicyProcessor"/> interface.
		/// </summary>
		/// <param name="timeout">The execution budget; must be greater than <see cref="TimeSpan.Zero"/>.</param>
		/// <param name="bulkErrorProcessor"><see cref="IBulkErrorProcessor"/></param>
		/// <returns></returns>
		public static ITimeoutPolicyProcessor CreateDefault(TimeSpan timeout, IBulkErrorProcessor bulkErrorProcessor) => new TimeoutPolicyProcessor(timeout, bulkErrorProcessor);

		internal static TimeoutPolicyProcessor CreateFailingOnError(TimeSpan timeout)
		{
			return new TimeoutPolicyProcessor(timeout)
			{
				_failedIfError = true
			};
		}

		internal static TimeoutPolicyProcessor CreateFailingOnError(TimeSpan timeout, IBulkErrorProcessor bulkErrorProcessor)
		{
			return new TimeoutPolicyProcessor(timeout, bulkErrorProcessor)
			{
				_failedIfError = true
			};
		}

		///<inheritdoc cref = "ITimeoutPolicyProcessor.Execute"/>
		public PolicyResult Execute(Action action, CancellationToken token = default)
		{
			return Execute(action, _emptyErrorContext, token);
		}

		/// <summary>
		/// Executes the delegate <paramref name="action"/> with the <paramref name="param"/> argument, enforcing the timeout budget.
		/// </summary>
		/// <typeparam name="TParam">The type of the parameter of <paramref name="action"/>.</typeparam>
		/// <param name="action">The delegate to handle.</param>
		/// <param name="param">The parameter to pass to <paramref name="action"/>.</param>
		/// <param name="token"><see cref="CancellationToken"></see></param>
		/// <returns></returns>
		public PolicyResult Execute<TParam>(Action<TParam> action, TParam param, CancellationToken token = default)
		{
			return Execute(action, param, new EmptyErrorContext<TParam>(param), token);
		}

		/// <summary>
		/// Executes the delegate <paramref name="action"/> with an error context, enforcing the timeout budget.
		/// </summary>
		/// <typeparam name="TErrorContext">The type of the error context.</typeparam>
		/// <param name="action">The delegate to handle.</param>
		/// <param name="param">The error context value.</param>
		/// <param name="token"><see cref="CancellationToken"></see></param>
		/// <returns></returns>
		public PolicyResult Execute<TErrorContext>(Action action, TErrorContext param, CancellationToken token = default)
		{
			var emptyContext = new EmptyErrorContext<TErrorContext>(param);
			return Execute(action, (EmptyErrorContext)emptyContext, token);
		}

		private PolicyResult Execute(Action action, EmptyErrorContext emptyErrorContext, CancellationToken token = default)
		{
			if (action == null)
				return new PolicyResult().WithNoDelegateException();

			var result = PolicyResult.ForSync();

			if (token.IsCancellationRequested)
			{
				result.SetCanceledEarly();
				return result;
			}

			result.SetExecuted();

			var timedOut = false;
			try
			{
				var task = Task.Run(() => CancellationAwareInvocation.InvokeCapturingCancel(action, token), token);
				var delayTask = Task.Delay(_timeout, token);
				if (Task.WhenAny(task, delayTask).GetAwaiter().GetResult() == delayTask)
				{
					if (token.IsCancellationRequested)
					{
						result.SetFailedAndCanceled(new OperationCanceledException(token));
					}
					else
					{
						timedOut = true;
						ObserveAbandonedTask(task);
					}
				}
				else
				{
					result.SetResultBasedOnCancellation(task.GetAwaiter().GetResult());
				}
			}
			catch (OperationCanceledException oe) when (token.IsCancellationRequested)
			{
				result.SetFailedAndCanceled(oe);
			}
			catch (AggregateException ae) when (ae.IsOperationCanceledWithRequestedToken(token))
			{
				result.SetFailedAndCanceled(ae.GetCancellationException(token));
			}
			catch (Exception ex) when (!ShouldPropagateFilterUnsatisfied(ErrorFilter.GetCanHandle(), ex, false, result, out bool filterAccepted))
			{
				if (filterAccepted)
				{
					TryHandleByEvaluatingRuleThenProcessException(
						ex,
						result,
						emptyErrorContext,
						PolicyRule<Unit>.Default,
						ErrorProcessingCancellationEffect.Propagate,
						token);
					if (_failedIfError)
					{
						result.SetFailedInner();
					}
				}
			}

			if (timedOut)
			{
				HandleTimeout(result, emptyErrorContext, token);
			}
			return result;
		}

		private PolicyResult Execute<TParam>(Action<TParam> action, TParam param, EmptyErrorContext emptyErrorContext, CancellationToken token = default)
		{
			if (action == null)
				return new PolicyResult().WithNoDelegateException();

			var result = PolicyResult.ForSync();

			if (token.IsCancellationRequested)
			{
				result.SetCanceledEarly();
				return result;
			}

			result.SetExecuted();

			var timedOut = false;
			try
			{
				var task = Task.Run(() => CancellationAwareInvocation.InvokeCapturingCancel(action, param, token), token);
				var delayTask = Task.Delay(_timeout, token);
				if (Task.WhenAny(task, delayTask).GetAwaiter().GetResult() == delayTask)
				{
					if (token.IsCancellationRequested)
					{
						result.SetFailedAndCanceled(new OperationCanceledException(token));
					}
					else
					{
						timedOut = true;
						ObserveAbandonedTask(task);
					}
				}
				else
				{
					result.SetResultBasedOnCancellation(task.GetAwaiter().GetResult());
				}
			}
			catch (OperationCanceledException oe) when (token.IsCancellationRequested)
			{
				result.SetFailedAndCanceled(oe);
			}
			catch (AggregateException ae) when (ae.IsOperationCanceledWithRequestedToken(token))
			{
				result.SetFailedAndCanceled(ae.GetCancellationException(token));
			}
			catch (Exception ex) when (!ShouldPropagateFilterUnsatisfied(ErrorFilter.GetCanHandle(), ex, false, result, out bool filterAccepted))
			{
				if (filterAccepted)
				{
					TryHandleByEvaluatingRuleThenProcessException(
						ex,
						result,
						emptyErrorContext,
						PolicyRule<Unit>.Default,
						ErrorProcessingCancellationEffect.Propagate,
						token);
					if (_failedIfError)
					{
						result.SetFailedInner();
					}
				}
			}

			if (timedOut)
			{
				HandleTimeout(result, emptyErrorContext, token);
			}
			return result;
		}

		///<inheritdoc cref = "ITimeoutPolicyProcessor.Execute{T}"/>
		public PolicyResult<T> Execute<T>(Func<T> func, CancellationToken token = default)
		{
			return Execute(func, _emptyErrorContext, token);
		}

		/// <summary>
		/// Executes the delegate <paramref name="func"/> with the <paramref name="param"/> argument, enforcing the timeout budget.
		/// </summary>
		/// <typeparam name="TParam">The type of the parameter of <paramref name="func"/>.</typeparam>
		/// <typeparam name="T">The type of the result.</typeparam>
		/// <param name="func">The delegate to handle.</param>
		/// <param name="param">The parameter to pass to <paramref name="func"/>.</param>
		/// <param name="token"><see cref="CancellationToken"></see></param>
		/// <returns></returns>
		public PolicyResult<T> Execute<TParam, T>(Func<TParam, T> func, TParam param, CancellationToken token = default)
		{
			return Execute(func, param, new EmptyErrorContext<TParam>(param), token);
		}

		/// <summary>
		/// Executes the delegate <paramref name="func"/> with an error context, enforcing the timeout budget.
		/// </summary>
		/// <typeparam name="TErrorContext">The type of the error context.</typeparam>
		/// <typeparam name="T">The type of the result.</typeparam>
		/// <param name="func">The delegate to handle.</param>
		/// <param name="param">The error context value.</param>
		/// <param name="token"><see cref="CancellationToken"></see></param>
		/// <returns></returns>
		public PolicyResult<T> Execute<TErrorContext, T>(Func<T> func, TErrorContext param, CancellationToken token = default)
		{
			var emptyContext = new EmptyErrorContext<TErrorContext>(param);
			return Execute(func, (EmptyErrorContext)emptyContext, token);
		}

		private PolicyResult<T> Execute<T>(Func<T> func, EmptyErrorContext emptyErrorContext, CancellationToken token = default)
		{
			if (func == null)
				return new PolicyResult<T>().WithNoDelegateException();

			var result = PolicyResult<T>.ForSync();

			if (token.IsCancellationRequested)
			{
				result.SetCanceledEarly();
				return result;
			}

			result.SetExecuted();

			var timedOut = false;
			try
			{
				T outcome = default;
				var task = Task.Run(() => CancellationAwareInvocation.InvokeCapturingCancel(func, token, out outcome), token);
				var delayTask = Task.Delay(_timeout, token);
				if (Task.WhenAny(task, delayTask).GetAwaiter().GetResult() == delayTask)
				{
					if (token.IsCancellationRequested)
					{
						result.SetFailedAndCanceled(new OperationCanceledException(token));
					}
					else
					{
						timedOut = true;
						ObserveAbandonedTask(task);
					}
				}
				else
				{
					result.SetResultBasedOnCancellation(task.GetAwaiter().GetResult(), outcome);
				}
			}
			catch (OperationCanceledException oe) when (token.IsCancellationRequested)
			{
				result.SetFailedAndCanceled(oe);
			}
			catch (AggregateException ae) when (ae.IsOperationCanceledWithRequestedToken(token))
			{
				result.SetFailedAndCanceled(ae.GetCancellationException(token));
			}
			catch (Exception ex) when (!ShouldPropagateFilterUnsatisfied(ErrorFilter.GetCanHandle(), ex, false, result, out bool filterAccepted))
			{
				if (filterAccepted)
				{
					TryHandleByEvaluatingRuleThenProcessException(
						ex,
						result,
						emptyErrorContext,
						PolicyRule<Unit>.Default,
						ErrorProcessingCancellationEffect.Propagate,
						token);
					if (_failedIfError)
					{
						result.SetFailedInner();
					}
				}
			}

			if (timedOut)
			{
				HandleTimeout(result, emptyErrorContext, token);
			}
			return result;
		}

		private PolicyResult<T> Execute<TParam, T>(Func<TParam, T> func, TParam param, EmptyErrorContext emptyErrorContext, CancellationToken token = default)
		{
			if (func == null)
				return new PolicyResult<T>().WithNoDelegateException();

			var result = PolicyResult<T>.ForSync();

			if (token.IsCancellationRequested)
			{
				result.SetCanceledEarly();
				return result;
			}

			result.SetExecuted();

			var timedOut = false;
			try
			{
				T outcome = default;
				var task = Task.Run(() => CancellationAwareInvocation.InvokeCapturingCancel(func, param, token, out outcome), token);
				var delayTask = Task.Delay(_timeout, token);
				if (Task.WhenAny(task, delayTask).GetAwaiter().GetResult() == delayTask)
				{
					if (token.IsCancellationRequested)
					{
						result.SetFailedAndCanceled(new OperationCanceledException(token));
					}
					else
					{
						timedOut = true;
						ObserveAbandonedTask(task);
					}
				}
				else
				{
					result.SetResultBasedOnCancellation(task.GetAwaiter().GetResult(), outcome);
				}
			}
			catch (OperationCanceledException oe) when (token.IsCancellationRequested)
			{
				result.SetFailedAndCanceled(oe);
			}
			catch (AggregateException ae) when (ae.IsOperationCanceledWithRequestedToken(token))
			{
				result.SetFailedAndCanceled(ae.GetCancellationException(token));
			}
			catch (Exception ex) when (!ShouldPropagateFilterUnsatisfied(ErrorFilter.GetCanHandle(), ex, false, result, out bool filterAccepted))
			{
				if (filterAccepted)
				{
					TryHandleByEvaluatingRuleThenProcessException(
						ex,
						result,
						emptyErrorContext,
						PolicyRule<Unit>.Default,
						ErrorProcessingCancellationEffect.Propagate,
						token);
					if (_failedIfError)
					{
						result.SetFailedInner();
					}
				}
			}

			if (timedOut)
			{
				HandleTimeout(result, emptyErrorContext, token);
			}
			return result;
		}

		/// <summary>
		/// Processes a deadline breach: reports cancellation if the token was canceled, otherwise runs the
		/// synthetic <see cref="TimeoutPolicyException"/> through the standard error filter and processor pipeline.
		/// </summary>
		private void HandleTimeout(PolicyResult result, EmptyErrorContext emptyErrorContext, CancellationToken token)
		{
			if (token.IsCancellationRequested)
			{
				result.SetFailedAndCanceled(new OperationCanceledException(token));
				return;
			}

			var breach = new TimeoutPolicyException(_timeout);
			if (ShouldPropagateFilterUnsatisfied(ErrorFilter.GetCanHandle(), breach, false, result, out bool filterAccepted))
			{
				result.SetFailedWithError(breach);
				return;
			}

			if (filterAccepted)
			{
				TryHandleByEvaluatingRuleThenProcessException(
					breach,
					result,
					emptyErrorContext,
					PolicyRule<Unit>.Default,
					ErrorProcessingCancellationEffect.Propagate,
					token);
				if (_failedIfError)
				{
					result.SetFailedInner();
				}
			}
		}

		private async Task HandleTimeoutAsync(PolicyResult result, EmptyErrorContext emptyErrorContext, bool configureAwait, CancellationToken token)
		{
			if (token.IsCancellationRequested)
			{
				result.SetFailedAndCanceled(new OperationCanceledException(token));
				return;
			}

			var breach = new TimeoutPolicyException(_timeout);
			if (ShouldPropagateFilterUnsatisfied(ErrorFilter.GetCanHandle(), breach, false, result, out bool filterAccepted))
			{
				result.SetFailedWithError(breach);
				return;
			}

			if (filterAccepted)
			{
				await TryHandleByEvaluatingRuleThenProcessExceptionAsync(
					breach,
					result,
					emptyErrorContext,
					AsyncPolicyRule<Unit>.Default,
					ErrorProcessingCancellationEffect.Propagate,
					configureAwait,
					token).ConfigureAwait(configureAwait);
				if (_failedIfError)
				{
					result.SetFailedInner();
				}
			}
		}

		private static void ObserveAbandonedTask(Task task)
		{
			task.ContinueWith(
				t => _ = t.Exception,
				CancellationToken.None,
				TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
				TaskScheduler.Default);
		}

		public TimeoutPolicyProcessor WithErrorContextProcessorOf<TErrorContext>(Action<Exception, ProcessingErrorInfo<TErrorContext>> actionProcessor)
		{
			return this.WithErrorContextProcessorOf<TimeoutPolicyProcessor, TErrorContext>(actionProcessor);
		}

		public TimeoutPolicyProcessor WithErrorContextProcessorOf<TErrorContext>(Action<Exception, ProcessingErrorInfo<TErrorContext>> actionProcessor, CancellationType cancellationType)
		{
			return this.WithErrorContextProcessorOf<TimeoutPolicyProcessor, TErrorContext>(actionProcessor, cancellationType);
		}

		public TimeoutPolicyProcessor WithErrorContextProcessorOf<TErrorContext>(Action<Exception, ProcessingErrorInfo<TErrorContext>, CancellationToken> actionProcessor)
		{
			return this.WithErrorContextProcessorOf<TimeoutPolicyProcessor, TErrorContext>(actionProcessor);
		}

		public TimeoutPolicyProcessor WithErrorContextProcessorOf<TErrorContext>(Func<Exception, ProcessingErrorInfo<TErrorContext>, Task> funcProcessor)
		{
			return this.WithErrorContextProcessorOf<TimeoutPolicyProcessor, TErrorContext>(funcProcessor);
		}

		public TimeoutPolicyProcessor WithErrorContextProcessorOf<TErrorContext>(Func<Exception, ProcessingErrorInfo<TErrorContext>, Task> funcProcessor, CancellationType cancellationType)
		{
			return this.WithErrorContextProcessorOf<TimeoutPolicyProcessor, TErrorContext>(funcProcessor, cancellationType);
		}

		public TimeoutPolicyProcessor WithErrorContextProcessorOf<TErrorContext>(Func<Exception, ProcessingErrorInfo<TErrorContext>, CancellationToken, Task> funcProcessor)
		{
			return this.WithErrorContextProcessorOf<TimeoutPolicyProcessor, TErrorContext>(funcProcessor);
		}

		public TimeoutPolicyProcessor WithErrorContextProcessor<TErrorContext>(DefaultErrorProcessor<TErrorContext> errorProcessor)
		{
			return this.WithErrorContextProcessor<TimeoutPolicyProcessor, TErrorContext>(errorProcessor);
		}

		///<inheritdoc cref = "ICanAddErrorFilter{TimeoutPolicyProcessor}.AddErrorFilter(NonEmptyCatchBlockFilter)"/>
		public TimeoutPolicyProcessor AddErrorFilter(NonEmptyCatchBlockFilter filter)
		{
			this.AddNonEmptyCatchBlockFilter(filter);
			return this;
		}

		///<inheritdoc cref = "ICanAddErrorFilter{TimeoutPolicyProcessor}.AddErrorFilter(Func{IEmptyCatchBlockFilter, NonEmptyCatchBlockFilter})"/>
		public TimeoutPolicyProcessor AddErrorFilter(Func<IEmptyCatchBlockFilter, NonEmptyCatchBlockFilter> filterFactory)
		{
			this.AddNonEmptyCatchBlockFilter(filterFactory);
			return this;
		}
	}
}
