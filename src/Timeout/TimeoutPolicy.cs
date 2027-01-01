using System;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using PoliNorError.Extensions.PolicyErrorFiltering;
using PoliNorError.Extensions.PolicyResultHandling;

namespace PoliNorError
{
	/// <summary>
	/// A policy that limits the time allowed for the delegate execution.
	/// </summary>
	/// <remarks>
	/// <para>
	/// When the configured timeout expires the execution is canceled via a linked <see cref="CancellationToken"/>
	/// and the returned result is failed with <see cref="PolicyResultFailedReason.Timeout"/>. The failure is
	/// recorded as a <see cref="TimeoutRejectedException"/> in <see cref="PolicyResult.Errors"/>,
	/// <see cref="PolicyResult.LastError"/> and <see cref="PolicyResult.UnprocessedError"/>; it is not thrown
	/// from <c>Handle</c>/<c>HandleAsync</c>. Inspect the outcome with
	/// <see cref="TimeoutPolicyResultExtensions.IsTimeoutRejected"/>.
	/// </para>
	/// <para>
	/// Error filters and error processors apply only to exceptions thrown by the <b>delegate</b>, on the
	/// same path as a <see cref="SimplePolicy"/> created with failing-on-error semantics: a filter-matched
	/// delegate exception is processed and the result is failed with
	/// <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>. The policy's own timeout failure
	/// bypasses error filters and error processors and has <see cref="PolicyResult.ErrorFilterUnsatisfied"/>
	/// equal to <see langword="false"/>.
	/// </para>
	/// <para>
	/// Delegates that do not observe the cancellation token are still timed out: the policy stops waiting
	/// for the delegate task, cancels the linked token and observes late task faults. The abandoned work
	/// may continue running in the background. Synchronous delegates (<see cref="Action"/> and
	/// <see cref="Func{T}"/> overloads) cannot be canceled; they are executed on a thread-pool thread and
	/// abandoned on expiry, so their side effects may also continue after the policy returns.
	/// </para>
	/// <para>
	/// Cancellation: a caller-canceled <see cref="CancellationToken"/> takes precedence over the timeout
	/// and produces the usual canceled result (<see cref="PolicyResult.IsCanceled"/> equal to
	/// <see langword="true"/>) without a <see cref="TimeoutRejectedException"/>. A pre-canceled token
	/// returns a canceled-early result without starting the timeout.
	/// </para>
	/// <para>
	/// Composition: a timeout is an ordinary failure and does not stop sequential policy chains
	/// (<see cref="PolicyCollection"/>, <c>PolicyDelegateCollection</c>); subsequent elements (for example
	/// a fallback) still run. When this policy is used as an inner wrapped policy, the wrapper rethrows
	/// <see cref="PolicyResult.UnprocessedError"/> (<see cref="TimeoutRejectedException"/>) to the outer
	/// policy. When this policy wraps another policy, the timeout cancels the inner policy through the
	/// linked token; if the inner policy completes as canceled because of that deadline, the outer
	/// timeout result is still reported as <see cref="PolicyResultFailedReason.Timeout"/>.
	/// </para>
	/// </remarks>
	public sealed partial class TimeoutPolicy : Policy, IPolicyBase, IWithErrorFilter<TimeoutPolicy>, IWithInnerErrorFilter<TimeoutPolicy>
	{
		private readonly SimplePolicyProcessor _simpleProcessor;
		private readonly TimeSpan _timeout;

		/// <summary>
		/// Initializes a new instance of the <see cref="TimeoutPolicy"/> class with the specified timeout.
		/// </summary>
		/// <param name="timeout">The maximum time allowed for the delegate execution. Must be greater than zero and not exceed <see cref="int.MaxValue"/> milliseconds.</param>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is not a positive duration supported by the timeout implementation.</exception>
		public TimeoutPolicy(TimeSpan timeout) : this(SimplePolicyProcessor.CreateFailingOnError(), timeout) { }

		/// <summary>
		/// Initializes a new instance of the <see cref="TimeoutPolicy"/> class with the specified timeout and custom error processor.
		/// </summary>
		/// <param name="timeout">The maximum time allowed for the delegate execution. Must be greater than zero and not exceed <see cref="int.MaxValue"/> milliseconds.</param>
		/// <param name="processor"><see cref="IBulkErrorProcessor"/> applied to exceptions thrown by the delegate.</param>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is not a positive duration supported by the timeout implementation.</exception>
		public TimeoutPolicy(TimeSpan timeout, IBulkErrorProcessor processor) : this(SimplePolicyProcessor.CreateFailingOnError(processor), timeout) { }

