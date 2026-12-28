using System;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using PoliNorError.Extensions.PolicyErrorFiltering;
using PoliNorError.Extensions.PolicyResultHandling;

namespace PoliNorError
{
	/// <summary>
	/// A gate policy that allows the delegate to execute only while an <see cref="ICircuitBreaker"/> permits entry.
	/// </summary>
	/// <remarks>
	/// <para>
	/// When the circuit denies execution the returned result is failed with
	/// <see cref="PolicyResultFailedReason.ExecutionDenied"/>. Inspect the outcome with
	/// <see cref="CircuitBreakerPolicyResultExtensions.IsCircuitBreakerOpen"/> and
	/// <see cref="CircuitBreakerPolicyResultExtensions.GetCircuitBreakerRetryAfter"/>, or observe it in
	/// registered result handlers; the rejection is recorded as a <see cref="CircuitBreakerOpenException"/>.
	/// </para>
	/// <para>
	/// Error filters and error processors apply only to exceptions thrown by the <b>delegate</b> on the permitted path.
	/// An open-circuit rejection bypasses them, just like <see cref="NoDelegateException"/>.
	/// Delegate exceptions processed inside this policy are tagged with <see cref="PolicyAlias.Simple"/>
	/// because the inner simple processor owns error processing.
	/// </para>
	/// <para>
	/// On the permitted path a delegate exception that matches the configured error filter is handled by the
	/// inner simple processor (recorded in <see cref="PolicyResult.Errors"/>, error processors ran) and the
	/// returned result is <b>failed</b> with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/> -
	/// not canceled and not <see cref="PolicyResultFailedReason.ExecutionDenied"/>. Sequential chains
	/// (<see cref="PolicyCollection"/>, <c>PolicyDelegateCollection</c>) therefore continue with the next
	/// element, and when this policy is used as a wrapped inner policy the wrapper rethrows the original
	/// exception to the outer policy. Because of that rethrow, configure an <see cref="IBulkErrorProcessor"/>
	/// on one side of a wrap only (this policy or the outer policy), otherwise one exception is processed twice.
	/// </para>
	/// <para>
	/// Outcome recording: after a permitted execution completes, a successful result reports
	/// <see cref="ICircuitBreaker.OnSuccess"/>; a failed result that is neither canceled nor deliberately
	/// excluded by the configured error filter reports <see cref="ICircuitBreaker.OnFailure"/> - this
	/// includes the case where the filter predicate itself threw (such a result has
	/// <see cref="PolicyResult.ErrorFilterUnsatisfied"/> equal to <see langword="false"/>). Canceled
	/// outcomes - including canceled-early, where the delegate never ran - and outcomes excluded by the
	/// error filter (genuine rejection) report no verdict; when the breaker implements
	/// <see cref="ICircuitBreakerAbandonment"/>, they report
	/// <see cref="ICircuitBreakerAbandonment.OnAbandoned"/> instead, which releases a half-open trial slot.
	/// The same abandonment is reported when an exception escapes this policy's processor (for example a
	/// processor fault) - the exception is converted into a failed <see cref="PolicyResult"/> with
	/// <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>, the original exception is recorded in
	/// <see cref="PolicyResult.Errors"/> and <see cref="PolicyResult.LastError"/>, and
	/// <see cref="PolicyResult.ErrorFilterUnsatisfied"/> is <see langword="false"/> (only this policy's own
	/// error filter sets it). Faults thrown by
	/// breaker outcome callbacks (<see cref="ICircuitBreaker.OnSuccess"/>,
	/// <see cref="ICircuitBreaker.OnFailure"/>, <see cref="ICircuitBreakerAbandonment.OnAbandoned"/>) are
	/// likewise contained in the returned result instead of escaping. Recording happens before registered
	/// result handlers run, so handlers cannot influence the breaker state.
	/// </para>
	/// <para>
	/// Cancellation: a pre-canceled token returns a canceled-early result without consulting the breaker — the
	/// breaker entry method is not called, no circuit slot is consumed and no outcome is recorded. If the token
	/// is canceled between that check and entry, an <see cref="OperationCanceledException"/> thrown by the breaker
	/// is caught and mapped to the same canceled-early result; cancellation is never reported as an
	/// open-circuit denial.
	/// </para>
	/// <para>
	/// Composition: place the breaker as an <b>outer wrapper</b> of a retry policy
	/// (<c>retryPolicy.Then(circuitBreaker)</c>) so a single entry covers the whole retry sequence and the
	/// breaker sees the aggregate outcome of the call; place a fallback <b>outside</b> the breaker
	/// (<c>circuitBreakerPolicy.Then(fallbackPolicy)</c>) so that an open circuit is served by the fallback
	/// (degraded serving). With the breaker outside the fallback (<c>fallbackPolicy.Then(circuitBreaker)</c>)
	/// a fallback recovery is recorded as a circuit success, which hides the underlying failure from the
	/// breaker. As an element of any sequential chain (<see cref="PolicyCollection"/> and
	/// <c>PolicyDelegateCollection</c>) an open-circuit rejection also stops the chain: subsequent elements
	/// are skipped and the gated delegate is not run.
	/// </para>
	/// </remarks>
	public sealed partial class CircuitBreakerPolicy : Policy, IPolicyBase, IWithErrorFilter<CircuitBreakerPolicy>, IWithInnerErrorFilter<CircuitBreakerPolicy>
	{
		private readonly ISimplePolicyProcessor _simpleProcessor;
		private readonly ICircuitBreaker _circuitBreaker;

