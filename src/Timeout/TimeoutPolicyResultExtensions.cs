using System;

namespace PoliNorError
{
	/// <summary>
	/// Ergonomic accessors for open-gate outcomes stored in a <see cref="PolicyResult"/>.
	/// </summary>
	public static class TimeoutPolicyResultExtensions
	{
		/// <summary>
		/// Indicates whether the policy declined to execute the delegate because the timeout gate was open
		/// (<see cref="PolicyResultFailedReason.ExecutionDenied"/> with a recorded
		/// <see cref="TimeoutOpenException"/>).
		/// </summary>
		/// <remarks>
		/// Stricter than <see cref="RateLimitPolicyResultExtensions.IsExecutionDenied"/>: that method also
		/// matches rate-limiting and circuit-breaker rejections, this one matches only open-gate rejections.
		/// </remarks>
		/// <param name="result">The policy result to inspect.</param>
		/// <returns><see langword="true"/> if the timeout gate was open and execution was denied.</returns>
		public static bool IsTimeoutOpen(this PolicyResult result)
			=> result?.FailedReason == PolicyResultFailedReason.ExecutionDenied && result.LastError is TimeoutOpenException;

		/// <summary>
		/// Gets the wait time carried by the <see cref="TimeoutOpenException"/> of an open-gate rejection.
		/// </summary>
		/// <param name="result">The policy result to inspect.</param>
		/// <returns>
		/// The <see cref="TimeoutOpenException.RetryAfter"/> value of the recorded rejection,
		/// or <see langword="null"/> if the result is not an open-gate rejection or the wait time is unknown.
		/// </returns>
		public static TimeSpan? GetTimeoutRetryAfter(this PolicyResult result) => (result?.LastError as TimeoutOpenException)?.RetryAfter;
	}
}