		internal TimeoutPolicy(SimplePolicyProcessor processor, TimeSpan timeout) : base(processor)
		{
			if (timeout <= TimeSpan.Zero)
			{
				throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "Timeout must be greater than zero.");
			}
			if (timeout.TotalMilliseconds > int.MaxValue)
			{
				throw new ArgumentOutOfRangeException(nameof(timeout), timeout, $"Timeout must not exceed {int.MaxValue} milliseconds.");
			}

			_simpleProcessor = processor ?? throw new ArgumentNullException(nameof(processor));
			_timeout = timeout;
		}

		/// <summary>
		/// Gets the maximum time allowed for the delegate execution.
		/// </summary>
		public TimeSpan Timeout => _timeout;

		/// <summary>
		/// Executes the <paramref name="action"/> synchronously with a timeout.
		/// </summary>
		/// <param name="action">The action to execute.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		/// <returns><see cref="PolicyResult"/>; a timeout is failed with <see cref="PolicyResultFailedReason.Timeout"/> and records a <see cref="TimeoutRejectedException"/>.</returns>
		public PolicyResult Handle(Action action, CancellationToken token = default)
		{
			if (action == null)
			{
				return NoDelegateResult(token);
			}

			if (token.IsCancellationRequested)
			{
				var canceledResult = _simpleProcessor.Execute(action, token);
				canceledResult.SetPolicyName(PolicyName);
				return HandlePolicyResult(canceledResult, token);
			}

			var context = new TimeoutExecutionContext(token, _timeout);
			try
			{
				var (Act, Wrapper) = WrapDelegateIfNeed(action, context.DeadlineToken);
				var timedAction = new Action(() => RunWithTimeout(Act, context, _timeout, token, Wrapper != null));
				var result = _simpleProcessor.ExecuteWithPolicyFailureSelector(timedAction, EmptyErrorContext.DefaultSimple, token, context.State.SelectFailureReason)
								  .SetWrappedPolicyResults(Wrapper, PolicyName);
				HandlePolicyResult(result, token);
				return result;
			}
			finally
			{
				context.Dispose();
			}
		}

		/// <summary>
		/// Executes the <paramref name="action"/> synchronously with an error context parameter and a timeout.
		/// </summary>
		/// <typeparam name="TErrorContext">The type of the error context parameter.</typeparam>
		/// <param name="action">The action to execute.</param>
		/// <param name="param">The error context parameter.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		public PolicyResult Handle<TErrorContext>(Action action, TErrorContext param, CancellationToken token = default)
		{
			if (action == null)
			{
				return NoDelegateResult(token);
			}

			if (token.IsCancellationRequested)
			{
				var canceledResult = _simpleProcessor.Execute(action, param, token);
				canceledResult.SetPolicyName(PolicyName);
				return HandlePolicyResult(canceledResult, token);
			}

			var context = new TimeoutExecutionContext(token, _timeout);
			try
			{
				var (Act, Wrapper) = WrapDelegateIfNeed(action, context.DeadlineToken);
				var timedAction = new Action(() => RunWithTimeout(Act, context, _timeout, token, Wrapper != null));
				var emptyContext = (EmptyErrorContext)new EmptyErrorContext<TErrorContext>(param);
				var result = _simpleProcessor.ExecuteWithPolicyFailureSelector(timedAction, emptyContext, token, context.State.SelectFailureReason)
								  .SetWrappedPolicyResults(Wrapper, PolicyName);
				HandlePolicyResult(result, token);
				return result;
			}
			finally
			{
				context.Dispose();
			}
		}

		/// <summary>
		/// Executes an action with a parameter synchronously using the timeout policy.
		/// </summary>
		/// <typeparam name="TParam">The type of the parameter.</typeparam>
		/// <param name="action">The action to execute.</param>
		/// <param name="param">The parameter to pass to the action.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		public PolicyResult Handle<TParam>(Action<TParam> action, TParam param, CancellationToken token = default)
		{
			if (action == null)
			{
				return NoDelegateResult(token);
			}

			if (HasPolicyWrapperFactory)
			{
				return Handle(action.Apply(param), token);
			}

			if (token.IsCancellationRequested)
			{
				var canceledResult = _simpleProcessor.Execute(action, param, token);
				canceledResult.SetPolicyName(PolicyName);
				return HandlePolicyResult(canceledResult, token);
			}

			var context = new TimeoutExecutionContext(token, _timeout);
			try
			{
				var emptyContext = new EmptyErrorContext<TParam>(param);
				var timedAction = new Action<TParam>(p => RunWithTimeout(() => action(p), context, _timeout, token, false));
				var result = _simpleProcessor.ExecuteWithPolicyFailureSelector(timedAction, param, emptyContext, token, context.State.SelectFailureReason)
								  .SetPolicyName(PolicyName);
				HandlePolicyResult(result, token);
				return result;
			}
			finally
			{
				context.Dispose();
			}
		}

