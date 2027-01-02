using System;

namespace PoliNorError
{
	/// <summary>
	/// The error recorded in a <see cref="PolicyResult"/> when the deadline of a <see cref="TimeoutPolicy"/>
	/// expires before the handled delegate completes.
	/// </summary>
	/// <remarks>
	/// The exception is recorded in the result (see <see cref="PolicyResult.Errors"/> /
	/// <see cref="PolicyResult.LastError"/>) and never thrown out of <c>Handle</c>/<c>HandleAsync</c>.
	/// Inspect a timeout outcome with <see cref="TimeoutPolicyResultExtensions.IsTimeoutRejected"/>.
	/// Like the other policy-generated exceptions it derives from plain <see cref="Exception"/>,
	/// so on the wrapped-policy path it flows to an outer policy as an ordinary exception:
	/// error filters and error processors of that outer policy apply to it normally.
	/// </remarks>
#pragma warning disable RCS1194 // Implement exception constructors.
	public class TimeoutRejectedException : Exception
#pragma warning restore RCS1194 // Implement exception constructors.
	{
		/// <summary>
		/// Initializes a new instance of the <see cref="TimeoutRejectedException"/> class.
		/// </summary>
		/// <param name="timeout">The policy deadline that expired.</param>
		public TimeoutRejectedException(TimeSpan timeout) : this(null, timeout) { }

		/// <summary>
		/// Initializes a new instance of the <see cref="TimeoutRejectedException"/> class with a message.
		/// </summary>
		/// <param name="message">The message that describes the error.</param>
		/// <param name="timeout">The policy deadline that expired.</param>
		public TimeoutRejectedException(string message, TimeSpan timeout) : base(message)
		{
			Timeout = timeout;
		}

		/// <summary>
		/// Gets the deadline of the <see cref="TimeoutPolicy"/> that expired.
		/// </summary>
		public TimeSpan Timeout { get; }
	}

	/// <summary>
	/// Internal marker created only by the deadline race of the <see cref="TimeoutPolicy"/> instance
	/// that owns the call. It is excluded from that policy's error filter, recorded in
	/// <see cref="PolicyResult.Errors"/> and then replaced by the public
	/// <see cref="TimeoutRejectedException"/> before the result leaves <c>Handle</c>/<c>HandleAsync</c>,
	/// so it never appears in a returned result. Deriving from the public type keeps a leak degradable
	/// (a <c>catch (TimeoutRejectedException)</c> still matches) while the more derived type keeps
	/// finalization origin-accurate.
	/// </summary>
	internal sealed class TimeoutRejectedExceptionInner : TimeoutRejectedException
	{
		internal TimeoutRejectedExceptionInner(TimeSpan timeout) : base(timeout) { }
	}
}
