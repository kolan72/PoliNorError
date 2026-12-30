using System;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using PoliNorError.Extensions.PolicyErrorFiltering;
using PoliNorError.Extensions.PolicyResultHandling;

namespace PoliNorError
{
	/// <summary>
	/// A gate policy that executes the delegate with a fixed execution budget; a permitted attempt that exceeds
	/// the budget opens an internal gate for a cooldown and, while open, executions are denied.
	/// </summary>
	/// <remarks>
	/// <para>
	/// When the gate denies execution the returned result is failed with
	/// <see cref="PolicyResultFailedReason.ExecutionDenied"/>. Inspect the outcome with
	/// <see cref="TimeoutPolicyResultExtensions.IsTimeoutOpen"/> and
	/// <see cref="TimeoutPolicyResultExtensions.GetTimeoutRetryAfter"/>, or observe it in registered result
	/// handlers; the denial is recorded as a <see cref="TimeoutOpenException"/>.
	/// </para>
	/// <para>
	/// Deadline enforcement is non-cooperative. Synchronous delegates run on the thread pool and asynchronous
	/// delegates are raced against a delay; when the budget is exceeded the delegate is abandoned and keeps
	/// running in the background. The breach is recorded in <see cref="PolicyResult.Errors"/> as a synthetic
	/// <see cref="TimeoutPolicyException"/>, the result is failed with
	/// <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>, and the gate opens for the cooldown
	/// duration. Only a breach opens the gate: successes, delegate exceptions (including filter-excluded
	/// ones), cancellations and denials leave the gate unchanged.
	/// </para>
	/// <para>
	/// Error filters and error processors apply only to exceptions processed on the <b>permitted</b> path -
	/// the delegate's exceptions and the synthetic <see cref="TimeoutPolicyException"/>. A denial while the gate
	/// is open bypasses them, just like <see cref="NoDelegateException"/>. Delegate exceptions processed inside
	/// this policy are tagged with <see cref="PolicyAlias.Simple"/> because the inner timeout processor owns
	/// error processing. Excluding <see cref="TimeoutPolicyException"/> from the error filter prevents a breach
	/// from opening the gate (the result is failed with <see cref="PolicyResult.ErrorFilterUnsatisfied"/> equal
	/// to <see langword="true"/>).
	/// </para>
	/// <para>
	/// On the permitted path a delegate exception that matches the configured error filter is handled by the
	/// inner timeout processor (recorded in <see cref="PolicyResult.Errors"/>, error processors ran) and the
	/// returned result is <b>failed</b> with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/> -
	/// not canceled and not <see cref="PolicyResultFailedReason.ExecutionDenied"/>. Sequential chains
	/// (<see cref="PolicyCollection"/>, <c>PolicyDelegateCollection</c>) therefore continue with the next
	/// element, and when this policy is used as a wrapped inner policy the wrapper rethrows the original
	/// exception to the outer policy. Because of that rethrow, configure an <see cref="IBulkErrorProcessor"/>
	/// on one side of a wrap only (this policy or the outer policy), otherwise one exception is processed twice.
	/// </para>
	/// <para>
	/// Cancellation: a pre-canceled token returns a canceled-early result without consulting the gate - the
	/// gate is not entered and no outcome is recorded. If the token is canceled during a permitted execution,
	/// the result is failed and canceled with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/> and
	/// the gate is not opened; when cancellation races the deadline, cancellation is reported instead of a
	/// breach.
	/// </para>
	/// <para>
	/// Composition: place this policy as an <b>outer wrapper</b> of a retry policy
	/// (<c>retryPolicy.Then(timeoutPolicy)</c>) so a single budget covers the whole retry sequence; place a
	/// fallback <b>outside</b> the timeout policy (<c>timeoutPolicy.Then(fallbackPolicy)</c>) so that a breach
	/// or an open-gate denial is served by the fallback (degraded serving). Avoid retrying an open gate
	/// without <c>ExcludeError&lt;TimeoutOpenException&gt;()</c>: retrying a denial burns attempts while the
	/// gate stays open. As an element of any sequential chain (<see cref="PolicyCollection"/> and
	/// <c>PolicyDelegateCollection</c>) an open-gate denial also stops the chain: subsequent elements are
	/// skipped and the gated delegate is not run.
	/// </para>
	/// </remarks>
	public sealed partial class TimeoutPolicy : Policy, IPolicyBase, IWithErrorFilter<TimeoutPolicy>, IWithInnerErrorFilter<TimeoutPolicy>
	{
		private readonly TimeoutPolicyProcessor _processor;
		private readonly TimeoutGate _gate;
		private readonly TimeSpan _openDuration;

