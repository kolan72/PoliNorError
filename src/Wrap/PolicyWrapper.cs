using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	internal abstract class PolicyWrapper : PolicyWrapperBase
	{
		protected readonly Func<CancellationToken, Task> _func;
		protected readonly Action _action;
		protected readonly FlexSyncEnumerable<PolicyDelegateResult>.IWrapper _policyHandledResults;

		private protected PolicyWrapper(Func<CancellationToken, Task> func, CancellationToken token, bool configureAwait, bool synchronizeResults = false) : base(token, configureAwait)
		{
			_policyHandledResults = new FlexSyncEnumerable<PolicyDelegateResult>(synchronizeResults);
			_func = func;
		}

		private protected PolicyWrapper(Action action, CancellationToken token, bool synchronizeResults = false) : base(token)
		{
			_policyHandledResults = new FlexSyncEnumerable<PolicyDelegateResult>(synchronizeResults);
			_action = action;
		}

		internal abstract Task HandleAsync(CancellationToken token);

		internal abstract void Handle();

		internal IEnumerable<PolicyDelegateResult> GetPolicyDelegateResultsSnapshot() => _policyHandledResults.ToList();
	}
}