		/// <summary>
		/// Executes the <paramref name="func"/> synchronously with a timeout and returns the result.
		/// </summary>
		/// <typeparam name="T">The type of the result returned by the function.</typeparam>
		/// <param name="func">The function to execute.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		/// <returns><see cref="PolicyResult{T}"/>; a timeout is failed with <see cref="PolicyResultFailedReason.Timeout"/> and leaves <see cref="PolicyResult{T}.Result"/> at its default value.</returns>
		public PolicyResult<T> Handle<T>(Func<T> func, CancellationToken token = default)
		{
			if (func == null)
			{
				return NoDelegateResult<T>(token);
			}

			if (token.IsCancellationRequested)
			{
				var canceledResult = _simpleProcessor.Execute(func, token);
				canceledResult.SetPolicyName(PolicyName);
				return HandlePolicyResult(canceledResult, token);
			}

			var context = new TimeoutExecutionContext(token, _timeout);
			try
			{
				var (Fn, Wrapper) = WrapDelegateIfNeed(func, context.DeadlineToken);
				var timedFunc = new Func<T>(() => RunWithTimeout(Fn, context, _timeout, token, Wrapper != null));
				var result = _simpleProcessor.ExecuteWithPolicyFailureSelector(timedFunc, EmptyErrorContext.DefaultSimple, token, context.State.SelectFailureReason)
								  .SetWrappedPolicyResults(Wrapper, PolicyName);
				HandlePolicyResult(result, token);
				return result;
			}
			finally
			{
				context.Dispose();
			}
		}

		/// <summary>
		/// Executes a function with a parameter synchronously using the timeout policy.
		/// </summary>
		/// <typeparam name="TParam">The type of the parameter.</typeparam>
		/// <typeparam name="T">The type of the result returned by the function.</typeparam>
		/// <param name="func">The function to execute.</param>
		/// <param name="param">The parameter to pass to the function.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		public PolicyResult<T> Handle<TParam, T>(Func<TParam, T> func, TParam param, CancellationToken token = default)
		{
			if (func == null)
			{
				return NoDelegateResult<T>(token);
			}

			if (HasPolicyWrapperFactory)
			{
				return Handle(func.Apply(param), token);
			}

			if (token.IsCancellationRequested)
			{
				var canceledResult = _simpleProcessor.Execute(func, param, token);
				canceledResult.SetPolicyName(PolicyName);
				return HandlePolicyResult(canceledResult, token);
			}

			var context = new TimeoutExecutionContext(token, _timeout);
			try
			{
				var emptyContext = new EmptyErrorContext<TParam>(param);
				var timedFunc = new Func<TParam, T>(p => RunWithTimeout(() => func(p), context, _timeout, token, false));
				var result = _simpleProcessor.ExecuteWithPolicyFailureSelector(timedFunc, param, emptyContext, token, context.State.SelectFailureReason)
								  .SetPolicyName(PolicyName);
				HandlePolicyResult(result, token);
				return result;
			}
			finally
			{
				context.Dispose();
			}
		}

		/// <summary>
		/// Executes a function synchronously with an error context parameter and a timeout.
		/// </summary>
		/// <typeparam name="TErrorContext">The type of the error context parameter.</typeparam>
		/// <typeparam name="T">The type of the result returned by the function.</typeparam>
		/// <param name="func">The function to execute.</param>
		/// <param name="param">The error context parameter.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		public PolicyResult<T> Handle<TErrorContext, T>(Func<T> func, TErrorContext param, CancellationToken token = default)
		{
			if (func == null)
			{
				return NoDelegateResult<T>(token);
			}

			if (token.IsCancellationRequested)
			{
				var canceledResult = _simpleProcessor.Execute(func, param, token);
				canceledResult.SetPolicyName(PolicyName);
				return HandlePolicyResult(canceledResult, token);
			}

			var context = new TimeoutExecutionContext(token, _timeout);
			try
			{
				var (Fn, Wrapper) = WrapDelegateIfNeed(func, context.DeadlineToken);
				var timedFunc = new Func<T>(() => RunWithTimeout(Fn, context, _timeout, token, Wrapper != null));
				var emptyContext = (EmptyErrorContext)new EmptyErrorContext<TErrorContext>(param);
				var result = _simpleProcessor.ExecuteWithPolicyFailureSelector(timedFunc, emptyContext, token, context.State.SelectFailureReason)
								  .SetWrappedPolicyResults(Wrapper, PolicyName);
				HandlePolicyResult(result, token);
				return result;
			}
			finally
			{
				context.Dispose();
			}
		}

