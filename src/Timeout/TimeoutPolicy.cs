using System;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using PoliNorError.Extensions.PolicyErrorFiltering;
using PoliNorError.Extensions.PolicyResultHandling;

namespace PoliNorError
{
	/// <summary>
	/// A policy that enforces a hard deadline on the handled delegate: when <see cref="Timeout"/> expires
	/// before the delegate completes, the returned result is failed with
	/// <see cref="PolicyResultFailedReason.Timeout"/> and records a <see cref="TimeoutRejectedException"/>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The timeout is reported, not thrown: <c>Handle</c>/<c>HandleAsync</c> always return a
	/// <see cref="PolicyResult"/> whose <see cref="PolicyResult.Errors"/>, <see cref="PolicyResult.LastError"/>
	/// and <see cref="PolicyResult.UnprocessedError"/> carry the <see cref="TimeoutRejectedException"/>;
	/// inspect the outcome with <see cref="TimeoutPolicyResultExtensions.IsTimeoutRejected"/> or in
	/// registered result handlers. A timeout result is <see cref="PolicyResult.IsFailed"/>,
	/// not <see cref="PolicyResult.IsCanceled"/>, leaves <see cref="PolicyResult{T}.Result"/> at its
	/// default value and never runs error processors.
	/// </para>
	/// <para>
	/// Error filters and error processors apply only to exceptions thrown by the <b>delegate</b>.
	/// The policy's own deadline bypasses them: the internal marker it races is hard-excluded
	/// before any user filter predicate is evaluated and is replaced before the result is exposed,
	/// exactly like the rejections of <see cref="RateLimitPolicy"/> and <see cref="CircuitBreakerPolicy"/>
	/// bypass them. A <see cref="TimeoutRejectedException"/> thrown by the delegate itself - or rethrown from a
	/// nested <see cref="TimeoutPolicy"/> whose own deadline fired - is an ordinary exception:
	/// it is filtered, processed and reported as <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>,
	/// never as <see cref="PolicyResultFailedReason.Timeout"/>.
	/// </para>
	/// <para>
	/// Cancellation: a caller-canceled token takes precedence over the deadline. A pre-canceled token
	/// skips the timeout machinery entirely and returns the processor's canceled-early result; a
	/// cancellation observed while the delegate runs is reported as a canceled result
	/// (<see cref="PolicyResult.PolicyCanceledError"/>), never as a timeout.
	/// </para>
	/// <para>
	/// Composition: a timeout result does <b>not</b> stop a sequential chain
	/// (<see cref="PolicyCollection"/>, <c>PolicyDelegateCollection</c>) - the next element runs,
	/// unlike a gate rejection (<see cref="PolicyResultFailedReason.ExecutionDenied"/>). When this
	/// policy is used as an inner wrapped policy, the wrapper rethrows the recorded
	/// <see cref="TimeoutRejectedException"/> to the outer policy as an ordinary exception. When it
	/// wraps another policy, the deadline token flows into the wrapped policy so it observes the
	/// deadline as well.
	/// </para>
	/// <para>
	/// Threading: the deadline starts when handling starts (when the per-call timeout state is
	/// created), so it includes the delegate's synchronous prefix. The asynchronous overloads run the
	/// delegate on the caller's context and race it against the deadline timer, abandoning it on
	/// expiry (its eventual outcome is observed, never surfaced as an unobserved task exception).
	/// Synchronously blocking code cannot be preempted without offloading: if the delegate blocks
	/// past the deadline, the call returns once that code yields or returns and then reports a
	/// timeout instead of accepting the result. The linked token passed to the delegate is valid
	/// only while the delegate is running; fire-and-forget child work registering on it after the
	/// delegate returns is not supported. Abandoned work that never completes retains its
	/// token/state until completion.
	/// </para>
	/// <para>
	/// The <b>sync</b> overloads enforce the deadline by offloading the delegate to the thread pool
	/// (<c>Task.Run</c> + <c>Wait(remaining)</c>): the delegate moves to the thread pool and changes
	/// synchronization-context/thread-affinity semantics, it may keep running with its side effects
	/// after <c>Handle</c> returns, and its late exceptions are swallowed (never surfacing as
	/// unobserved task exceptions).
	/// </para>
	/// </remarks>
	public sealed partial class TimeoutPolicy : Policy, IPolicyBase, IWithErrorFilter<TimeoutPolicy>, IWithInnerErrorFilter<TimeoutPolicy>
	{
		private readonly SimplePolicyProcessor _simpleProcessor;

