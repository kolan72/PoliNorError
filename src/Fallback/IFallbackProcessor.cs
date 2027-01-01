using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	/// <summary>
	/// Defines methods common to all Fallback processors.
	/// </summary>
	public interface IFallbackProcessor : IPolicyProcessor
	{
		/// <summary>
		/// Executes <paramref name="action"/> and invokes <paramref name="fallback"/> if an exception occurs.
		/// </summary>
		/// <param name="action">The delegate to handle.</param>
		/// <param name="fallback">The fallback delegate to handle an exception.</param>
		/// <param name="token">A cancellation token to cancel handling.</param>
		/// <returns><see cref="PolicyResult"/></returns>
		PolicyResult Fallback(Action action, Action<CancellationToken> fallback, CancellationToken token = default);

		/// <summary>
		/// Executes <paramref name="func"/> and invokes <paramref name="fallback"/> if an exception occurs.
		/// </summary>
		/// <typeparam name="T">The type of the result.</typeparam>
		/// <param name="func">The delegate to handle.</param>
		/// <param name="fallback">The fallback delegate to handle an exception.</param>
		/// <param name="token">A cancellation token to cancel handling.</param>
		/// <returns><see cref="PolicyResult{T}"/></returns>
		PolicyResult<T> Fallback<T>(Func<T> func, Func<CancellationToken, T> fallback, CancellationToken token = default);

		/// <summary>
		/// Executes <paramref name="func"/> asynchronously and invokes <paramref name="fallback"/> if an exception occurs.
		/// </summary>
		/// <param name="func">The delegate to handle.</param>
		/// <param name="fallback">The fallback delegate to handle an exception.</param>
		/// <param name="configureAwait">Specifies whether the asynchronous execution should attempt to continue on the captured context.</param>
		/// <param name="token">A cancellation token to cancel handling.</param>
		/// <returns><see cref="PolicyResult"/></returns>
		Task<PolicyResult> FallbackAsync(Func<CancellationToken, Task> func, Func<CancellationToken, Task> fallback, bool configureAwait = false, CancellationToken token = default);

		/// <summary>
		/// Executes <paramref name="func"/> asynchronously and invokes <paramref name="fallback"/> if an exception occurs.
		/// </summary>
		/// <typeparam name="T">The type of the result.</typeparam>
		/// <param name="func">The delegate to handle.</param>
		/// <param name="fallback">The fallback delegate to handle an exception.</param>
		/// <param name="configureAwait">Specifies whether the asynchronous execution should attempt to continue on the captured context.</param>
		/// <param name="token">A cancellation token to cancel handling.</param>
		/// <returns><see cref="PolicyResult{T}"/></returns>
		Task<PolicyResult<T>> FallbackAsync<T>(Func<CancellationToken, Task<T>> func, Func<CancellationToken, Task<T>> fallback, bool configureAwait = false, CancellationToken token = default);
	}
}