		/// <summary>
		/// Initializes a new instance of the <see cref="TimeoutPolicy"/> class.
		/// </summary>
		/// <param name="timeout">The execution budget; must be greater than <see cref="TimeSpan.Zero"/>.</param>
		/// <param name="openDuration">How long the gate stays open after a breach; must be greater than <see cref="TimeSpan.Zero"/>.</param>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> or <paramref name="openDuration"/> is not greater than <see cref="TimeSpan.Zero"/>.</exception>
		public TimeoutPolicy(TimeSpan timeout, TimeSpan openDuration)
			: this(TimeoutPolicyProcessor.CreateFailingOnError(timeout), openDuration, null)
		{
		}

		/// <summary>
		/// Initializes a new instance of the <see cref="TimeoutPolicy"/> class with a custom error processor.
		/// </summary>
		/// <param name="timeout">The execution budget; must be greater than <see cref="TimeSpan.Zero"/>.</param>
		/// <param name="openDuration">How long the gate stays open after a breach; must be greater than <see cref="TimeSpan.Zero"/>.</param>
		/// <param name="processor"><see cref="IBulkErrorProcessor"/> applied to exceptions processed on the permitted path.</param>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> or <paramref name="openDuration"/> is not greater than <see cref="TimeSpan.Zero"/>.</exception>
		public TimeoutPolicy(TimeSpan timeout, TimeSpan openDuration, IBulkErrorProcessor processor)
			: this(TimeoutPolicyProcessor.CreateFailingOnError(timeout, processor), openDuration, null)
		{
		}

		/// <summary>
		/// Initializes a new instance of the <see cref="TimeoutPolicy"/> class with a custom timestamp provider.
		/// </summary>
		/// <param name="timeout">The execution budget; must be greater than <see cref="TimeSpan.Zero"/>.</param>
		/// <param name="openDuration">How long the gate stays open after a breach; must be greater than <see cref="TimeSpan.Zero"/>.</param>
		/// <param name="timestampProvider">A function that returns the current timestamp in Stopwatch ticks, or <see langword="null"/> to use the default.</param>
		/// <param name="processor"><see cref="IBulkErrorProcessor"/> applied to exceptions processed on the permitted path.</param>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> or <paramref name="openDuration"/> is not greater than <see cref="TimeSpan.Zero"/>.</exception>
		internal TimeoutPolicy(TimeSpan timeout, TimeSpan openDuration, Func<long> timestampProvider, IBulkErrorProcessor processor = null)
			: this(TimeoutPolicyProcessor.CreateFailingOnError(timeout, processor), openDuration, timestampProvider)
		{
		}

		private TimeoutPolicy(TimeoutPolicyProcessor processor, TimeSpan openDuration, Func<long> timestampProvider)
			: base(processor)
		{
			if (openDuration <= TimeSpan.Zero)
			{
				throw new ArgumentOutOfRangeException(nameof(openDuration), openDuration, $"{nameof(openDuration)} must be greater than {nameof(TimeSpan.Zero)}.");
			}
			_processor = processor ?? throw new ArgumentNullException(nameof(processor));
			_openDuration = openDuration;
			_gate = new TimeoutGate(timestampProvider);
		}

