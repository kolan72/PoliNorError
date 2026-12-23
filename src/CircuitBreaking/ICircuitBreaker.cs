using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	/// <summary>
	/// Decides whether an execution attempt may proceed and records the outcome of permitted attempts.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Implementations must be thread-safe. <see cref="TryEnter"/> decides whether an attempt is allowed;
	/// <see cref="OnSuccess"/> and <see cref="OnFailure"/> report the outcome of an attempt that was permitted.
	/// <see cref="CircuitBreakerResult.RetryAfter"/> is ignored when the result is permitted.
	/// </para>
	/// <para>
	/// Entry may throw <see cref="OperationCanceledException"/> for a canceled token — never report cancellation
	/// as a denial (the policy never passes a pre-canceled token to <see cref="TryEnter"/>).
	/// Every permitted entry must be followed by exactly one call to either <see cref="OnSuccess"/>
	/// or <see cref="OnFailure"/> after the attempt completes, with the sole exception of canceled attempts,
	/// which are followed by neither call.
	/// </para>
	/// <para>
	/// One instance represents one circuit scope; a single breaker instance may be shared by several policies.
	/// </para>
	/// </remarks>
	public interface ICircuitBreaker
	{
		/// <summary>
		/// Synchronously attempts to enter the circuit.
		/// </summary>
		/// <param name="token">A cancellation token to cancel the entry attempt.</param>
		/// <returns>A <see cref="CircuitBreakerResult"/> describing whether entry was permitted.</returns>
		/// <exception cref="OperationCanceledException"><paramref name="token"/> has been canceled.</exception>
		CircuitBreakerResult TryEnter(CancellationToken token = default);

		/// <summary>
		/// Asynchronously attempts to enter the circuit.
		/// </summary>
		/// <param name="token">A cancellation token to cancel the entry attempt.</param>
		/// <returns>A task that yields a <see cref="CircuitBreakerResult"/> describing whether entry was permitted.</returns>
		/// <exception cref="OperationCanceledException"><paramref name="token"/> has been canceled.</exception>
		Task<CircuitBreakerResult> TryEnterAsync(CancellationToken token = default);

		/// <summary>
		/// Reports that a permitted attempt completed successfully.
		/// </summary>
		void OnSuccess();

		/// <summary>
		/// Reports that a permitted attempt failed.
		/// </summary>
		void OnFailure();
	}
}
