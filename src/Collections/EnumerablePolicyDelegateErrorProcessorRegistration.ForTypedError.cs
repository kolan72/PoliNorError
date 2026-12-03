using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	public static partial class EnumerablePolicyDelegateErrorProcessorRegistration
	{
		/// <summary>
		/// Adds a typed error processor to the policy of the last element in a collection of PolicyDelegates.
		/// </summary>
		/// <typeparam name="T">The type of collection of PolicyDelegates.</typeparam>
		/// <typeparam name="TException">The type of exception to process.</typeparam>
		/// <param name="policyDelegateCollection">A collection of PolicyDelegates.</param>
		/// <param name="actionProcessor">A delegate for error processor.</param>
		/// <returns>A collection of PolicyDelegates.</returns>
		internal static T WithTypedErrorProcessorOf<T, TException>(this T policyDelegateCollection, Action<TException, ProcessingErrorInfo> actionProcessor) where T : IEnumerable<PolicyDelegateBase>, ICanAddErrorProcessor where TException : Exception
				=> policyDelegateCollection.WithTypedErrorProcessorOf(actionProcessor, _addErrorProcessorAction);

		/// <summary>
		/// Adds a typed error processor to the policy of the last element in a collection of PolicyDelegates.
		/// </summary>
		/// <typeparam name="T">The type of collection of PolicyDelegates.</typeparam>
		/// <typeparam name="TException">The type of exception to process.</typeparam>
		/// <param name="policyDelegateCollection">A collection of PolicyDelegates.</param>
		/// <param name="actionProcessor">A delegate for error processor.</param>
		/// <returns>A collection of PolicyDelegates.</returns>
		internal static T WithTypedErrorProcessorOf<T, TException>(this T policyDelegateCollection, Action<TException, ProcessingErrorInfo, CancellationToken> actionProcessor) where T : IEnumerable<PolicyDelegateBase>, ICanAddErrorProcessor where TException : Exception
				=> policyDelegateCollection.WithTypedErrorProcessorOf(actionProcessor, _addErrorProcessorAction);

		/// <summary>
		/// Adds a typed error processor to the policy of the last element in a collection of PolicyDelegates.
		/// </summary>
		/// <typeparam name="T">The type of collection of PolicyDelegates.</typeparam>
		/// <typeparam name="TException">The type of exception to process.</typeparam>
		/// <param name="policyDelegateCollection">A collection of PolicyDelegates.</param>
		/// <param name="actionProcessor">A delegate for error processor.</param>
		/// <param name="cancellationType">A cancellation type.</param>
		/// <returns>A collection of PolicyDelegates.</returns>
		internal static T WithTypedErrorProcessorOf<T, TException>(this T policyDelegateCollection, Action<TException, ProcessingErrorInfo> actionProcessor, CancellationType cancellationType) where T : IEnumerable<PolicyDelegateBase>, ICanAddErrorProcessor where TException : Exception
				=> policyDelegateCollection.WithTypedErrorProcessorOf(actionProcessor, cancellationType, _addErrorProcessorAction);

		/// <summary>
		/// Adds a typed error processor to the policy of the last element in a collection of PolicyDelegates.
		/// </summary>
		/// <typeparam name="T">The type of collection of PolicyDelegates.</typeparam>
		/// <typeparam name="TException">The type of exception to process.</typeparam>
		/// <param name="policyDelegateCollection">A collection of PolicyDelegates.</param>
		/// <param name="funcProcessor">A delegate for error processor.</param>
		/// <returns>A collection of PolicyDelegates.</returns>
		internal static T WithTypedErrorProcessorOf<T, TException>(this T policyDelegateCollection, Func<TException, ProcessingErrorInfo, Task> funcProcessor) where T : IEnumerable<PolicyDelegateBase>, ICanAddErrorProcessor where TException : Exception
				=> policyDelegateCollection.WithTypedErrorProcessorOf(funcProcessor, _addErrorProcessorAction);

		/// <summary>
		/// Adds a typed error processor to the policy of the last element in a collection of PolicyDelegates.
		/// </summary>
		/// <typeparam name="T">The type of collection of PolicyDelegates.</typeparam>
		/// <typeparam name="TException">The type of exception to process.</typeparam>
		/// <param name="policyDelegateCollection">A collection of PolicyDelegates.</param>
		/// <param name="funcProcessor">A delegate for error processor.</param>
		/// <param name="cancellationType">A cancellation type.</param>
		/// <returns>A collection of PolicyDelegates.</returns>
		internal static T WithTypedErrorProcessorOf<T, TException>(this T policyDelegateCollection, Func<TException, ProcessingErrorInfo, Task> funcProcessor, CancellationType cancellationType) where T : IEnumerable<PolicyDelegateBase>, ICanAddErrorProcessor where TException : Exception
				=> policyDelegateCollection.WithTypedErrorProcessorOf(funcProcessor, cancellationType, _addErrorProcessorAction);

		/// <summary>
		/// Adds a typed error processor to the policy of the last element in a collection of PolicyDelegates.
		/// </summary>
		/// <typeparam name="T">The type of collection of PolicyDelegates.</typeparam>
		/// <typeparam name="TException">The type of exception to process.</typeparam>
		/// <param name="policyDelegateCollection">A collection of PolicyDelegates.</param>
		/// <param name="funcProcessor">A delegate for error processor.</param>
		/// <returns>A collection of PolicyDelegates.</returns>
		internal static T WithTypedErrorProcessorOf<T, TException>(this T policyDelegateCollection, Func<TException, ProcessingErrorInfo, CancellationToken, Task> funcProcessor) where T : IEnumerable<PolicyDelegateBase>, ICanAddErrorProcessor where TException : Exception
				=> policyDelegateCollection.WithTypedErrorProcessorOf(funcProcessor, _addErrorProcessorAction);

		/// <summary>
		/// Adds a typed error processor implementation to the policy of the last element in a collection of PolicyDelegates.
		/// </summary>
		/// <typeparam name="T">The type of collection of PolicyDelegates.</typeparam>
		/// <typeparam name="TException">The type of exception to process.</typeparam>
		/// <param name="policyDelegateCollection">A collection of PolicyDelegates.</param>
		/// <param name="errorProcessor">An error processor to add.</param>
		/// <returns>A collection of PolicyDelegates.</returns>
		internal static T WithTypedErrorProcessor<T, TException>(this T policyDelegateCollection, DefaultTypedErrorProcessor<TException> errorProcessor) where T : IEnumerable<PolicyDelegateBase>, ICanAddErrorProcessor where TException : Exception
				=> policyDelegateCollection.WithTypedErrorProcessor(errorProcessor, _addErrorProcessorAction);
	}
}