		/// <summary>
		/// Attempts to enter the gate and, when permitted, executes the <paramref name="action"/> synchronously.
		/// </summary>
		/// <param name="action">The action to execute when the gate permits it.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		/// <returns><see cref="PolicyResult"/>; a denial is failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/>; a filter-matched delegate exception or a budget breach is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
		public PolicyResult Handle(Action action, CancellationToken token = default)
		{
			if (action == null)
			{
				return NoDelegateResult(token);
			}

			if (token.IsCancellationRequested)
			{
				var canceledResult = _processor.Execute(action, token);
				canceledResult.SetPolicyName(PolicyName);
				return HandlePolicyResult(canceledResult, token);
			}

			var entry = TryEnterGate();
			if (!entry.IsPermitted)
			{
				return HandlePolicyResult(
					ToOpenGateResult(entry, PolicyResult.ForSync()),
					token);
			}

			PolicyWrapper wrapper = null;
			var result = ExecutePermitted(() =>
			{
				var wrapped = WrapDelegateIfNeed(action, token);
				wrapper = wrapped.Wrapper;
				return _processor.Execute(wrapped.Act, token);
			}, () => PolicyResult.ForSync());
			result.SetWrappedPolicyResults(wrapper, PolicyName);

			return HandlePolicyResult(result, token);
		}

		/// <summary>
		/// Attempts to enter the gate and, when permitted, executes the <paramref name="func"/> synchronously.
		/// </summary>
		/// <typeparam name="T">The type of the return value of <paramref name="func"/>.</typeparam>
		/// <param name="func">The function to execute when the gate permits it.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		/// <returns><see cref="PolicyResult{T}"/>; a denial is failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/> and leaves <see cref="PolicyResult{T}.Result"/> at its default value; a filter-matched delegate exception or a budget breach is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
		public PolicyResult<T> Handle<T>(Func<T> func, CancellationToken token = default)
		{
			if (func == null)
			{
				return NoDelegateResult<T>(token);
			}

			if (token.IsCancellationRequested)
			{
				var canceledResult = _processor.Execute(func, token);
				canceledResult.SetPolicyName(PolicyName);
				return HandlePolicyResult(canceledResult, token);
			}

			var entry = TryEnterGate();
			if (!entry.IsPermitted)
			{
				return HandlePolicyResult(
					ToOpenGateResult(entry, PolicyResult<T>.ForSync()),
					token);
			}

			PolicyWrapper<T> wrapper = null;
			var result = ExecutePermitted(() =>
			{
				var wrapped = WrapDelegateIfNeed(func, token);
				wrapper = wrapped.Wrapper;
				return _processor.Execute(wrapped.Fn, token);
			}, () => PolicyResult<T>.ForSync());
			result.SetWrappedPolicyResults(wrapper, PolicyName);

			return HandlePolicyResult(result, token);
		}

		/// <summary>
		/// Attempts to enter the gate and, when permitted, executes the <paramref name="func"/> delegate with the <paramref name="param"/> argument.
		/// </summary>
		/// <remarks>
		/// The <paramref name="param"/> value flows to typed error processors (<c>OnError</c> /
		/// <c>ConfigureErrorProcessors</c>) as <see cref="ProcessingErrorInfo{TParam}.Param"/> on the permitted path.
		/// An open-gate denial bypasses error processors and leaves <see cref="PolicyResult{T}.Result"/> at its default value.
		/// </remarks>
		/// <typeparam name="TParam">The type of the parameter of <paramref name="func"/>.</typeparam>
		/// <typeparam name="T">The type of the return value of <paramref name="func"/>.</typeparam>
		/// <param name="func">The function to execute when the gate permits it.</param>
		/// <param name="param">The parameter to pass to <paramref name="func"/>.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		/// <returns><see cref="PolicyResult{T}"/>; a denial is failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/> and leaves <see cref="PolicyResult{T}.Result"/> at its default value; a filter-matched delegate exception or a budget breach is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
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

			ThrowIfProcessorIsNotDefault(out TimeoutPolicyProcessor processor);

			var entry = TryEnterGate();
			if (!entry.IsPermitted)
			{
				return HandlePolicyResult(
					ToOpenGateResult(entry, PolicyResult<T>.ForSync()),
					token);
			}

			var result = ExecutePermitted(() => processor.Execute(func, param, token), () => PolicyResult<T>.ForSync());
			result.SetPolicyName(PolicyName);

			return HandlePolicyResult(result, token);
		}

