using System;

namespace PoliNorError
{
	/// <summary>
	/// The error recorded in a <see cref="PolicyResult"/> when a <see cref="TimeoutPolicy"/> denies execution
	/// because its gate is open.
	/// </summary>
#pragma warning disable RCS1194 // Implement exception constructors.
	public class TimeoutOpenException : Exception
#pragma warning restore RCS1194 // Implement exception constructors.
	{
		/// <summary>
		/// Initializes a new instance of the <see cref="TimeoutOpenException"/> class.
		/// </summary>
		/// <param name="retryAfter">The time to wait before the gate may permit an attempt again; <see langword="null"/> when unknown.</param>
		public TimeoutOpenException(TimeSpan? retryAfter) : this(null, retryAfter) { }

		/// <summary>
		/// Initializes a new instance of the <see cref="TimeoutOpenException"/> class with a message.
		/// </summary>
		/// <param name="message">The message that describes the error.</param>
		/// <param name="retryAfter">The time to wait before the gate may permit an attempt again; <see langword="null"/> when unknown.</param>
		public TimeoutOpenException(string message, TimeSpan? retryAfter) : base(message)
		{
			RetryAfter = retryAfter;
		}

		/// <summary>
		/// Gets the time to wait before the gate may permit an attempt again; <see langword="null"/> when unknown.
		/// </summary>
		public TimeSpan? RetryAfter { get; }
	}
}
