using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	public static class AsyncPipelineFuncBuilderExtensions
	{
		/// <summary>
		/// Adds an asynchronous function to the pipeline that transforms the output with a simple (non-retry) policy.
		/// </summary>
		/// <typeparam name="TIn">The input type for the pipeline.</typeparam>
		/// <typeparam name="TOut">The current output type of the pipeline.</typeparam>
		/// <typeparam name="TNext">The type of the next step's output.</typeparam>
		/// <param name="pipelineFuncBuilder">The asynchronous pipeline function builder.</param>
		/// <param name="fNext">The asynchronous function to add to the pipeline.</param>
		/// <param name="policyName">An optional name for the policy. If null, the policy uses its type name.</param>
		/// <returns>A step builder for the next pipeline stage.</returns>
		public static IAsyncPipelineFuncStepBuilder<TIn, TOut, TNext> AddFunc<TIn, TOut, TNext>(
			this IAsyncPipelineFuncBuilder<TIn, TOut> pipelineFuncBuilder,
			Func<TOut, CancellationToken, Task<TNext>> fNext,
			string policyName = null)
		{
			return pipelineFuncBuilder.AddFunc(fNext, policyName is null ? new SimplePolicy() : new SimplePolicy().WithPolicyName(policyName));
		}

		/// <summary>
		/// Adds an asynchronous function to the pipeline that transforms the output with a retry policy.
		/// </summary>
		/// <typeparam name="TIn">The input type for the pipeline.</typeparam>
		/// <typeparam name="TOut">The current output type of the pipeline.</typeparam>
		/// <typeparam name="TNext">The type of the next step's output.</typeparam>
		/// <param name="pipelineFuncBuilder">The asynchronous pipeline function builder.</param>
		/// <param name="fNext">The asynchronous function to add to the pipeline.</param>
		/// <param name="retryCount">The maximum number of retry attempts.</param>
		/// <param name="retryDelay">The delay between retries. If null, no delay is used.</param>
		/// <param name="policyName">An optional name for the policy. If null, the policy uses its type name.</param>
		/// <returns>A step builder for the next pipeline stage.</returns>
		public static IAsyncPipelineFuncStepBuilder<TIn, TOut, TNext> AddFuncWithRetry<TIn, TOut, TNext>(
			this IAsyncPipelineFuncBuilder<TIn, TOut> pipelineFuncBuilder,
			Func<TOut, CancellationToken, Task<TNext>> fNext,
			int retryCount,
			RetryDelay retryDelay = null,
			string policyName = null)
		{
			var retryPolicy = new RetryPolicy(retryCount, retryDelay: retryDelay);
			return pipelineFuncBuilder.AddFunc(fNext, policyName is null ? retryPolicy : retryPolicy.WithPolicyName(policyName));
		}

		/// <summary>
		/// Adds an asynchronous function to the pipeline that transforms the output with an infinite retry policy.
		/// </summary>
		/// <typeparam name="TIn">The input type for the pipeline.</typeparam>
		/// <typeparam name="TOut">The current output type of the pipeline.</typeparam>
		/// <typeparam name="TNext">The type of the next step's output.</typeparam>
		/// <param name="pipelineFuncBuilder">The asynchronous pipeline function builder.</param>
		/// <param name="fNext">The asynchronous function to add to the pipeline.</param>
		/// <param name="retryDelay">The delay between retries. If null, no delay is used.</param>
		/// <param name="policyName">An optional name for the policy. If null, the policy uses its type name.</param>
		/// <returns>A step builder for the next pipeline stage.</returns>
		public static IAsyncPipelineFuncStepBuilder<TIn, TOut, TNext> AddFuncWithInfiniteRetry<TIn, TOut, TNext>(
			this IAsyncPipelineFuncBuilder<TIn, TOut> pipelineFuncBuilder,
			Func<TOut, CancellationToken, Task<TNext>> fNext,
			RetryDelay retryDelay = null,
			string policyName = null)
		{
			var retryPolicy = RetryPolicy.InfiniteRetries(retryDelay: retryDelay);
			return pipelineFuncBuilder.AddFunc(fNext, policyName is null ? retryPolicy : retryPolicy.WithPolicyName(policyName));
		}

		/// <summary>
		/// Adds an asynchronous function to the pipeline that transforms the output with a fallback policy using an asynchronous fallback function.
		/// </summary>
		/// <typeparam name="TIn">The input type for the pipeline.</typeparam>
		/// <typeparam name="TOut">The current output type of the pipeline.</typeparam>
		/// <typeparam name="TNext">The type of the next step's output.</typeparam>
		/// <param name="pipelineFuncBuilder">The asynchronous pipeline function builder.</param>
		/// <param name="fNext">The asynchronous function to add to the pipeline.</param>
		/// <param name="fallbackFunc">The asynchronous fallback function to execute when the primary function fails.</param>
		/// <param name="policyName">An optional name for the policy. If null, the policy uses its type name.</param>
		/// <returns>A step builder for the next pipeline stage.</returns>
		public static IAsyncPipelineFuncStepBuilder<TIn, TOut, TNext> AddFuncWithFallback<TIn, TOut, TNext>(
			this IAsyncPipelineFuncBuilder<TIn, TOut> pipelineFuncBuilder,
			Func<TOut, CancellationToken, Task<TNext>> fNext,
			Func<Task<TNext>> fallbackFunc,
			string policyName = null)
		{
			var fallbackPolicy = new FallbackPolicy()
				.WithAsyncFallbackFunc(fallbackFunc);
			return pipelineFuncBuilder.AddFunc(fNext, policyName is null ? fallbackPolicy : fallbackPolicy.WithPolicyName(policyName));
		}

		/// <summary>
		/// Adds an asynchronous function to the pipeline that transforms the output with a fallback policy using an asynchronous fallback function with cancellation support.
		/// </summary>
		/// <typeparam name="TIn">The input type for the pipeline.</typeparam>
		/// <typeparam name="TOut">The current output type of the pipeline.</typeparam>
		/// <typeparam name="TNext">The type of the next step's output.</typeparam>
		/// <param name="pipelineFuncBuilder">The asynchronous pipeline function builder.</param>
		/// <param name="fNext">The asynchronous function to add to the pipeline.</param>
		/// <param name="fallbackFunc">The asynchronous fallback function to execute when the primary function fails.</param>
		/// <param name="policyName">An optional name for the policy. If null, the policy uses its type name.</param>
		/// <returns>A step builder for the next pipeline stage.</returns>
		public static IAsyncPipelineFuncStepBuilder<TIn, TOut, TNext> AddFuncWithFallback<TIn, TOut, TNext>(
			this IAsyncPipelineFuncBuilder<TIn, TOut> pipelineFuncBuilder,
			Func<TOut, CancellationToken, Task<TNext>> fNext,
			Func<CancellationToken, Task<TNext>> fallbackFunc,
			string policyName = null)
		{
			var fallbackPolicy = new FallbackPolicy()
				.WithAsyncFallbackFunc(fallbackFunc);
			return pipelineFuncBuilder.AddFunc(fNext, policyName is null ? fallbackPolicy : fallbackPolicy.WithPolicyName(policyName));
		}
	}
}
