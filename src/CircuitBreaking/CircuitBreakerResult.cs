using System;

namespace PoliNorError
{
	/// <summary>
	/// Represents the outcome of an attempt to enter an <see cref="ICircuitBreaker"/>.
	/// </summary>
	public readonly struct CircuitBreakerResult : IEquatable<CircuitBreakerResult>
	{
		private CircuitBreakerResult(bool isPermitted, TimeSpan? retryAfter)
		{
			IsPermitted = isPermitted;
			RetryAfter = retryAfter;
		}

		/// <summary>
		/// Gets a <see cref="CircuitBreakerResult"/> that grants permission to execute.
		/// </summary>
		public static CircuitBreakerResult Permitted { get; } = new CircuitBreakerResult(true, null);

		/// <summary>
		/// Creates a <see cref="CircuitBreakerResult"/> that denies permission to execute.
		/// </summary>
		/// <param name="retryAfter">
		/// The time to wait before the circuit may permit an attempt again.
		/// <see langword="null"/> means the wait time is unknown.
		/// </param>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="retryAfter"/> is negative.</exception>
		public static CircuitBreakerResult Denied(TimeSpan? retryAfter = null)
		{
			if (retryAfter < TimeSpan.Zero)
			{
				throw new ArgumentOutOfRangeException(nameof(retryAfter), retryAfter, "RetryAfter cannot be negative.");
			}
			return new CircuitBreakerResult(false, retryAfter);
		}

		/// <summary>
		/// Indicates whether the attempt was permitted.
		/// </summary>
		public bool IsPermitted { get; }

		/// <summary>
		/// Gets the time to wait before the circuit may permit an attempt again.
		/// <see langword="null"/> means either the attempt was permitted or the wait time is unknown.
		/// Ignored when <see cref="IsPermitted"/> is <see langword="true"/>.
		/// </summary>
		public TimeSpan? RetryAfter { get; }

		public bool Equals(CircuitBreakerResult other) => IsPermitted == other.IsPermitted && RetryAfter == other.RetryAfter;

		public override bool Equals(object obj) => obj is CircuitBreakerResult other && Equals(other);

		public override int GetHashCode()
		{
			unchecked
			{
				var hashCode = IsPermitted.GetHashCode();
				hashCode = (hashCode * 397) ^ (RetryAfter.HasValue ? RetryAfter.Value.GetHashCode() : 0);
				return hashCode;
			}
		}

		public static bool operator ==(CircuitBreakerResult left, CircuitBreakerResult right) => left.Equals(right);

		public static bool operator !=(CircuitBreakerResult left, CircuitBreakerResult right) => !left.Equals(right);
	}
}
