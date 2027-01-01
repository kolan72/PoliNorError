using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	/// <summary>
	/// Extension methods for pipeline function composition.
	/// </summary>
	internal static class PipelineFuncExtensions
	{
		/// <summary>
		/// Binds two pipeline functions together, creating a composed function.
		/// </summary>
		/// <typeparam name="T">The input type.</typeparam>
		/// <typeparam name="M">The intermediate type.</typeparam>
		/// <typeparam name="U">The output type.</typeparam>
		/// <param name="func">The first function in the composition.</param>
		/// <param name="funcNext">The second function in the composition.</param>
		/// <returns>A composed function that executes both functions in sequence.</returns>
		internal static Func<T, CancellationToken, PipelineResult<U>> Bind<T, M, U>(this Func<T, CancellationToken, PipelineResult<M>> func, Func<M, CancellationToken, PipelineResult<U>> funcNext)
		{
			return (t, ct) =>
			{
				var result = func(t, ct);
				if (result.IsFailed)
				{
					return PipelineResult<U>.Failure(result.FailedPolicyResult);
				}

				var resultNext = funcNext(result.SucceededPolicyResult.Result, ct);

				if (resultNext.IsFailed)
				{
					return PipelineResult<U>.Failure(resultNext.FailedPolicyResult);
				}
				return PipelineResult<U>.Success(resultNext.SucceededPolicyResult);
			};
		}

		/// <summary>
		/// Wraps a synchronous function with a resilience policy, producing a pipeline-compatible delegate.
		/// </summary>
		/// <typeparam name="TIn">The input type accepted by the function.</typeparam>
		/// <typeparam name="TOut">The output type returned by the function.</typeparam>
		/// <param name="func">The synchronous function to be executed under the policy.</param>
		/// <param name="policy">The resilience policy (<see cref="RetryPolicy"/>, <see cref="FallbackPolicy"/>, <see cref="SimplePolicy"/>, <see cref="RateLimitPolicy"/>, <see cref="CircuitBreakerPolicy"/>, or <see cref="TimeoutPolicy"/>) that governs execution of <paramref name="func"/>.</param>
		/// <returns>
		/// A <c>Func&lt;TIn, CancellationToken, PipelineResult&lt;TOut&gt;&gt;</c> that executes <paramref name="func"/>
		/// through <paramref name="policy"/> and returns a <see cref="PipelineResult{TOut}"/> representing
		/// success, failure, or cancellation of the operation.
		/// </returns>
		/// <remarks>
		/// A step is treated as failed when the policy result is failed (<see cref="PolicyResult.IsFailed"/>,
		/// including a failure set by a policy result handler), is canceled, or, for a
		/// <see cref="SimplePolicy"/>, records an error even though the policy handled it
		/// (<see cref="PolicyResult.NoError"/> is <see langword="false"/>).
		/// </remarks>
		internal static Func<TIn, CancellationToken, PipelineResult<TOut>> ToPipelineFunc<TIn, TOut>(this Func<TIn, TOut> func, IPolicyBase policy)
		{
			Func<TIn, CancellationToken, PolicyResult<TOut>> handler;
			bool isSimplePolicy;
			switch (policy)
			{
				case RetryPolicy rp:
					handler = (t, ct) => rp.Handle(func, t, ct);
					isSimplePolicy = false;
					break;
				case FallbackPolicy fp:
					handler = (t, ct) => fp.Handle(func, t, ct);
					isSimplePolicy = false;
					break;
				case SimplePolicy sp:
					handler = (t, ct) => sp.Handle(func, t, ct);
					isSimplePolicy = true;
					break;
				case RateLimitPolicy rlp:
					handler = (t, ct) => rlp.Handle(func, t, ct);
					isSimplePolicy = false;
					break;
				case CircuitBreakerPolicy cbp:
					handler = (t, ct) => cbp.Handle(func, t, ct);
					isSimplePolicy = false;
					break;
				case TimeoutPolicy tp:
					handler = (t, ct) => tp.Handle(func, t, ct);
					isSimplePolicy = false;
					break;
				default:
					var notSupportedError = new NotSupportedException(
						$"Pipelines support only {nameof(RetryPolicy)}, {nameof(FallbackPolicy)}, {nameof(SimplePolicy)}, {nameof(RateLimitPolicy)}, {nameof(CircuitBreakerPolicy)} and {nameof(TimeoutPolicy)}. Got: {policy?.GetType().Name ?? "null"}.");
					return (_, __) => PipelineResult<TOut>.Failure(new PolicyResult().SetFailedWithError(notSupportedError, PolicyResultFailedReason.UnsupportedPolicy));
			}

			return (t, ct) =>
			{
				var res = handler(t, ct);
				return ToPipelineResult(res, isSimplePolicy);
			};
		}

		/// <summary>
		/// Binds two asynchronous pipeline functions together, creating a composed function.
		/// </summary>
		/// <typeparam name="T">The input type.</typeparam>
		/// <typeparam name="M">The intermediate type.</typeparam>
		/// <typeparam name="U">The output type.</typeparam>
		/// <param name="func">The first asynchronous function in the composition.</param>
		/// <param name="funcNext">The second asynchronous function in the composition.</param>
		/// <returns>A composed asynchronous function that executes both functions in sequence.</returns>
		internal static Func<T, CancellationToken, Task<PipelineResult<U>>> BindAsync<T, M, U>(this Func<T, CancellationToken, Task<PipelineResult<M>>> func, Func<M, CancellationToken, Task<PipelineResult<U>>> funcNext)
		{
			return async (t, ct) =>
			{
				var result = await func(t, ct).ConfigureAwait(false);
				if (result.IsFailed)
				{
					return PipelineResult<U>.Failure(result.FailedPolicyResult);
				}

				var resultNext = await funcNext(result.SucceededPolicyResult.Result, ct).ConfigureAwait(false);

				if (resultNext.IsFailed)
				{
					return PipelineResult<U>.Failure(resultNext.FailedPolicyResult);
				}
				return PipelineResult<U>.Success(resultNext.SucceededPolicyResult);
			};
		}

		/// <summary>
		/// Wraps an asynchronous function with a resilience policy, producing a pipeline-compatible delegate.
		/// </summary>
		/// <typeparam name="TIn">The input type accepted by the function.</typeparam>
		/// <typeparam name="TOut">The output type returned by the function.</typeparam>
		/// <param name="func">The asynchronous function to be executed under the policy.</param>
		/// <param name="policy">The resilience policy (<see cref="RetryPolicy"/>, <see cref="FallbackPolicy"/>, <see cref="SimplePolicy"/>, <see cref="RateLimitPolicy"/>, <see cref="CircuitBreakerPolicy"/>, or <see cref="TimeoutPolicy"/>) that governs execution of <paramref name="func"/>.</param>
		/// <returns>
		/// A <c>Func&lt;TIn, CancellationToken, Task&lt;PipelineResult&lt;TOut&gt;&gt;&gt;</c> that asynchronously executes <paramref name="func"/>
		/// through <paramref name="policy"/> and returns a <see cref="PipelineResult{TOut}"/> representing
		/// success, failure, or cancellation of the operation.
		/// </returns>
		/// <remarks>
		/// A step is treated as failed when the policy result is failed (<see cref="PolicyResult.IsFailed"/>,
		/// including a failure set by a policy result handler), is canceled, or, for a
		/// <see cref="SimplePolicy"/>, records an error even though the policy handled it
		/// (<see cref="PolicyResult.NoError"/> is <see langword="false"/>).
		/// </remarks>
		internal static Func<TIn, CancellationToken, Task<PipelineResult<TOut>>> ToPipelineFuncAsync<TIn, TOut>(this Func<TIn, CancellationToken, Task<TOut>> func, IPolicyBase policy)
		{
			Func<TIn, CancellationToken, Task<PolicyResult<TOut>>> handler;
			bool isSimplePolicy;
			switch (policy)
			{
				case RetryPolicy rp:
					handler = (t, ct) => rp.HandleAsync(func, t, configureAwait: false, ct);
					isSimplePolicy = false;
					break;
				case FallbackPolicy fp:
					handler = (t, ct) => fp.HandleAsync(func, t, configureAwait: false, ct);
					isSimplePolicy = false;
					break;
				case SimplePolicy sp:
					handler = (t, ct) => sp.HandleAsync(func, t, configureAwait: false, ct);
					isSimplePolicy = true;
					break;
				case RateLimitPolicy rlp:
					handler = (t, ct) => rlp.HandleAsync(func, t, configureAwait: false, ct);
					isSimplePolicy = false;
					break;
				case CircuitBreakerPolicy cbp:
					handler = (t, ct) => cbp.HandleAsync(func, t, configureAwait: false, ct);
					isSimplePolicy = false;
					break;
				case TimeoutPolicy tp:
					handler = (t, ct) => tp.HandleAsync(func, t, configureAwait: false, ct);
					isSimplePolicy = false;
					break;
				default:
					var notSupportedError = new NotSupportedException(
						$"Async pipelines support only {nameof(RetryPolicy)}, {nameof(FallbackPolicy)}, {nameof(SimplePolicy)}, {nameof(RateLimitPolicy)}, {nameof(CircuitBreakerPolicy)} and {nameof(TimeoutPolicy)}. Got: {policy?.GetType().Name ?? "null"}.");
					return (_, __) => Task.FromResult(PipelineResult<TOut>.Failure(new PolicyResult().SetFailedWithError(notSupportedError, PolicyResultFailedReason.UnsupportedPolicy)));
			}

			return async (t, ct) =>
			{
				var res = await handler(t, ct).ConfigureAwait(false);
				return ToPipelineResult(res, isSimplePolicy);
			};
		}

		private static PipelineResult<TOut> ToPipelineResult<TOut>(PolicyResult<TOut> res, bool isSimplePolicy)
		{
			if (res.IsFailed || res.IsCanceled || (isSimplePolicy && !res.NoError))
			{
				return PipelineResult<TOut>.Failure(res);
			}
			return PipelineResult<TOut>.Success(res);
		}
	}
}