		/// <summary>
		/// Initializes a new instance of the <see cref="TimeoutPolicy"/> class.
		/// </summary>
		/// <param name="timeout">The deadline for the handled delegate.</param>
		/// <exception cref="ArgumentOutOfRangeException">
		/// <paramref name="timeout"/> is less than or equal to <see cref="TimeSpan.Zero"/>
		/// (this also rejects <see cref="System.Threading.Timeout.InfiniteTimeSpan"/>), or its total number of
		/// milliseconds is greater than <see cref="int.MaxValue"/>.
		/// </exception>
		public TimeoutPolicy(TimeSpan timeout) : this(timeout, (IBulkErrorProcessor)null)
		{
		}

		/// <summary>
		/// Initializes a new instance of the <see cref="TimeoutPolicy"/> class with a custom error processor.
		/// </summary>
		/// <param name="timeout">The deadline for the handled delegate.</param>
		/// <param name="processor"><see cref="IBulkErrorProcessor"/> applied to exceptions thrown by the delegate.</param>
		/// <exception cref="ArgumentOutOfRangeException">
		/// <paramref name="timeout"/> is less than or equal to <see cref="TimeSpan.Zero"/>
		/// (this also rejects <see cref="System.Threading.Timeout.InfiniteTimeSpan"/>), or its total number of
		/// milliseconds is greater than <see cref="int.MaxValue"/>.
		/// </exception>
		public TimeoutPolicy(TimeSpan timeout, IBulkErrorProcessor processor) : this(timeout, CreateProcessor(processor))
		{
		}

		private TimeoutPolicy(TimeSpan timeout, SimplePolicyProcessor processor) : base(processor)
		{
			ValidateTimeout(timeout);
			Timeout = timeout;
			_simpleProcessor = processor;
		}

		/// <summary>
		/// Gets the deadline enforced on the handled delegate.
		/// </summary>
		public TimeSpan Timeout { get; }

		private static SimplePolicyProcessor CreateProcessor(IBulkErrorProcessor processor)
		{
			var simpleProcessor = SimplePolicyProcessor.CreateFailingOnError(processor);
			// The internal marker created by this policy's own deadline race is hard-excluded
			// before any user filter predicate runs, so it is recorded but never processed;
			// finalization replaces it with the public TimeoutRejectedException.
			simpleProcessor.ErrorFilter.AddHardExcludedErrorFilter<TimeoutRejectedExceptionInner>();
			return simpleProcessor;
		}

