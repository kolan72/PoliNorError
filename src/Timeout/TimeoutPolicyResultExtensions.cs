using System;

namespace PoliNorError
{
	/// <summary>
	/// Ergonomic accessors for timeout outcomes stored in a <see cref="PolicyResult"/>.
	/// </summary>
	public static class TimeoutPolicyResultExtensions
	{
		/// <summary>
		/// Indicates whether the delegate did not complete before the policy timeout expired
		/// (<see cref="PolicyResultFailedReason.Timeout"/>).
		/// </summary>
		/// <param name="result">The policy result to inspect.</param>
		/// <returns><see langword="true"/> if the policy timed out the delegate execution.</returns>
		public static bool IsTimeoutRejected(this PolicyResult result) =>
			result?.FailedReason == PolicyResultFailedReason.Timeout && result.LastError is TimeoutRejectedException;

		/// <summary>
		/// Gets the timeout configured on the policy that produced a timeout failure.
		/// </summary>
		/// <param name="result">The policy result to inspect.</param>
		/// <returns>
		/// The <see cref="TimeoutRejectedException.Timeout"/> value of the recorded timeout failure,
		/// or <see langword="null"/> if the result is not a timeout failure.
		/// </returns>
		public static TimeSpan? GetTimeout(this PolicyResult result) =>
			(result?.LastError as TimeoutRejectedException)?.Timeout;
	}
}