		/// <summary>
		/// Initializes a new instance of the <see cref="CircuitBreakerPolicy"/> class.
		/// </summary>
		/// <param name="circuitBreaker">The breaker that gates delegate execution.</param>
		/// <exception cref="ArgumentNullException"><paramref name="circuitBreaker"/> is <see langword="null"/>.</exception>
		public CircuitBreakerPolicy(ICircuitBreaker circuitBreaker)
			: this(SimplePolicyProcessor.CreateFailingOnError(), circuitBreaker)
		{
		}

		/// <summary>
		/// Initializes a new instance of the <see cref="CircuitBreakerPolicy"/> class with a custom error processor.
		/// </summary>
		/// <param name="circuitBreaker">The breaker that gates delegate execution.</param>
		/// <param name="processor"><see cref="IBulkErrorProcessor"/> applied to exceptions thrown by the delegate.</param>
		/// <exception cref="ArgumentNullException"><paramref name="circuitBreaker"/> is <see langword="null"/>.</exception>
		public CircuitBreakerPolicy(ICircuitBreaker circuitBreaker, IBulkErrorProcessor processor)
			: this(SimplePolicyProcessor.CreateFailingOnError(processor), circuitBreaker)
		{
		}

		private CircuitBreakerPolicy(ISimplePolicyProcessor processor, ICircuitBreaker circuitBreaker) : base(processor)
		{
			_simpleProcessor = processor ?? throw new ArgumentNullException(nameof(processor));
			_circuitBreaker = circuitBreaker ?? throw new ArgumentNullException(nameof(circuitBreaker));
		}

		/// <summary>
		/// Attempts to enter the circuit and, when permitted, executes the <paramref name="action"/> synchronously.
		/// </summary>
		/// <param name="action">The action to execute when the gate permits it.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		/// <returns><see cref="PolicyResult"/>; a rejection is failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/>; a filter-matched delegate exception is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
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

			var entry = TryEnterCircuit(token);
			if (!entry.IsPermitted)
			{
				return HandlePolicyResult(
					ToOpenCircuitResult(entry, PolicyResult.ForSync()),
					token);
			}

			PolicyWrapper wrapper = null;
			var result = ExecutePermitted(() =>
			{
				var wrapped = WrapDelegateIfNeed(action, token);
				wrapper = wrapped.Wrapper;
				return _simpleProcessor.Execute(wrapped.Act, token);
			}, () => PolicyResult.ForSync());
			result.SetWrappedPolicyResults(wrapper, PolicyName);