		private static void ValidateTimeout(TimeSpan timeout)
		{
			if (timeout <= TimeSpan.Zero)
			{
				throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "The timeout must be greater than zero.");
			}
			if (timeout.TotalMilliseconds > int.MaxValue)
			{
				throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "The timeout must not exceed Int32.MaxValue milliseconds.");
			}
		}

		/// <summary>
		/// Handles the <paramref name="action"/> synchronously, abandoning it when <see cref="Timeout"/> expires.
		/// </summary>
		/// <param name="action">The action to execute under the deadline.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests; it takes precedence over the deadline.</param>
		/// <returns><see cref="PolicyResult"/>; a timeout is failed with <see cref="PolicyResultFailedReason.Timeout"/>; a filter-matched delegate exception is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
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

			var state = new TimeoutState(token, Timeout);
			PolicyResult result;
			try
			{
				var (Act, Wrapper) = WrapDelegateIfNeed(action, state.LinkedToken, synchronizeResults: true);
				result = _simpleProcessor.Execute(() => RunSync(Act, state), token)
							  .SetWrappedPolicyResults(Wrapper, PolicyName);

				FinalizeTimeoutResult(result, state);
			}
			finally
			{
				if (!state.Abandoned)
				{
					state.Dispose();
				}
			}
			return HandlePolicyResult(result, token);
		}

		/// <summary>
		/// Handles the <paramref name="func"/> synchronously, abandoning it when <see cref="Timeout"/> expires.
		/// </summary>
		/// <typeparam name="T">The type of the return value of <paramref name="func"/>.</typeparam>
		/// <param name="func">The function to execute under the deadline.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests; it takes precedence over the deadline.</param>
		/// <returns><see cref="PolicyResult{T}"/>; a timeout is failed with <see cref="PolicyResultFailedReason.Timeout"/> and leaves <see cref="PolicyResult{T}.Result"/> at its default value; a filter-matched delegate exception is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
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

			var state = new TimeoutState(token, Timeout);
			PolicyResult<T> result;
			try
			{
				var (Fn, Wrapper) = WrapDelegateIfNeed(func, state.LinkedToken, synchronizeResults: true);
				result = _simpleProcessor.Execute(() => RunSync(Fn, state), token)
							  .SetWrappedPolicyResults(Wrapper, PolicyName);

				FinalizeTimeoutResult(result, state);
			}
			finally
			{
				if (!state.Abandoned)
				{
					state.Dispose();
				}
			}
			return HandlePolicyResult(result, token);
		}

		/// <summary>
		/// Handles the <paramref name="action"/> delegate with the <paramref name="param"/> argument synchronously, abandoning it when <see cref="Timeout"/> expires.
		/// </summary>
		/// <remarks>
		/// The <paramref name="param"/> value flows to typed error processors (<c>OnError</c> /
		/// <c>ConfigureErrorProcessors</c>) as <see cref="ProcessingErrorInfo{TParam}.Param"/> on the delegate path.
		/// A timeout bypasses error processors and leaves <see cref="PolicyResult{T}.Result"/> at its default value.
		/// </remarks>
		/// <typeparam name="TParam">The type of the parameter of <paramref name="action"/>.</typeparam>
		/// <param name="action">The action to execute under the deadline.</param>
		/// <param name="param">The parameter to pass to <paramref name="action"/>.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests; it takes precedence over the deadline.</param>
		/// <returns><see cref="PolicyResult"/>; a timeout is failed with <see cref="PolicyResultFailedReason.Timeout"/>; a filter-matched delegate exception is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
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

			var state = new TimeoutState(token, Timeout);
			PolicyResult result;
			try
			{
				result = _simpleProcessor.Execute<TParam>(p => RunSync(() => action(p), state), param, token)
							  .SetPolicyName(PolicyName);

				FinalizeTimeoutResult(result, state);
			}
			finally
			{
				if (!state.Abandoned)
				{
					state.Dispose();
				}
			}
			return HandlePolicyResult(result, token);
		}

		/// <summary>
		/// Handles the <paramref name="func"/> delegate with the <paramref name="param"/> argument synchronously, abandoning it when <see cref="Timeout"/> expires.
		/// </summary>
		/// <remarks>
		/// The <paramref name="param"/> value flows to typed error processors (<c>OnError</c> /
		/// <c>ConfigureErrorProcessors</c>) as <see cref="ProcessingErrorInfo{TParam}.Param"/> on the delegate path.
		/// A timeout bypasses error processors and leaves <see cref="PolicyResult{T}.Result"/> at its default value.
		/// </remarks>
		/// <typeparam name="TParam">The type of the parameter of <paramref name="func"/>.</typeparam>
		/// <typeparam name="T">The type of the return value of <paramref name="func"/>.</typeparam>
		/// <param name="func">The function to execute under the deadline.</param>
		/// <param name="param">The parameter to pass to <paramref name="func"/>.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests; it takes precedence over the deadline.</param>
		/// <returns><see cref="PolicyResult{T}"/>; a timeout is failed with <see cref="PolicyResultFailedReason.Timeout"/> and leaves <see cref="PolicyResult{T}.Result"/> at its default value; a filter-matched delegate exception is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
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

			var state = new TimeoutState(token, Timeout);
			PolicyResult<T> result;
			try
			{
				result = _simpleProcessor.Execute<TParam, T>(p => RunSync(() => func(p), state), param, token)
							  .SetPolicyName(PolicyName);

				FinalizeTimeoutResult(result, state);
			}
			finally
			{
				if (!state.Abandoned)
				{
					state.Dispose();
				}
			}
			return HandlePolicyResult(result, token);
		}

		/// <summary>
		/// Handles the asynchronous <paramref name="func"/> delegate, abandoning it when <see cref="Timeout"/> expires.
		/// </summary>
		/// <param name="func">The asynchronous action to execute under the deadline.</param>
		/// <param name="configureAwait">Whether to configure await for the async operation.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests; it takes precedence over the deadline.</param>
		/// <returns>A task that yields a <see cref="PolicyResult"/>; a timeout is failed with <see cref="PolicyResultFailedReason.Timeout"/>; a filter-matched delegate exception is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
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

			var state = new TimeoutState(token, Timeout);
			PolicyResult result;
			try
			{
				var (Fn, Wrapper) = WrapDelegateIfNeed(func, state.LinkedToken, configureAwait, synchronizeResults: true);
				result = (await _simpleProcessor.ExecuteAsync(ct => RunAsync(Fn, state, configureAwait), configureAwait, token).ConfigureAwait(configureAwait))
								.SetWrappedPolicyResults(Wrapper, PolicyName);

				FinalizeTimeoutResult(result, state);
			}
			finally
			{
				if (!state.Abandoned)
				{
					state.Dispose();
				}
			}
			return await HandlePolicyResultAsync(result, configureAwait, token).ConfigureAwait(configureAwait);
		}

		/// <summary>
		/// Handles the asynchronous <paramref name="func"/> delegate, abandoning it when <see cref="Timeout"/> expires.
		/// </summary>
		/// <typeparam name="T">The type of the return value of <paramref name="func"/>.</typeparam>
		/// <param name="func">The asynchronous function to execute under the deadline.</param>
		/// <param name="configureAwait">Whether to configure await for the async operation.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests; it takes precedence over the deadline.</param>
		/// <returns>A task that yields a <see cref="PolicyResult{T}"/>; a timeout is failed with <see cref="PolicyResultFailedReason.Timeout"/> and leaves <see cref="PolicyResult{T}.Result"/> at its default value; a filter-matched delegate exception is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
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

			var state = new TimeoutState(token, Timeout);
			PolicyResult<T> result;
			try
			{
				var (Fn, Wrapper) = WrapDelegateIfNeed(func, state.LinkedToken, configureAwait, synchronizeResults: true);
				result = (await _simpleProcessor.ExecuteAsync(ct => RunAsync(Fn, state, configureAwait), configureAwait, token).ConfigureAwait(configureAwait))
								.SetWrappedPolicyResults(Wrapper, PolicyName);

				FinalizeTimeoutResult(result, state);
			}
			finally
			{
				if (!state.Abandoned)
				{
					state.Dispose();
				}
			}
			return await HandlePolicyResultAsync(result, configureAwait, token).ConfigureAwait(configureAwait);
		}

		/// <summary>
		/// Handles the asynchronous <paramref name="func"/> delegate with the <paramref name="param"/> argument, abandoning it when <see cref="Timeout"/> expires.
		/// </summary>
		/// <remarks>
		/// The <paramref name="param"/> value flows to typed error processors (<c>OnError</c> /
		/// <c>ConfigureErrorProcessors</c>) as <see cref="ProcessingErrorInfo{TParam}.Param"/> on the delegate path.
		/// A timeout bypasses error processors and leaves <see cref="PolicyResult{T}.Result"/> at its default value.
		/// </remarks>
		/// <typeparam name="TParam">The type of the parameter of <paramref name="func"/>.</typeparam>
		/// <param name="func">The asynchronous action to execute under the deadline.</param>
		/// <param name="param">The parameter to pass to <paramref name="func"/>.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests; it takes precedence over the deadline.</param>
		/// <returns>A task that yields a <see cref="PolicyResult"/>; a timeout is failed with <see cref="PolicyResultFailedReason.Timeout"/>; a filter-matched delegate exception is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
		public Task<PolicyResult> HandleAsync<TParam>(Func<TParam, CancellationToken, Task> func, TParam param, CancellationToken token)
		{
			return HandleAsync(func, param, false, token);
		}

		/// <summary>
		/// Handles the asynchronous <paramref name="func"/> delegate with the <paramref name="param"/> argument, abandoning it when <see cref="Timeout"/> expires.
		/// </summary>
		/// <remarks>
		/// The <paramref name="param"/> value flows to typed error processors (<c>OnError</c> /
		/// <c>ConfigureErrorProcessors</c>) as <see cref="ProcessingErrorInfo{TParam}.Param"/> on the delegate path.
		/// A timeout bypasses error processors and leaves <see cref="PolicyResult{T}.Result"/> at its default value.
		/// </remarks>
		/// <typeparam name="TParam">The type of the parameter of <paramref name="func"/>.</typeparam>
		/// <param name="func">The asynchronous action to execute under the deadline.</param>
		/// <param name="param">The parameter to pass to <paramref name="func"/>.</param>
		/// <param name="configureAwait">Whether to configure await for the async operation.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests; it takes precedence over the deadline.</param>
		/// <returns>A task that yields a <see cref="PolicyResult"/>; a timeout is failed with <see cref="PolicyResultFailedReason.Timeout"/>; a filter-matched delegate exception is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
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

			var state = new TimeoutState(token, Timeout);
			PolicyResult result;
			try
			{
				result = (await _simpleProcessor.ExecuteAsync<TParam>((p, _) => RunAsync(ct => func(p, ct), state, configureAwait), param, configureAwait, token).ConfigureAwait(configureAwait))
								.SetPolicyName(PolicyName);

				FinalizeTimeoutResult(result, state);
			}
			finally
			{
				if (!state.Abandoned)
				{
					state.Dispose();
				}
			}
			return await HandlePolicyResultAsync(result, configureAwait, token).ConfigureAwait(configureAwait);
		}

		/// <summary>
		/// Handles the asynchronous <paramref name="func"/> delegate with the <paramref name="param"/> argument, abandoning it when <see cref="Timeout"/> expires.
		/// </summary>
		/// <remarks>
		/// The <paramref name="param"/> value flows to typed error processors (<c>OnError</c> /
		/// <c>ConfigureErrorProcessors</c>) as <see cref="ProcessingErrorInfo{TParam}.Param"/> on the delegate path.
		/// A timeout bypasses error processors and leaves <see cref="PolicyResult{T}.Result"/> at its default value.
		/// </remarks>
		/// <typeparam name="TParam">The type of the parameter of <paramref name="func"/>.</typeparam>
		/// <typeparam name="T">The type of the return value of <paramref name="func"/>.</typeparam>
		/// <param name="func">The asynchronous function to execute under the deadline.</param>
		/// <param name="param">The parameter to pass to <paramref name="func"/>.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests; it takes precedence over the deadline.</param>
		/// <returns>A task that yields a <see cref="PolicyResult{T}"/>; a timeout is failed with <see cref="PolicyResultFailedReason.Timeout"/> and leaves <see cref="PolicyResult{T}.Result"/> at its default value; a filter-matched delegate exception is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
		public Task<PolicyResult<T>> HandleAsync<TParam, T>(Func<TParam, CancellationToken, Task<T>> func, TParam param, CancellationToken token)
		{
			return HandleAsync(func, param, false, token);
		}

		/// <summary>
		/// Handles the asynchronous <paramref name="func"/> delegate with the <paramref name="param"/> argument, abandoning it when <see cref="Timeout"/> expires.
		/// </summary>
		/// <remarks>
		/// The <paramref name="param"/> value flows to typed error processors (<c>OnError</c> /
		/// <c>ConfigureErrorProcessors</c>) as <see cref="ProcessingErrorInfo{TParam}.Param"/> on the delegate path.
		/// A timeout bypasses error processors and leaves <see cref="PolicyResult{T}.Result"/> at its default value.
		/// </remarks>
		/// <typeparam name="TParam">The type of the parameter of <paramref name="func"/>.</typeparam>
		/// <typeparam name="T">The type of the return value of <paramref name="func"/>.</typeparam>
		/// <param name="func">The asynchronous function to execute under the deadline.</param>
		/// <param name="param">The parameter to pass to <paramref name="func"/>.</param>
		/// <param name="configureAwait">Whether to configure await for the async operation.</param>
		/// <param name="token">The cancellation token to monitor for cancellation requests; it takes precedence over the deadline.</param>
		/// <returns>A task that yields a <see cref="PolicyResult{T}"/>; a timeout is failed with <see cref="PolicyResultFailedReason.Timeout"/> and leaves <see cref="PolicyResult{T}.Result"/> at its default value; a filter-matched delegate exception is handled and failed with <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.</returns>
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

			var state = new TimeoutState(token, Timeout);
			PolicyResult<T> result;
			try
			{
				result = (await _simpleProcessor.ExecuteAsync<TParam, T>((p, _) => RunAsync(ct => func(p, ct), state, configureAwait), param, configureAwait, token).ConfigureAwait(configureAwait))
								.SetPolicyName(PolicyName);

				FinalizeTimeoutResult(result, state);
			}
			finally
			{
				if (!state.Abandoned)
				{
					state.Dispose();
				}
			}
			return await HandlePolicyResultAsync(result, configureAwait, token).ConfigureAwait(configureAwait);
		}

		// Runs strictly after Execute* and strictly before HandlePolicyResult*, so result handlers
		// observe the finalized state. A timeout is detected from either the state flag or a
		// recorded marker, and finalization is deterministic and never throws.
		private void FinalizeTimeoutResult(PolicyResult result, TimeoutState state)
		{
			TimeoutRejectedExceptionInner recordedMarker = null;
			foreach (var error in result.Errors)
			{
				if (error is TimeoutRejectedExceptionInner marker)
				{
					recordedMarker = marker;
					break;
				}
			}

			if (!state.TimedOut && recordedMarker is null)
			{
				return;
			}

			var timeoutException = new TimeoutRejectedException(state.Timeout);
			result.SetTimeoutFailed(timeoutException, recordedMarker);
		}

		/// <summary>
		/// Includes a specific exception type with an optional predicate for filtering.
		/// </summary>
		/// <remarks>
		/// Error filters apply only to exceptions thrown by the delegate; the policy's own timeout bypasses them.
		/// </remarks>
		/// <typeparam name="TException">The type of exception to include.</typeparam>
		/// <param name="func">Optional predicate function to filter exceptions.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy IncludeError<TException>(Func<TException, bool> func = null) where TException : Exception => this.IncludeError<TimeoutPolicy, TException>(func);

		/// <summary>
		/// Includes exceptions based on a LINQ expression predicate.
		/// </summary>
		/// <remarks>
		/// Error filters apply only to exceptions thrown by the delegate; the policy's own timeout bypasses them.
		/// </remarks>
		/// <param name="expression">The expression predicate to filter exceptions.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy IncludeError(Expression<Func<Exception, bool>> expression) => this.IncludeError<TimeoutPolicy>(expression);

		/// <summary>
		/// Excludes a specific exception type with an optional predicate for filtering.
		/// </summary>
		/// <remarks>
		/// Error filters apply only to exceptions thrown by the delegate; the policy's own timeout bypasses them.
		/// </remarks>
		/// <typeparam name="TException">The type of exception to exclude.</typeparam>
		/// <param name="func">Optional predicate function to filter exceptions.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy ExcludeError<TException>(Func<TException, bool> func = null) where TException : Exception => this.ExcludeError<TimeoutPolicy, TException>(func);

		/// <summary>
		/// Excludes exceptions based on a LINQ expression predicate.
		/// </summary>
		/// <remarks>
		/// Error filters apply only to exceptions thrown by the delegate; the policy's own timeout bypasses them.
		/// </remarks>
		/// <param name="expression">The expression predicate to filter exceptions.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy ExcludeError(Expression<Func<Exception, bool>> expression) => this.ExcludeError<TimeoutPolicy>(expression);

		/// <summary>
		/// Includes a set of two specific exception types.
		/// </summary>
		/// <typeparam name="TException1">The first type of exception to include.</typeparam>
		/// <typeparam name="TException2">The second type of exception to include.</typeparam>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy IncludeErrorSet<TException1, TException2>() where TException1 : Exception where TException2 : Exception => this.IncludeErrorSet<TimeoutPolicy, TException1, TException2>();

		/// <summary>
		/// Includes exceptions based on an error set.
		/// </summary>
		/// <param name="errorSet">The error set containing exceptions to include.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy IncludeErrorSet(IErrorSet errorSet) => this.IncludeErrorSet<TimeoutPolicy>(errorSet);

		/// <summary>
		/// Excludes a set of two specific exception types.
		/// </summary>
		/// <typeparam name="TException1">The first type of exception to exclude.</typeparam>
		/// <typeparam name="TException2">The second type of exception to exclude.</typeparam>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy ExcludeErrorSet<TException1, TException2>() where TException1 : Exception where TException2 : Exception => this.ExcludeErrorSet<TimeoutPolicy, TException1, TException2>();

		/// <summary>
		/// Excludes exceptions based on an error set.
		/// </summary>
		/// <param name="errorSet">The error set containing exceptions to exclude.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy ExcludeErrorSet(IErrorSet errorSet) => this.ExcludeErrorSet<TimeoutPolicy>(errorSet);

		/// <summary>
		/// Specifies the type- and optionally <paramref name="predicate"/> predicate-based filter condition for the inner exception of a handling exception to be included in the handling by the <see cref="TimeoutPolicy"/>.
		/// </summary>
		/// <remarks>
		/// Inner error filters apply only to exceptions thrown by the delegate; the policy's own timeout bypasses them.
		/// </remarks>
		/// <typeparam name="TInnerException">A type of an inner exception.</typeparam>
		/// <param name="predicate">A predicate that an inner exception should satisfy.</param>
		/// <returns>The current TimeoutPolicy instance for method chaining.</returns>
		public TimeoutPolicy IncludeInnerError<TInnerException>(Func<TInnerException, bool> predicate = null) where TInnerException : Exception => this.IncludeInnerError<TimeoutPolicy, TInnerException>(predicate);

		/// <summary>
		/// Specifies the type- and optionally <paramref name="predicate"/> predicate-based filter condition for the inner exception of a handling exception to be excluded from the handling by the <see cref="TimeoutPolicy"/>.
		/// </summary>
		/// <remarks>
		/// Inner error filters apply only to exceptions thrown by the delegate; the policy's own timeout bypasses them.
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
	}
}
