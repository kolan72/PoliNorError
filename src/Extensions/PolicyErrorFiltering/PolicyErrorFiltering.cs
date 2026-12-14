using System;
using System.Linq.Expressions;

namespace PoliNorError.Extensions.PolicyErrorFiltering
{
	/// <summary>
	/// Provides extension methods for configuring error filters on a <see cref="Policy"/>, allowing exceptions to be included in or excluded from handling.
	/// </summary>
	public static class PolicyErrorFiltering
	{
		/// <summary>
		/// Excludes exceptions matching the specified error filter expression from handling.
		/// </summary>
		/// <typeparam name="T">The type of the policy, which must inherit from <see cref="Policy"/>.</typeparam>
		/// <param name="errorPolicy">The policy to which the excluded error filter is added.</param>
		/// <param name="handledErrorFilter">An expression that evaluates to <see langword="true"/> for exceptions that should be excluded.</param>
		/// <returns>The policy instance for method chaining.</returns>
		public static T ExcludeError<T>(this T errorPolicy, Expression<Func<Exception, bool>> handledErrorFilter) where T : Policy
		{
			errorPolicy.PolicyProcessor.AddExcludedErrorFilter(handledErrorFilter);
			return errorPolicy;
		}

		/// <summary>
		/// Excludes exceptions of type <typeparamref name="TException"/> from handling, optionally narrowed by a predicate.
		/// </summary>
		/// <typeparam name="T">The type of the policy, which must inherit from <see cref="Policy"/>.</typeparam>
		/// <typeparam name="TException">The type of exception to exclude.</typeparam>
		/// <param name="errorPolicy">The policy to which the excluded error filter is added.</param>
		/// <param name="func">A predicate that evaluates to <see langword="true"/> for exceptions that should be excluded. Can be <see langword="null"/> to exclude all exceptions of type <typeparamref name="TException"/>.</param>
		/// <returns>The policy instance for method chaining.</returns>
		public static T ExcludeError<T, TException>(this T errorPolicy, Func<TException, bool> func = null) where T : Policy where TException : Exception
		{
			errorPolicy.PolicyProcessor.AddExcludedErrorFilter(func);
			return errorPolicy;
		}

		/// <summary>
		/// Includes exceptions matching the specified error filter expression in handling.
		/// </summary>
		/// <typeparam name="T">The type of the policy, which must inherit from <see cref="Policy"/>.</typeparam>
		/// <param name="errorPolicy">The policy to which the included error filter is added.</param>
		/// <param name="handledErrorFilter">An expression that evaluates to <see langword="true"/> for exceptions that should be handled.</param>
		/// <returns>The policy instance for method chaining.</returns>
		public static T IncludeError<T>(this T errorPolicy, Expression<Func<Exception, bool>> handledErrorFilter) where T : Policy
		{
			errorPolicy.PolicyProcessor.AddIncludedErrorFilter(handledErrorFilter);
			return errorPolicy;
		}

		/// <summary>
		/// Includes exceptions of type <typeparamref name="TException"/> in handling, optionally narrowed by a predicate.
		/// </summary>
		/// <typeparam name="T">The type of the policy, which must inherit from <see cref="Policy"/>.</typeparam>
		/// <typeparam name="TException">The type of exception to include.</typeparam>
		/// <param name="errorPolicy">The policy to which the included error filter is added.</param>
		/// <param name="func">A predicate that evaluates to <see langword="true"/> for exceptions that should be handled. Can be <see langword="null"/> to include all exceptions of type <typeparamref name="TException"/>.</param>
		/// <returns>The policy instance for method chaining.</returns>
		public static T IncludeError<T, TException>(this T errorPolicy, Func<TException, bool> func = null) where T : Policy where TException : Exception
		{
			errorPolicy.PolicyProcessor.AddIncludedErrorFilter(func);
			return errorPolicy;
		}

		/// <summary>
		/// Includes an error set containing exceptions of type <typeparamref name="TException1"/> and <typeparamref name="TException2"/> in handling.
		/// </summary>
		/// <typeparam name="T">The type of the policy, which must inherit from <see cref="Policy"/>.</typeparam>
		/// <typeparam name="TException1">The first type of exception to include.</typeparam>
		/// <typeparam name="TException2">The second type of exception to include.</typeparam>
		/// <param name="errorPolicy">The policy to which the included error set is added.</param>
		/// <returns>The policy instance for method chaining.</returns>
		public static T IncludeErrorSet<T, TException1, TException2>(this T errorPolicy) where T : Policy where TException1 : Exception where TException2 : Exception
		{
			errorPolicy.PolicyProcessor.AddIncludedErrorSet<TException1, TException2>();
			return errorPolicy;
		}

