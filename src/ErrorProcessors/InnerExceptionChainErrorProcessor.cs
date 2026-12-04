using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	/// <summary>
	/// Error processor that invokes a delegate for the processed exception and for every exception
	/// in its <see cref="Exception.InnerException"/> chain, from the outermost to the innermost exception.
	/// </summary>
	/// <remarks>
	/// <para>
	/// For <see cref="AggregateException"/> only the first inner exception is visited, because the traversal
	/// follows <see cref="Exception.InnerException"/>. Call <see cref="AggregateException.Flatten"/> beforehand
	/// if every aggregated exception should be processed.
	/// </para>
	/// <para>
	/// If the delegate throws, the remaining exceptions in the chain are not processed and the exception propagates.
	/// </para>
	/// <para>
	/// The <see cref="CancellationToken"/> is checked between chain items and also passed to the delegate.
	/// </para>
	/// <para>
	/// When only an asynchronous function is supplied, synchronous <see cref="IErrorProcessor.Process"/> blocks
	/// for the whole chain walk via the library's sync-over-async bridge; task faults surface as
	/// <see cref="AggregateException"/> there (existing library-wide behavior).
	/// </para>
	/// </remarks>
	public class InnerExceptionChainErrorProcessor : ErrorProcessorBase<ProcessingErrorInfo>
	{
		/// <summary>
		/// Initializes a new instance with a synchronous action that does not use a cancellation token.
		/// </summary>
		/// <param name="actionProcessor">The action to invoke for every exception in the chain.</param>
		public InnerExceptionChainErrorProcessor(Action<Exception, ProcessingErrorInfo> actionProcessor)
			: this(Wrap(actionProcessor))
		{
		}

		/// <summary>
		/// Initializes a new instance with a cancellation token-aware synchronous action.
		/// </summary>
		/// <param name="actionProcessor">The action to invoke for every exception in the chain.</param>
		public InnerExceptionChainErrorProcessor(Action<Exception, ProcessingErrorInfo, CancellationToken> actionProcessor)
		{
			if (actionProcessor == null)
				throw new ArgumentNullException(nameof(actionProcessor));
			SetSyncRunner((ex, info, token) => InvokeForChain(actionProcessor, ex, info, token));
		}

		/// <summary>
		/// Initializes a new instance with a synchronous action and the cancellation behavior.
		/// </summary>
		/// <param name="actionProcessor">The action to invoke for every exception in the chain.</param>
		/// <param name="cancellationType">The cancellation behavior for the action.</param>
		public InnerExceptionChainErrorProcessor(Action<Exception, ProcessingErrorInfo> actionProcessor, CancellationType cancellationType)
		{
			if (actionProcessor == null)
				throw new ArgumentNullException(nameof(actionProcessor));
			var wrappedActionProcessor = Wrap(actionProcessor);
			SetSyncRunner((ex, info) => InvokeForChain(wrappedActionProcessor, ex, info, default), cancellationType);
		}

		/// <summary>
		/// Initializes a new instance with an asynchronous function that does not use a cancellation token.
		/// </summary>
		/// <param name="funcProcessor">The asynchronous function to invoke for every exception in the chain.</param>
		public InnerExceptionChainErrorProcessor(Func<Exception, ProcessingErrorInfo, Task> funcProcessor)
			: this(Wrap(funcProcessor))
		{
		}

		/// <summary>
		/// Initializes a new instance with a cancellation token-aware asynchronous function.
		/// </summary>
		/// <param name="funcProcessor">The asynchronous function to invoke for every exception in the chain.</param>
		public InnerExceptionChainErrorProcessor(Func<Exception, ProcessingErrorInfo, CancellationToken, Task> funcProcessor)
		{
			if (funcProcessor == null)
				throw new ArgumentNullException(nameof(funcProcessor));
			SetAsyncRunner((ex, info, token) => InvokeForChainAsync(funcProcessor, ex, info, token));
		}

		/// <summary>
		/// Initializes a new instance with an asynchronous function and the cancellation behavior.
		/// </summary>
		/// <param name="funcProcessor">The asynchronous function to invoke for every exception in the chain.</param>
		/// <param name="cancellationType">The cancellation behavior for the function.</param>
		public InnerExceptionChainErrorProcessor(Func<Exception, ProcessingErrorInfo, Task> funcProcessor, CancellationType cancellationType)
		{
			if (funcProcessor == null)
				throw new ArgumentNullException(nameof(funcProcessor));
			var wrappedFuncProcessor = Wrap(funcProcessor);
			SetAsyncRunner((ex, info) => InvokeForChainAsync(wrappedFuncProcessor, ex, info, default), cancellationType);
		}

		protected override Func<ProcessingErrorInfo, ProcessingErrorInfo> ParameterConverter => (_) => _;

		private static void InvokeForChain(Action<Exception, ProcessingErrorInfo, CancellationToken> actionProcessor, Exception error, ProcessingErrorInfo info, CancellationToken token)
		{
			for (var current = error; current != null; current = current.InnerException)
			{
				token.ThrowIfCancellationRequested();
				actionProcessor(current, info, token);
			}
		}

		private static async Task InvokeForChainAsync(Func<Exception, ProcessingErrorInfo, CancellationToken, Task> funcProcessor, Exception error, ProcessingErrorInfo info, CancellationToken token)
		{
			for (var current = error; current != null; current = current.InnerException)
			{
				token.ThrowIfCancellationRequested();
				await funcProcessor(current, info, token).ConfigureAwait(false);
			}
		}

		private static Action<Exception, ProcessingErrorInfo, CancellationToken> Wrap(Action<Exception, ProcessingErrorInfo> actionProcessor)
		{
			if (actionProcessor == null)
				throw new ArgumentNullException(nameof(actionProcessor));
			return (ex, info, _) => actionProcessor(ex, info);
		}

		private static Func<Exception, ProcessingErrorInfo, CancellationToken, Task> Wrap(Func<Exception, ProcessingErrorInfo, Task> funcProcessor)
		{
			if (funcProcessor == null)
				throw new ArgumentNullException(nameof(funcProcessor));
			return (ex, info, _) => funcProcessor(ex, info);
		}
	}
}
