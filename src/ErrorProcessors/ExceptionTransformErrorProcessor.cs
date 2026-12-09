using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	/// <summary>
	/// Error processor that maps the handled exception to another exception via a delegate.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The exception returned by the delegate is passed only to subsequent processors in the same
	/// <see cref="BulkErrorProcessor"/>; it does not replace <see cref="BulkErrorProcessor.BulkProcessResult.HandlingError"/>
	/// or the exception stored in <see cref="PolicyResult"/>.
	/// </para>
	/// <para>
	/// A <c>null</c> return from the delegate leaves the incoming exception unchanged.
	/// </para>
	/// <para>
	/// When only an asynchronous function is supplied, synchronous <see cref="IErrorProcessor.Process"/> blocks
	/// via the library's sync-over-async bridge; task faults surface as <see cref="AggregateException"/> there
	/// (existing library-wide behavior).
	/// </para>
	/// <para>
	/// Delegate faults are contained per the <see cref="IBulkErrorProcessor.Process"/> remarks: they are caught,
	/// recorded as <see cref="BulkErrorProcessor.ProcessStatus.Faulted"/> and do not stop subsequent processors.
	/// </para>
	/// </remarks>
	public class ExceptionTransformErrorProcessor : IErrorProcessor
	{
		private readonly Func<Exception, ProcessingErrorInfo, CancellationToken, Exception> _syncFunc;
		private readonly Func<Exception, ProcessingErrorInfo, CancellationToken, Task<Exception>> _asyncFunc;

		/// <summary>
		/// Initializes a new instance with a cancellation token-aware synchronous function.
		/// </summary>
		/// <param name="funcProcessor">The function that maps the handled exception to another exception.</param>
		/// <exception cref="ArgumentNullException">Thrown when funcProcessor is null.</exception>
		public ExceptionTransformErrorProcessor(Func<Exception, ProcessingErrorInfo, CancellationToken, Exception> funcProcessor)
		{
			_syncFunc = funcProcessor ?? throw new ArgumentNullException(nameof(funcProcessor));
		}

		/// <summary>
		/// Initializes a new instance with a cancellation token-aware asynchronous function.
		/// </summary>
		/// <param name="funcProcessor">The function that maps the handled exception to another exception.</param>
		/// <exception cref="ArgumentNullException">Thrown when funcProcessor is null.</exception>
		public ExceptionTransformErrorProcessor(Func<Exception, ProcessingErrorInfo, CancellationToken, Task<Exception>> funcProcessor)
		{
			_asyncFunc = funcProcessor ?? throw new ArgumentNullException(nameof(funcProcessor));
		}

		/// <summary>
		/// Initializes a new instance with a synchronous function that does not use a cancellation token.
		/// </summary>
		/// <param name="funcProcessor">The function that maps the handled exception to another exception.</param>
		/// <exception cref="ArgumentNullException">Thrown when funcProcessor is null.</exception>
		public ExceptionTransformErrorProcessor(Func<Exception, ProcessingErrorInfo, Exception> funcProcessor)
		{
			if (funcProcessor == null)
				throw new ArgumentNullException(nameof(funcProcessor));
			_syncFunc = (ex, info, _) => funcProcessor(ex, info);
		}

		/// <summary>
		/// Initializes a new instance with an asynchronous function that does not use a cancellation token.
		/// </summary>
		/// <param name="funcProcessor">The function that maps the handled exception to another exception.</param>
		/// <exception cref="ArgumentNullException">Thrown when funcProcessor is null.</exception>
		public ExceptionTransformErrorProcessor(Func<Exception, ProcessingErrorInfo, Task<Exception>> funcProcessor)
		{
			if (funcProcessor == null)
				throw new ArgumentNullException(nameof(funcProcessor));
			_asyncFunc = (ex, info, _) => funcProcessor(ex, info);
		}

		/// <inheritdoc/>
		public Exception Process(Exception error, ProcessingErrorInfo catchBlockProcessErrorInfo = null,
			CancellationToken cancellationToken = default)
		{
			if (_syncFunc != null)
				return _syncFunc(error, catchBlockProcessErrorInfo, cancellationToken) ?? error;
			var task = _asyncFunc(error, catchBlockProcessErrorInfo, cancellationToken);
			task.Wait(cancellationToken);
			return task.Result ?? error;
		}

		/// <inheritdoc/>
		public async Task<Exception> ProcessAsync(Exception error, ProcessingErrorInfo catchBlockProcessErrorInfo = null,
			bool configAwait = false, CancellationToken cancellationToken = default)
		{
			if (_asyncFunc != null)
				return (await _asyncFunc(error, catchBlockProcessErrorInfo, cancellationToken).ConfigureAwait(configAwait)) ?? error;
			return _syncFunc(error, catchBlockProcessErrorInfo, cancellationToken) ?? error;
		}
	}
}
