using System;
using System.Threading.Tasks;

namespace PoliNorError
{
	public sealed partial class TimeoutPolicy
	{
		private readonly struct TimeoutEntry
		{
			private TimeoutEntry(bool permitted, TimeSpan? retryAfter)
			{
				IsPermitted = permitted;
				RetryAfter = retryAfter;
			}

			public static TimeoutEntry Permitted { get; } = new TimeoutEntry(true, null);

			public static TimeoutEntry Denied(TimeSpan? retryAfter) => new TimeoutEntry(false, retryAfter);

			public bool IsPermitted { get; }

			public TimeSpan? RetryAfter { get; }
		}

		private TimeoutEntry TryEnterGate()
		{
			return _gate.TryEnter(out TimeSpan? retryAfter)
				? TimeoutEntry.Permitted
				: TimeoutEntry.Denied(retryAfter);
		}

		private T ToOpenGateResult<T>(in TimeoutEntry entry, T emptyResult)
			where T : PolicyResult
		{
			return emptyResult.WithTimeoutDenialAndPolicyNameFrom(
				entry.RetryAfter,
				PolicyName);
		}

		private T ExecutePermitted<T>(Func<T> execute, Func<T> emptyResultFactory)
			where T : PolicyResult
		{
			T result;
			try
			{
				result = execute();
			}
			catch (Exception ex)
			{
				return CreateFailedResult(emptyResultFactory(), ex);
			}

			return RecordOutcomeSafely(result);
		}

		private async Task<T> ExecutePermittedAsync<T>(
			Func<Task<T>> execute,
			Func<T> emptyResultFactory,
			bool configureAwait)
			where T : PolicyResult
		{
			T result;
			try
			{
				result = await execute().ConfigureAwait(configureAwait);
			}
			catch (Exception ex)
			{
				return CreateFailedResult(emptyResultFactory(), ex);
			}

			return RecordOutcomeSafely(result);
		}

		private static T CreateFailedResult<T>(T result, Exception ex)
			where T : PolicyResult
		{
			result.SetFailedWithError(ex, PolicyResultFailedReason.PolicyProcessorFailed);
			return result;
		}

		private T RecordOutcomeSafely<T>(T result) where T : PolicyResult
		{
			try
			{
				RecordOutcome(result);
			}
			catch (Exception ex)
			{
				result.AddError(ex);
				if (!result.IsFailed)
				{
					result.SetFailedInner(PolicyResultFailedReason.PolicyProcessorFailed);
				}
			}
			return result;
		}
	}
}
