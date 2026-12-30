using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	/// <summary>
	/// A blockable workload that keeps a delegate running until the test releases it, so timeout tests are
	/// deterministic and abandoned work can be released promptly.
	/// </summary>
	internal sealed class BlockingWorkload : IDisposable
	{
		private readonly ManualResetEventSlim _gate = new ManualResetEventSlim(false);
		private readonly TaskCompletionSource<bool> _tcs = new TaskCompletionSource<bool>();

		public Action SyncAction => () => _gate.Wait();

		public Action<int> SyncActionWithParam => _ => _gate.Wait();

		public Func<int> SyncFunc => () => { _gate.Wait(); return 42; };

		public Func<int, int> SyncFuncWithParam => p => { _gate.Wait(); return p; };

		public Func<CancellationToken, Task> AsyncAction => async ct => { await _tcs.Task.ConfigureAwait(false); };

		public Func<CancellationToken, Task<int>> AsyncFunc => async ct => { await _tcs.Task.ConfigureAwait(false); return 42; };

		public Func<int, CancellationToken, Task<int>> AsyncFuncWithParam => async (p, ct) => { await _tcs.Task.ConfigureAwait(false); return p; };

		public Func<int, CancellationToken, Task> AsyncActionWithParam => async (p, ct) => { await _tcs.Task.ConfigureAwait(false); };

		public static TimeSpan ShortTimeout => TimeSpan.FromMilliseconds(40);

		public static TimeSpan LongTimeout => TimeSpan.FromSeconds(10);

		public void Release()
		{
			_gate.Set();
			_tcs.TrySetResult(true);
		}

		public void Dispose()
		{
			Release();
			_gate.Dispose();
		}
	}
}
