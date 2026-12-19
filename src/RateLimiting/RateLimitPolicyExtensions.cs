using System;

namespace PoliNorError
{
	/// <summary>
	/// Provides rate-limiting wrap extension methods for policies.
	/// </summary>
	public static class RateLimitPolicyExtensions
	{
		/// <summary>
		/// Wraps the policy in an outer <see cref="RateLimitPolicy"/> gated by <paramref name="limiter"/>.
		/// </summary>
		/// <param name="policy">The policy to wrap.</param>
		/// <param name="limiter">The limiter that gates execution of the wrapped policy.</param>
		/// <returns>A new <see cref="RateLimitPolicy"/> that wraps <paramref name="policy"/>.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="policy"/> or <paramref name="limiter"/> is <see langword="null"/>.</exception>
		/// <remarks>
		/// <para>
		/// When the limiter denies execution, the wrapped policy does not run and the returned result is failed with
		/// <see cref="PolicyResultFailedReason.ExecutionDenied"/> and records a <see cref="RateLimitException"/>.
		/// </para>
		/// <para>
		/// A <see cref="RetryPolicy"/> wrapped by this method acquires a single permit for the whole retry sequence,
		/// not one permit per attempt. For per-attempt limiting use the reversed composition
		/// (<c>new RateLimitPolicy(limiter).Then(retryPolicy)</c> or <c>retryPolicy.WrapPolicy(new RateLimitPolicy(limiter))</c>).
		/// </para>
		/// <para>
		/// When <paramref name="policy"/> is a <see cref="PolicyCollection"/>, the whole collection is gated once,
		/// unlike adding a <see cref="RateLimitPolicy"/> as an element of the collection.
		/// </para>
		/// <para>
		/// Policy-specific configuration must be applied before wrapping because the result type is
		/// <see cref="RateLimitPolicy"/>.
		/// </para>
		/// </remarks>
		public static RateLimitPolicy WrapWithRateLimit(
			this IPolicyBase policy,
			IRateLimiter limiter)
		{
			if (policy == null)
			{
				throw new ArgumentNullException(nameof(policy));
			}

			if (limiter == null)
			{
				throw new ArgumentNullException(nameof(limiter));
			}

			if (policy is PolicyCollection collection)
			{
				return collection.Then(new RateLimitPolicy(limiter));
			}

			return policy.Then(new RateLimitPolicy(limiter));
		}

		/// <summary>
		/// Wraps the policy collection in an outer <see cref="RateLimitPolicy"/> gated by <paramref name="limiter"/>.
		/// </summary>
		/// <param name="policyCollection">The policy collection to wrap.</param>
		/// <param name="limiter">The limiter that gates execution of the wrapped collection.</param>
		/// <param name="throwOnWrappedCollectionFailed">Shows how an exception is generated if the last policy in the collection fails.</param>
		/// <returns>A new <see cref="RateLimitPolicy"/> that wraps <paramref name="policyCollection"/>.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="policyCollection"/> or <paramref name="limiter"/> is <see langword="null"/>.</exception>
		/// <remarks>
		/// <para>
		/// When the limiter denies execution, the wrapped collection does not run and the returned result is failed with
		/// <see cref="PolicyResultFailedReason.ExecutionDenied"/> and records a <see cref="RateLimitException"/>.
		/// </para>
		/// <para>
		/// The whole collection is gated once, unlike adding a <see cref="RateLimitPolicy"/> as an element of the collection.
		/// </para>
		/// <para>
		/// Collection configuration must be applied before wrapping because the result type is
		/// <see cref="RateLimitPolicy"/>.
		/// </para>
		/// </remarks>
		public static RateLimitPolicy WrapWithRateLimit(
			this PolicyCollection policyCollection,
			IRateLimiter limiter,
			ThrowOnWrappedCollectionFailed throwOnWrappedCollectionFailed = ThrowOnWrappedCollectionFailed.LastError)
		{
			if (policyCollection == null)
			{
				throw new ArgumentNullException(nameof(policyCollection));
			}

			if (limiter == null)
			{
				throw new ArgumentNullException(nameof(limiter));
			}

			return policyCollection.Then(new RateLimitPolicy(limiter), throwOnWrappedCollectionFailed);
		}
	}
}
