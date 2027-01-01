using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	/// <summary>
	/// A SimplePolicy processor that can handle delegates.
	/// </summary>
	public sealed class SimplePolicyProcessor : PolicyProcessor, ISimplePolicyProcessor, ICanAddErrorFilter<SimplePolicyProcessor>
	{
		private readonly EmptyErrorContext _emptyErrorContext;

		private readonly bool _rethrowIfErrorFilterUnsatisfied;

		private bool _failedIfError;

		///<inheritdoc cref = "SimplePolicyProcessor(IBulkErrorProcessor, bool)"/>
		public SimplePolicyProcessor(bool rethrowIfErrorFilterUnsatisfied = false) : this(null, rethrowIfErrorFilterUnsatisfied) { }

		/// <summary>
		/// Initializes a new instance of the SimplePolicyProcessor
		/// </summary>
		/// <param name="bulkErrorProcessor"><see cref="IBulkErrorProcessor"/></param>
		/// <param name="rethrowIfErrorFilterUnsatisfied">Specifies whether an exception is rethrown if the error filter is unsatisfied.</param>
		public SimplePolicyProcessor(IBulkErrorProcessor bulkErrorProcessor, bool rethrowIfErrorFilterUnsatisfied = false) : this(bulkErrorProcessor, null, rethrowIfErrorFilterUnsatisfied)
		{ }

		internal SimplePolicyProcessor(CatchBlockFilter catchBlockFilter, IBulkErrorProcessor bulkErrorProcessor = null, bool rethrowIfErrorFilterUnsatisfied = false) : this(bulkErrorProcessor, (catchBlockFilter ?? new CatchBlockFilter()).ErrorFilter, rethrowIfErrorFilterUnsatisfied)
		{ }

		private SimplePolicyProcessor(IBulkErrorProcessor bulkErrorProcessor, ExceptionFilter exceptionFilter, bool rethrowIfErrorFilterUnsatisfied) : base(exceptionFilter ?? new ExceptionFilter(), bulkErrorProcessor)
		{
			_emptyErrorContext = EmptyErrorContext.DefaultSimple;
			_rethrowIfErrorFilterUnsatisfied = rethrowIfErrorFilterUnsatisfied;
		}

		///<inheritdoc cref = "CreateDefault(IBulkErrorProcessor, bool)"/>
		public static ISimplePolicyProcessor CreateDefault(bool rethrowIfErrorFilterUnsatisfied = false) => new SimplePolicyProcessor(rethrowIfErrorFilterUnsatisfied);

		/// <summary>
		/// Creates and returns the <see cref="SimplePolicyProcessor"/> class, which represents the default implementation of the <see cref="ISimplePolicyProcessor"/> interface.
		/// </summary>
		/// <param name="bulkErrorProcessor"><see cref="IBulkErrorProcessor"/></param>
		/// <param name="rethrowIfErrorFilterUnsatisfied">Specifies whether an exception is rethrown if the error filter is unsatisfied.</param>
		/// <returns></returns>
		public static ISimplePolicyProcessor CreateDefault(IBulkErrorProcessor bulkErrorProcessor, bool rethrowIfErrorFilterUnsatisfied = false) => new SimplePolicyProcessor(bulkErrorProcessor, rethrowIfErrorFilterUnsatisfied);

		internal static SimplePolicyProcessor CreateFailingOnError()
		{
			return new SimplePolicyProcessor
			{
				_failedIfError = true
			};
		}

		internal static SimplePolicyProcessor CreateFailingOnError(IBulkErrorProcessor bulkErrorProcessor)
		{
			return new SimplePolicyProcessor(bulkErrorProcessor)
			{
				_failedIfError = true
			};
		}

		///<inheritdoc cref = "ISimplePolicyProcessor.Execute"/>
		public PolicyResult Execute(Action action, CancellationToken token = default)
		{
			return Execute(action, _emptyErrorContext, token);
		}

		public PolicyResult Execute<TParam>(Action<TParam> action, TParam param, CancellationToken token = default)
		{
			return Execute(action, param, new EmptyErrorContext<TParam>(param), token);
		}

		public PolicyResult Execute<TErrorContext>(Action action, TErrorContext param, CancellationToken token = default)
		{
			var emptyContext = new EmptyErrorContext<TErrorContext>(param);
			return Execute(action, (EmptyErrorContext)emptyContext, token);
		}

		private PolicyResult Execute<TParam>(Action<TParam> action, TParam param, EmptyErrorContext emptyErrorContext, CancellationToken token = default)
		{
			return ExecuteWithPolicyFailureSelector(action, param, emptyErrorContext, token, null);
		}

		internal PolicyResult ExecuteWithPolicyFailureSelector<TParam>(Action<TParam> action, TParam param, EmptyErrorContext emptyErrorContext, CancellationToken token = default, Func<Exception, PolicyResultFailedReason?> policyFailureSelector = null)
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

			try
			{
				var oe = CancellationAwareInvocation.InvokeCapturingCancel(action, param, token);
				result.SetResultBasedOnCancellation(oe);
			}
			catch (AggregateException ae) when (token.IsCancellationRequested)
			{
				result.SetFailedAndCanceled(ae.GetCancellationException(token));
			}
			catch (Exception ex) when (TryGetPolicyFailureReason(policyFailureSelector, ex, out var policyFailureReason))
			{
				result.AddError(ex);
				result.SetFailedInner(policyFailureReason);
			}
			catch (Exception ex) when (!ShouldPropagateFilterUnsatisfied(ErrorFilter.GetCanHandle(), ex, _rethrowIfErrorFilterUnsatisfied, result, out bool filterAccepted))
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
			return result;
		}

		private PolicyResult Execute(Action action, EmptyErrorContext emptyErrorContext, CancellationToken token = default)
		{
			return ExecuteWithPolicyFailureSelector(action, emptyErrorContext, token, null);
		}

		internal PolicyResult ExecuteWithPolicyFailureSelector(Action action, EmptyErrorContext emptyErrorContext, CancellationToken token = default, Func<Exception, PolicyResultFailedReason?> policyFailureSelector = null)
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

			try
			{
				var oe = CancellationAwareInvocation.InvokeCapturingCancel(action, token);
				result.SetResultBasedOnCancellation(oe);
			}
			catch (AggregateException ae) when (token.IsCancellationRequested)
			{
				result.SetFailedAndCanceled(ae.GetCancellationException(token));
			}
			catch (Exception ex) when (TryGetPolicyFailureReason(policyFailureSelector, ex, out var policyFailureReason))
			{
				result.AddError(ex);
				result.SetFailedInner(policyFailureReason);
			}
			catch (Exception ex) when (!ShouldPropagateFilterUnsatisfied(ErrorFilter.GetCanHandle(), ex, _rethrowIfErrorFilterUnsatisfied, result, out bool filterAccepted))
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
			return result;
		}

		private static bool TryGetPolicyFailureReason(Func<Exception, PolicyResultFailedReason?> policyFailureSelector, Exception ex, out PolicyResultFailedReason failedReason)
		{
			failedReason = PolicyResultFailedReason.None;
			if (policyFailureSelector is null)
			{
				return false;
			}
			var reason = policyFailureSelector(ex);
			if (reason is null)
			{
				return false;
			}
			failedReason = reason.Value;
			return true;
		}

		///<inheritdoc cref = "ISimplePolicyProcessor.Execute{T}"/>
		public PolicyResult<T> Execute<T>(Func<T> func, CancellationToken token = default)
		{
			return Execute(func, _emptyErrorContext, token);
		}

		public PolicyResult<T> Execute<TParam, T>(Func<TParam, T> func, TParam param, CancellationToken token = default)
		{
			return Execute(func, param, new EmptyErrorContext<TParam>(param), token);
		}

		public PolicyResult<T> Execute<TErrorContext, T>(Func<T> func, TErrorContext param, CancellationToken token = default)
		{
			var emptyContext = new EmptyErrorContext<TErrorContext>(param);
			return Execute(func, (EmptyErrorContext)emptyContext, token);
		}

		private PolicyResult<T> Execute<TParam, T>(Func<TParam, T> func, TParam param, EmptyErrorContext emptyErrorContext, CancellationToken token = default)
		{
			return ExecuteWithPolicyFailureSelector(func, param, emptyErrorContext, token, null);
		}

		internal PolicyResult<T> ExecuteWithPolicyFailureSelector<TParam, T>(Func<TParam, T> func, TParam param, EmptyErrorContext emptyErrorContext, CancellationToken token = default, Func<Exception, PolicyResultFailedReason?> policyFailureSelector = null)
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

			try
			{
				var oe = CancellationAwareInvocation.InvokeCapturingCancel(func, param, token, out T outcome);
				result.SetResultBasedOnCancellation(oe, outcome);
			}
			catch (AggregateException ae) when (ae.IsOperationCanceledWithRequestedToken(token))
			{
				result.SetFailedAndCanceled(ae.GetCancellationException(token));
			}
			catch (Exception ex) when (TryGetPolicyFailureReason(policyFailureSelector, ex, out var policyFailureReason))
			{
				result.AddError(ex);
				result.SetFailedInner(policyFailureReason);
			}
			catch (Exception ex) when (!ShouldPropagateFilterUnsatisfied(ErrorFilter.GetCanHandle(), ex, _rethrowIfErrorFilterUnsatisfied, result, out bool filterAccepted))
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
			return result;
		}

		private PolicyResult<T> Execute<T>(Func<T> func, EmptyErrorContext emptyErrorContext, CancellationToken token = default)
		{
			return ExecuteWithPolicyFailureSelector(func, emptyErrorContext, token, null);
		}

		internal PolicyResult<T> ExecuteWithPolicyFailureSelector<T>(Func<T> func, EmptyErrorContext emptyErrorContext, CancellationToken token = default, Func<Exception, PolicyResultFailedReason?> policyFailureSelector = null)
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

			try
			{
				var oe = CancellationAwareInvocation.InvokeCapturingCancel(func, token, out T outcome);
				result.SetResultBasedOnCancellation(oe, outcome);
			}
			catch (AggregateException ae) when (ae.IsOperationCanceledWithRequestedToken(token))
			{
				result.SetFailedAndCanceled(ae.GetCancellationException(token));
			}
			catch (Exception ex) when (TryGetPolicyFailureReason(policyFailureSelector, ex, out var policyFailureReason))
			{
				result.AddError(ex);
				result.SetFailedInner(policyFailureReason);
			}
			catch (Exception ex) when (!ShouldPropagateFilterUnsatisfied(ErrorFilter.GetCanHandle(), ex, _rethrowIfErrorFilterUnsatisfied, result, out bool filterAccepted))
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
			return result;
		}

		///<inheritdoc cref = "ISimplePolicyProcessor.ExecuteAsync"/>
		public async Task<PolicyResult> ExecuteAsync(Func<CancellationToken, Task> func, bool configureAwait = false, CancellationToken token = default)
		{
			return await ExecuteAsync(func, _emptyErrorContext, configureAwait, token).ConfigureAwait(configureAwait);
		}

		public Task<PolicyResult> ExecuteAsync<TParam>(Func<TParam, CancellationToken, Task> func, TParam param, CancellationToken token)
		{
			return ExecuteAsync(func, param, false, token);
		}

		public async Task<PolicyResult> ExecuteAsync<TParam>(Func<TParam, CancellationToken, Task> func, TParam param, bool configureAwait = false, CancellationToken token = default)
		{
			return await ExecuteAsync(func, param, new EmptyErrorContext<TParam>(param), configureAwait, token).ConfigureAwait(configureAwait);
		}

		public Task<PolicyResult> ExecuteAsync<TErrorContext>(Func<CancellationToken, Task> func, TErrorContext param, CancellationToken token)
		{
			return ExecuteAsync(func, param, false, token);
		}

		public async Task<PolicyResult> ExecuteAsync<TErrorContext>(Func<CancellationToken, Task> func, TErrorContext param, bool configureAwait = false, CancellationToken token = default)
		{
			var emptyContext = new EmptyErrorContext<TErrorContext>(param);
			return await ExecuteAsync(func, (EmptyErrorContext)emptyContext, configureAwait, token).ConfigureAwait(configureAwait);
		}

		private async Task<PolicyResult> ExecuteAsync<TParam>(Func<TParam, CancellationToken, Task> func, TParam param, EmptyErrorContext emptyErrorContext, bool configureAwait = false, CancellationToken token = default)
		{
			return await ExecuteAsyncWithPolicyFailureSelector(func, param, emptyErrorContext, configureAwait, token, null).ConfigureAwait(configureAwait);
		}

		internal async Task<PolicyResult> ExecuteAsyncWithPolicyFailureSelector<TParam>(Func<TParam, CancellationToken, Task> func, TParam param, EmptyErrorContext emptyErrorContext, bool configureAwait = false, CancellationToken token = default, Func<Exception, PolicyResultFailedReason?> policyFailureSelector = null)
		{
			if (func == null)
				return new PolicyResult().WithNoDelegateException();

			var result = PolicyResult.InitByConfigureAwait(configureAwait);

			if (token.IsCancellationRequested)
			{
				result.SetCanceledEarly();
				return result;
			}

			result.SetExecuted();

			try
			{
				await func(param, token).ConfigureAwait(configureAwait);
				result.SetOk();
			}
			catch (OperationCanceledException oe) when (token.IsCancellationRequested)
			{
				result.SetFailedAndCanceled(oe);
			}
			catch (Exception ex) when (TryGetPolicyFailureReason(policyFailureSelector, ex, out var policyFailureReason))
			{
				result.AddError(ex);
				result.SetFailedInner(policyFailureReason);
			}
			catch (Exception ex) when (!ShouldPropagateFilterUnsatisfied(ErrorFilter.GetCanHandle(), ex, _rethrowIfErrorFilterUnsatisfied, result, out bool filterAccepted))
			{
				if (filterAccepted)
				{
					await TryHandleByEvaluatingRuleThenProcessExceptionAsync(
						ex,
						result,
						emptyErrorContext,
						AsyncPolicyRule<Unit>.Default,
						ErrorProcessingCancellationEffect.Propagate,
						configureAwait,
						token)
						.ConfigureAwait(configureAwait);
					if (_failedIfError)
					{
						result.SetFailedInner();
					}
				}
			}
			return result;
		}

		private async Task<PolicyResult> ExecuteAsync(Func<CancellationToken, Task> func, EmptyErrorContext emptyErrorContext, bool configureAwait = false, CancellationToken token = default)
		{
			return await ExecuteAsyncWithPolicyFailureSelector(func, emptyErrorContext, configureAwait, token, null).ConfigureAwait(configureAwait);
		}

		internal async Task<PolicyResult> ExecuteAsyncWithPolicyFailureSelector(Func<CancellationToken, Task> func, EmptyErrorContext emptyErrorContext, bool configureAwait = false, CancellationToken token = default, Func<Exception, PolicyResultFailedReason?> policyFailureSelector = null)
		{
			if (func == null)
				return new PolicyResult().WithNoDelegateException();

			var result = PolicyResult.InitByConfigureAwait(configureAwait);

			if (token.IsCancellationRequested)
			{
				result.SetCanceledEarly();
				return result;
			}

			result.SetExecuted();

			try
			{
				await func(token).ConfigureAwait(configureAwait);
				result.SetOk();
			}
			catch (OperationCanceledException oe) when (token.IsCancellationRequested)
			{
				result.SetFailedAndCanceled(oe);
			}
			catch (Exception ex) when (TryGetPolicyFailureReason(policyFailureSelector, ex, out var policyFailureReason))
			{
				result.AddError(ex);
				result.SetFailedInner(policyFailureReason);
			}
			catch (Exception ex) when (!ShouldPropagateFilterUnsatisfied(ErrorFilter.GetCanHandle(), ex, _rethrowIfErrorFilterUnsatisfied, result, out bool filterAccepted))
			{
				if (filterAccepted)
				{
					await TryHandleByEvaluatingRuleThenProcessExceptionAsync(
						ex,
						result,
						emptyErrorContext,
						AsyncPolicyRule<Unit>.Default,
						ErrorProcessingCancellationEffect.Propagate,
						configureAwait,
						token)
						.ConfigureAwait(configureAwait);
					if (_failedIfError)
					{
						result.SetFailedInner();
					}
				}
			}
			return result;
		}

		///<inheritdoc cref = "ISimplePolicyProcessor.ExecuteAsync{T}"/>
		public async Task<PolicyResult<T>> ExecuteAsync<T>(Func<CancellationToken, Task<T>> func, bool configureAwait = false, CancellationToken token = default)
		{
			return await ExecuteAsync(func, _emptyErrorContext, configureAwait, token).ConfigureAwait(configureAwait);
		}

		public Task<PolicyResult<T>> ExecuteAsync<TParam, T>(Func<TParam, CancellationToken, Task<T>> func, TParam param, CancellationToken token)
		{
			return ExecuteAsync(func, param, false, token);
		}

		public async Task<PolicyResult<T>> ExecuteAsync<TParam, T>(Func<TParam, CancellationToken, Task<T>> func, TParam param, bool configureAwait = false, CancellationToken token = default)
		{
			return await ExecuteAsync(func, param, new EmptyErrorContext<TParam>(param), configureAwait, token).ConfigureAwait(configureAwait);
		}

		public Task<PolicyResult<T>> ExecuteAsync<TErrorContext, T>(Func<CancellationToken, Task<T>> func, TErrorContext param, CancellationToken token)
		{
			return ExecuteAsync(func, param, false, token);
		}

		public async Task<PolicyResult<T>> ExecuteAsync<TErrorContext, T>(Func<CancellationToken, Task<T>> func, TErrorContext param, bool configureAwait = false, CancellationToken token = default)
		{
			var emptyContext = new EmptyErrorContext<TErrorContext>(param);
			return await ExecuteAsync(func, (EmptyErrorContext)emptyContext, configureAwait, token).ConfigureAwait(configureAwait);
		}

		private async Task<PolicyResult<T>> ExecuteAsync<TParam, T>(Func<TParam, CancellationToken, Task<T>> func, TParam param, EmptyErrorContext emptyErrorContext, bool configureAwait = false, CancellationToken token = default)
		{
			return await ExecuteAsyncWithPolicyFailureSelector(func, param, emptyErrorContext, configureAwait, token, null).ConfigureAwait(configureAwait);
		}

		internal async Task<PolicyResult<T>> ExecuteAsyncWithPolicyFailureSelector<TParam, T>(Func<TParam, CancellationToken, Task<T>> func, TParam param, EmptyErrorContext emptyErrorContext, bool configureAwait = false, CancellationToken token = default, Func<Exception, PolicyResultFailedReason?> policyFailureSelector = null)
		{
			if (func == null)
				return new PolicyResult<T>().WithNoDelegateException();

			var result = PolicyResult<T>.InitByConfigureAwait(configureAwait);

			if (token.IsCancellationRequested)
			{
				result.SetCanceledEarly();
				return result;
			}

			result.SetExecuted();

			try
			{
				var resAction = await func(param, token).ConfigureAwait(configureAwait);
				result.SetResult(resAction);
				result.SetOk();
			}
			catch (OperationCanceledException oe) when (token.IsCancellationRequested)
			{
				result.SetFailedAndCanceled(oe);
			}
			catch (Exception ex) when (TryGetPolicyFailureReason(policyFailureSelector, ex, out var policyFailureReason))
			{
				result.AddError(ex);
				result.SetFailedInner(policyFailureReason);
			}
			catch (Exception ex) when (!ShouldPropagateFilterUnsatisfied(ErrorFilter.GetCanHandle(), ex, _rethrowIfErrorFilterUnsatisfied, result, out bool filterAccepted))
			{
				if (filterAccepted)
				{
					await TryHandleByEvaluatingRuleThenProcessExceptionAsync(
						ex,
						result,
						emptyErrorContext,
						AsyncPolicyRule<Unit>.Default,
						ErrorProcessingCancellationEffect.Propagate,
						configureAwait,
						token)
						.ConfigureAwait(configureAwait);
					if (_failedIfError)
					{
						result.SetFailedInner();
					}
				}
			}
			return result;
		}

		private async Task<PolicyResult<T>> ExecuteAsync<T>(Func<CancellationToken, Task<T>> func, EmptyErrorContext emptyErrorContext, bool configureAwait = false, CancellationToken token = default)
		{
			return await ExecuteAsyncWithPolicyFailureSelector(func, emptyErrorContext, configureAwait, token, null).ConfigureAwait(configureAwait);
		}

		internal async Task<PolicyResult<T>> ExecuteAsyncWithPolicyFailureSelector<T>(Func<CancellationToken, Task<T>> func, EmptyErrorContext emptyErrorContext, bool configureAwait = false, CancellationToken token = default, Func<Exception, PolicyResultFailedReason?> policyFailureSelector = null)
		{
			if (func == null)
				return new PolicyResult<T>().WithNoDelegateException();

			var result = PolicyResult<T>.InitByConfigureAwait(configureAwait);

			if (token.IsCancellationRequested)
			{
				result.SetCanceledEarly();
				return result;
			}

			result.SetExecuted();

			try
			{
				var resAction = await func(token).ConfigureAwait(configureAwait);
				result.SetResult(resAction);
				result.SetOk();
			}
			catch (OperationCanceledException oe) when(token.IsCancellationRequested)
			{
				result.SetFailedAndCanceled(oe);
			}
			catch (Exception ex) when (TryGetPolicyFailureReason(policyFailureSelector, ex, out var policyFailureReason))
			{
				result.AddError(ex);
				result.SetFailedInner(policyFailureReason);
			}
			catch (Exception ex) when (!ShouldPropagateFilterUnsatisfied(ErrorFilter.GetCanHandle(), ex, _rethrowIfErrorFilterUnsatisfied, result, out bool filterAccepted))
			{
				if (filterAccepted)
				{
					await TryHandleByEvaluatingRuleThenProcessExceptionAsync(
						ex,
						result,
						emptyErrorContext,
						AsyncPolicyRule<Unit>.Default,
						ErrorProcessingCancellationEffect.Propagate,
						configureAwait,
						token)
						.ConfigureAwait(configureAwait);
					if (_failedIfError)
					{
						result.SetFailedInner();
					}
				}
			}
			return result;
		}

		public SimplePolicyProcessor WithErrorContextProcessorOf<TErrorContext>(Action<Exception, ProcessingErrorInfo<TErrorContext>> actionProcessor)
		{
			return this.WithErrorContextProcessorOf<SimplePolicyProcessor, TErrorContext>(actionProcessor);
		}

		public SimplePolicyProcessor WithErrorContextProcessorOf<TErrorContext>(Action<Exception, ProcessingErrorInfo<TErrorContext>> actionProcessor, CancellationType cancellationType)
		{
			return this.WithErrorContextProcessorOf<SimplePolicyProcessor, TErrorContext>(actionProcessor, cancellationType);
		}

		public SimplePolicyProcessor WithErrorContextProcessorOf<TErrorContext>(Action<Exception, ProcessingErrorInfo<TErrorContext>, CancellationToken> actionProcessor)
		{
			return this.WithErrorContextProcessorOf<SimplePolicyProcessor, TErrorContext>(actionProcessor);
		}

		public SimplePolicyProcessor WithErrorContextProcessorOf<TErrorContext>(Func<Exception, ProcessingErrorInfo<TErrorContext>, Task> funcProcessor)
		{
			return this.WithErrorContextProcessorOf<SimplePolicyProcessor, TErrorContext>(funcProcessor);
		}

		public SimplePolicyProcessor WithErrorContextProcessorOf<TErrorContext>(Func<Exception, ProcessingErrorInfo<TErrorContext>, Task> funcProcessor, CancellationType cancellationType)
		{
			return this.WithErrorContextProcessorOf<SimplePolicyProcessor, TErrorContext>(funcProcessor, cancellationType);
		}

		public SimplePolicyProcessor WithErrorContextProcessorOf<TErrorContext>(Func<Exception, ProcessingErrorInfo<TErrorContext>, CancellationToken, Task> funcProcessor)
		{
			return this.WithErrorContextProcessorOf<SimplePolicyProcessor, TErrorContext>(funcProcessor);
		}

		public SimplePolicyProcessor WithErrorContextProcessor<TErrorContext>(DefaultErrorProcessor<TErrorContext> errorProcessor)
		{
			return this.WithErrorContextProcessor<SimplePolicyProcessor, TErrorContext>(errorProcessor);
		}

		///<inheritdoc cref = "ICanAddErrorFilter{SimplePolicyProcessor}.AddErrorFilter(NonEmptyCatchBlockFilter)"/>
		public SimplePolicyProcessor AddErrorFilter(NonEmptyCatchBlockFilter filter)
		{
			this.AddNonEmptyCatchBlockFilter(filter);
			return this;
		}

		///<inheritdoc cref = "ICanAddErrorFilter{SimplePolicyProcessor}.AddErrorFilter(Func{IEmptyCatchBlockFilter, NonEmptyCatchBlockFilter})"/>
		public SimplePolicyProcessor AddErrorFilter(Func<IEmptyCatchBlockFilter, NonEmptyCatchBlockFilter> filterFactory)
		{
			this.AddNonEmptyCatchBlockFilter(filterFactory);
			return this;
		}
	}
}
