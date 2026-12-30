using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	public static class TimeoutPolicyProcessorTypedErrorProcessorRegistration
	{
		/// <summary>
		/// Adds a typed error processor to the timeout processor.
		/// </summary>
		/// <typeparam name="TException">The type of the exception.</typeparam>
		/// <param name="timeoutProcessor">The timeout processor.</param>
		/// <param name="actionProcessor">The action processor.</param>
		/// <returns>The timeout processor with the added error processor.</returns>
		public static ITimeoutPolicyProcessor WithTypedErrorProcessorOf<TException>(this ITimeoutPolicyProcessor timeoutProcessor, Action<TException, ProcessingErrorInfo> actionProcessor) where TException : Exception
			=> timeoutProcessor.WithTypedErrorProcessorOf<ITimeoutPolicyProcessor, TException>(actionProcessor);

		/// <summary>
		/// Adds a typed error processor to the timeout processor.
		/// </summary>
		/// <typeparam name="TException">The type of the exception.</typeparam>
		/// <param name="timeoutProcessor">The timeout processor.</param>
		/// <param name="actionProcessor">The action processor.</param>
		/// <param name="cancellationType">The cancellation type.</param>
		/// <returns>The timeout processor with the added error processor.</returns>
		public static ITimeoutPolicyProcessor WithTypedErrorProcessorOf<TException>(this ITimeoutPolicyProcessor timeoutProcessor, Action<TException, ProcessingErrorInfo> actionProcessor, CancellationType cancellationType) where TException : Exception
			=> timeoutProcessor.WithTypedErrorProcessorOf<ITimeoutPolicyProcessor, TException>(actionProcessor, cancellationType);

		/// <summary>
		/// Adds a typed error processor to the timeout processor.
		/// </summary>
		/// <typeparam name="TException">The type of the exception.</typeparam>
		/// <param name="timeoutProcessor">The timeout processor.</param>
		/// <param name="actionProcessor">The action processor.</param>
		/// <returns>The timeout processor with the added error processor.</returns>
		public static ITimeoutPolicyProcessor WithTypedErrorProcessorOf<TException>(this ITimeoutPolicyProcessor timeoutProcessor, Action<TException, ProcessingErrorInfo, CancellationToken> actionProcessor) where TException : Exception
			=> timeoutProcessor.WithTypedErrorProcessorOf<ITimeoutPolicyProcessor, TException>(actionProcessor);

		/// <summary>
		/// Adds a typed error processor to the timeout processor.
		/// </summary>
		/// <typeparam name="TException">The type of the exception.</typeparam>
		/// <param name="timeoutProcessor">The timeout processor.</param>
		/// <param name="funcProcessor">The function processor.</param>
		/// <returns>The timeout processor with the added error processor.</returns>
		public static ITimeoutPolicyProcessor WithTypedErrorProcessorOf<TException>(this ITimeoutPolicyProcessor timeoutProcessor, Func<TException, ProcessingErrorInfo, Task> funcProcessor) where TException : Exception
			=> timeoutProcessor.WithTypedErrorProcessorOf<ITimeoutPolicyProcessor, TException>(funcProcessor);

		/// <summary>
		/// Adds a typed error processor to the timeout processor.
		/// </summary>
		/// <typeparam name="TException">The type of the exception.</typeparam>
		/// <param name="timeoutProcessor">The timeout processor.</param>
		/// <param name="funcProcessor">The function processor.</param>
		/// <param name="cancellationType">The cancellation type.</param>
		/// <returns>The timeout processor with the added error processor.</returns>
		public static ITimeoutPolicyProcessor WithTypedErrorProcessorOf<TException>(this ITimeoutPolicyProcessor timeoutProcessor, Func<TException, ProcessingErrorInfo, Task> funcProcessor, CancellationType cancellationType) where TException : Exception
			=> timeoutProcessor.WithTypedErrorProcessorOf<ITimeoutPolicyProcessor, TException>(funcProcessor, cancellationType);

		/// <summary>
		/// Adds a typed error processor to the timeout processor that uses a Func with CancellationToken.
		/// </summary>
		/// <typeparam name="TException">The type of the exception.</typeparam>
		/// <param name="timeoutProcessor">The timeout processor.</param>
		/// <param name="funcProcessor">The function processor.</param>
		/// <returns>The timeout processor with the added error processor.</returns>
		public static ITimeoutPolicyProcessor WithTypedErrorProcessorOf<TException>(this ITimeoutPolicyProcessor timeoutProcessor, Func<TException, ProcessingErrorInfo, CancellationToken, Task> funcProcessor) where TException : Exception
			=> timeoutProcessor.WithTypedErrorProcessorOf<ITimeoutPolicyProcessor, TException>(funcProcessor);

		/// <summary>
		/// Adds a typed error processor to the timeout processor.
		/// </summary>
		/// <typeparam name="TException">The type of the exception.</typeparam>
		/// <param name="timeoutProcessor">The timeout processor.</param>
		/// <param name="errorProcessor">The error processor.</param>
		/// <returns>The timeout processor with the added error processor.</returns>
		public static ITimeoutPolicyProcessor WithTypedErrorProcessor<TException>(this ITimeoutPolicyProcessor timeoutProcessor, DefaultTypedErrorProcessor<TException> errorProcessor) where TException : Exception
			=> timeoutProcessor.WithTypedErrorProcessor<ITimeoutPolicyProcessor, TException>(errorProcessor);
	}
}
