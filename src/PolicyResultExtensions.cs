using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	internal static class PolicyResultExtensions
	{
		internal static void AddBulkProcessorErrors(this PolicyResult policyResult, BulkErrorProcessor.BulkProcessResult bulkProcessResult)
		{
			if (bulkProcessResult.HasProcessErrors)
			{
				policyResult.AddCatchBlockErrors(bulkProcessResult.ToCatchBlockExceptions());
			}
		}

#pragma warning disable S1133 // Deprecated code should be removed
		[Obsolete("This method is obsolete")]
#pragma warning restore S1133 // Deprecated code should be removed
		internal static bool WasResultSetToFailureByCatchBlock(this PolicyResult policyResult, HandleCatchBlockResult canHandleResult)
		{
			switch (canHandleResult)
			{
				case HandleCatchBlockResult.FailedByPolicyRules:
					policyResult.SetFailedInner();
					break;
				case HandleCatchBlockResult.FailedByErrorFilter:
					policyResult.SetFailedAndFilterUnsatisfied();
					break;
				case HandleCatchBlockResult.Canceled:
					policyResult.SetFailedAndCanceled();
					break;
			}
			return policyResult.IsFailed;
		}

#pragma warning disable S1133 // Deprecated code should be removed
		[Obsolete("This method is obsolete")]
#pragma warning restore S1133 // Deprecated code should be removed
		internal static bool ChangeByRetryDelayResult(this PolicyResult policyResult, BasicResult basicResult, Exception handlingException)
		{
			if (policyResult.IsFailed)
				return false;

			if (basicResult is null)
				return true;

			if (!basicResult.IsBasicSuccess)
			{
				if (basicResult.IsFailed)
				{
					policyResult.SetFailedWithCatchBlockError(basicResult.Error, handlingException, CatchBlockExceptionSource.PolicyRule);
				}
				else if (basicResult.IsCanceled)
				{
					policyResult.SetFailedAndCanceled();
				}
			}
			return true;
		}

		// TRUE means "stop processing subsequent elements of a sequential chain"
		// (success, cancellation, or an execution-denied gate result).
		internal static bool ShouldStopSequentialHandling(this PolicyResult prevResult)
		{
			return prevResult != null &&
			       (prevResult.IsCanceled ||
			        !prevResult.IsFailed ||
			        prevResult.FailedReason == PolicyResultFailedReason.ExecutionDenied);
		}

		internal static T SetFailedWithError<T>(this T retryResult, Exception exception, PolicyResultFailedReason failedReason = PolicyResultFailedReason.DelegateIsNull) where T : PolicyResult
		{
			retryResult.AddError(exception);
			retryResult.SetFailedInner(failedReason);
			return retryResult;
		}

		internal static T SetPolicyName<T>(this T retryResult, string policyName) where T : PolicyResult
		{
			retryResult.PolicyName = policyName;
			return retryResult;
		}

		internal static void SetFailedWithCatchBlockError(this PolicyResult result, Exception processException, Exception handlingException, CatchBlockExceptionSource errorSource = CatchBlockExceptionSource.Unknown)
		{
			result.AddCatchBlockError(new CatchBlockException(processException, handlingException, errorSource, true));
			result.SetFailedInner();
		}

		internal static void AddErrorAndCatchBlockFilterError(this PolicyResult result, Exception ex, Exception filterException)
		{
			result.AddError(ex);
			result.SetFailedWithCatchBlockError(filterException, ex, CatchBlockExceptionSource.ErrorFilter);
		}

		internal static T WithNoDelegateException<T>(this T retryResult) where T : PolicyResult
		{
			return retryResult.SetFailedWithError(new NoDelegateException());
		}

		internal static T WithNoDelegateExceptionAndPolicyNameFrom<T>(this T retryResult, string policyName) where T : PolicyResult
		{
			return retryResult.SetFailedWithError(NoDelegateException.ForPolicyName(policyName)).SetPolicyName(policyName);
		}

		internal static T WithRateLimitRejectionAndPolicyNameFrom<T>(this T rejectedResult, RateLimitResult acquire, string policyName) where T : PolicyResult
		{
			return rejectedResult
				.SetFailedWithError(new RateLimitException(acquire.RetryAfter), PolicyResultFailedReason.ExecutionDenied)
				.SetPolicyName(policyName);
		}

		internal static T WithCircuitBreakerRejectionAndPolicyNameFrom<T>(this T rejectedResult, CircuitBreakerResult entry, string policyName) where T : PolicyResult
		{
			return rejectedResult
				.SetFailedWithError(new CircuitBreakerOpenException(entry.RetryAfter), PolicyResultFailedReason.ExecutionDenied)
				.SetPolicyName(policyName);
		}

		internal static T WithTimeoutDenialAndPolicyNameFrom<T>(this T rejectedResult, TimeSpan? retryAfter, string policyName) where T : PolicyResult
		{
			return rejectedResult
				.SetFailedWithError(new TimeoutOpenException(retryAfter), PolicyResultFailedReason.ExecutionDenied)
				.SetPolicyName(policyName);
		}

		internal async static Task<PolicyResult> HandleResultMisc(this PolicyResult policyRetryResult, IEnumerable<IHandlerRunner> handlerRunners, bool configureAwait, CancellationToken token)
		{
			var curRes = policyRetryResult;
			foreach (var handler in handlerRunners)
			{
				try
				{
					if (handler.SyncRun)
					{
						handler.Run(curRes, token);
					}
					else
					{
						await handler.RunAsync(curRes, token).ConfigureAwait(configureAwait);
					}
				}
				catch (Exception ex)
				{
					curRes.AddWrappedHandleResultError(ex, handler.CollectionIndex);
				}
			}
			return curRes;
		}

		internal async static Task<PolicyResult<T>> HandleResultMisc<T>(this PolicyResult<T> policyRetryResult, IEnumerable<IHandlerRunnerT> handlerRunners, bool configureAwait, CancellationToken token)
		{
			var curRes = policyRetryResult;
			foreach (var handler in handlerRunners)
			{
				try
				{
					if (handler.SyncRun)
					{
						handler.Run(curRes, token);
					}
					else
					{
						await handler.RunAsync(curRes, token).ConfigureAwait(configureAwait);
					}
				}
				catch (Exception ex)
				{
					curRes.AddWrappedHandleResultError(ex, handler.CollectionIndex);
				}
			}
			return curRes;
		}

		internal async static Task<PolicyResult> HandleResultAsync(this PolicyResult policyRetryResult, IEnumerable<IHandlerRunner> handlerRunners, bool configureAwait, CancellationToken token)
		{
			var curRes = policyRetryResult;
			foreach (var handler in handlerRunners)
			{
				try
				{
					await handler.RunAsync(curRes, token).ConfigureAwait(configureAwait);
				}
				catch (Exception ex)
				{
					curRes.AddWrappedHandleResultError(ex, handler.CollectionIndex);
				}
			}
			return curRes;
		}

		internal async static Task<PolicyResult<T>> HandleResultAsync<T>(this PolicyResult<T> policyRetryResult, IEnumerable<IHandlerRunnerT> handlerRunners, bool configureAwait, CancellationToken token)
		{
			var curRes = policyRetryResult;
			foreach (var handler in handlerRunners)
			{
				try
				{
					await handler.RunAsync(curRes, token).ConfigureAwait(configureAwait);
				}
				catch (Exception ex)
				{
					curRes.AddWrappedHandleResultError(ex, handler.CollectionIndex);
				}
			}
			return curRes;
		}

		internal static PolicyResult HandleResultSync(this PolicyResult policyRetryResult, IEnumerable<IHandlerRunner> handlerRunners, CancellationToken token)
		{
			var curRes = policyRetryResult;
			foreach (var handler in handlerRunners)
			{
				try
				{
					handler.Run(curRes, token);
				}
				catch (Exception ex)
				{
					curRes.AddWrappedHandleResultError(ex, handler.CollectionIndex);
				}
			}
			return curRes;
		}

		internal static PolicyResult<T> HandleResultSync<T>(this PolicyResult<T> policyRetryResult, IEnumerable<IHandlerRunnerT> handlerRunners, CancellationToken token)
		{
			var curRes = policyRetryResult;
			foreach (var handler in handlerRunners)
			{
				try
				{
					handler.Run(curRes, token);
				}
				catch (Exception ex)
				{
					curRes.AddWrappedHandleResultError(ex, handler.CollectionIndex);
				}
			}
			return curRes;
		}

		internal static PolicyResult HandleResultForceSync(this PolicyResult policyRetryResult, IEnumerable<IHandlerRunner> handlerRunners, CancellationToken token)
		{
			var curRes = policyRetryResult;
			foreach (var handler in handlerRunners)
			{
				try
				{
					if (handler.SyncRun)
					{
						handler.Run(curRes, token);
					}
					else
					{
						Task.Run(() => handler.RunAsync(curRes, token), token).Wait(token);
					}
				}
				catch (AggregateException ae)
				{
					if (ae.IsOperationCanceledWithRequestedToken(token))
					{
						curRes.AddWrappedHandleResultError(new OperationCanceledException(token), handler.CollectionIndex);
					}
					else
					{
						curRes.AddWrappedHandleResultErrors(ae.InnerExceptions, handler.CollectionIndex);
					}
				}
				catch (Exception ex)
				{
					curRes.AddWrappedHandleResultError(ex, handler.CollectionIndex);
				}
			}
			return curRes;
		}

		internal static PolicyResult<T> HandleResultForceSync<T>(this PolicyResult<T> policyRetryResult, IEnumerable<IHandlerRunnerT> handlerRunners, CancellationToken token)
		{
			var curRes = policyRetryResult;
			foreach (var handler in handlerRunners)
			{
				try
				{
					if (handler.SyncRun)
					{
						handler.Run(curRes, token);
					}
					else
					{
						Task.Run(() => handler.RunAsync(curRes, token), token).Wait(token);
					}
				}
				catch (AggregateException ae)
				{
					if (ae.IsOperationCanceledWithRequestedToken(token))
					{
						curRes.AddWrappedHandleResultError(new OperationCanceledException(token), handler.CollectionIndex);
					}
					else
					{
						curRes.AddWrappedHandleResultErrors(ae.InnerExceptions, handler.CollectionIndex);
					}
				}
				catch (Exception ex)
				{
					curRes.AddWrappedHandleResultError(ex, handler.CollectionIndex);
				}
			}
			return curRes;
		}

		internal static void AddWrappedHandleResultError(this PolicyResult policyResult, Exception ex, int handlerIndex)
		{
			policyResult.AddHandleResultError(new PolicyResultHandlingException(ex, handlerIndex));
		}

		internal static void AddWrappedHandleResultErrors(this PolicyResult policyResult, IEnumerable<Exception> exs, int handlerIndex)
		{
			var handlePolicyResultErrors = exs.Select((ex) => new PolicyResultHandlingException(ex, handlerIndex));
			policyResult.AddHandleResultErrors(handlePolicyResultErrors);
		}

		internal static PolicyResult SetWrappedPolicyResults(this PolicyResult policyResult, PolicyWrapper wrapper)
		{
			if (wrapper != null)
			{
				policyResult.WrappedPolicyResults = wrapper.PolicyDelegateResults;
			}
			return policyResult;
		}

		internal static PolicyResult<T> SetWrappedPolicyResults<T>(this PolicyResult<T> policyResult, PolicyWrapper<T> wrapper)
		{
			if (wrapper != null)
			{
				policyResult.WrappedPolicyResults = wrapper.PolicyDelegateResults;
			}
			return policyResult;
		}

		internal static PolicyResult SetWrappedPolicyResults(this PolicyResult policyResult, PolicyWrapper wrapper, string policyName)
		{
			return policyResult.SetWrappedPolicyResults(wrapper).SetPolicyName(policyName);
		}

		internal static PolicyResult<T> SetWrappedPolicyResults<T>(this PolicyResult<T> policyResult, PolicyWrapper<T> wrapper, string policyName)
		{
			return policyResult.SetWrappedPolicyResults(wrapper).SetPolicyName(policyName);
		}

		internal static void ChangeByErrorData(this PolicyResult policyResult, Exception error)
		{
			if (error.DataContainsKeyStringWithValue(PolinorErrorConsts.EXCEPTION_DATA_ERRORFILTERUNSATISFIED_KEY, true))
			{
				policyResult.ErrorFilterUnsatisfied = true;
			}
		}

		internal static T GetResultOrDefault<T>(this PolicyResult<T> policyResult) => policyResult != null ? policyResult.Result : default;

		internal static (Exception, int) GetErrorInWrappedResults(this PolicyResult policyResult, int lastIndex)
		{
			if (policyResult?.NoError == false)
				return (policyResult.Errors.FirstOrDefault(), lastIndex);

			var wrappedResults = policyResult?.GetWrappedPolicyResults();
			var currentIndex = lastIndex - 1;

			while (wrappedResults != null)
			{
				if (wrappedResults.FirstOrDefault()?.GetResult().Errors.Any() == true)
				{
					break;
				}
				else
				{
					wrappedResults = wrappedResults.FirstOrDefault()?.GetResult().GetWrappedPolicyResults();
					currentIndex--;
				}
			}
			Exception error = wrappedResults?.FirstOrDefault()?.GetResult().Errors?.FirstOrDefault();
			return (error, currentIndex);
		}

		internal static LastPolicyResultState ToLastPolicyResultState(this PolicyResult policyResult)
		{
			return new LastPolicyResultState() { IsCanceled = policyResult?.IsCanceled, IsFailed = policyResult?.IsFailed };
		}

		internal static void HandlePolicyRuleFailure(this PolicyResult policyResult, Exception policyRuleError, bool canceled, Exception originalError)
		{
			if (!(policyRuleError is null))
			{
				if (canceled)
				{
					policyResult.SetFailedAndCanceled((OperationCanceledException)policyRuleError);
					policyResult.AddCatchBlockError(new CatchBlockException(policyRuleError, originalError, CatchBlockExceptionSource.PolicyRule));
				}
				else
				{
					policyResult.SetFailedWithCatchBlockError(policyRuleError, originalError, CatchBlockExceptionSource.PolicyRule);
				}
			}
			else
			{
				policyResult.SetFailedInner();
			}
		}
	}
}