		/// <summary>
		/// Executes the asynchronous <paramref name="func"/> with a timeout.
		/// </summary>
		/// <param name="func">The asynchronous action to execute.</param>
		/// <param name="configureAwait">Whether to configure await for the async operation.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		/// <returns><see cref="PolicyResult"/>; a timeout is failed with <see cref="PolicyResultFailedReason.Timeout"/> and records a <see cref="TimeoutRejectedException"/>.</returns>
		public async Task<PolicyResult> HandleAsync(Func<CancellationToken, Task> func, bool configureAwait = false, CancellationToken token = default)
		{
			if (func == null)
			{
				return await NoDelegateResultAsync(configureAwait, token).ConfigureAwait(configureAwait);
			}

			if (token.IsCancellationRequested)
			{
				var canceledResult = await _simpleProcessor.ExecuteAsync(func, configureAwait, token).ConfigureAwait(configureAwait);
				canceledResult.SetPolicyName(PolicyName);
				return await HandlePolicyResultAsync(canceledResult, configureAwait, token).ConfigureAwait(configureAwait);
			}

			var context = new TimeoutExecutionContext(token, _timeout);
			try
			{
				var (Fn, Wrapper) = WrapDelegateIfNeed(func, context.DeadlineToken, configureAwait);
				var timedFunc = new Func<CancellationToken, Task>(_ => RunWithTimeoutAsync(Fn, context, _timeout, token, configureAwait));
				var result = (await _simpleProcessor.ExecuteAsyncWithPolicyFailureSelector(timedFunc, EmptyErrorContext.DefaultSimple, configureAwait, token, context.State.SelectFailureReason).ConfigureAwait(configureAwait))
								  .SetWrappedPolicyResults(Wrapper, PolicyName);
				await HandlePolicyResultAsync(result, configureAwait, token).ConfigureAwait(configureAwait);
				return result;
			}
			finally
			{
				context.Dispose();
			}
		}

		/// <summary>
		/// Executes the asynchronous <paramref name="func"/> with an error context parameter and a timeout.
		/// </summary>
		/// <typeparam name="TErrorContext">The type of the error context parameter.</typeparam>
		/// <param name="func">The asynchronous action to execute.</param>
		/// <param name="param">The error context parameter.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		public Task<PolicyResult> HandleAsync<TErrorContext>(Func<CancellationToken, Task> func, TErrorContext param, CancellationToken token)
		{
			return HandleAsync(func, param, false, token);
		}

		/// <summary>
		/// Executes the asynchronous <paramref name="func"/> with an error context parameter and a timeout.
		/// </summary>
		/// <typeparam name="TErrorContext">The type of the error context parameter.</typeparam>
		/// <param name="func">The asynchronous action to execute.</param>
		/// <param name="param">The error context parameter.</param>
		/// <param name="configureAwait">Whether to configure await for the async operation.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		public async Task<PolicyResult> HandleAsync<TErrorContext>(Func<CancellationToken, Task> func, TErrorContext param, bool configureAwait, CancellationToken token)
		{
			if (func == null)
			{
				return await NoDelegateResultAsync(configureAwait, token).ConfigureAwait(configureAwait);
			}

			if (token.IsCancellationRequested)
			{
				var canceledResult = await _simpleProcessor.ExecuteAsync(func, param, configureAwait, token).ConfigureAwait(configureAwait);
				canceledResult.SetPolicyName(PolicyName);
				return await HandlePolicyResultAsync(canceledResult, configureAwait, token).ConfigureAwait(configureAwait);
			}

			var context = new TimeoutExecutionContext(token, _timeout);
			try
			{
				var (Fn, Wrapper) = WrapDelegateIfNeed(func, context.DeadlineToken, configureAwait);
				var timedFunc = new Func<CancellationToken, Task>(_ => RunWithTimeoutAsync(Fn, context, _timeout, token, configureAwait));
				var emptyContext = (EmptyErrorContext)new EmptyErrorContext<TErrorContext>(param);
				var result = (await _simpleProcessor.ExecuteAsyncWithPolicyFailureSelector(timedFunc, emptyContext, configureAwait, token, context.State.SelectFailureReason).ConfigureAwait(configureAwait))
								  .SetWrappedPolicyResults(Wrapper, PolicyName);
				await HandlePolicyResultAsync(result, configureAwait, token).ConfigureAwait(configureAwait);
				return result;
			}
			finally
			{
				context.Dispose();
			}
		}