		/// <summary>
		/// Attempts to enter the gate asynchronously and, when permitted, executes the <paramref name="func"/> delegate.
		/// </summary>
		/// <param name="func">The asynchronous action to execute when the gate permits it.</param>
		/// <param name="configureAwait">Whether to configure await for the async operation.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		/// <returns>A task that yields a <see cref="PolicyResult"/>; a denial is failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/>; a filter-matched delegate exception or a budget breach is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
		public async Task<PolicyResult> HandleAsync(Func<CancellationToken, Task> func, bool configureAwait = false, CancellationToken token = default)
		{
			if (func == null)
			{
				return await NoDelegateResultAsync(configureAwait, token).ConfigureAwait(configureAwait);
			}

			if (token.IsCancellationRequested)
			{
				var canceledResult = await _processor.ExecuteAsync(func, configureAwait, token).ConfigureAwait(configureAwait);
				canceledResult.SetPolicyName(PolicyName);
				return await HandlePolicyResultAsync(canceledResult, configureAwait, token).ConfigureAwait(configureAwait);
			}

			var entry = TryEnterGate();
			if (!entry.IsPermitted)
			{
				var rejection = ToOpenGateResult(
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
				return _processor.ExecuteAsync(wrapped.Fn, configureAwait, token);
			}, () => PolicyResult.InitByConfigureAwait(configureAwait), configureAwait).ConfigureAwait(configureAwait);
			result.SetWrappedPolicyResults(wrapper, PolicyName);

			return await HandlePolicyResultAsync(result, configureAwait, token).ConfigureAwait(configureAwait);
		}

		/// <summary>
		/// Attempts to enter the gate asynchronously and, when permitted, executes the <paramref name="func"/> delegate.
		/// </summary>
		/// <typeparam name="T">The type of the return value of <paramref name="func"/>.</typeparam>
		/// <param name="func">The asynchronous function to execute when the gate permits it.</param>
		/// <param name="configureAwait">Whether to configure await for the async operation.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		/// <returns>A task that yields a <see cref="PolicyResult{T}"/>; a denial is failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/> and leaves <see cref="PolicyResult{T}.Result"/> at its default value; a filter-matched delegate exception or a budget breach is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
		public async Task<PolicyResult<T>> HandleAsync<T>(Func<CancellationToken, Task<T>> func, bool configureAwait = false, CancellationToken token = default)
		{
			if (func == null)
			{
				return await NoDelegateResultAsync<T>(configureAwait, token).ConfigureAwait(configureAwait);
			}

			if (token.IsCancellationRequested)
			{
				var canceledResult = await _processor.ExecuteAsync(func, configureAwait, token).ConfigureAwait(configureAwait);
				canceledResult.SetPolicyName(PolicyName);
				return await HandlePolicyResultAsync(canceledResult, configureAwait, token).ConfigureAwait(configureAwait);
			}

			var entry = TryEnterGate();
			if (!entry.IsPermitted)
			{
				var rejection = ToOpenGateResult(
					entry,
					PolicyResult<T>.InitByConfigureAwait(configureAwait));

				return await HandlePolicyResultAsync(rejection, configureAwait, token)
					.ConfigureAwait(configureAwait);
			}

			PolicyWrapper<T> wrapper = null;
			var result = await ExecutePermittedAsync(() =>
			{
				var wrapped = WrapDelegateIfNeed(func, token, configureAwait);
				wrapper = wrapped.Wrapper;
				return _processor.ExecuteAsync(wrapped.Fn, configureAwait, token);
			}, () => PolicyResult<T>.InitByConfigureAwait(configureAwait), configureAwait).ConfigureAwait(configureAwait);
			result.SetWrappedPolicyResults(wrapper, PolicyName);

			return await HandlePolicyResultAsync(result, configureAwait, token).ConfigureAwait(configureAwait);
		}

