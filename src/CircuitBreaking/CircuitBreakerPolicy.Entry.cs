using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	public sealed partial class CircuitBreakerPolicy
	{
		private readonly struct CircuitBreakerEntry
		{
			private enum Kind { Permitted, Denied, Canceled, Failed }

			private readonly Kind _kind;

			private CircuitBreakerEntry(
				Kind kind,
				CircuitBreakerResult denial = default,
				Exception failure = null)
			{
				_kind = kind;
				Denial = denial;
				Failure = failure;
			}

			public static CircuitBreakerEntry Permitted { get; } =
				new CircuitBreakerEntry(Kind.Permitted);

			public static CircuitBreakerEntry Canceled { get; } =
				new CircuitBreakerEntry(Kind.Canceled);

			public static CircuitBreakerEntry Denied(CircuitBreakerResult denial) =>
				new CircuitBreakerEntry(Kind.Denied, denial);

			public static CircuitBreakerEntry Failed(Exception failure) =>
				new CircuitBreakerEntry(Kind.Failed, failure: failure);

			public bool IsPermitted => _kind == Kind.Permitted;
			public bool IsDenied => _kind == Kind.Denied;
			public bool IsCanceled => _kind == Kind.Canceled;
			public bool IsFailed => _kind == Kind.Failed;

			public CircuitBreakerResult Denial { get; }
			public Exception Failure { get; }
		}

		private CircuitBreakerEntry TryEnterCircuit(CancellationToken token)
		{
			try
			{
				var entry = _circuitBreaker.TryEnter(token);
				return entry.IsPermitted
					? CircuitBreakerEntry.Permitted
					: CircuitBreakerEntry.Denied(entry);
			}
			catch (OperationCanceledException) when (token.IsCancellationRequested)
			{
				return CircuitBreakerEntry.Canceled;
			}
			catch (Exception ex)
			{
				return CircuitBreakerEntry.Failed(ex);
			}
		}

		private async Task<CircuitBreakerEntry> TryEnterCircuitAsync(
			CancellationToken token,
			bool configureAwait)
		{
			try
			{
				var entry = await _circuitBreaker.TryEnterAsync(token)
					.ConfigureAwait(configureAwait);

				return entry.IsPermitted
					? CircuitBreakerEntry.Permitted
					: CircuitBreakerEntry.Denied(entry);
			}
			catch (OperationCanceledException) when (token.IsCancellationRequested)
			{
				return CircuitBreakerEntry.Canceled;
			}
			catch (Exception ex)
			{
				return CircuitBreakerEntry.Failed(ex);
			}
		}

		private T ToOpenCircuitResult<T>(in CircuitBreakerEntry entry, T emptyResult)
			where T : PolicyResult
		{
			if (entry.IsCanceled)
			{
				emptyResult.SetCanceledEarly();
				emptyResult.SetPolicyName(PolicyName);
				return emptyResult;
			}

			if (entry.IsFailed)
			{
				emptyResult.AddError(entry.Failure);
				emptyResult.SetFailedInner(PolicyResultFailedReason.PolicyProcessorFailed);
				emptyResult.SetPolicyName(PolicyName);
				return emptyResult;
			}

			if (entry.IsDenied)
			{
				return emptyResult.WithCircuitBreakerRejectionAndPolicyNameFrom(
					entry.Denial,
					PolicyName);
			}

			throw new InvalidOperationException(
				"A permitted entry does not produce a rejection result.");
		}

		private Task<PolicyResult<TResult>> HandleCircuitRejectionAsync<TResult>(
			in CircuitBreakerEntry entry,
			bool configureAwait,
			CancellationToken token)
		{
			var rejection = ToOpenCircuitResult(
				in entry,
				PolicyResult<TResult>.InitByConfigureAwait(configureAwait));

			return HandlePolicyResultAsync(rejection, configureAwait, token);
		}

		private T ExecutePermitted<T>(Func<T> execute) where T : PolicyResult
		{
			try
			{
				var result = execute();
				RecordOutcome(result);
				return result;
			}
			catch
			{
				// The processor threw (e.g. rethrowIfErrorFilterUnsatisfied): release the trial slot.
				AbandonOutcome();
				throw;
			}
		}

		private async Task<T> ExecutePermittedAsync<T>(Func<Task<T>> execute, bool configureAwait) where T : PolicyResult
		{
			try
			{
				var result = await execute().ConfigureAwait(configureAwait);
				RecordOutcome(result);
				return result;
			}
			catch
			{
				AbandonOutcome();
				throw;
			}
		}

		private void AbandonOutcome() =>
			(_circuitBreaker as ICircuitBreakerAbandonment)?.OnAbandoned();
	}
}