		/// <summary>
		/// Executes an action with a parameter asynchronously using the timeout policy.
		/// </summary>
		/// <typeparam name="TParam">The type of the parameter.</typeparam>
		/// <param name="func">The asynchronous action to execute.</param>
		/// <param name="param">The parameter to pass to the action.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		public Task<PolicyResult> HandleAsync<TParam>(Func<TParam, CancellationToken, Task> func, TParam param, CancellationToken token)
		{
			return HandleAsync(func, param, false, token);
		}

		/// <summary>
		/// Executes an action with a parameter asynchronously using the timeout policy.
		/// </summary>
		/// <typeparam name="TParam">The type of the parameter.</typeparam>
		/// <param name="func">The asynchronous action to execute.</param>
		/// <param name="param">The parameter to pass to the action.</param>
		/// <param name="configureAwait">Whether to configure await for the async operation.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		public async Task<PolicyResult> HandleAsync<TParam>(Func<TParam, CancellationToken, Task> func, TParam param, bool configureAwait, CancellationToken token)
		{
			if (func == null)
			{
				return await NoDelegateResultAsync(configureAwait, token).ConfigureAwait(configureAwait);
			}

			if (HasPolicyWrapperFactory)
			{
				return await HandleAsync(func.Apply(param), configureAwait, token).ConfigureAwait(configureAwait);
			}

			if (token.IsCancellationRequested)
			{
				var canceledResult = await _simpleProcessor.ExecuteAsync(func, param, configureAwait, token).ConfigureAwait(configureAwait);
				canceledResult.SetPolicyName(PolicyName);
				return await HandlePolicyResultAsync(canceledResult, configureAwait, token).ConfigureAwait(configureAwait);
			}

			var context = new TimeoutExecutionContext(token, _timeout);
			try
			{
				var emptyContext = new EmptyErrorContext<TParam>(param);
				var timedFunc = new Func<TParam, CancellationToken, Task>((p, _) => RunWithTimeoutAsync(ct => func(p, ct), context, _timeout, token, configureAwait));
				var result = (await _simpleProcessor.ExecuteAsyncWithPolicyFailureSelector(timedFunc, param, emptyContext, configureAwait, token, context.State.SelectFailureReason).ConfigureAwait(configureAwait))
								  .SetPolicyName(PolicyName);
				await HandlePolicyResultAsync(result, configureAwait, token).ConfigureAwait(configureAwait);
				return result;
			}
			finally
			{
				context.Dispose();
			}
		}

		/// <summary>
		/// Executes the asynchronous <paramref name="func"/> with a timeout and returns the result.
		/// </summary>
		/// <typeparam name="T">The type of the result returned by the function.</typeparam>
		/// <param name="func">The asynchronous function to execute.</param>
		/// <param name="configureAwait">Whether to configure await for the async operation.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		/// <returns><see cref="PolicyResult{T}"/>; a timeout is failed with <see cref="PolicyResultFailedReason.Timeout"/> and leaves <see cref="PolicyResult{T}.Result"/> at its default value.</returns>
		public async Task<PolicyResult<T>> HandleAsync<T>(Func<CancellationToken, Task<T>> func, bool configureAwait = false, CancellationToken token = default)
		{
			if (func == null)
			{
				return await NoDelegateResultAsync<T>(configureAwait, token).ConfigureAwait(configureAwait);
			}

			if (token.IsCancellationRequested)
			{
				var canceledResult = await _simpleProcessor.ExecuteAsync(func, configureAwait, token).ConfigureAwait(configureAwait);
				canceledResult.SetPolicyName(PolicyName);
				return await HandlePolicyResultAsync(canceledResult, configureAwait, token).ConfigureAwait(configureAwait);
			}

			var context = new TimeoutExecutionContext(token, _timeout);
			try
			{
				var (Fn, Wrapper) = WrapDelegateIfNeed(func, context.DeadlineToken, configureAwait);
				var timedFunc = new Func<CancellationToken, Task<T>>(_ => RunWithTimeoutAsync(Fn, context, _timeout, token, configureAwait));
				var result = (await _simpleProcessor.ExecuteAsyncWithPolicyFailureSelector(timedFunc, EmptyErrorContext.DefaultSimple, configureAwait, token, context.State.SelectFailureReason).ConfigureAwait(configureAwait))
								  .SetWrappedPolicyResults(Wrapper, PolicyName);
				await HandlePolicyResultAsync(result, configureAwait, token).ConfigureAwait(configureAwait);
				return result;
			}
			finally
			{
				context.Dispose();
			}
		}

