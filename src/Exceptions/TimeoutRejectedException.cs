using System;

namespace PoliNorError
{
	/// <summary>
	/// The error recorded in a <see cref="PolicyResult"/> when a <see cref="TimeoutPolicy"/> times out.
	/// </summary>
#pragma warning disable RCS1194 // Implement exception constructors.
	public class TimeoutRejectedException : Exception
#pragma warning restore RCS1194 // Implement exception constructors.
	{
		/// <summary>
		/// Initializes a new instance of the <see cref="TimeoutRejectedException"/> class.
		/// </summary>
		/// <param name="timeout">The time allowed for the delegate execution.</param>
		public TimeoutRejectedException(TimeSpan timeout) : this(null, timeout) { }

		/// <summary>
		/// Initializes a new instance of the <see cref="TimeoutRejectedException"/> class with a message.
		/// </summary>
		/// <param name="message">The message that describes the error.</param>
		/// <param name="timeout">The time allowed for the delegate execution.</param>
		public TimeoutRejectedException(string message, TimeSpan timeout) : this(message, timeout, null) { }

		/// <summary>
		/// Initializes a new instance of the <see cref="TimeoutRejectedException"/> class with a message and an inner exception.
		/// </summary>
		/// <param name="message">The message that describes the error.</param>
		/// <param name="timeout">The time allowed for the delegate execution.</param>
		/// <param name="innerException">The exception that is the cause of the current exception.</param>
		public TimeoutRejectedException(string message, TimeSpan timeout, Exception innerException) : base(message, innerException)
		{
			Timeout = timeout;
		}

		/// <summary>
		/// Gets the time allowed for the delegate execution.
		/// </summary>
		public TimeSpan Timeout { get; }
	}
}
