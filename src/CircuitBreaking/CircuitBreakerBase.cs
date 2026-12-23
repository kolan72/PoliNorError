using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	/// <summary>
	/// Base class for circuit breakers that implement only the synchronous entry check.
	/// </summary>
	public abstract class CircuitBreakerBase : ICircuitBreaker
	{
		/// <summary>
		/// Synchronously attempts to enter the circuit.
		/// </summary>
		/// <param name="token">A cancellation token to cancel the entry attempt.</param>
		/// <returns>A <see cref="CircuitBreakerResult"/> describing whether entry was permitted.</returns>
		public abstract CircuitBreakerResult TryEnter(CancellationToken token = default);

		/// <summary>
		/// Asynchronously attempts to enter the circuit by running <see cref="TryEnter"/> on the calling thread.
		/// </summary>
		/// <param name="token">A cancellation token to cancel the entry attempt.</param>
		/// <returns>A completed task that yields a <see cref="CircuitBreakerResult"/> describing whether entry was permitted.</returns>
		public virtual Task<CircuitBreakerResult> TryEnterAsync(CancellationToken token = default)
		{
			return Task.FromResult(TryEnter(token));
		}

		/// <inheritdoc cref="ICircuitBreaker.OnSuccess"/>
		public abstract void OnSuccess();

		/// <inheritdoc cref="ICircuitBreaker.OnFailure"/>
		public abstract void OnFailure();
	}
}
