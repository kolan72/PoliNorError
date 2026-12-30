using System;

namespace PoliNorError
{
	/// <summary>
	/// The error recorded in a <see cref="PolicyResult"/> when a <see cref="TimeoutPolicy"/> detects that a
	/// permitted delegate exceeded its execution budget.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This exception is synthesized by the <see cref="TimeoutPolicy"/>'s processor when the deadline fires
	/// before the delegate completes. It is recorded in <see cref="PolicyResult.Errors"/> and
	/// <see cref="PolicyResult.LastError"/> on the permitted path and, unless the configured error filter
	/// excluded it, opens the timeout gate for the cooldown duration.
	/// </para>
	/// <para>
	/// A <see cref="TimeoutPolicyException"/> thrown by the delegate itself is indistinguishable from a
	/// policy-imposed breach: it is processed by the same filter pipeline and can trip the gate.
	/// </para>
	/// </remarks>
#pragma warning disable RCS1194 // Implement exception constructors.
	public class TimeoutPolicyException : TimeoutException
#pragma warning restore RCS1194 // Implement exception constructors.
	{
		/// <summary>
		/// Initializes a new instance of the <see cref="TimeoutPolicyException"/> class.
		/// </summary>
		/// <param name="timeout">The execution budget that was exceeded.</param>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is not greater than <see cref="TimeSpan.Zero"/>.</exception>
		public TimeoutPolicyException(TimeSpan timeout)
			: this($"The delegate exceeded the timeout of {timeout}.", timeout)
		{
		}

		/// <summary>
		/// Initializes a new instance of the <see cref="TimeoutPolicyException"/> class with a message.
		/// </summary>
		/// <param name="message">The message that describes the error.</param>
		/// <param name="timeout">The execution budget that was exceeded.</param>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is not greater than <see cref="TimeSpan.Zero"/>.</exception>
		public TimeoutPolicyException(string message, TimeSpan timeout) : base(message)
		{
			if (timeout <= TimeSpan.Zero)
			{
				throw new ArgumentOutOfRangeException(nameof(timeout), timeout, $"{nameof(timeout)} must be greater than {nameof(TimeSpan.Zero)}.");
			}
		}
	}
}