		/// <summary>
		/// Executes a function with a parameter asynchronously using the timeout policy.
		/// </summary>
		/// <typeparam name="TParam">The type of the parameter passed to the delegate.</typeparam>
		/// <typeparam name="T">The type of the result returned by the delegate.</typeparam>
		/// <param name="func">The delegate to execute asynchronously.</param>
		/// <param name="param">The parameter to pass to the delegate.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		public Task<PolicyResult<T>> HandleAsync<TParam, T>(Func<TParam, CancellationToken, Task<T>> func, TParam param, CancellationToken token)
		{
			return HandleAsync(func, param, false, token);
		}

		/// <summary>
		/// Executes a function with a parameter asynchronously using the timeout policy.
		/// </summary>
		/// <typeparam name="TParam">The type of the parameter passed to the delegate.</typeparam>
		/// <typeparam name="T">The type of the result returned by the delegate.</typeparam>
		/// <param name="func">The delegate to execute asynchronously.</param>
		/// <param name="param">The parameter to pass to the delegate.</param>
		/// <param name="configureAwait">Whether to configure await for the async operation.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		public async Task<PolicyResult<T>> HandleAsync<TParam, T>(Func<TParam, CancellationToken, Task<T>> func, TParam param, bool configureAwait, CancellationToken token)
		{
			if (func == null)
			{
				return await NoDelegateResultAsync<T>(configureAwait, token).ConfigureAwait(configureAwait);
			}

			if (HasPolicyWrapperFactory)
			{
				return await HandleAsync(func.Apply(param), configureAwait, token).ConfigureAwait(configureAwait);
			}

			if (token.IsCancellationRequested)
			{
				var canceledResult = await _simpleProcessor.ExecuteAsync(func, param, configureAwait, token).ConfigureAwait(configureAwait);
				canceledResult.SetPolicyName(PolicyName);
				return await HandlePolicyResultAsync(canceledResult, configureAwait, token).ConfigureAwait(configureAwait);
			}

			var context = new TimeoutExecutionContext(token, _timeout);
			try
			{
				var emptyContext = new EmptyErrorContext<TParam>(param);
				var timedFunc = new Func<TParam, CancellationToken, Task<T>>((p, _) => RunWithTimeoutAsync(ct => func(p, ct), context, _timeout, token, configureAwait));
				var result = (await _simpleProcessor.ExecuteAsyncWithPolicyFailureSelector(timedFunc, param, emptyContext, configureAwait, token, context.State.SelectFailureReason).ConfigureAwait(configureAwait))
								  .SetPolicyName(PolicyName);
				await HandlePolicyResultAsync(result, configureAwait, token).ConfigureAwait(configureAwait);
				return result;
			}
			finally
			{
				context.Dispose();
			}
		}

		/// <summary>
		/// Executes the asynchronous <paramref name="func"/> with an error context parameter and a timeout.
		/// </summary>
		/// <typeparam name="TErrorContext">The type of the error context parameter.</typeparam>
		/// <typeparam name="T">The type of the result returned by the delegate.</typeparam>
		/// <param name="func">The delegate to execute asynchronously.</param>
		/// <param name="param">The error context parameter to pass to the delegate.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		public Task<PolicyResult<T>> HandleAsync<TErrorContext, T>(Func<CancellationToken, Task<T>> func, TErrorContext param, CancellationToken token)
		{
			return HandleAsync(func, param, false, token);
		}

		/// <summary>
		/// Executes the asynchronous <paramref name="func"/> with an error context parameter and a timeout.
		/// </summary>
		/// <typeparam name="TErrorContext">The type of the error context parameter.</typeparam>
		/// <typeparam name="T">The type of the result returned by the delegate.</typeparam>
		/// <param name="func">The delegate to execute asynchronously.</param>
		/// <param name="param">The error context parameter to pass to the delegate.</param>
		/// <param name="configureAwait">Whether to configure await for the async operation.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		public async Task<PolicyResult<T>> HandleAsync<TErrorContext, T>(Func<CancellationToken, Task<T>> func, TErrorContext param, bool configureAwait, CancellationToken token)
		{
			if (func == null)
			{
				return await NoDelegateResultAsync<T>(configureAwait, token).ConfigureAwait(configureAwait);
			}

			if (token.IsCancellationRequested)
			{
				var canceledResult = await _simpleProcessor.ExecuteAsync(func, param, configureAwait, token).ConfigureAwait(configureAwait);
				canceledResult.SetPolicyName(PolicyName);
				return await HandlePolicyResultAsync(canceledResult, configureAwait, token).ConfigureAwait(configureAwait);
			}

			var context = new TimeoutExecutionContext(token, _timeout);
			try
			{
				var (Fn, Wrapper) = WrapDelegateIfNeed(func, context.DeadlineToken, configureAwait);
				var timedFunc = new Func<CancellationToken, Task<T>>(_ => RunWithTimeoutAsync(Fn, context, _timeout, token, configureAwait));
				var emptyContext = (EmptyErrorContext)new EmptyErrorContext<TErrorContext>(param);
				var result = (await _simpleProcessor.ExecuteAsyncWithPolicyFailureSelector(timedFunc, emptyContext, configureAwait, token, context.State.SelectFailureReason).ConfigureAwait(configureAwait))
								  .SetWrappedPolicyResults(Wrapper, PolicyName);
				await HandlePolicyResultAsync(result, configureAwait, token).ConfigureAwait(configureAwait);
				return result;
			}
			finally
			{
				context.Dispose();
			}
		}

