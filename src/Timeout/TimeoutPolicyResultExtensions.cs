namespace PoliNorError
{
	/// <summary>
	/// Ergonomic accessors for timeout outcomes stored in a <see cref="PolicyResult"/>.
	/// </summary>
	public static class TimeoutPolicyResultExtensions
	{
		/// <summary>
		/// Indicates whether the handling failed because the <see cref="TimeoutPolicy"/> deadline expired
		/// (<see cref="PolicyResultFailedReason.Timeout"/>).
		/// </summary>
		/// <param name="result">The policy result to inspect.</param>
		/// <returns><see langword="true"/> if the handling was rejected by a timeout.</returns>
		public static bool IsTimeoutRejected(this PolicyResult result) => result?.FailedReason == PolicyResultFailedReason.Timeout;
	}
}