			return HandlePolicyResult(result, token);
		}

		/// <summary>
		/// Attempts to enter the circuit and, when permitted, executes the <paramref name="func"/> synchronously.
		/// </summary>
		/// <typeparam name="T">The type of the return value of <paramref name="func"/>.</typeparam>
		/// <param name="func">The function to execute when the gate permits it.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		/// <returns><see cref="PolicyResult{T}"/>; a rejection is failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/> and leaves <see cref="PolicyResult{T}.Result"/> at its default value; a filter-matched delegate exception is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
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

			var entry = TryEnterCircuit(token);
			if (!entry.IsPermitted)
			{
				return HandlePolicyResult(
					ToOpenCircuitResult(entry, PolicyResult<T>.ForSync()),
					token);
			}

			PolicyWrapper<T> wrapper = null;
			var result = ExecutePermitted(() =>
			{
				var wrapped = WrapDelegateIfNeed(func, token);
				wrapper = wrapped.Wrapper;
				return _simpleProcessor.Execute(wrapped.Fn, token);
			}, () => PolicyResult<T>.ForSync());
			result.SetWrappedPolicyResults(wrapper, PolicyName);

			return HandlePolicyResult(result, token);
		}

		/// <summary>
		/// Attempts to enter the circuit and, when permitted, executes the <paramref name="func"/> delegate with the <paramref name="param"/> argument.
		/// </summary>
		/// <remarks>
		/// The <paramref name="param"/> value flows to typed error processors (<c>OnError</c> /
		/// <c>ConfigureErrorProcessors</c>) as <see cref="ProcessingErrorInfo{TParam}.Param"/> on the permitted path.
		/// An open-circuit rejection bypasses error processors and leaves <see cref="PolicyResult{T}.Result"/> at its default value.
		/// </remarks>
		/// <typeparam name="TParam">The type of the parameter of <paramref name="func"/>.</typeparam>
		/// <typeparam name="T">The type of the return value of <paramref name="func"/>.</typeparam>
		/// <param name="func">The function to execute when the gate permits it.</param>
		/// <param name="param">The parameter to pass to <paramref name="func"/>.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		/// <returns><see cref="PolicyResult{T}"/>; a rejection is failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/> and leaves <see cref="PolicyResult{T}.Result"/> at its default value; a filter-matched delegate exception is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
		public PolicyResult<T> Handle<TParam, T>(Func<TParam, T> func, TParam param, CancellationToken token = default)
		{
			if (func == null)
			{
				return NoDelegateResult<T>(token);
			}

			if (token.IsCancellationRequested)
			{
				var canceledResult = PolicyResult<T>.ForSync();
				canceledResult.SetCanceledEarly();
				canceledResult.SetPolicyName(PolicyName);
				return HandlePolicyResult(canceledResult, token);
			}

			if (HasPolicyWrapperFactory)
			{
				return Handle(func.Apply(param), token);
			}

			ThrowIfProcessorIsNotDefault(out SimplePolicyProcessor processor);

			var entry = TryEnterCircuit(token);
			if (!entry.IsPermitted)
			{
				return HandlePolicyResult(
					ToOpenCircuitResult(entry, PolicyResult<T>.ForSync()),
					token);
			}

			var result = ExecutePermitted(() => processor.Execute(func, param, token), () => PolicyResult<T>.ForSync());
			result.SetPolicyName(PolicyName);

			return HandlePolicyResult(result, token);
		}

		/// <summary>
		/// Attempts to enter the circuit asynchronously and, when permitted, executes the <paramref name="func"/> delegate.
		/// </summary>
		/// <param name="func">The asynchronous action to execute when the gate permits it.</param>
		/// <param name="configureAwait">Whether to configure await for the async operation.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		/// <returns>A task that yields a <see cref="PolicyResult"/>; a rejection is failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/>; a filter-matched delegate exception is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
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

			var entry = await TryEnterCircuitAsync(token, configureAwait)
				.ConfigureAwait(configureAwait);

			if (!entry.IsPermitted)
			{
				var rejection = ToOpenCircuitResult(
					entry,
					PolicyResult.InitByConfigureAwait(configureAwait));

				return await HandlePolicyResultAsync(rejection, configureAwait, token)
					.ConfigureAwait(configureAwait);
			}

			PolicyWrapper wrapper = null;
			var result = await ExecutePermittedAsync(() =>
			{
				var wrapped = WrapDelegateIfNeed(func, token, configureAwait);
				wrapper = wrapped.Wrapper;
				return _simpleProcessor.ExecuteAsync(wrapped.Fn, configureAwait, token);
			}, () => PolicyResult.InitByConfigureAwait(configureAwait), configureAwait).ConfigureAwait(configureAwait);
			result.SetWrappedPolicyResults(wrapper, PolicyName);

			return await HandlePolicyResultAsync(result, configureAwait, token).ConfigureAwait(configureAwait);
		}

		/// <summary>
		/// Attempts to enter the circuit asynchronously and, when permitted, executes the <paramref name="func"/> delegate.
		/// </summary>
		/// <typeparam name="T">The type of the return value of <paramref name="func"/>.</typeparam>
		/// <param name="func">The asynchronous function to execute when the gate permits it.</param>
		/// <param name="configureAwait">Whether to configure await for the async operation.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		/// <returns>A task that yields a <see cref="PolicyResult{T}"/>; a rejection is failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/> and leaves <see cref="PolicyResult{T}.Result"/> at its default value; a filter-matched delegate exception is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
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

			var entry = await TryEnterCircuitAsync(token, configureAwait)
				.ConfigureAwait(configureAwait);

			if (!entry.IsPermitted)
			{
				return await HandleCircuitRejectionAsync<T>(in entry, configureAwait, token)
					.ConfigureAwait(configureAwait);
			}

			PolicyWrapper<T> wrapper = null;
			var result = await ExecutePermittedAsync(() =>
			{
				var wrapped = WrapDelegateIfNeed(func, token, configureAwait);
				wrapper = wrapped.Wrapper;
				return _simpleProcessor.ExecuteAsync(wrapped.Fn, configureAwait, token);
			}, () => PolicyResult<T>.InitByConfigureAwait(configureAwait), configureAwait).ConfigureAwait(configureAwait);
			result.SetWrappedPolicyResults(wrapper, PolicyName);

			return await HandlePolicyResultAsync(result, configureAwait, token).ConfigureAwait(configureAwait);
		}

		/// <summary>
		/// Attempts to enter the circuit asynchronously and, when permitted, executes the <paramref name="func"/> delegate with the <paramref name="param"/> argument.
		/// </summary>
		/// <remarks>
		/// The <paramref name="param"/> value flows to typed error processors (<c>OnError</c> /
		/// <c>ConfigureErrorProcessors</c>) as <see cref="ProcessingErrorInfo{TParam}.Param"/> on the permitted path.
		/// An open-circuit rejection bypasses error processors and leaves <see cref="PolicyResult{T}.Result"/> at its default value.
		/// </remarks>
		/// <typeparam name="TParam">The type of the parameter of <paramref name="func"/>.</typeparam>
		/// <typeparam name="T">The type of the return value of <paramref name="func"/>.</typeparam>
		/// <param name="func">The asynchronous function to execute when the gate permits it.</param>
		/// <param name="param">The parameter to pass to <paramref name="func"/>.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		/// <returns>A task that yields a <see cref="PolicyResult{T}"/>; a rejection is failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/> and leaves <see cref="PolicyResult{T}.Result"/> at its default value; a filter-matched delegate exception is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
		public Task<PolicyResult<T>> HandleAsync<TParam, T>(Func<TParam, CancellationToken, Task<T>> func, TParam param, CancellationToken token)
		{
			return HandleAsync(func, param, false, token);
		}

		/// <summary>
		/// Attempts to enter the circuit asynchronously and, when permitted, executes the <paramref name="func"/> delegate with the <paramref name="param"/> argument.
		/// </summary>
		/// <remarks>
		/// The <paramref name="param"/> value flows to typed error processors (<c>OnError</c> /
		/// <c>ConfigureErrorProcessors</c>) as <see cref="ProcessingErrorInfo{TParam}.Param"/> on the permitted path.
		/// An open-circuit rejection bypasses error processors and leaves <see cref="PolicyResult{T}.Result"/> at its default value.
		/// </remarks>
		/// <typeparam name="TParam">The type of the parameter of <paramref name="func"/>.</typeparam>
		/// <typeparam name="T">The type of the return value of <paramref name="func"/>.</typeparam>
		/// <param name="func">The asynchronous function to execute when the gate permits it.</param>
		/// <param name="param">The parameter to pass to <paramref name="func"/>.</param>
		/// <param name="configureAwait">Whether to configure await for the async operation.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		/// <returns>A task that yields a <see cref="PolicyResult{T}"/>; a rejection is failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/> and leaves <see cref="PolicyResult{T}.Result"/> at its default value; a filter-matched delegate exception is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
		public async Task<PolicyResult<T>> HandleAsync<TParam, T>(Func<TParam, CancellationToken, Task<T>> func, TParam param, bool configureAwait, CancellationToken token)
		{
			if (func == null)
			{
				return await NoDelegateResultAsync<T>(configureAwait, token).ConfigureAwait(configureAwait);
			}

			if (token.IsCancellationRequested)
			{
				var canceledResult = PolicyResult<T>.InitByConfigureAwait(configureAwait);
				canceledResult.SetCanceledEarly();
				canceledResult.SetPolicyName(PolicyName);
				return await HandlePolicyResultAsync(canceledResult, configureAwait, token).ConfigureAwait(configureAwait);
			}

			if (HasPolicyWrapperFactory)
			{
				return await HandleAsync(func.Apply(param), configureAwait, token).ConfigureAwait(configureAwait);
			}

			ThrowIfProcessorIsNotDefault(out SimplePolicyProcessor processor);

			var entry = await TryEnterCircuitAsync(token, configureAwait).ConfigureAwait(configureAwait);
			if (!entry.IsPermitted)
			{
				return await HandleCircuitRejectionAsync<T>(in entry, configureAwait, token).ConfigureAwait(configureAwait);
			}

			var result = await ExecutePermittedAsync(
				() => processor.ExecuteAsync(func, param, configureAwait, token),
				() => PolicyResult<T>.InitByConfigureAwait(configureAwait),
				configureAwait).ConfigureAwait(configureAwait);
			result.SetPolicyName(PolicyName);

			return await HandlePolicyResultAsync(result, configureAwait, token).ConfigureAwait(configureAwait);
		}

		/// <summary>
		/// Includes a specific exception type with an optional predicate for filtering.
		/// </summary>
		/// <remarks>
		/// Error filters apply only to exceptions thrown by the delegate when circuit entry is permitted.
		/// Open-circuit rejections (denied execution) bypass error filters and are always failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/>;
		/// including an exception type on this policy is therefore a no-op for the rejection — to fail fast on an open circuit, apply the filter on the wrapping policies instead.
		/// </remarks>
		/// <typeparam name="TException">The type of exception to include.</typeparam>
		/// <param name="func">Optional predicate function to filter exceptions.</param>
		/// <returns>The current CircuitBreakerPolicy instance for method chaining.</returns>
		public CircuitBreakerPolicy IncludeError<TException>(Func<TException, bool> func = null) where TException : Exception => this.IncludeError<CircuitBreakerPolicy, TException>(func);

		/// <summary>
		/// Includes exceptions based on a LINQ expression predicate.
		/// </summary>
		/// <remarks>
		/// Error filters apply only to exceptions thrown by the delegate when circuit entry is permitted.
		/// Open-circuit rejections (denied execution) bypass error filters and are always failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/>;
		/// including an exception type on this policy is therefore a no-op for the rejection — to fail fast on an open circuit, apply the filter on the wrapping policies instead.
		/// </remarks>
		/// <param name="expression">The expression predicate to filter exceptions.</param>
		/// <returns>The current CircuitBreakerPolicy instance for method chaining.</returns>
		public CircuitBreakerPolicy IncludeError(Expression<Func<Exception, bool>> expression) => this.IncludeError<CircuitBreakerPolicy>(expression);

		/// <summary>
		/// Excludes a specific exception type with an optional predicate for filtering.
		/// </summary>
		/// <remarks>
		/// Error filters apply only to exceptions thrown by the delegate when circuit entry is permitted.
		/// Open-circuit rejections (denied execution) bypass error filters and are always failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/>;
		/// excluding an exception type on this policy is therefore a no-op for the rejection — to fail fast on an open circuit, apply the exclusion on the wrapping policies instead.
		/// On this policy the filter also decides which delegate failures are reported to the breaker:
		/// an excluded (filter-unsatisfied) failure is not recorded as a circuit failure and cannot trip the circuit.
		/// </remarks>
		/// <typeparam name="TException">The type of exception to exclude.</typeparam>
		/// <param name="func">Optional predicate function to filter exceptions.</param>
		/// <returns>The current CircuitBreakerPolicy instance for method chaining.</returns>
		public CircuitBreakerPolicy ExcludeError<TException>(Func<TException, bool> func = null) where TException : Exception => this.ExcludeError<CircuitBreakerPolicy, TException>(func);

		/// <summary>
		/// Excludes exceptions based on a LINQ expression predicate.
		/// </summary>
		/// <remarks>
		/// Error filters apply only to exceptions thrown by the delegate when circuit entry is permitted.
		/// Open-circuit rejections (denied execution) bypass error filters and are always failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/>;
		/// excluding an exception type on this policy is therefore a no-op for the rejection — to fail fast on an open circuit, apply the exclusion on the wrapping policies instead.
		/// On this policy the filter also decides which delegate failures are reported to the breaker:
		/// an excluded (filter-unsatisfied) failure is not recorded as a circuit failure and cannot trip the circuit.
		/// </remarks>
		/// <param name="expression">The expression predicate to filter exceptions.</param>
		/// <returns>The current CircuitBreakerPolicy instance for method chaining.</returns>
		public CircuitBreakerPolicy ExcludeError(Expression<Func<Exception, bool>> expression) => this.ExcludeError<CircuitBreakerPolicy>(expression);

		/// <summary>
		/// Specifies the type- and optionally <paramref name="predicate"/> predicate-based filter condition for the inner exception of a handling exception to be included in the handling by the <see cref="CircuitBreakerPolicy"/>.
		/// </summary>
		/// <remarks>
		/// Inner error filters apply only to exceptions thrown by the delegate when circuit entry is permitted.
		/// Open-circuit rejections (denied execution) bypass inner error filters and are always failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/>;
		/// including an inner exception type on this policy is therefore a no-op for the rejection — to fail fast on an open circuit, apply the filter on the wrapping policies instead.
		/// </remarks>
		/// <typeparam name="TInnerException">A type of an inner exception.</typeparam>
		/// <param name="predicate">A predicate that an inner exception should satisfy.</param>
		/// <returns>The current CircuitBreakerPolicy instance for method chaining.</returns>
		public CircuitBreakerPolicy IncludeInnerError<TInnerException>(Func<TInnerException, bool> predicate = null) where TInnerException : Exception => this.IncludeInnerError<CircuitBreakerPolicy, TInnerException>(predicate);

		/// <summary>
		/// Specifies the type- and optionally <paramref name="predicate"/> predicate-based filter condition for the inner exception of a handling exception to be excluded from the handling by the <see cref="CircuitBreakerPolicy"/>.
		/// </summary>
		/// <remarks>
		/// Inner error filters apply only to exceptions thrown by the delegate when circuit entry is permitted.
		/// Open-circuit rejections (denied execution) bypass inner error filters and are always failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/>;
		/// excluding an inner exception type on this policy is therefore a no-op for the rejection — to fail fast on an open circuit, apply the exclusion on the wrapping policies instead.
		/// </remarks>
		/// <typeparam name="TInnerException">A type of an inner exception.</typeparam>
		/// <param name="predicate">A predicate that an inner exception should satisfy.</param>
		/// <returns>The current CircuitBreakerPolicy instance for method chaining.</returns>
		public CircuitBreakerPolicy ExcludeInnerError<TInnerException>(Func<TInnerException, bool> predicate = null) where TInnerException : Exception => this.ExcludeInnerError<CircuitBreakerPolicy, TInnerException>(predicate);

		/// <summary>
		/// Adds a synchronous action handler for policy results.
		/// </summary>
		/// <param name="action">The action to execute when a policy result is available.</param>
		/// <returns>The current CircuitBreakerPolicy instance for method chaining.</returns>
		public CircuitBreakerPolicy AddPolicyResultHandler(Action<PolicyResult> action)
		{
			return this.AddHandlerForPolicyResult(action);
		}

		/// <summary>
		/// Adds a synchronous action handler for policy results with cancellation type conversion.
		/// </summary>
		/// <param name="action">The action to execute when a policy result is available.</param>
		/// <param name="convertType">The cancellation type conversion to apply.</param>
		/// <returns>The current CircuitBreakerPolicy instance for method chaining.</returns>
		public CircuitBreakerPolicy AddPolicyResultHandler(Action<PolicyResult> action, CancellationType convertType)
		{
			return this.AddHandlerForPolicyResult(action, convertType);
		}

		/// <summary>
		/// Adds a synchronous action handler for policy results with cancellation token support.
		/// </summary>
		/// <param name="action">The action to execute when a policy result is available, with cancellation token.</param>
		/// <returns>The current CircuitBreakerPolicy instance for method chaining.</returns>
		public CircuitBreakerPolicy AddPolicyResultHandler(Action<PolicyResult, CancellationToken> action)
		{
			return this.AddHandlerForPolicyResult(action);
		}

		/// <summary>
		/// Adds an asynchronous function handler for policy results.
		/// </summary>
		/// <param name="func">The function to execute when a policy result is available.</param>
		/// <returns>The current CircuitBreakerPolicy instance for method chaining.</returns>
		public CircuitBreakerPolicy AddPolicyResultHandler(Func<PolicyResult, Task> func)
		{
			return this.AddHandlerForPolicyResult(func);
		}

		/// <summary>
		/// Adds an asynchronous function handler for policy results with cancellation type conversion.
		/// </summary>
		/// <param name="func">The function to execute when a policy result is available.</param>
		/// <param name="convertType">The cancellation type conversion to apply.</param>
		/// <returns>The current CircuitBreakerPolicy instance for method chaining.</returns>
		public CircuitBreakerPolicy AddPolicyResultHandler(Func<PolicyResult, Task> func, CancellationType convertType)
		{
			return this.AddHandlerForPolicyResult(func, convertType);
		}

		/// <summary>
		/// Adds an asynchronous function handler for policy results with cancellation token support.
		/// </summary>
		/// <param name="func">The function to execute when a policy result is available, with cancellation token.</param>
		/// <returns>The current CircuitBreakerPolicy instance for method chaining.</returns>
		public CircuitBreakerPolicy AddPolicyResultHandler(Func<PolicyResult, CancellationToken, Task> func)
		{
			return this.AddHandlerForPolicyResult(func);
		}

		/// <summary>
		/// Adds a synchronous action handler for typed policy results.
		/// </summary>
		/// <typeparam name="T">The type of the policy result value.</typeparam>
		/// <param name="action">The action to execute when a typed policy result is available.</param>
		/// <returns>The current CircuitBreakerPolicy instance for method chaining.</returns>
		public CircuitBreakerPolicy AddPolicyResultHandler<T>(Action<PolicyResult<T>> action)
		{
			return this.AddHandlerForPolicyResult(action);
		}

		/// <summary>
		/// Adds a synchronous action handler for typed policy results with cancellation type conversion.
		/// </summary>
		/// <typeparam name="T">The type of the policy result value.</typeparam>
		/// <param name="action">The action to execute when a typed policy result is available.</param>
		/// <param name="convertType">The cancellation type conversion to apply.</param>
		/// <returns>The current CircuitBreakerPolicy instance for method chaining.</returns>
		public CircuitBreakerPolicy AddPolicyResultHandler<T>(Action<PolicyResult<T>> action, CancellationType convertType)
		{
			return this.AddHandlerForPolicyResult(action, convertType);
		}

		/// <summary>
		/// Adds a synchronous action handler for typed policy results with cancellation token support.
		/// </summary>
		/// <typeparam name="T">The type of the policy result value.</typeparam>
		/// <param name="action">The action to execute when a typed policy result is available, with cancellation token.</param>
		/// <returns>The current CircuitBreakerPolicy instance for method chaining.</returns>
		public CircuitBreakerPolicy AddPolicyResultHandler<T>(Action<PolicyResult<T>, CancellationToken> action)
		{
			return this.AddHandlerForPolicyResult(action);
		}

		/// <summary>
		/// Adds an asynchronous function handler for typed policy results.
		/// </summary>
		/// <typeparam name="T">The type of the policy result value.</typeparam>
		/// <param name="func">The function to execute when a typed policy result is available.</param>
		/// <returns>The current CircuitBreakerPolicy instance for method chaining.</returns>
		public CircuitBreakerPolicy AddPolicyResultHandler<T>(Func<PolicyResult<T>, Task> func)
		{
			return this.AddHandlerForPolicyResult(func);
		}

		/// <summary>
		/// Adds an asynchronous function handler for typed policy results with cancellation type conversion.
		/// </summary>
		/// <typeparam name="T">The type of the policy result value.</typeparam>
		/// <param name="func">The function to execute when a typed policy result is available.</param>
		/// <param name="convertType">The cancellation type conversion to apply.</param>
		/// <returns>The current CircuitBreakerPolicy instance for method chaining.</returns>
		public CircuitBreakerPolicy AddPolicyResultHandler<T>(Func<PolicyResult<T>, Task> func, CancellationType convertType)
		{
			return this.AddHandlerForPolicyResult(func, convertType);
		}

		/// <summary>
		/// Adds an asynchronous function handler for typed policy results with cancellation token support.
		/// </summary>
		/// <typeparam name="T">The type of the policy result value.</typeparam>
		/// <param name="func">The function to execute when a typed policy result is available, with cancellation token.</param>
		/// <returns>The current CircuitBreakerPolicy instance for method chaining.</returns>
		public CircuitBreakerPolicy AddPolicyResultHandler<T>(Func<PolicyResult<T>, CancellationToken, Task> func)
		{
			return this.AddHandlerForPolicyResult(func);
		}

		private void RecordOutcome(PolicyResult result)
		{
			// Canceled executions — including canceled-early (NoError && IsCanceled) — get no verdict,
			// but a half-open trial slot must still be released.
			if (result.IsCanceled)
			{
				AbandonOutcomeSafely();
				return;
			}

			if (result.NoError)
			{
				_circuitBreaker.OnSuccess();
				return;
			}

			if (result.IsFailed && !result.ErrorFilterUnsatisfied)
			{
				_circuitBreaker.OnFailure();
				return;
			}

			if (result.IsFailed)
			{
				// Filter-excluded failure: no verdict, but release the trial slot.
				AbandonOutcomeSafely();
			}
		}

		private void ThrowIfProcessorIsNotDefault(out SimplePolicyProcessor proc)
		{
			ThrowHelper.ThrowIfNotImplemented(_simpleProcessor, out proc);
		}
	}
}
