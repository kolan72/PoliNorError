using System;
using System.Linq.Expressions;

namespace PoliNorError
{
	/// <summary>
	/// Provides extension methods to set error filters to ITimeoutPolicyProcessor.
	/// </summary>
	public static class TimeoutPolicyProcessorErrorFiltering
	{
		/// <summary>
		/// Specifies <typeparamref name="TException"/> type- and optionally <paramref name="func"/> predicate-based filter condition for including exception to the processing by the <paramref name="timeoutPolicyProcessor"/> processor.
		/// </summary>
		/// <typeparam name="TException">A type of exception.</typeparam>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <param name="func">A predicate that an exception should satisfy.</param>
		/// <returns></returns>
		public static ITimeoutPolicyProcessor IncludeError<TException>(this ITimeoutPolicyProcessor timeoutPolicyProcessor, Func<TException, bool> func = null) where TException : Exception => timeoutPolicyProcessor.IncludeError<ITimeoutPolicyProcessor, TException>(func);

		/// <summary>
		/// Specifies <paramref name="predicate"/> predicate-based filter condition for including exception to the processing by the <paramref name="timeoutPolicyProcessor"/> processor.
		/// </summary>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <param name="predicate">A predicate that an exception should satisfy.</param>
		/// <returns></returns>
		public static ITimeoutPolicyProcessor IncludeError(this ITimeoutPolicyProcessor timeoutPolicyProcessor, Expression<Func<Exception, bool>> predicate) => timeoutPolicyProcessor.IncludeError<ITimeoutPolicyProcessor>(predicate);

		/// <summary>
		/// Specifies two types-based filter condition for including an exception in the processing performed by the <paramref name="timeoutPolicyProcessor"/> processor.
		/// </summary>
		/// <typeparam name="TException1">A type of exception.</typeparam>
		/// <typeparam name="TException2">A type of exception.</typeparam>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <returns></returns>
		public static ITimeoutPolicyProcessor IncludeErrorSet<TException1, TException2>(this ITimeoutPolicyProcessor timeoutPolicyProcessor) where TException1 : Exception where TException2 : Exception
			=> timeoutPolicyProcessor.IncludeErrorSet<ITimeoutPolicyProcessor, TException1, TException2>();

		/// <summary>
		/// Specifies the <see cref="IErrorSet"/> interface-based filter conditions for including a set of exceptions in the processing performed by the <paramref name="timeoutPolicyProcessor"/> processor.
		/// </summary>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <param name="errorSet"><see cref="IErrorSet"/></param>
		/// <returns>A processor for Timeout policy.</returns>
		public static ITimeoutPolicyProcessor IncludeErrorSet(this ITimeoutPolicyProcessor timeoutPolicyProcessor, IErrorSet errorSet)
			=> timeoutPolicyProcessor.IncludeErrorSet<ITimeoutPolicyProcessor>(errorSet);

		/// <summary>
		/// Specifies the type- and optionally <paramref name="predicate"/> predicate-based filter condition for the inner exception of a handling exception to be included in the processing by the <paramref name="timeoutPolicyProcessor"/> processor.
		/// </summary>
		/// <typeparam name="TInnerException">A type of an inner exception.</typeparam>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <param name="predicate">A predicate that an inner exception should satisfy.</param>
		/// <returns></returns>
		public static ITimeoutPolicyProcessor IncludeInnerError<TInnerException>(this ITimeoutPolicyProcessor timeoutPolicyProcessor, Func<TInnerException, bool> predicate = null) where TInnerException : Exception
			=> timeoutPolicyProcessor.IncludeInnerError<ITimeoutPolicyProcessor, TInnerException>(predicate);

		/// <summary>
		/// Specifies <typeparamref name="TException"/> type- and optionally <paramref name="func"/> predicate-based filter condition for excluding exception from the processing by the <paramref name="timeoutPolicyProcessor"/> processor.
		/// </summary>
		/// <typeparam name="TException">A type of exception.</typeparam>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <param name="func">A predicate that an exception should satisfy.</param>
		/// <returns></returns>
		public static ITimeoutPolicyProcessor ExcludeError<TException>(this ITimeoutPolicyProcessor timeoutPolicyProcessor, Func<TException, bool> func = null) where TException : Exception => timeoutPolicyProcessor.ExcludeError<ITimeoutPolicyProcessor, TException>(func);

		/// <summary>
		/// Specifies  <paramref name="predicate"/> predicate-based filter condition for excluding exception from the processing by the <paramref name="timeoutPolicyProcessor"/> processor.
		/// </summary>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <param name="predicate">A predicate that an exception should satisfy.</param>
		/// <returns></returns>
		public static ITimeoutPolicyProcessor ExcludeError(this ITimeoutPolicyProcessor timeoutPolicyProcessor, Expression<Func<Exception, bool>> predicate) => timeoutPolicyProcessor.ExcludeError<ITimeoutPolicyProcessor>(predicate);

		/// <summary>
		/// Specifies two types-based filter condition for excluding an exception from the processing performed by the <paramref name="timeoutPolicyProcessor"/> processor.
		/// </summary>
		/// <typeparam name="TException1">A type of exception.</typeparam>
		/// <typeparam name="TException2">A type of exception.</typeparam>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <returns></returns>
		public static ITimeoutPolicyProcessor ExcludeErrorSet<TException1, TException2>(this ITimeoutPolicyProcessor timeoutPolicyProcessor) where TException1 : Exception where TException2 : Exception
			=> timeoutPolicyProcessor.ExcludeErrorSet<ITimeoutPolicyProcessor, TException1, TException2>();

		/// <summary>
		/// Specifies the <see cref="IErrorSet"/> interface-based filter conditions for excluding a set of exceptions in the processing performed by the <paramref name="timeoutPolicyProcessor"/> processor.
		/// </summary>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <param name="errorSet"><see cref="IErrorSet"/></param>
		/// <returns>A processor for Timeout policy.</returns>
		public static ITimeoutPolicyProcessor ExcludeErrorSet(this ITimeoutPolicyProcessor timeoutPolicyProcessor, IErrorSet errorSet)
			=> timeoutPolicyProcessor.ExcludeErrorSet<ITimeoutPolicyProcessor>(errorSet);

		/// <summary>
		/// Specifies the type- and optionally <paramref name="predicate"/> predicate-based filter condition for the inner exception of a handling exception to be excluded from the processing by the <paramref name="timeoutPolicyProcessor"/> processor.
		/// </summary>
		/// <typeparam name="TInnerException">A type of an inner exception.</typeparam>
		/// <param name="timeoutPolicyProcessor">A processor for Timeout policy.</param>
		/// <param name="predicate">A predicate that an inner exception should satisfy.</param>
		/// <returns></returns>
		public static ITimeoutPolicyProcessor ExcludeInnerError<TInnerException>(this ITimeoutPolicyProcessor timeoutPolicyProcessor, Func<TInnerException, bool> predicate = null) where TInnerException : Exception
			=> timeoutPolicyProcessor.ExcludeInnerError<ITimeoutPolicyProcessor, TInnerException>(predicate);
	}
}
