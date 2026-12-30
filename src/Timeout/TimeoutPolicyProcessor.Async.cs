using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	public sealed partial class TimeoutPolicyProcessor
	{
		///<inheritdoc cref = "ITimeoutPolicyProcessor.ExecuteAsync"/>
		public async Task<PolicyResult> ExecuteAsync(Func<CancellationToken, Task> func, bool configureAwait = false, CancellationToken token = default)
		{
			return await ExecuteAsync(func, _emptyErrorContext, configureAwait, token).ConfigureAwait(configureAwait);
		}

		/// <summary>
		/// Executes the delegate <paramref name="func"/> asynchronously with the <paramref name="param"/> argument, enforcing the timeout budget.
		/// </summary>
		/// <typeparam name="TParam">The type of the parameter of <paramref name="func"/>.</typeparam>
		/// <param name="func">The delegate to handle.</param>
		/// <param name="param">The parameter to pass to <paramref name="func"/>.</param>
		/// <param name="token"><see cref="CancellationToken"></see></param>
		/// <returns></returns>
		public Task<PolicyResult> ExecuteAsync<TParam>(Func<TParam, CancellationToken, Task> func, TParam param, CancellationToken token)
		{
			return ExecuteAsync(func, param, false, token);
		}

		/// <summary>
		/// Executes the delegate <paramref name="func"/> asynchronously with the <paramref name="param"/> argument, enforcing the timeout budget.
		/// </summary>
		/// <typeparam name="TParam">The type of the parameter of <paramref name="func"/>.</typeparam>
		/// <param name="func">The delegate to handle.</param>
		/// <param name="param">The parameter to pass to <paramref name="func"/>.</param>
		/// <param name="configureAwait">Specifies whether the asynchronous execution should attempt to continue on the captured context.</param>
		/// <param name="token"><see cref="CancellationToken"></see></param>
		/// <returns></returns>
		public async Task<PolicyResult> ExecuteAsync<TParam>(Func<TParam, CancellationToken, Task> func, TParam param, bool configureAwait = false, CancellationToken token = default)
		{
			return await ExecuteAsync(func, param, new EmptyErrorContext<TParam>(param), configureAwait, token).ConfigureAwait(configureAwait);
		}

		/// <summary>
		/// Executes the delegate <paramref name="func"/> asynchronously with an error context, enforcing the timeout budget.
		/// </summary>
		/// <typeparam name="TErrorContext">The type of the error context.</typeparam>
		/// <param name="func">The delegate to handle.</param>
		/// <param name="param">The error context value.</param>
		/// <param name="token"><see cref="CancellationToken"></see></param>
		/// <returns></returns>
		public Task<PolicyResult> ExecuteAsync<TErrorContext>(Func<CancellationToken, Task> func, TErrorContext param, CancellationToken token)
		{
			return ExecuteAsync(func, param, false, token);
		}

		/// <summary>
		/// Executes the delegate <paramref name="func"/> asynchronously with an error context, enforcing the timeout budget.
		/// </summary>
		/// <typeparam name="TErrorContext">The type of the error context.</typeparam>
		/// <param name="func">The delegate to handle.</param>
		/// <param name="param">The error context value.</param>
		/// <param name="configureAwait">Specifies whether the asynchronous execution should attempt to continue on the captured context.</param>
		/// <param name="token"><see cref="CancellationToken"></see></param>
		/// <returns></returns>
		public async Task<PolicyResult> ExecuteAsync<TErrorContext>(Func<CancellationToken, Task> func, TErrorContext param, bool configureAwait = false, CancellationToken token = default)
		{
			var emptyContext = new EmptyErrorContext<TErrorContext>(param);
			return await ExecuteAsync(func, (EmptyErrorContext)emptyContext, configureAwait, token).ConfigureAwait(configureAwait);
		}

		private async Task<PolicyResult> ExecuteAsync<TParam>(Func<TParam, CancellationToken, Task> func, TParam param, EmptyErrorContext emptyErrorContext, bool configureAwait = false, CancellationToken token = default)
		{
			if (func == null)
				return new PolicyResult().WithNoDelegateException();

			var result = PolicyResult.InitByConfigureAwait(configureAwait);

			if (token.IsCancellationRequested)
			{
				result.SetCanceledEarly();
				return result;
			}

			result.SetExecuted();

			var timedOut = false;
			try
			{
				var funcTask = func(param, token);
				var delayTask = Task.Delay(_timeout, token);
				if (await Task.WhenAny(funcTask, delayTask).ConfigureAwait(configureAwait) == delayTask)
				{
					timedOut = true;
					ObserveAbandonedTask(funcTask);
				}
				else
				{
					await funcTask.ConfigureAwait(configureAwait);
					result.SetOk();
				}
			}
			catch (OperationCanceledException oe) when (token.IsCancellationRequested)
			{
				result.SetFailedAndCanceled(oe);
			}
			catch (Exception ex) when (!ShouldPropagateFilterUnsatisfied(ErrorFilter.GetCanHandle(), ex, false, result, out bool filterAccepted))
			{
				if (filterAccepted)
				{
					await TryHandleByEvaluatingRuleThenProcessExceptionAsync(
						ex,
						result,
						emptyErrorContext,
						AsyncPolicyRule<Unit>.Default,
						ErrorProcessingCancellationEffect.Propagate,
						configureAwait,
						token)
						.ConfigureAwait(configureAwait);
					if (_failedIfError)
					{
						result.SetFailedInner();
					}
				}
			}

			if (timedOut)
			{
				await HandleTimeoutAsync(result, emptyErrorContext, configureAwait, token).ConfigureAwait(configureAwait);
			}
			return result;
		}

		private async Task<PolicyResult> ExecuteAsync(Func<CancellationToken, Task> func, EmptyErrorContext emptyErrorContext, bool configureAwait = false, CancellationToken token = default)
		{
			if (func == null)
				return new PolicyResult().WithNoDelegateException();

			var result = PolicyResult.InitByConfigureAwait(configureAwait);

			if (token.IsCancellationRequested)
			{
				result.SetCanceledEarly();
				return result;
			}

			result.SetExecuted();

			var timedOut = false;
			try
			{
				var funcTask = func(token);
				var delayTask = Task.Delay(_timeout, token);
				if (await Task.WhenAny(funcTask, delayTask).ConfigureAwait(configureAwait) == delayTask)
				{
					timedOut = true;
					ObserveAbandonedTask(funcTask);
				}
				else
				{
					await funcTask.ConfigureAwait(configureAwait);
					result.SetOk();
				}
			}
			catch (OperationCanceledException oe) when (token.IsCancellationRequested)
			{
				result.SetFailedAndCanceled(oe);
			}
			catch (Exception ex) when (!ShouldPropagateFilterUnsatisfied(ErrorFilter.GetCanHandle(), ex, false, result, out bool filterAccepted))
			{
				if (filterAccepted)
				{
					await TryHandleByEvaluatingRuleThenProcessExceptionAsync(
						ex,
						result,
						emptyErrorContext,
						AsyncPolicyRule<Unit>.Default,
						ErrorProcessingCancellationEffect.Propagate,
						configureAwait,
						token)
						.ConfigureAwait(configureAwait);
					if (_failedIfError)
					{
						result.SetFailedInner();
					}
				}
			}

			if (timedOut)
			{
				await HandleTimeoutAsync(result, emptyErrorContext, configureAwait, token).ConfigureAwait(configureAwait);
			}
			return result;
		}

		///<inheritdoc cref = "ITimeoutPolicyProcessor.ExecuteAsync{T}"/>
		public async Task<PolicyResult<T>> ExecuteAsync<T>(Func<CancellationToken, Task<T>> func, bool configureAwait = false, CancellationToken token = default)
		{
			return await ExecuteAsync(func, _emptyErrorContext, configureAwait, token).ConfigureAwait(configureAwait);
		}

		/// <summary>
		/// Executes the delegate <paramref name="func"/> asynchronously with the <paramref name="param"/> argument, enforcing the timeout budget.
		/// </summary>
		/// <typeparam name="TParam">The type of the parameter of <paramref name="func"/>.</typeparam>
		/// <typeparam name="T">The type of the result.</typeparam>
		/// <param name="func">The delegate to handle.</param>
		/// <param name="param">The parameter to pass to <paramref name="func"/>.</param>
		/// <param name="token"><see cref="CancellationToken"></see></param>
		/// <returns></returns>
		public Task<PolicyResult<T>> ExecuteAsync<TParam, T>(Func<TParam, CancellationToken, Task<T>> func, TParam param, CancellationToken token)
		{
			return ExecuteAsync(func, param, false, token);
		}

		/// <summary>
		/// Executes the delegate <paramref name="func"/> asynchronously with the <paramref name="param"/> argument, enforcing the timeout budget.
		/// </summary>
		/// <typeparam name="TParam">The type of the parameter of <paramref name="func"/>.</typeparam>
		/// <typeparam name="T">The type of the result.</typeparam>
		/// <param name="func">The delegate to handle.</param>
		/// <param name="param">The parameter to pass to <paramref name="func"/>.</param>
		/// <param name="configureAwait">Specifies whether the asynchronous execution should attempt to continue on the captured context.</param>
		/// <param name="token"><see cref="CancellationToken"></see></param>
		/// <returns></returns>
		public async Task<PolicyResult<T>> ExecuteAsync<TParam, T>(Func<TParam, CancellationToken, Task<T>> func, TParam param, bool configureAwait = false, CancellationToken token = default)
		{
			return await ExecuteAsync(func, param, new EmptyErrorContext<TParam>(param), configureAwait, token).ConfigureAwait(configureAwait);
		}

		/// <summary>
		/// Executes the delegate <paramref name="func"/> asynchronously with an error context, enforcing the timeout budget.
		/// </summary>
		/// <typeparam name="TErrorContext">The type of the error context.</typeparam>
		/// <typeparam name="T">The type of the result.</typeparam>
		/// <param name="func">The delegate to handle.</param>
		/// <param name="param">The error context value.</param>
		/// <param name="token"><see cref="CancellationToken"></see></param>
		/// <returns></returns>
		public Task<PolicyResult<T>> ExecuteAsync<TErrorContext, T>(Func<CancellationToken, Task<T>> func, TErrorContext param, CancellationToken token)
		{
			return ExecuteAsync(func, param, false, token);
		}

		/// <summary>
		/// Executes the delegate <paramref name="func"/> asynchronously with an error context, enforcing the timeout budget.
		/// </summary>
		/// <typeparam name="TErrorContext">The type of the error context.</typeparam>
		/// <typeparam name="T">The type of the result.</typeparam>
		/// <param name="func">The delegate to handle.</param>
		/// <param name="param">The error context value.</param>
		/// <param name="configureAwait">Specifies whether the asynchronous execution should attempt to continue on the captured context.</param>
		/// <param name="token"><see cref="CancellationToken"></see></param>
		/// <returns></returns>
		public async Task<PolicyResult<T>> ExecuteAsync<TErrorContext, T>(Func<CancellationToken, Task<T>> func, TErrorContext param, bool configureAwait = false, CancellationToken token = default)
		{
			var emptyContext = new EmptyErrorContext<TErrorContext>(param);
			return await ExecuteAsync(func, (EmptyErrorContext)emptyContext, configureAwait, token).ConfigureAwait(configureAwait);
		}

		private async Task<PolicyResult<T>> ExecuteAsync<TParam, T>(Func<TParam, CancellationToken, Task<T>> func, TParam param, EmptyErrorContext emptyErrorContext, bool configureAwait = false, CancellationToken token = default)
		{
			if (func == null)
				return new PolicyResult<T>().WithNoDelegateException();

			var result = PolicyResult<T>.InitByConfigureAwait(configureAwait);

			if (token.IsCancellationRequested)
			{
				result.SetCanceledEarly();
				return result;
			}

			result.SetExecuted();

			var timedOut = false;
			try
			{
				var funcTask = func(param, token);
				var delayTask = Task.Delay(_timeout, token);
				if (await Task.WhenAny(funcTask, delayTask).ConfigureAwait(configureAwait) == delayTask)
				{
					timedOut = true;
					ObserveAbandonedTask(funcTask);
				}
				else
				{
					var resAction = await funcTask.ConfigureAwait(configureAwait);
					result.SetResult(resAction);
					result.SetOk();
				}
			}
			catch (OperationCanceledException oe) when (token.IsCancellationRequested)
			{
				result.SetFailedAndCanceled(oe);
			}
			catch (Exception ex) when (!ShouldPropagateFilterUnsatisfied(ErrorFilter.GetCanHandle(), ex, false, result, out bool filterAccepted))
			{
				if (filterAccepted)
				{
					await TryHandleByEvaluatingRuleThenProcessExceptionAsync(
						ex,
						result,
						emptyErrorContext,
						AsyncPolicyRule<Unit>.Default,
						ErrorProcessingCancellationEffect.Propagate,
						configureAwait,
						token)
						.ConfigureAwait(configureAwait);
					if (_failedIfError)
					{
						result.SetFailedInner();
					}
				}
			}

			if (timedOut)
			{
				await HandleTimeoutAsync(result, emptyErrorContext, configureAwait, token).ConfigureAwait(configureAwait);
			}
			return result;
		}

		private async Task<PolicyResult<T>> ExecuteAsync<T>(Func<CancellationToken, Task<T>> func, EmptyErrorContext emptyErrorContext, bool configureAwait = false, CancellationToken token = default)
		{
			if (func == null)
				return new PolicyResult<T>().WithNoDelegateException();

			var result = PolicyResult<T>.InitByConfigureAwait(configureAwait);

			if (token.IsCancellationRequested)
			{
				result.SetCanceledEarly();
				return result;
			}

			result.SetExecuted();

			var timedOut = false;
			try
			{
				var funcTask = func(token);
				var delayTask = Task.Delay(_timeout, token);
				if (await Task.WhenAny(funcTask, delayTask).ConfigureAwait(configureAwait) == delayTask)
				{
					timedOut = true;
					ObserveAbandonedTask(funcTask);
				}
				else
				{
					var resAction = await funcTask.ConfigureAwait(configureAwait);
					result.SetResult(resAction);
					result.SetOk();
				}
			}
			catch (OperationCanceledException oe) when (token.IsCancellationRequested)
			{
				result.SetFailedAndCanceled(oe);
			}
			catch (Exception ex) when (!ShouldPropagateFilterUnsatisfied(ErrorFilter.GetCanHandle(), ex, false, result, out bool filterAccepted))
			{
				if (filterAccepted)
				{
					await TryHandleByEvaluatingRuleThenProcessExceptionAsync(
						ex,
						result,
						emptyErrorContext,
						AsyncPolicyRule<Unit>.Default,
						ErrorProcessingCancellationEffect.Propagate,
						configureAwait,
						token)
						.ConfigureAwait(configureAwait);
					if (_failedIfError)
					{
						result.SetFailedInner();
					}
				}
			}

			if (timedOut)
			{
				await HandleTimeoutAsync(result, emptyErrorContext, configureAwait, token).ConfigureAwait(configureAwait);
			}
			return result;
		}
	}
}
