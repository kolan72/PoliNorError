using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	/// <summary>
	/// Base class for rate limiters that implement only the synchronous acquisition core.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Acquisitions are serialized by an internal lock and cancellation is checked before taking the lock and
	/// again after acquiring it, so derived classes do not need their own synchronization and a permit is never
	/// consumed when the token is canceled, including cancellation that happens while waiting for the lock.
	/// </para>
	/// <para>
	/// This is the supported extension point for custom rate limiters: derive from this class and implement
	/// <see cref="TryAcquireCore"/>.
	/// </para>
	/// </remarks>
	public abstract class RateLimiterBase : IRateLimiter
	{
		private readonly object _sync = new object();

		/// <summary>
		/// Synchronously attempts to acquire one permit.
		/// </summary>
		/// <param name="token">A cancellation token to cancel the acquisition attempt.</param>
		/// <returns>A <see cref="RateLimitResult"/> describing whether the permit was granted.</returns>
		/// <exception cref="System.OperationCanceledException"><paramref name="token"/> has been canceled, including cancellation that happened while waiting for the internal lock.</exception>
		public RateLimitResult TryAcquire(CancellationToken token = default)
		{
			token.ThrowIfCancellationRequested();

			lock (_sync)
			{
				// Canceled while waiting for the lock: bail out before a permit can be consumed.
				token.ThrowIfCancellationRequested();

				return TryAcquireCore();
			}
		}

		/// <summary>
		/// Attempts to acquire one permit while holding the internal lock.
		/// </summary>
		/// <returns>A <see cref="RateLimitResult"/> describing whether the permit was granted.</returns>
		/// <remarks>
		/// Called once per acquisition while holding the internal lock, after cancellation has already been checked.
		/// Implementations must not block, perform I/O, invoke user callbacks, or call back into the limiter,
		/// because holding the lock in the core can deadlock with another caller.
		/// </remarks>
		protected abstract RateLimitResult TryAcquireCore();

		/// <summary>
		/// Asynchronously attempts to acquire one permit by running <see cref="TryAcquire"/> on the calling thread.
		/// </summary>
		/// <param name="token">A cancellation token to cancel the acquisition attempt.</param>
		/// <returns>A task that yields a <see cref="RateLimitResult"/> describing whether the permit was granted.</returns>
		/// <remarks>
		/// The default implementation bridges to <see cref="TryAcquire"/> and therefore inherits its locking and
		/// cancellation checks. Overrides for async-native limiters must provide their own synchronization.
		/// </remarks>
		public virtual Task<RateLimitResult> TryAcquireAsync(CancellationToken token = default)
		{
			return Task.FromResult(TryAcquire(token));
		}
	}
}