		/// <summary>
		/// Includes the specified error set in handling.
		/// </summary>
		/// <typeparam name="T">The type of the policy, which must inherit from <see cref="Policy"/>.</typeparam>
		/// <param name="errorPolicy">The policy to which the included error set is added.</param>
		/// <param name="errorSet">The error set containing exception types to include.</param>
		/// <returns>The policy instance for method chaining.</returns>
		public static T IncludeErrorSet<T>(this T errorPolicy, IErrorSet errorSet) where T : Policy
		{
			errorPolicy.PolicyProcessor.AddIncludedErrorSet(errorSet);
			return errorPolicy;
		}

		/// <summary>
		/// Excludes an error set containing exceptions of type <typeparamref name="TException1"/> and <typeparamref name="TException2"/> from handling.
		/// </summary>
		/// <typeparam name="T">The type of the policy, which must inherit from <see cref="Policy"/>.</typeparam>
		/// <typeparam name="TException1">The first type of exception to exclude.</typeparam>
		/// <typeparam name="TException2">The second type of exception to exclude.</typeparam>
		/// <param name="errorPolicy">The policy to which the excluded error set is added.</param>
		/// <returns>The policy instance for method chaining.</returns>
		public static T ExcludeErrorSet<T, TException1, TException2>(this T errorPolicy) where T : Policy where TException1 : Exception where TException2 : Exception
		{
			errorPolicy.PolicyProcessor.AddExcludedErrorSet<TException1, TException2>();
			return errorPolicy;
		}

		/// <summary>
		/// Excludes the specified error set from handling.
		/// </summary>
		/// <typeparam name="T">The type of the policy, which must inherit from <see cref="Policy"/>.</typeparam>
		/// <param name="errorPolicy">The policy to which the excluded error set is added.</param>
		/// <param name="errorSet">The error set containing exception types to exclude.</param>
		/// <returns>The policy instance for method chaining.</returns>
		public static T ExcludeErrorSet<T>(this T errorPolicy, IErrorSet errorSet) where T : Policy
		{
			errorPolicy.PolicyProcessor.AddExcludedErrorSet(errorSet);
			return errorPolicy;
		}

		/// <summary>
		/// Includes inner exceptions of type <typeparamref name="TInnerException"/> in handling, optionally narrowed by a predicate.
		/// </summary>
		/// <typeparam name="T">The type of the policy, which must inherit from <see cref="Policy"/>.</typeparam>
		/// <typeparam name="TInnerException">The type of inner exception to include.</typeparam>
		/// <param name="errorPolicy">The policy to which the included inner error filter is added.</param>
		/// <param name="func">A predicate that evaluates to <see langword="true"/> for inner exceptions that should be handled. Can be <see langword="null"/> to include all inner exceptions of type <typeparamref name="TInnerException"/>.</param>
		/// <returns>The policy instance for method chaining.</returns>
		public static T IncludeInnerError<T, TInnerException>(this T errorPolicy, Func<TInnerException, bool> func = null) where T : Policy where TInnerException : Exception
		{
			errorPolicy.PolicyProcessor.AddIncludedInnerErrorFilter(func);
			return errorPolicy;
		}

		/// <summary>
		/// Excludes inner exceptions of type <typeparamref name="TInnerException"/> from handling, optionally narrowed by a predicate.
		/// </summary>
		/// <typeparam name="T">The type of the policy, which must inherit from <see cref="Policy"/>.</typeparam>
		/// <typeparam name="TInnerException">The type of inner exception to exclude.</typeparam>
		/// <param name="errorPolicy">The policy to which the excluded inner error filter is added.</param>
		/// <param name="func">A predicate that evaluates to <see langword="true"/> for inner exceptions that should be excluded. Can be <see langword="null"/> to exclude all inner exceptions of type <typeparamref name="TInnerException"/>.</param>
		/// <returns>The policy instance for method chaining.</returns>
		public static T ExcludeInnerError<T, TInnerException>(this T errorPolicy, Func<TInnerException, bool> func = null) where T : Policy where TInnerException : Exception
		{
			errorPolicy.PolicyProcessor.AddExcludedInnerErrorFilter(func);
			return errorPolicy;
		}
	}
}
