using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	/// <summary>
	/// Static factory class for creating asynchronous pipeline function builders.
	/// </summary>
	public static class AsyncPipelineFuncBuilder
	{
		/// <summary>
		/// Starts a new asynchronous pipeline with the specified function using the default SimplePolicy.
		/// </summary>
		/// <typeparam name="TIn">The input type for the pipeline.</typeparam>
		/// <typeparam name="TOut">The output type for the first step.</typeparam>
		/// <param name="func">The initial asynchronous function for the pipeline.</param>
		/// <param name="policyName">An optional name for the policy. If null, the policy uses its type name.</param>
		/// <returns>A pipeline builder for constructing the pipeline.</returns>
		public static AsyncPipelineFuncBuilder<TIn, TIn, TOut> StartWith<TIn, TOut>(Func<TIn, CancellationToken, Task<TOut>> func, string policyName = null)
		{
			var policy = policyName is null ? new SimplePolicy() : new SimplePolicy().WithPolicyName(policyName);
			return new AsyncPipelineFuncBuilder<TIn, TIn, TOut>(func.ToPipelineFuncAsync(policy), policy);
		}

		/// <summary>
		/// Starts a new asynchronous pipeline with the specified function using a specified policy.
		/// </summary>
		/// <typeparam name="TIn">The input type for the pipeline.</typeparam>
		/// <typeparam name="TOut">The output type for the first step.</typeparam>
		/// <param name="func">The initial asynchronous function for the pipeline.</param>
		/// <param name="policy">The policy to use for error handling. If null, a SimplePolicy will be created.</param>
		/// <returns>A pipeline builder for constructing the pipeline.</returns>
		public static AsyncPipelineFuncBuilder<TIn, TIn, TOut> StartWith<TIn, TOut>(Func<TIn, CancellationToken, Task<TOut>> func, IPolicyBase policy)
		{
			var actualPolicy = policy ?? new SimplePolicy();
			return new AsyncPipelineFuncBuilder<TIn, TIn, TOut>(func.ToPipelineFuncAsync(actualPolicy), actualPolicy);
		}

		/// <summary>
		/// Starts a new asynchronous pipeline with the specified function using a retry policy.
		/// </summary>
		/// <typeparam name="TIn">The input type for the pipeline.</typeparam>
		/// <typeparam name="TOut">The output type for the first step.</typeparam>
		/// <param name="func">The initial asynchronous function for the pipeline.</param>
		/// <param name="retryCount">The number of retry attempts.</param>
		/// <param name="retryDelay">Optional retry delay configuration.</param>
		/// <param name="policyName">An optional name for the policy. If null, the policy uses its type name.</param>
		/// <returns>A pipeline builder for constructing the pipeline.</returns>
		public static AsyncPipelineFuncBuilder<TIn, TIn, TOut> StartWithRetry<TIn, TOut>(
			Func<TIn, CancellationToken, Task<TOut>> func,
			int retryCount,
			RetryDelay retryDelay = null,
			string policyName = null)
		{
			var retryPolicy = new RetryPolicy(retryCount, retryDelay: retryDelay);
			return StartWith(func, policyName is null ? retryPolicy : retryPolicy.WithPolicyName(policyName));
		}

		/// <summary>
		/// Starts a new asynchronous pipeline with the specified function using an infinite retry policy.
		/// </summary>
		/// <typeparam name="TIn">The input type for the pipeline.</typeparam>
		/// <typeparam name="TOut">The output type for the first step.</typeparam>
		/// <param name="func">The initial asynchronous function for the pipeline.</param>
		/// <param name="retryDelay">Optional retry delay configuration.</param>
		/// <param name="policyName">An optional name for the policy. If null, the policy uses its type name.</param>
		/// <returns>A pipeline builder for constructing the pipeline.</returns>
		public static AsyncPipelineFuncBuilder<TIn, TIn, TOut> StartWithInfiniteRetry<TIn, TOut>(
			Func<TIn, CancellationToken, Task<TOut>> func,
			RetryDelay retryDelay = null,
			string policyName = null)
		{
			var retryPolicy = RetryPolicy.InfiniteRetries(retryDelay: retryDelay);
			return StartWith(func, policyName is null ? retryPolicy : retryPolicy.WithPolicyName(policyName));
		}

		/// <summary>
		/// Starts a new asynchronous pipeline with the specified function using a fallback policy.
		/// </summary>
		/// <typeparam name="TIn">The input type for the pipeline.</typeparam>
		/// <typeparam name="TOut">The output type for the first step.</typeparam>
		/// <param name="func">The initial asynchronous function for the pipeline.</param>
		/// <param name="fallbackFunc">The asynchronous fallback function to execute if the main function fails.</param>
		/// <param name="policyName">An optional name for the policy. If null, the policy uses its type name.</param>
		/// <returns>A pipeline builder for constructing the pipeline.</returns>
		public static AsyncPipelineFuncBuilder<TIn, TIn, TOut> StartWithFallback<TIn, TOut>(
			Func<TIn, CancellationToken, Task<TOut>> func,
			Func<Task<TOut>> fallbackFunc,
			string policyName = null)
		{
			var fallbackPolicy = new FallbackPolicy()
				.WithAsyncFallbackFunc(fallbackFunc);
			return StartWith(func, policyName is null ? fallbackPolicy : fallbackPolicy.WithPolicyName(policyName));
		}

		/// <summary>
		/// Starts a new asynchronous pipeline with the specified function using a fallback policy that accepts a cancellation token.
		/// </summary>
		/// <typeparam name="TIn">The input type for the pipeline.</typeparam>
		/// <typeparam name="TOut">The output type for the first step.</typeparam>
		/// <param name="func">The initial asynchronous function for the pipeline.</param>
		/// <param name="fallbackFunc">The asynchronous fallback function to execute if the main function fails.</param>
		/// <param name="policyName">An optional name for the policy. If null, the policy uses its type name.</param>
		/// <returns>A pipeline builder for constructing the pipeline.</returns>
		public static AsyncPipelineFuncBuilder<TIn, TIn, TOut> StartWithFallback<TIn, TOut>(
			Func<TIn, CancellationToken, Task<TOut>> func,
			Func<CancellationToken, Task<TOut>> fallbackFunc,
			string policyName = null)
		{
			var fallbackPolicy = new FallbackPolicy()
				.WithAsyncFallbackFunc(fallbackFunc);
			return StartWith(func, policyName is null ? fallbackPolicy : fallbackPolicy.WithPolicyName(policyName));
		}
	}
}