		/// <summary>
		/// Includes a specific exception type with an optional predicate for filtering.
		/// </summary>
		/// <remarks>
		/// Error filters apply only to exceptions thrown by the delegate. The policy's own timeout failure
		/// bypasses error filters and is always failed with <see cref="PolicyResultFailedReason.Timeout"/>.
		/// </remarks>
		/// <typeparam name="TException">The type of exception to include.</typeparam>
		/// <param name="func">Optional predicate function to filter exceptions.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy IncludeError<TException>(Func<TException, bool> func = null) where TException : Exception => this.IncludeError<TimeoutPolicy, TException>(func);

		/// <summary>
		/// Includes exceptions based on a LINQ expression predicate.
		/// </summary>
		/// <remarks>
		/// Error filters apply only to exceptions thrown by the delegate. The policy's own timeout failure
		/// bypasses error filters and is always failed with <see cref="PolicyResultFailedReason.Timeout"/>.
		/// </remarks>
		/// <param name="expression">The expression predicate to filter exceptions.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy IncludeError(Expression<Func<Exception, bool>> expression) => this.IncludeError<TimeoutPolicy>(expression);

		/// <summary>
		/// Excludes a specific exception type with an optional predicate for filtering.
		/// </summary>
		/// <remarks>
		/// Error filters apply only to exceptions thrown by the delegate. The policy's own timeout failure
		/// bypasses error filters and is always failed with <see cref="PolicyResultFailedReason.Timeout"/>.
		/// </remarks>
		/// <typeparam name="TException">The type of exception to exclude.</typeparam>
		/// <param name="func">Optional predicate function to filter exceptions.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy ExcludeError<TException>(Func<TException, bool> func = null) where TException : Exception => this.ExcludeError<TimeoutPolicy, TException>(func);

		/// <summary>
		/// Excludes exceptions based on a LINQ expression predicate.
		/// </summary>
		/// <remarks>
		/// Error filters apply only to exceptions thrown by the delegate. The policy's own timeout failure
		/// bypasses error filters and is always failed with <see cref="PolicyResultFailedReason.Timeout"/>.
		/// </remarks>
		/// <param name="expression">The expression predicate to filter exceptions.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy ExcludeError(Expression<Func<Exception, bool>> expression) => this.ExcludeError<TimeoutPolicy>(expression);

		/// <summary>
		/// Specifies the type- and optionally <paramref name="predicate"/> predicate-based filter condition for the inner exception of a handling exception to be included in the handling by the <see cref="TimeoutPolicy"/>.
		/// </summary>
		/// <typeparam name="TInnerException">A type of an inner exception.</typeparam>
		/// <param name="predicate">A predicate that an inner exception should satisfy.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy IncludeInnerError<TInnerException>(Func<TInnerException, bool> predicate = null) where TInnerException : Exception => this.IncludeInnerError<TimeoutPolicy, TInnerException>(predicate);

		/// <summary>
		/// Specifies the type- and optionally <paramref name="predicate"/> predicate-based filter condition for the inner exception of a handling exception to be excluded from the handling by the <see cref="TimeoutPolicy"/>.
		/// </summary>
		/// <typeparam name="TInnerException">A type of an inner exception.</typeparam>
		/// <param name="predicate">A predicate that an inner exception should satisfy.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy ExcludeInnerError<TInnerException>(Func<TInnerException, bool> predicate = null) where TInnerException : Exception => this.ExcludeInnerError<TimeoutPolicy, TInnerException>(predicate);

