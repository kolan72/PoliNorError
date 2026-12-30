using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	/// <summary>
	/// Provides extension helper methods to invoke ITimeoutPolicyProcessor.ExecuteAsync methods when the configureAwait parameter is set to false.
	/// </summary>
	public static class TimeoutPolicyProcessorAsyncExecuting
	{
		///<inheritdoc cref = "ITimeoutPolicyProcessor.ExecuteAsync"/>
		public static Task<PolicyResult> ExecuteAsync(this ITimeoutPolicyProcessor timeoutPolicyProcessor, Func<CancellationToken, Task> func, CancellationToken token)
													=> timeoutPolicyProcessor.ExecuteAsync(func, false, token);

		///<inheritdoc cref = "ITimeoutPolicyProcessor.ExecuteAsync{T}"/>
		public static Task<PolicyResult<T>> ExecuteAsync<T>(this ITimeoutPolicyProcessor timeoutPolicyProcessor, Func<CancellationToken, Task<T>> func, CancellationToken token)
													=> timeoutPolicyProcessor.ExecuteAsync(func, false, token);
	}
}