		/// <summary>
		/// Attempts to enter the gate asynchronously and, when permitted, executes the <paramref name="func"/> delegate with the <paramref name="param"/> argument.
		/// </summary>
		/// <remarks>
		/// The <paramref name="param"/> value flows to typed error processors (<c>OnError</c> /
		/// <c>ConfigureErrorProcessors</c>) as <see cref="ProcessingErrorInfo{TParam}.Param"/> on the permitted path.
		/// An open-gate denial bypasses error processors and leaves <see cref="PolicyResult{T}.Result"/> at its default value.
		/// </remarks>
		/// <typeparam name="TParam">The type of the parameter of <paramref name="func"/>.</typeparam>
		/// <typeparam name="T">The type of the return value of <paramref name="func"/>.</typeparam>
		/// <param name="func">The asynchronous function to execute when the gate permits it.</param>
		/// <param name="param">The parameter to pass to <paramref name="func"/>.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		/// <returns>A task that yields a <see cref="PolicyResult{T}"/>; a denial is failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/> and leaves <see cref="PolicyResult{T}.Result"/> at its default value; a filter-matched delegate exception or a budget breach is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
		public Task<PolicyResult<T>> HandleAsync<TParam, T>(Func<TParam, CancellationToken, Task<T>> func, TParam param, CancellationToken token)
		{
			return HandleAsync(func, param, false, token);
		}

		/// <summary>
		/// Attempts to enter the gate asynchronously and, when permitted, executes the <paramref name="func"/> delegate with the <paramref name="param"/> argument.
		/// </summary>
		/// <remarks>
		/// The <paramref name="param"/> value flows to typed error processors (<c>OnError</c> /
		/// <c>ConfigureErrorProcessors</c>) as <see cref="ProcessingErrorInfo{TParam}.Param"/> on the permitted path.
		/// An open-gate denial bypasses error processors and leaves <see cref="PolicyResult{T}.Result"/> at its default value.
		/// </remarks>
		/// <typeparam name="TParam">The type of the parameter of <paramref name="func"/>.</typeparam>
		/// <typeparam name="T">The type of the return value of <paramref name="func"/>.</typeparam>
		/// <param name="func">The asynchronous function to execute when the gate permits it.</param>
		/// <param name="param">The parameter to pass to <paramref name="func"/>.</param>
		/// <param name="configureAwait">Whether to configure await for the async operation.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests.</param>
		/// <returns>A task that yields a <see cref="PolicyResult{T}"/>; a denial is failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/> and leaves <see cref="PolicyResult{T}.Result"/> at its default value; a filter-matched delegate exception or a budget breach is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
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

			ThrowIfProcessorIsNotDefault(out TimeoutPolicyProcessor processor);

