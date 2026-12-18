using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	public sealed partial class RateLimitPolicy
	{
		private readonly struct RateLimitAcquisition
		{
			private enum Kind { Permitted, Denied, Canceled, Failed }

			private readonly Kind _kind;

			private RateLimitAcquisition(
				Kind kind,
				RateLimitResult denial = default,
				Exception failure = null)
			{
				_kind = kind;
				Denial = denial;
				Failure = failure;
			}

			public static RateLimitAcquisition Permitted { get; } =
				new RateLimitAcquisition(Kind.Permitted);

			public static RateLimitAcquisition Canceled { get; } =
				new RateLimitAcquisition(Kind.Canceled);

			public static RateLimitAcquisition Denied(RateLimitResult denial) =>
				new RateLimitAcquisition(Kind.Denied, denial);

			public static RateLimitAcquisition Failed(Exception failure) =>
				new RateLimitAcquisition(Kind.Failed, failure: failure);

			public bool IsPermitted => _kind == Kind.Permitted;
			public bool IsDenied => _kind == Kind.Denied;
			public bool IsCanceled => _kind == Kind.Canceled;
			public bool IsFailed => _kind == Kind.Failed;

			public RateLimitResult Denial { get; }
			public Exception Failure { get; }
		}

		private RateLimitAcquisition TryAcquirePermit(CancellationToken token)
		{
			try
			{
				var acquire = _rateLimiter.TryAcquire(token);
				return acquire.IsPermitted
					? RateLimitAcquisition.Permitted
					: RateLimitAcquisition.Denied(acquire);
			}
			catch (OperationCanceledException) when (token.IsCancellationRequested)
			{
				return RateLimitAcquisition.Canceled;
			}
			catch (Exception ex)
			{
				return RateLimitAcquisition.Failed(ex);
			}
		}

		private async Task<RateLimitAcquisition> TryAcquirePermitAsync(
			CancellationToken token,
			bool configureAwait)
		{
			try
			{
				var acquire = await _rateLimiter.TryAcquireAsync(token)
					.ConfigureAwait(configureAwait);

				return acquire.IsPermitted
					? RateLimitAcquisition.Permitted
					: RateLimitAcquisition.Denied(acquire);
			}
			catch (OperationCanceledException) when (token.IsCancellationRequested)
			{
				return RateLimitAcquisition.Canceled;
			}
			catch (Exception ex)
			{
				return RateLimitAcquisition.Failed(ex);
			}
		}

		private T ToRejectionResult<T>(RateLimitAcquisition acquisition, T emptyResult)
			where T : PolicyResult
		{
			if (acquisition.IsCanceled)
			{
				emptyResult.SetCanceledEarly();
				emptyResult.SetPolicyName(PolicyName);
				return emptyResult;
			}

			if (acquisition.IsFailed)
			{
				emptyResult.AddError(acquisition.Failure);
				emptyResult.SetFailedInner(PolicyResultFailedReason.PolicyProcessorFailed);
				emptyResult.SetPolicyName(PolicyName);
				return emptyResult;
			}

			if (acquisition.IsDenied)
			{
				return emptyResult.WithRateLimitRejectionAndPolicyNameFrom(
					acquisition.Denial,
					PolicyName);
			}

			throw new InvalidOperationException(
				"A permitted acquisition does not produce a rejection result.");
		}
	}
}
