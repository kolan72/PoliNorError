using System;

namespace PoliNorError
{
	/// <summary>
	/// The error recorded in a <see cref="PolicyResult"/> when a <see cref="CircuitBreakerPolicy"/> denies execution.
	/// </summary>
#pragma warning disable RCS1194 // Implement exception constructors.
	public class CircuitBreakerOpenException : Exception
#pragma warning restore RCS1194 // Implement exception constructors.
	{
		/// <summary>
		/// Initializes a new instance of the <see cref="CircuitBreakerOpenException"/> class.
		/// </summary>
		/// <param name="retryAfter">The time to wait before the circuit may permit an attempt again; <see langword="null"/> when unknown.</param>
		public CircuitBreakerOpenException(TimeSpan? retryAfter) : this(null, retryAfter) { }

		/// <summary>
		/// Initializes a new instance of the <see cref="CircuitBreakerOpenException"/> class with a message.
		/// </summary>
		/// <param name="message">The message that describes the error.</param>
		/// <param name="retryAfter">The time to wait before the circuit may permit an attempt again; <see langword="null"/> when unknown.</param>
		public CircuitBreakerOpenException(string message, TimeSpan? retryAfter) : base(message)
		{
			RetryAfter = retryAfter;
		}

		/// <summary>
		/// Gets the time to wait before the circuit may permit an attempt again; <see langword="null"/> when unknown.
		/// </summary>
		public TimeSpan? RetryAfter { get; }
	}
}
