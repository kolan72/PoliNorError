using System;

namespace PoliNorError
{
	/// <summary>
	/// Provides circuit-breaking wrap extension methods for policies.
	/// </summary>
	public static class CircuitBreakerPolicyExtensions
	{
		/// <summary>
		/// Wraps the policy in an outer <see cref="CircuitBreakerPolicy"/> gated by <paramref name="breaker"/>.
		/// </summary>
		/// <param name="policy">The policy to wrap.</param>
		/// <param name="breaker">The breaker that gates execution of the wrapped policy.</param>
		/// <returns>A new <see cref="CircuitBreakerPolicy"/> that wraps <paramref name="policy"/>.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="policy"/> or <paramref name="breaker"/> is <see langword="null"/>.</exception>
		/// <remarks>
		/// <para>
		/// When the circuit is open, the wrapped policy does not run and the returned result is failed with
		/// <see cref="PolicyResultFailedReason.ExecutionDenied"/> and records a <see cref="CircuitBreakerOpenException"/>.
		/// </para>
		/// <para>
		/// A <see cref="RetryPolicy"/> wrapped by this method is gated once for the whole retry sequence,
		/// not once per attempt, and the breaker sees the aggregate outcome of that call. For per-attempt
		/// gating use the reversed composition (<c>new CircuitBreakerPolicy(breaker).Then(retryPolicy)</c> or
		/// <c>retryPolicy.WrapPolicy(new CircuitBreakerPolicy(breaker))</c>).
		/// </para>
		/// <para>
		/// When <paramref name="policy"/> is a <see cref="PolicyCollection"/>, the whole collection is gated once,
		/// unlike adding a <see cref="CircuitBreakerPolicy"/> as an element of the collection.
		/// </para>
		/// <para>
		/// Policy-specific configuration must be applied before wrapping because the result type is
		/// <see cref="CircuitBreakerPolicy"/>.
		/// </para>
		/// </remarks>
		public static CircuitBreakerPolicy WrapWithCircuitBreaker(
			this IPolicyBase policy,
			ICircuitBreaker breaker)
		{
			if (policy == null)
			{
				throw new ArgumentNullException(nameof(policy));
			}

			if (breaker == null)
			{
				throw new ArgumentNullException(nameof(breaker));
			}

			if (policy is PolicyCollection collection)
			{
				return collection.Then(new CircuitBreakerPolicy(breaker));
			}

			return policy.Then(new CircuitBreakerPolicy(breaker));
		}

		/// <summary>
		/// Wraps the policy collection in an outer <see cref="CircuitBreakerPolicy"/> gated by <paramref name="breaker"/>.
		/// </summary>
		/// <param name="policyCollection">The policy collection to wrap.</param>
		/// <param name="breaker">The breaker that gates execution of the wrapped collection.</param>
		/// <param name="throwOnWrappedCollectionFailed">Shows how an exception is generated if the last policy in the collection fails.</param>
		/// <returns>A new <see cref="CircuitBreakerPolicy"/> that wraps <paramref name="policyCollection"/>.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="policyCollection"/> or <paramref name="breaker"/> is <see langword="null"/>.</exception>
		/// <remarks>
		/// <para>
		/// When the circuit is open, the wrapped collection does not run and the returned result is failed with
		/// <see cref="PolicyResultFailedReason.ExecutionDenied"/> and records a <see cref="CircuitBreakerOpenException"/>.
		/// </para>
		/// <para>
		/// The whole collection is gated once, unlike adding a <see cref="CircuitBreakerPolicy"/> as an element of the collection.
		/// </para>
		/// <para>
		/// Collection configuration must be applied before wrapping because the result type is
		/// <see cref="CircuitBreakerPolicy"/>.
		/// </para>
		/// </remarks>
		public static CircuitBreakerPolicy WrapWithCircuitBreaker(
			this PolicyCollection policyCollection,
			ICircuitBreaker breaker,
			ThrowOnWrappedCollectionFailed throwOnWrappedCollectionFailed = ThrowOnWrappedCollectionFailed.LastError)
		{
			if (policyCollection == null)
			{
				throw new ArgumentNullException(nameof(policyCollection));
			}

			if (breaker == null)
			{
				throw new ArgumentNullException(nameof(breaker));
			}

			return policyCollection.Then(new CircuitBreakerPolicy(breaker), throwOnWrappedCollectionFailed);
		}
	}
}
