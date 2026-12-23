using System;

namespace PoliNorError
{
	/// <summary>
	/// Ergonomic accessors for open-circuit outcomes stored in a <see cref="PolicyResult"/>.
	/// </summary>
	public static class CircuitBreakerPolicyResultExtensions
	{
		/// <summary>
		/// Indicates whether the policy declined to execute the delegate because the circuit was open
		/// (<see cref="PolicyResultFailedReason.ExecutionDenied"/> with a recorded
		/// <see cref="CircuitBreakerOpenException"/>).
		/// </summary>
		/// <remarks>
		/// Stricter than <see cref="RateLimitPolicyResultExtensions.IsExecutionDenied"/>: that method also
		/// matches rate-limiting rejections, this one matches only open-circuit rejections.
		/// </remarks>
		/// <param name="result">The policy result to inspect.</param>
		/// <returns><see langword="true"/> if the circuit was open and execution was denied.</returns>
		public static bool IsCircuitBreakerOpen(this PolicyResult result)
			=> result?.FailedReason == PolicyResultFailedReason.ExecutionDenied && result.LastError is CircuitBreakerOpenException;

		/// <summary>
		/// Gets the wait time carried by the <see cref="CircuitBreakerOpenException"/> of an open-circuit rejection.
		/// </summary>
		/// <param name="result">The policy result to inspect.</param>
		/// <returns>
		/// The <see cref="CircuitBreakerOpenException.RetryAfter"/> value of the recorded rejection,
		/// or <see langword="null"/> if the result is not an open-circuit rejection or the wait time is unknown.
		/// </returns>
		public static TimeSpan? GetCircuitBreakerRetryAfter(this PolicyResult result) => (result?.LastError as CircuitBreakerOpenException)?.RetryAfter;
	}
}
