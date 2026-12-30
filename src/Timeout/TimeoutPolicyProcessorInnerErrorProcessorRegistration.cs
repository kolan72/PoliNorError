using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	public static class TimeoutPolicyProcessorInnerErrorProcessorRegistration
	{
		/// <summary>
		/// Adds an error processor for handling inner exception only if it has the <typeparamref name="TException"/> type.
		/// </summary>
		/// <typeparam name="TException">A type of inner exception.</typeparam>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <param name="actionProcessor">A delegate for error processor.</param>
		/// <returns>A processor for Timeout policy.</returns>
		public static ITimeoutPolicyProcessor WithInnerErrorProcessorOf<TException>(this ITimeoutPolicyProcessor timeoutPolicyProcessor, Action<TException> actionProcessor) where TException : Exception
			=> timeoutPolicyProcessor.WithInnerErrorProcessorOf<ITimeoutPolicyProcessor, TException>(actionProcessor);

		/// <summary>
		/// Adds an error processor for handling inner exception only if it has the <typeparamref name="TException"/> type.
		/// </summary>
		/// <typeparam name="TException">A type of inner exception.</typeparam>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <param name="actionProcessor">A delegate for error processor.</param>
		/// <returns>A processor for Timeout policy.</returns>
		public static ITimeoutPolicyProcessor WithInnerErrorProcessorOf<TException>(this ITimeoutPolicyProcessor timeoutPolicyProcessor, Action<TException, CancellationToken> actionProcessor) where TException : Exception
			=> timeoutPolicyProcessor.WithInnerErrorProcessorOf<ITimeoutPolicyProcessor, TException>(actionProcessor);

		/// <summary>
		/// Adds an error processor for handling inner exception only if it has the <typeparamref name="TException"/> type.
		/// </summary>
		/// <typeparam name="TException">A type of inner exception.</typeparam>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <param name="actionProcessor">A delegate for error processor.</param>
		/// <param name="cancellationType">A cancellation type.</param>
		/// <returns>A processor for Timeout policy.</returns>
		public static ITimeoutPolicyProcessor WithInnerErrorProcessorOf<TException>(this ITimeoutPolicyProcessor timeoutPolicyProcessor, Action<TException> actionProcessor, CancellationType cancellationType) where TException : Exception
			=> timeoutPolicyProcessor.WithInnerErrorProcessorOf<ITimeoutPolicyProcessor, TException>(actionProcessor, cancellationType);

		/// <summary>
		/// Adds an error processor for handling inner exception only if it has the <typeparamref name="TException"/> type.
		/// </summary>
		/// <typeparam name="TException">A type of inner exception.</typeparam>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <param name="funcProcessor">A delegate for error processor.</param>
		/// <returns>A processor for Timeout policy.</returns>
		public static ITimeoutPolicyProcessor WithInnerErrorProcessorOf<TException>(this ITimeoutPolicyProcessor timeoutPolicyProcessor, Func<TException, Task> funcProcessor) where TException : Exception
			=> timeoutPolicyProcessor.WithInnerErrorProcessorOf<ITimeoutPolicyProcessor, TException>(funcProcessor);

		/// <summary>
		/// Adds an error processor for handling inner exception only if it has the <typeparamref name="TException"/> type.
		/// </summary>
		/// <typeparam name="TException">A type of inner exception.</typeparam>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <param name="funcProcessor">A delegate for error processor.</param>
		/// <param name="cancellationType">A cancellation type.</param>
		/// <returns>A processor for Timeout policy.</returns>
		public static ITimeoutPolicyProcessor WithInnerErrorProcessorOf<TException>(this ITimeoutPolicyProcessor timeoutPolicyProcessor, Func<TException, Task> funcProcessor, CancellationType cancellationType) where TException : Exception
			=> timeoutPolicyProcessor.WithInnerErrorProcessorOf<ITimeoutPolicyProcessor, TException>(funcProcessor, cancellationType);

		/// <summary>
		/// Adds an error processor for handling inner exception only if it has the <typeparamref name="TException"/> type.
		/// </summary>
		/// <typeparam name="TException">A type of inner exception.</typeparam>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <param name="funcProcessor">A delegate for error processor.</param>
		/// <returns>A processor for Timeout policy.</returns>
		public static ITimeoutPolicyProcessor WithInnerErrorProcessorOf<TException>(this ITimeoutPolicyProcessor timeoutPolicyProcessor, Func<TException, CancellationToken, Task> funcProcessor) where TException : Exception
			=> timeoutPolicyProcessor.WithInnerErrorProcessorOf<ITimeoutPolicyProcessor, TException>(funcProcessor);

		/// <summary>
		/// Adds an error processor for handling inner exception only if it has the <typeparamref name="TException"/> type.
		/// </summary>
		/// <typeparam name="TException">A type of inner exception.</typeparam>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <param name="actionProcessor">A delegate for error processor.</param>
		/// <returns>A processor for Timeout policy.</returns>
		public static ITimeoutPolicyProcessor WithInnerErrorProcessorOf<TException>(this ITimeoutPolicyProcessor timeoutPolicyProcessor, Action<TException, ProcessingErrorInfo> actionProcessor) where TException : Exception
			=> timeoutPolicyProcessor.WithInnerErrorProcessorOf<ITimeoutPolicyProcessor, TException>(actionProcessor);

		/// <summary>
		/// Adds an error processor for handling inner exception only if it has the <typeparamref name="TException"/> type.
		/// </summary>
		/// <typeparam name="TException">A type of inner exception.</typeparam>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <param name="actionProcessor">A delegate for error processor.</param>
		/// <returns>A processor for Timeout policy.</returns>
		public static ITimeoutPolicyProcessor WithInnerErrorProcessorOf<TException>(this ITimeoutPolicyProcessor timeoutPolicyProcessor, Action<TException, ProcessingErrorInfo, CancellationToken> actionProcessor) where TException : Exception
			=> timeoutPolicyProcessor.WithInnerErrorProcessorOf<ITimeoutPolicyProcessor, TException>(actionProcessor);

		/// <summary>
		/// Adds an error processor for handling inner exception only if it has the <typeparamref name="TException"/> type.
		/// </summary>
		/// <typeparam name="TException">A type of inner exception.</typeparam>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <param name="actionProcessor">A delegate for error processor.</param>
		/// <param name="cancellationType">A cancellation type.</param>
		/// <returns>A processor for Timeout policy.</returns>
		public static ITimeoutPolicyProcessor WithInnerErrorProcessorOf<TException>(this ITimeoutPolicyProcessor timeoutPolicyProcessor, Action<TException, ProcessingErrorInfo> actionProcessor, CancellationType cancellationType) where TException : Exception
			=> timeoutPolicyProcessor.WithInnerErrorProcessorOf<ITimeoutPolicyProcessor, TException>(actionProcessor, cancellationType);

		/// <summary>
		/// Adds an error processor for handling inner exception only if it has the <typeparamref name="TException"/> type.
		/// </summary>
		/// <typeparam name="TException">A type of inner exception.</typeparam>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <param name="funcProcessor">A delegate for error processor.</param>
		/// <returns>A processor for Timeout policy.</returns>
		public static ITimeoutPolicyProcessor WithInnerErrorProcessorOf<TException>(this ITimeoutPolicyProcessor timeoutPolicyProcessor, Func<TException, ProcessingErrorInfo, Task> funcProcessor) where TException : Exception
			=> timeoutPolicyProcessor.WithInnerErrorProcessorOf<ITimeoutPolicyProcessor, TException>(funcProcessor);

		/// <summary>
		/// Adds an error processor for handling inner exception only if it has the <typeparamref name="TException"/> type.
		/// </summary>
		/// <typeparam name="TException">A type of inner exception.</typeparam>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <param name="funcProcessor">A delegate for error processor.</param>
		/// <param name="cancellationType">A cancellation type.</param>
		/// <returns>A processor for Timeout policy.</returns>
		public static ITimeoutPolicyProcessor WithInnerErrorProcessorOf<TException>(this ITimeoutPolicyProcessor timeoutPolicyProcessor, Func<TException, ProcessingErrorInfo, Task> funcProcessor, CancellationType cancellationType) where TException : Exception
			=> timeoutPolicyProcessor.WithInnerErrorProcessorOf<ITimeoutPolicyProcessor, TException>(funcProcessor, cancellationType);

		/// <summary>
		/// Adds an error processor for handling inner exception only if it has the <typeparamref name="TException"/> type.
		/// </summary>
		/// <typeparam name="TException">A type of inner exception.</typeparam>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <param name="funcProcessor">A delegate for error processor.</param>
		/// <returns>A processor for Timeout policy.</returns>
		public static ITimeoutPolicyProcessor WithInnerErrorProcessorOf<TException>(this ITimeoutPolicyProcessor timeoutPolicyProcessor, Func<TException, ProcessingErrorInfo, CancellationToken, Task> funcProcessor) where TException : Exception
			=> timeoutPolicyProcessor.WithInnerErrorProcessorOf<ITimeoutPolicyProcessor, TException>(funcProcessor);

		/// <summary>
		/// Adds an error processor for handling inner exception only if it has the <typeparamref name="TException"/> type.
		/// </summary>
		/// <typeparam name="TException">A type of inner exception.</typeparam>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <param name="innerErrorProcessor">An inner error processor.</param>
		/// <returns>A processor for Timeout policy.</returns>
		public static ITimeoutPolicyProcessor WithInnerErrorProcessor<TException>(this ITimeoutPolicyProcessor timeoutPolicyProcessor, DefaultInnerErrorProcessor<TException> innerErrorProcessor) where TException : Exception
			=> timeoutPolicyProcessor.WithInnerErrorProcessor<ITimeoutPolicyProcessor, TException>(innerErrorProcessor);
	}
}
