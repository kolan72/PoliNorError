using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	/// <summary>
	/// Error processor that invokes a delegate for every exception in the flattened
	/// <see cref="AggregateException.InnerExceptions"/> of the processed exception.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The delegate receives only the flattened leaf exceptions: the <see cref="AggregateException"/>
	/// itself is never passed to it, nested aggregate exceptions are unwrapped by
	/// <see cref="AggregateException.Flatten"/>, and empty aggregates invoke nothing.
	/// </para>
	/// <para>
	/// Exceptions that are not <see cref="AggregateException"/> (including custom subclasses of other
	/// exception types) are ignored. An <see cref="AggregateException"/> subclass is still processed,
	/// because the guard uses a type pattern rather than an exact type check.
	/// </para>
	/// <para>
	/// <see cref="AggregateException.Flatten"/> does not follow <see cref="Exception.InnerException"/>
	/// links of non-aggregate leaf exceptions; such a leaf is visited exactly once.
	/// </para>
	/// <para>
	/// If the delegate throws, the remaining exceptions are not processed and the exception propagates.
	/// </para>
	/// <para>
	/// The <see cref="CancellationToken"/> is checked between flattened items and also passed to the delegate.
	/// </para>
	/// <para>
	/// When only an asynchronous function is supplied, synchronous <see cref="IErrorProcessor.Process"/> blocks
	/// for the whole loop via the library's sync-over-async bridge; task faults surface as
	/// <see cref="AggregateException"/> there (existing library-wide behavior).
	/// </para>
	/// </remarks>
	public class AggregateExceptionFlattenErrorProcessor : ErrorProcessorBase<ProcessingErrorInfo>
	{
		/// <summary>
		/// Initializes a new instance with a synchronous action that does not use a cancellation token.
		/// </summary>
		/// <param name="actionProcessor">The action to invoke for every flattened exception.</param>
		/// <exception cref="ArgumentNullException">Thrown when actionProcessor is null.</exception>
		public AggregateExceptionFlattenErrorProcessor(Action<Exception, ProcessingErrorInfo> actionProcessor)
			: this(Wrap(actionProcessor))
		{
		}

		/// <summary>
		/// Initializes a new instance with a cancellation token-aware synchronous action.
		/// </summary>
		/// <param name="actionProcessor">The action to invoke for every flattened exception.</param>
		/// <exception cref="ArgumentNullException">Thrown when actionProcessor is null.</exception>
		public AggregateExceptionFlattenErrorProcessor(Action<Exception, ProcessingErrorInfo, CancellationToken> actionProcessor)
		{
			if (actionProcessor == null)
				throw new ArgumentNullException(nameof(actionProcessor));
			SetSyncRunner((ex, info, token) => InvokeFlattened(actionProcessor, ex, info, token));
		}

		/// <summary>
		/// Initializes a new instance with a synchronous action and the cancellation behavior.
		/// </summary>
		/// <param name="actionProcessor">The action to invoke for every flattened exception.</param>
		/// <param name="cancellationType">The cancellation behavior for the action.</param>
		/// <exception cref="ArgumentNullException">Thrown when actionProcessor is null.</exception>
		public AggregateExceptionFlattenErrorProcessor(Action<Exception, ProcessingErrorInfo> actionProcessor, CancellationType cancellationType)
		{
			if (actionProcessor == null)
				throw new ArgumentNullException(nameof(actionProcessor));
			var wrappedActionProcessor = Wrap(actionProcessor);
			SetSyncRunner((ex, info) => InvokeFlattened(wrappedActionProcessor, ex, info, default), cancellationType);
		}

		/// <summary>
		/// Initializes a new instance with an asynchronous function that does not use a cancellation token.
		/// </summary>
		/// <param name="funcProcessor">The asynchronous function to invoke for every flattened exception.</param>
		/// <exception cref="ArgumentNullException">Thrown when funcProcessor is null.</exception>
		public AggregateExceptionFlattenErrorProcessor(Func<Exception, ProcessingErrorInfo, Task> funcProcessor)
			: this(Wrap(funcProcessor))
		{
		}

		/// <summary>
		/// Initializes a new instance with a cancellation token-aware asynchronous function.
		/// </summary>
		/// <param name="funcProcessor">The asynchronous function to invoke for every flattened exception.</param>
		/// <exception cref="ArgumentNullException">Thrown when funcProcessor is null.</exception>
		public AggregateExceptionFlattenErrorProcessor(Func<Exception, ProcessingErrorInfo, CancellationToken, Task> funcProcessor)
		{
			if (funcProcessor == null)
				throw new ArgumentNullException(nameof(funcProcessor));
			SetAsyncRunner((ex, info, token) => InvokeFlattenedAsync(funcProcessor, ex, info, token));
		}

		/// <summary>
		/// Initializes a new instance with an asynchronous function and the cancellation behavior.
		/// </summary>
		/// <param name="funcProcessor">The asynchronous function to invoke for every flattened exception.</param>
		/// <param name="cancellationType">The cancellation behavior for the function.</param>
		/// <exception cref="ArgumentNullException">Thrown when funcProcessor is null.</exception>
		public AggregateExceptionFlattenErrorProcessor(Func<Exception, ProcessingErrorInfo, Task> funcProcessor, CancellationType cancellationType)
		{
			if (funcProcessor == null)
				throw new ArgumentNullException(nameof(funcProcessor));
			var wrappedFuncProcessor = Wrap(funcProcessor);
			SetAsyncRunner((ex, info) => InvokeFlattenedAsync(wrappedFuncProcessor, ex, info, default), cancellationType);
		}

		protected override Func<ProcessingErrorInfo, ProcessingErrorInfo> ParameterConverter => (_) => _;

		private static void InvokeFlattened(Action<Exception, ProcessingErrorInfo, CancellationToken> actionProcessor, Exception error, ProcessingErrorInfo info, CancellationToken token)
		{
			if (!(error is AggregateException aex))
				return;
			foreach (Exception inner in aex.Flatten().InnerExceptions)
			{
				token.ThrowIfCancellationRequested();
				actionProcessor(inner, info, token);
			}
		}

		private static async Task InvokeFlattenedAsync(Func<Exception, ProcessingErrorInfo, CancellationToken, Task> funcProcessor, Exception error, ProcessingErrorInfo info, CancellationToken token)
		{
			if (!(error is AggregateException aex))
				return;
			foreach (Exception inner in aex.Flatten().InnerExceptions)
			{
				token.ThrowIfCancellationRequested();
				await funcProcessor(inner, info, token).ConfigureAwait(false);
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
