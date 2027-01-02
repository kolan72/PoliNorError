using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace PoliNorError
{
	/// <summary>
	/// Stores execution results after calling the policy's non-generic <see cref="IPolicyBase.Handle"/> or <see cref="IPolicyBase.HandleAsync"/> methods.
	/// </summary>
	public class PolicyResult
	{
		private readonly FlexSyncEnumerable<Exception> _errors;
		private readonly FlexSyncEnumerable<CatchBlockException> _catchBlockErrors;
		private readonly FlexSyncEnumerable<PolicyResultHandlingException> _handleResultErrors;

		private Exception _unprocessedError;
		private Exception _lastError;

		internal bool _executed;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static PolicyResult ForSync() => new PolicyResult();

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static PolicyResult ForSync(int errorCapacity) => new PolicyResult(false, errorCapacity);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static PolicyResult ForNotSync() => new PolicyResult(true);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static PolicyResult ForNotSync(int errorCapacity) => new PolicyResult(true, errorCapacity);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static PolicyResult InitByConfigureAwait(bool configureAwait) => !configureAwait ? ForNotSync() : ForSync();

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static PolicyResult InitByConfigureAwait(bool configureAwait, int errorCapacity) => !configureAwait ? ForNotSync(errorCapacity) : ForSync(errorCapacity);

		/// <summary>
		/// Creates <see cref="PolicyResult"/>.
		/// </summary>
		/// <param name="forAsync">Indicates whether PolicyResult was created to store the results of handling sync or async delegate.</param>
		/// <param name="errorCapacity">Initial capacity for the <see cref="Errors"/> collection storage.</param>
		public PolicyResult(bool forAsync = false, int errorCapacity = 0)
		{
			Async = forAsync;
			_errors = new FlexSyncEnumerable<Exception>(forAsync, errorCapacity);
			FailedReason = PolicyResultFailedReason.None;
			_catchBlockErrors = new FlexSyncEnumerable<CatchBlockException>(forAsync);
			_handleResultErrors = new FlexSyncEnumerable<PolicyResultHandlingException>(forAsync);
		}

		/// <summary>
		/// Represents the collection of <see cref="Exception"/>s where the exception is stored by default.
		/// </summary>
		public IEnumerable<Exception> Errors => _errors;

		/// <summary>
		/// Indicates whether error storage is customised.
		/// </summary>
		public bool ErrorsNotUsed { get; internal set; }

		/// <summary>
		/// Collection of <see cref="CatchBlockException"/> exceptions.
		/// </summary>
		public IEnumerable<CatchBlockException> CatchBlockErrors => _catchBlockErrors;

		/// <summary>
		/// Collection of <see cref="PolicyResultHandlingException"/> exceptions.
		/// </summary>
		public IEnumerable<PolicyResultHandlingException> PolicyResultHandlingErrors => _handleResultErrors;

		/// <summary>
		/// Sets the <see cref="IsFailed"/> property to <see langword="true"/>.
		/// </summary>
		public void SetFailed()
		{
			if (!IsFailed)
			{
				IsFailed = true;
			}
		}

		/// <summary>
		///  Indicates successful handling.
		/// </summary>
		public bool IsSuccess => !IsFailed && !IsCanceled;

		/// <summary>
		/// Indicates that, despite errors during the handling, the policy handled the delegate successfully.
		/// </summary>
		public bool IsPolicySuccess => !NoError && IsSuccess;

		/// <summary>
		/// Indicates whether the handling was canceled.
		/// </summary>
		public bool IsCanceled { get; protected set; }

		/// <summary>
		/// Indicates that there were no exceptions at all when the delegate was called.
		/// </summary>
		public bool NoError { get; protected set; }

		/// <summary>
		/// Indicates failed handling.
		/// </summary>
		public bool IsFailed { get; protected set; }

		///<inheritdoc cref = "PolicyResultFailedReason"/>
		public PolicyResultFailedReason FailedReason { get; internal set; }

		/// <summary>
		/// Indicates that error filter conditions have not been satisfied.
		/// </summary>
		/// <remarks>
		/// Set to <see langword="true"/> only when the error filter predicate ran and rejected the exception.
		/// It is <b>not</b> set when the predicate itself throws - in that case inspect
		/// <see cref="CatchBlockErrors"/> for an entry whose
		/// <see cref="CatchBlockException.ExceptionSource"/> is
		/// <see cref="CatchBlockExceptionSource.ErrorFilter"/> (with <see cref="CatchBlockException.IsCritical"/>
		/// equal to <see langword="true"/>).
		/// Either way the result is <see cref="IsFailed"/> with
		/// <see cref="PolicyResultFailedReason.PolicyProcessorFailed"/>.
		/// </remarks>
		public bool ErrorFilterUnsatisfied { get; internal set; }

		/// <summary>
		/// Represents an exception that was not handled correctly within the catch block. To find out the failed reason, see the <see cref="FailedReason "/> property.
		/// </summary>
		public Exception UnprocessedError
		{
			get { return _unprocessedError ?? ((IsFailed && (FailedReason == PolicyResultFailedReason.DelegateIsNull || FailedReason == PolicyResultFailedReason.PolicyProcessorFailed || FailedReason == PolicyResultFailedReason.UnhandledError || FailedReason == PolicyResultFailedReason.ExecutionDenied || FailedReason == PolicyResultFailedReason.Timeout))
														? LastError
														: null); }
			internal set { _unprocessedError = value; }
		}

		/// <summary>
		/// Gets the last exception passed to the <see cref="AddError(Exception)"/> method.
		/// </summary>
		public Exception LastError => _lastError;

		/// <summary>
		/// An exception in itself or wrapped in the AggregateException caused the processing to break with the <see cref="IsFailed"/>property equaling true.
		/// </summary>
		public Exception CriticalError => CatchBlockErrors.FirstOrDefault(ce => ce.IsCritical)?.ProcessingException;

		/// <summary>
		/// Contains the collection of <see cref="PolicyDelegateResult"/> results of wrapping a policy or <see cref="PolicyCollection"/> collection by the policy
		/// that gives rise to this <see cref="PolicyResult"/> result.
		/// </summary>
		public IEnumerable<PolicyDelegateResult> WrappedPolicyResults { get; internal set; }

		/// <summary>
		/// Represents the name of the policy whose results this PolicyResult contains.
		/// </summary>
		public string PolicyName { get; internal set; }

		/// <summary>
		/// Represents the index of the PolicyResult handler that set <see cref="PolicyResult.IsFailed"/> property to true.
		/// </summary>
		public int FailedHandlerIndex { get; internal set; } = -1;

		/// <summary>
		/// Gets the exception thrown during policy execution when cancellation occurred.
		/// </summary>
		public OperationCanceledException PolicyCanceledError { get; internal set; }

		/// <summary>
		/// Gets the wrapped policy execution status.
		/// </summary>
		/// <remarks>
		/// The status is determined by:
		/// <list type="number">
		///   <item><description>Returns <see cref="WrappedPolicyStatus.NotExecuted"/> if wrapping policy was not executed</description></item>
		///   <item><description>Otherwise checks the (last) wrapped policy result status</description></item>
		///   <item><description>Returns <see cref="WrappedPolicyStatus.None"/> if no wrapped policy exists</description></item>
		/// </list>
		/// </remarks>
		/// <value>
		/// The computed <see cref="WrappedPolicyStatus"/>.
		/// </value>
		public WrappedPolicyStatus WrappedStatus
		{
			get
			{
				if (Status == PolicyStatus.NotExecuted)
				{
					return WrappedPolicyStatus.NotExecuted;
				}

				var lastWrappedResultStatus = GetLastWrappedPolicyResult()?.Status?.Status?.Status;
				if (lastWrappedResultStatus is null)
				{
					return WrappedPolicyStatus.None;
				}

				switch ((PolicyResultStatus)lastWrappedResultStatus.Value)
				{
					case PolicyResultStatus.NoError:
						return WrappedPolicyStatus.NoError;
					case PolicyResultStatus.PolicySuccess:
						return WrappedPolicyStatus.PolicySuccess;
					case PolicyResultStatus.Canceled:
						return WrappedPolicyStatus.Canceled;
					case PolicyResultStatus.Failed:
						return WrappedPolicyStatus.Failed;
					case PolicyResultStatus.FailedWithCancellation:
						return WrappedPolicyStatus.FailedWithCancellation;
					case PolicyResultStatus.NotExecuted:
						return WrappedPolicyStatus.NotExecuted;
					default:
						return WrappedPolicyStatus.None;
				}
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void SetFailedInner(PolicyResultFailedReason failedReason = PolicyResultFailedReason.PolicyProcessorFailed)
		{
			IsFailed = true;
			FailedReason = failedReason;
		}

		protected void SetErrors(IEnumerable<Exception> exceptions)
		{
			throw new NotImplementedException();
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void AddError(Exception exception)
		{
			_errors.Add(exception);
			_lastError = exception;
		}

		// Swaps a recorded error in place (used by TimeoutPolicy to replace its internal
		// marker exception with the public TimeoutRejectedException before the result is exposed).
		internal bool ReplaceError(Exception oldError, Exception newError)
		{
			if (!_errors.Replace(oldError, newError))
			{
				return false;
			}
			if (ReferenceEquals(_lastError, oldError))
			{
				_lastError = newError;
			}
			if (ReferenceEquals(_unprocessedError, oldError))
			{
				_unprocessedError = newError;
			}
			return true;
		}

		internal void SetTimeoutFailed(Exception timeoutException, Exception markerToReplace)
		{
			if (markerToReplace is null || !ReplaceError(markerToReplace, timeoutException))
			{
				AddError(timeoutException);
			}
			ErrorFilterUnsatisfied = false;
			IsCanceled = false;
			PolicyCanceledError = null;
			NoError = false;
			IsFailed = true;
			FailedReason = PolicyResultFailedReason.Timeout;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void AddCatchBlockError(CatchBlockException catchBlockException)
		{
			_catchBlockErrors.Add(catchBlockException);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void AddCatchBlockErrors(IEnumerable<CatchBlockException> catchBlockExceptions)
		{
			_catchBlockErrors.AddRange(catchBlockExceptions);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void AddHandleResultError(PolicyResultHandlingException handlePolicyResultException)
		{
			_handleResultErrors.Add(handlePolicyResultException);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void AddHandleResultErrors(IEnumerable<PolicyResultHandlingException> handlePolicyResultExceptions)
		{
			_handleResultErrors.AddRange(handlePolicyResultExceptions);
		}

		internal void SaveFilterCatchAndMarkFailed(Exception ex, Exception filterError)
		{
			if (!(filterError is null))
			{
				// The filter predicate itself threw: the exception was never classified.
				AddCatchBlockError(new CatchBlockException(filterError, ex, CatchBlockExceptionSource.ErrorFilter, true));
				SetFailedInner();
			}
			else
			{
				SetFailedAndFilterUnsatisfied();
			}
			AddError(ex);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void SetOk()
		{
			NoError = true;
		}

#pragma warning disable S1133 // Deprecated code should be removed
		[Obsolete("This method is obsolete")]
#pragma warning restore S1133 // Deprecated code should be removed
		internal void SetFailedAndCanceled()
		{
			SetCanceled();
			SetFailedInner();
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void SetFailedAndCanceled(OperationCanceledException exception)
		{
			SetCanceled();
			SetFailedInner();
			PolicyCanceledError = exception;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void SetFailedAndFilterUnsatisfied()
		{
			ErrorFilterUnsatisfied = true;
			SetFailedInner();
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void SetCanceled()
		{
			IsCanceled = true;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void SetCanceledEarly()
		{
			IsCanceled = true;
			NoError = true;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void SetExecuted()
		{
			_executed = true;
		}

		internal bool Async { get; }

		internal PolicyStatus Status
		{
			get
			{
				if (!_executed && !NoError && !IsFailed && !IsCanceled)
				{
					return PolicyStatus.NotExecuted;
				}
				else if (IsFailed)
				{
					if (IsCanceled)
						return PolicyStatus.FailedWithCancellation;
					else
						return PolicyStatus.Failed;
				}
				else if (IsCanceled)
				{
					return PolicyStatus.Canceled;
				}
				else if (NoError)
				{
					return PolicyStatus.NoError;
				}
				else
				{
					return PolicyStatus.PolicySuccess;
				}
			}
		}

		internal virtual PolicyResult GetLastWrappedPolicyResult()
		{
			return WrappedPolicyResults?.LastOrDefault()?.Result;
		}

		internal virtual IEnumerable<PolicyDelegateResultBase> GetWrappedPolicyResults() => WrappedPolicyResults;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void SetResultBasedOnCancellation(OperationCanceledException oe)
		{
			if (oe is null)
			{
				SetOk();
			}
			else
			{
				SetFailedAndCanceled(oe);
			}
		}
	}

	/// <summary>
	/// Stores execution results after calling the policy's generic <see cref="IPolicyBase.Handle{T}"/> or <see cref="IPolicyBase.HandleAsync{T}"/> methods.
	/// </summary>
	/// <typeparam name="T">Type of result.</typeparam>
	public class PolicyResult<T> : PolicyResult
	{
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static new PolicyResult<T> ForSync() => new PolicyResult<T>();

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static new PolicyResult<T> ForSync(int errorCapacity) => new PolicyResult<T>(false, errorCapacity);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static new PolicyResult<T> ForNotSync() => new PolicyResult<T>(true);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static new PolicyResult<T> ForNotSync(int errorCapacity) => new PolicyResult<T>(true, errorCapacity);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static new PolicyResult<T> InitByConfigureAwait(bool configureAwait) => !configureAwait ? ForNotSync() : ForSync();

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static new PolicyResult<T> InitByConfigureAwait(bool configureAwait, int errorCapacity) => !configureAwait ? ForNotSync(errorCapacity) : ForSync(errorCapacity);

		///<inheritdoc cref = "PolicyResult(bool, int)"/>
		public PolicyResult(bool forAsync = false, int errorCapacity = 0) : base(forAsync, errorCapacity){}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void SetResult(T result)
		{
			Result = result;
		}

		/// <summary>
		/// Contains the result of the delegate handling.
		/// </summary>
		public T Result { get; private set; }

		/// <summary>
		/// Contains the collection of <see cref="PolicyDelegateResult{T}"/> results of wrapping a policy or <see cref="PolicyCollection"/> collection by the policy
		/// that gives rise to this <see cref="PolicyResult{T}"/> result.
		/// </summary>
		public new IEnumerable<PolicyDelegateResult<T>> WrappedPolicyResults { get; internal set; }

		internal override PolicyResult GetLastWrappedPolicyResult()
		{
			return WrappedPolicyResults?.LastOrDefault()?.Result;
		}

		internal override IEnumerable<PolicyDelegateResultBase> GetWrappedPolicyResults() => WrappedPolicyResults;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void SetResultBasedOnCancellation(OperationCanceledException oe, T result)
		{
			if (oe is null)
			{
				SetOk();
				SetResult(result);
			}
			else
			{
				SetFailedAndCanceled(oe);
			}
		}
	}

	/// <summary>
	/// Represents the reason why the <see cref="PolicyResult.IsFailed"/> property was set to <see langword="true"/>.
	/// </summary>
	public enum PolicyResultFailedReason
	{
		/// <summary>
		/// Default value.
		/// </summary>
		None,
		/// <summary>
		/// The delegate to handle is null.
		/// </summary>
		DelegateIsNull,
		/// <summary>
		/// The <see cref="PolicyResult.IsFailed"/> property was set to <see langword="true"/> during processing by a policy processor.
		/// </summary>
		PolicyProcessorFailed,
		/// <summary>
		/// The <see cref="PolicyResult.IsFailed"/> property was set to <see langword="true"/> by a PolicyResult handler.
		/// </summary>
		PolicyResultHandlerFailed,
		/// <summary>
		/// Policy  (re-)throws exception.
		/// </summary>
		UnhandledError,
		/// <summary>
		/// The policy passed to a pipeline is not one of the supported policy types.
		/// </summary>
		UnsupportedPolicy,
		/// <summary>
		/// The policy declined to execute the delegate (for example, no rate-limit permit was available
		/// or the circuit of a <see cref="CircuitBreakerPolicy"/> was open).
		/// The policy itself ran and returned a failed result.
		/// In sequential policy chains a result with this reason stops the chain:
		/// remaining policies are not executed.
		/// </summary>
		ExecutionDenied,
		/// <summary>
		/// The deadline of a <see cref="TimeoutPolicy"/> expired before the delegate completed.
		/// The policy itself ran and returned a failed result whose error is a
		/// <see cref="TimeoutRejectedException"/>. Unlike <see cref="ExecutionDenied"/>,
		/// a result with this reason does not stop a sequential policy chain.
		/// </summary>
		Timeout
	}

	internal class PolicyStatus
	{
		public static readonly PolicyStatus NotExecuted = new PolicyStatus(ResultStatusValue.NotExecuted);
		public static readonly PolicyStatus NoError = new PolicyStatus(ResultStatusValue.NoError);
		public static readonly PolicyStatus PolicySuccess = new PolicyStatus(ResultStatusValue.PolicySuccess);
		public static readonly PolicyStatus Failed = new PolicyStatus(ResultStatusValue.Failed);
		public static readonly PolicyStatus Canceled = new PolicyStatus(ResultStatusValue.Canceled);
		public static readonly PolicyStatus FailedWithCancellation = new PolicyStatus(ResultStatusValue.FailedWithCancellation);

		internal PolicyStatus(ResultStatusValue resultStatus)
		{
			Status = resultStatus;
		}

		internal ResultStatusValue Status { get; }
	}

	/// <summary>
	/// Represents possible status values for wrapped policy executions.
	/// </summary>
	public class WrappedPolicyStatus
	{
		/// <summary>Indicates that the policy was not executed.</summary>
		public static readonly WrappedPolicyStatus NotExecuted = new WrappedPolicyStatus(ResultStatusValue.NotExecuted);

		/// <summary>Indicates that the execution completed without errors.</summary>
		public static readonly WrappedPolicyStatus NoError = new WrappedPolicyStatus(ResultStatusValue.NoError);

		/// <summary>Indicates that the policy executed successfully.</summary>
		public static readonly WrappedPolicyStatus PolicySuccess = new WrappedPolicyStatus(ResultStatusValue.PolicySuccess);

		/// <summary>Indicates that the policy execution failed.</summary>
		public static readonly WrappedPolicyStatus Failed = new WrappedPolicyStatus(ResultStatusValue.Failed);

		/// <summary>Indicates that the execution was canceled.</summary>
		public static readonly WrappedPolicyStatus Canceled = new WrappedPolicyStatus(ResultStatusValue.Canceled);

		/// <summary>Indicates that the policy execution failed due to cancellation.</summary>
		public static readonly WrappedPolicyStatus FailedWithCancellation = new WrappedPolicyStatus(ResultStatusValue.FailedWithCancellation);

		/// <summary>Indicates that no wrapped policy is present.</summary>
		public static readonly WrappedPolicyStatus None = new WrappedPolicyStatus(ResultStatusValue.NoneWrapped);

		internal WrappedPolicyStatus(ResultStatusValue resultStatus)
		{
			Status = resultStatus;
		}

		internal ResultStatusValue Status { get; }
	}

	internal class ResultStatusValue : IEquatable<ResultStatusValue>
	{
		public static readonly ResultStatusValue NotExecuted = new ResultStatusValue(PolicyResultStatus.NotExecuted);
		public static readonly ResultStatusValue NoError = new ResultStatusValue(PolicyResultStatus.NoError);
		public static readonly ResultStatusValue PolicySuccess = new ResultStatusValue(PolicyResultStatus.PolicySuccess);
		public static readonly ResultStatusValue Failed = new ResultStatusValue(PolicyResultStatus.Failed);
		public static readonly ResultStatusValue Canceled = new ResultStatusValue(PolicyResultStatus.Canceled);
		public static readonly ResultStatusValue FailedWithCancellation = new ResultStatusValue(PolicyResultStatus.FailedWithCancellation);

		public static readonly ResultStatusValue NoneWrapped = new ResultStatusValue(WrappedPolicyResultStatusPart.None);

		internal ResultStatusValue(PolicyResultStatus resultStatus)
		{
			Status = (int)resultStatus;
		}

		internal ResultStatusValue(WrappedPolicyResultStatusPart wrappedPolicyStatus)
		{
			Status = ((int)wrappedPolicyStatus + 1) * 100;
		}

		internal ResultStatusValue(int status)
		{
			Status = status;
		}

		internal int Status { get; }

		public bool Equals(ResultStatusValue other) => Status == other.Status;

		public override bool Equals(object obj) => obj is ResultStatusValue s && Equals(s);
		public override int GetHashCode() => Status.GetHashCode();

		public static bool operator ==(ResultStatusValue left, ResultStatusValue right) =>
			left.Equals(right);

		public static bool operator !=(ResultStatusValue left, ResultStatusValue right) =>
			!left.Equals(right);
	}

	internal enum PolicyResultStatus
	{
		NotExecuted = 0,
		NoError,
		PolicySuccess,
		Failed,
		Canceled,
		FailedWithCancellation
	}

	internal enum WrappedPolicyResultStatusPart
	{
		None = 0
	}
}