			var entry = TryEnterGate();
			if (!entry.IsPermitted)
			{
				var rejection = ToOpenGateResult(
					entry,
					PolicyResult<T>.InitByConfigureAwait(configureAwait));

				return await HandlePolicyResultAsync(rejection, configureAwait, token).ConfigureAwait(configureAwait);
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
		/// Error filters apply only to exceptions processed on the permitted path - the delegate's exceptions and
		/// the synthetic <see cref="TimeoutPolicyException"/> of a budget breach. Open-gate denials bypass error
		/// filters and are always failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/>; including an
		/// exception type on this policy is therefore a no-op for denials — to fail fast on an open gate, apply the
		/// filter on the wrapping policies instead.
		/// </remarks>
		/// <typeparam name="TException">The type of exception to include.</typeparam>
		/// <param name="func">Optional predicate function to filter exceptions.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy IncludeError<TException>(Func<TException, bool> func = null) where TException : Exception => this.IncludeError<TimeoutPolicy, TException>(func);

		/// <summary>
		/// Includes exceptions based on a LINQ expression predicate.
		/// </summary>
		/// <remarks>
		/// Error filters apply only to exceptions processed on the permitted path - the delegate's exceptions and
		/// the synthetic <see cref="TimeoutPolicyException"/> of a budget breach. Open-gate denials bypass error
		/// filters and are always failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/>; including an
		/// exception type on this policy is therefore a no-op for denials — to fail fast on an open gate, apply the
		/// filter on the wrapping policies instead.
		/// </remarks>
		/// <param name="expression">The expression predicate to filter exceptions.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy IncludeError(Expression<Func<Exception, bool>> expression) => this.IncludeError<TimeoutPolicy>(expression);

		/// <summary>
		/// Excludes a specific exception type with an optional predicate for filtering.
		/// </summary>
		/// <remarks>
		/// Error filters apply only to exceptions processed on the permitted path - the delegate's exceptions and
		/// the synthetic <see cref="TimeoutPolicyException"/> of a budget breach. Open-gate denials bypass error
		/// filters and are always failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/>; excluding an
		/// exception type on this policy is therefore a no-op for denials — to fail fast on an open gate, apply the
		/// exclusion on the wrapping policies instead.
		/// On this policy the filter also decides whether a breach opens the gate: an excluded
		/// <see cref="TimeoutPolicyException"/> (filter-unsatisfied) is not recorded as a breach and does not open the gate.
		/// </remarks>
		/// <typeparam name="TException">The type of exception to exclude.</typeparam>
		/// <param name="func">Optional predicate function to filter exceptions.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy ExcludeError<TException>(Func<TException, bool> func = null) where TException : Exception => this.ExcludeError<TimeoutPolicy, TException>(func);

		/// <summary>
		/// Excludes exceptions based on a LINQ expression predicate.
		/// </summary>
		/// <remarks>
		/// Error filters apply only to exceptions processed on the permitted path - the delegate's exceptions and
		/// the synthetic <see cref="TimeoutPolicyException"/> of a budget breach. Open-gate denials bypass error
		/// filters and are always failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/>; excluding an
		/// exception type on this policy is therefore a no-op for denials — to fail fast on an open gate, apply the
		/// exclusion on the wrapping policies instead.
		/// On this policy the filter also decides whether a breach opens the gate: an excluded
		/// <see cref="TimeoutPolicyException"/> (filter-unsatisfied) is not recorded as a breach and does not open the gate.
		/// </remarks>
		/// <param name="expression">The expression predicate to filter exceptions.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy ExcludeError(Expression<Func<Exception, bool>> expression) => this.ExcludeError<TimeoutPolicy>(expression);

		/// <summary>
		/// Specifies the type- and optionally <paramref name="predicate"/> predicate-based filter condition for the inner exception of a handling exception to be included in the handling by the <see cref="TimeoutPolicy"/>.
		/// </summary>
		/// <remarks>
		/// Inner error filters apply only to exceptions processed on the permitted path - the delegate's exceptions
		/// and the synthetic <see cref="TimeoutPolicyException"/> of a budget breach. Open-gate denials bypass inner
		/// error filters and are always failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/>; including
		/// an inner exception type on this policy is therefore a no-op for denials — to fail fast on an open gate,
		/// apply the filter on the wrapping policies instead.
		/// </remarks>
		/// <typeparam name="TInnerException">A type of an inner exception.</typeparam>
		/// <param name="predicate">A predicate that an inner exception should satisfy.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy IncludeInnerError<TInnerException>(Func<TInnerException, bool> predicate = null) where TInnerException : Exception => this.IncludeInnerError<TimeoutPolicy, TInnerException>(predicate);

		/// <summary>
		/// Specifies the type- and optionally <paramref name="predicate"/> predicate-based filter condition for the inner exception of a handling exception to be excluded from the handling by the <see cref="TimeoutPolicy"/>.
		/// </summary>
		/// <remarks>
		/// Inner error filters apply only to exceptions processed on the permitted path - the delegate's exceptions
		/// and the synthetic <see cref="TimeoutPolicyException"/> of a budget breach. Open-gate denials bypass inner
		/// error filters and are always failed with <see cref="PolicyResultFailedReason.ExecutionDenied"/>; excluding
		/// an inner exception type on this policy is therefore a no-op for denials — to fail fast on an open gate,
		/// apply the exclusion on the wrapping policies instead.
		/// </remarks>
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

		private void RecordOutcome(PolicyResult result)
		{
			if (result.IsCanceled)
			{
				return;
			}

			if (result.NoError)
			{
				return;
			}

			if (result.IsFailed && result.LastError is TimeoutPolicyException && !result.ErrorFilterUnsatisfied)
			{
				_gate.Open(_openDuration);
			}
		}

		private void ThrowIfProcessorIsNotDefault(out TimeoutPolicyProcessor proc)
		{
			ThrowHelper.ThrowIfNotImplemented(_processor, out proc);
		}
	}
}
