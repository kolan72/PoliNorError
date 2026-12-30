using System;

namespace PoliNorError
{
	/// <summary>
	/// Provides timeout wrap extension methods for policies.
	/// </summary>
	public static class TimeoutPolicyExtensions
	{
		/// <summary>
		/// Wraps the policy in an outer <see cref="TimeoutPolicy"/> that enforces <paramref name="timeout"/> and
		/// opens its gate for <paramref name="openDuration"/> after a breach.
		/// </summary>
		/// <param name="policy">The policy to wrap.</param>
		/// <param name="timeout">The execution budget for the wrapped policy; must be greater than <see cref="TimeSpan.Zero"/>.</param>
		/// <param name="openDuration">How long the gate stays open after a breach; must be greater than <see cref="TimeSpan.Zero"/>.</param>
		/// <returns>A new <see cref="TimeoutPolicy"/> that wraps <paramref name="policy"/>.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="policy"/> is <see langword="null"/>.</exception>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> or <paramref name="openDuration"/> is not greater than <see cref="TimeSpan.Zero"/>.</exception>
		/// <remarks>
		/// <para>
		/// When the gate is open, the wrapped policy does not run and the returned result is failed with
		/// <see cref="PolicyResultFailedReason.ExecutionDenied"/> and records a <see cref="TimeoutOpenException"/>.
		/// </para>
		/// <para>
		/// A <see cref="RetryPolicy"/> wrapped by this method runs under a single budget for the whole retry
		/// sequence, not one budget per attempt, and a breach of that budget opens the gate once. For per-attempt
		/// budgeting use the reversed composition (<c>new TimeoutPolicy(timeout, openDuration).Then(retryPolicy)</c> or
		/// <c>retryPolicy.WrapPolicy(new TimeoutPolicy(timeout, openDuration))</c>).
		/// </para>
		/// <para>
		/// When <paramref name="policy"/> is a <see cref="PolicyCollection"/>, the whole collection is budgeted once,
		/// unlike adding a <see cref="TimeoutPolicy"/> as an element of the collection.
		/// </para>
		/// <para>
		/// Policy-specific configuration must be applied before wrapping because the result type is
		/// <see cref="TimeoutPolicy"/>.
		/// </para>
		/// </remarks>
		public static TimeoutPolicy WrapWithTimeout(
			this IPolicyBase policy,
			TimeSpan timeout,
			TimeSpan openDuration)
		{
			if (policy == null)
			{
				throw new ArgumentNullException(nameof(policy));
			}

			if (policy is PolicyCollection collection)
			{
				return collection.Then(new TimeoutPolicy(timeout, openDuration));
			}

			return policy.Then(new TimeoutPolicy(timeout, openDuration));
		}

		/// <summary>
		/// Wraps the policy collection in an outer <see cref="TimeoutPolicy"/> that enforces <paramref name="timeout"/>
		/// and opens its gate for <paramref name="openDuration"/> after a breach.
		/// </summary>
		/// <param name="policyCollection">The policy collection to wrap.</param>
		/// <param name="timeout">The execution budget for the wrapped collection; must be greater than <see cref="TimeSpan.Zero"/>.</param>
		/// <param name="openDuration">How long the gate stays open after a breach; must be greater than <see cref="TimeSpan.Zero"/>.</param>
		/// <param name="throwOnWrappedCollectionFailed">Shows how an exception is generated if the last policy in the collection fails.</param>
		/// <returns>A new <see cref="TimeoutPolicy"/> that wraps <paramref name="policyCollection"/>.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="policyCollection"/> is <see langword="null"/>.</exception>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> or <paramref name="openDuration"/> is not greater than <see cref="TimeSpan.Zero"/>.</exception>
		/// <remarks>
		/// <para>
		/// When the gate is open, the wrapped collection does not run and the returned result is failed with
		/// <see cref="PolicyResultFailedReason.ExecutionDenied"/> and records a <see cref="TimeoutOpenException"/>.
		/// </para>
		/// <para>
		/// The whole collection is budgeted once, unlike adding a <see cref="TimeoutPolicy"/> as an element of the collection.
		/// </para>
		/// <para>
		/// Collection configuration must be applied before wrapping because the result type is
		/// <see cref="TimeoutPolicy"/>.
		/// </para>
		/// </remarks>
		public static TimeoutPolicy WrapWithTimeout(
			this PolicyCollection policyCollection,
			TimeSpan timeout,
			TimeSpan openDuration,
			ThrowOnWrappedCollectionFailed throwOnWrappedCollectionFailed = ThrowOnWrappedCollectionFailed.LastError)
		{
			if (policyCollection == null)
			{
				throw new ArgumentNullException(nameof(policyCollection));
			}

			return policyCollection.Then(new TimeoutPolicy(timeout, openDuration), throwOnWrappedCollectionFailed);
		}
	}
}