		/// <summary>
		/// Adds a synchronous action handler for policy results.
		/// </summary>
		/// <param name="action">The action to execute when a policy result is available.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy AddPolicyResultHandler(Action<PolicyResult> action)
		{
			return this.AddHandlerForPolicyResult(action);
		}

		/// <summary>
		/// Adds a synchronous action handler for policy results with cancellation type conversion.
		/// </summary>
		/// <param name="action">The action to execute when a policy result is available.</param>
		/// <param name="convertType">The cancellation type conversion to apply.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy AddPolicyResultHandler(Action<PolicyResult> action, CancellationType convertType)
		{
			return this.AddHandlerForPolicyResult(action, convertType);
		}

		/// <summary>
		/// Adds a synchronous action handler for policy results with cancellation token support.
		/// </summary>
		/// <param name="action">The action to execute when a policy result is available, with cancellation token.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy AddPolicyResultHandler(Action<PolicyResult, CancellationToken> action)
		{
			return this.AddHandlerForPolicyResult(action);
		}

		/// <summary>
		/// Adds an asynchronous function handler for policy results.
		/// </summary>
		/// <param name="func">The function to execute when a policy result is available.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy AddPolicyResultHandler(Func<PolicyResult, Task> func)
		{
			return this.AddHandlerForPolicyResult(func);
		}

		/// <summary>
		/// Adds an asynchronous function handler for policy results with cancellation type conversion.
		/// </summary>
		/// <param name="func">The function to execute when a policy result is available.</param>
		/// <param name="convertType">The cancellation type conversion to apply.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy AddPolicyResultHandler(Func<PolicyResult, Task> func, CancellationType convertType)
		{
			return this.AddHandlerForPolicyResult(func, convertType);
		}

		/// <summary>
		/// Adds an asynchronous function handler for policy results with cancellation token support.
		/// </summary>
		/// <param name="func">The function to execute when a policy result is available, with cancellation token.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy AddPolicyResultHandler(Func<PolicyResult, CancellationToken, Task> func)
		{
			return this.AddHandlerForPolicyResult(func);
		}

		/// <summary>
		/// Adds a synchronous action handler for typed policy results.
		/// </summary>
		/// <typeparam name="T">The type of the policy result value.</typeparam>
		/// <param name="action">The action to execute when a typed policy result is available.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy AddPolicyResultHandler<T>(Action<PolicyResult<T>> action)
		{
			return this.AddHandlerForPolicyResult(action);
		}

		/// <summary>
		/// Adds a synchronous action handler for typed policy results with cancellation type conversion.
		/// </summary>
		/// <typeparam name="T">The type of the policy result value.</typeparam>
		/// <param name="action">The action to execute when a typed policy result is available.</param>
		/// <param name="convertType">The cancellation type conversion to apply.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy AddPolicyResultHandler<T>(Action<PolicyResult<T>> action, CancellationType convertType)
		{
			return this.AddHandlerForPolicyResult(action, convertType);
		}

		/// <summary>
		/// Adds a synchronous action handler for typed policy results with cancellation token support.
		/// </summary>
		/// <typeparam name="T">The type of the policy result value.</typeparam>
		/// <param name="action">The action to execute when a typed policy result is available, with cancellation token.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy AddPolicyResultHandler<T>(Action<PolicyResult<T>, CancellationToken> action)
		{
			return this.AddHandlerForPolicyResult(action);
		}

		/// <summary>
		/// Adds an asynchronous function handler for typed policy results.
		/// </summary>
		/// <typeparam name="T">The type of the policy result value.</typeparam>
		/// <param name="func">The function to execute when a typed policy result is available.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy AddPolicyResultHandler<T>(Func<PolicyResult<T>, Task> func)
		{
			return this.AddHandlerForPolicyResult(func);
		}

		/// <summary>
		/// Adds an asynchronous function handler for typed policy results with cancellation type conversion.
		/// </summary>
		/// <typeparam name="T">The type of the policy result value.</typeparam>
		/// <param name="func">The function to execute when a typed policy result is available.</param>
		/// <param name="convertType">The cancellation type conversion to apply.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy AddPolicyResultHandler<T>(Func<PolicyResult<T>, Task> func, CancellationType convertType)
		{
			return this.AddHandlerForPolicyResult(func, convertType);
		}

		/// <summary>
		/// Adds an asynchronous function handler for typed policy results with cancellation token support.
		/// </summary>
		/// <typeparam name="T">The type of the policy result value.</typeparam>
		/// <param name="func">The function to execute when a typed policy result is available, with cancellation token.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy AddPolicyResultHandler<T>(Func<PolicyResult<T>, CancellationToken, Task> func)
		{
			return this.AddHandlerForPolicyResult(func);
		}
	}
}
