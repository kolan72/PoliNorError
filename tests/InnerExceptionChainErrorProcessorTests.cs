using NUnit.Framework;
using NUnit.Framework.Legacy;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	public class InnerExceptionChainErrorProcessorTests
	{
		private readonly Exception testException = new Exception("Test exception");
		private readonly ProcessingErrorInfo testErrorInfo = new ProcessingErrorInfo(new ProcessingErrorContext());

		[Test]
		public void Should_InnerExceptionChainErrorProcessor_Action_Sync_Walk_Entire_Chain()
		{
			var outer = CreateChain(out var middle, out var inner);
			var visited = new List<Exception>();
			var infos = new List<ProcessingErrorInfo>();
			var tokens = new List<CancellationToken>();

			using (var cts = new CancellationTokenSource())
			{
				var processor = new InnerExceptionChainErrorProcessor((ex, info, token) =>
				{
					visited.Add(ex);
					infos.Add(info);
					tokens.Add(token);
				});

				var result = processor.Process(outer, testErrorInfo, cts.Token);

				Assert.That(result, Is.SameAs(outer));
				Assert.That(visited, Is.EqualTo(new[] { outer, middle, inner }));
				Assert.That(infos, Has.All.SameAs(testErrorInfo));
				Assert.That(tokens, Has.All.EqualTo(cts.Token));
			}
		}

		[Test]
		public async Task Should_InnerExceptionChainErrorProcessor_Action_ProcessAsync_Runs_Synchronously()
		{
			var outer = CreateChain(out var middle, out var inner);
			var visited = new List<Exception>();
			var infos = new List<ProcessingErrorInfo>();

			var processor = new InnerExceptionChainErrorProcessor((ex, info) =>
			{
				visited.Add(ex);
				infos.Add(info);
			});

			var task = processor.ProcessAsync(outer, testErrorInfo);
			Assert.That(task.IsCompleted, Is.True);

			var result = await task;

			Assert.That(result, Is.SameAs(outer));
			Assert.That(visited, Is.EqualTo(new[] { outer, middle, inner }));
			Assert.That(infos, Has.All.SameAs(testErrorInfo));
		}

		[Test]
		public async Task Should_InnerExceptionChainErrorProcessor_Func_ProcessAsync_Awaits_Every_Chain_Item()
		{
			var outer = CreateChain(out var middle, out var inner);
			var visited = new List<Exception>();
			var infos = new List<ProcessingErrorInfo>();
			var tokens = new List<CancellationToken>();
			var awaitedCount = 0;

			async Task func(Exception ex, ProcessingErrorInfo info, CancellationToken token)
			{
				visited.Add(ex);
				infos.Add(info);
				tokens.Add(token);
				await Task.Delay(1);
				awaitedCount++;
			}

			using (var cts = new CancellationTokenSource())
			{
				var processor = new InnerExceptionChainErrorProcessor(func);

				var result = await processor.ProcessAsync(outer, testErrorInfo, false, cts.Token);

				Assert.That(result, Is.SameAs(outer));
				Assert.That(visited, Is.EqualTo(new[] { outer, middle, inner }));
				Assert.That(infos, Has.All.SameAs(testErrorInfo));
				Assert.That(tokens, Has.All.EqualTo(cts.Token));
				ClassicAssert.AreEqual(3, awaitedCount);
			}
		}

		[Test]
		public void Should_InnerExceptionChainErrorProcessor_Func_Sync_Process_Walk_Entire_Chain()
		{
			var outer = CreateChain(out _, out _);
			var count = 0;

			async Task func(Exception _, ProcessingErrorInfo __)
			{
				await Task.Delay(1);
				count++;
			}

			var processor = new InnerExceptionChainErrorProcessor(func);

			var result = processor.Process(outer, testErrorInfo);

			Assert.That(result, Is.SameAs(outer));
			ClassicAssert.AreEqual(3, count);
		}

		[Test]
		public void Should_InnerExceptionChainErrorProcessor_Single_Level_Exception_Invoked_Once()
		{
			var count = 0;
			var processor = new InnerExceptionChainErrorProcessor((_, __) => count++);

			var result = processor.Process(testException, testErrorInfo);

			Assert.That(result, Is.SameAs(testException));
			ClassicAssert.AreEqual(1, count);
		}

		[Test]
		public async Task Should_InnerExceptionChainErrorProcessor_Null_Error_No_Invocation()
		{
			var count = 0;
			var processor = new InnerExceptionChainErrorProcessor((_, __) => count++);

			var syncResult = processor.Process(null, testErrorInfo);
			ClassicAssert.IsNull(syncResult);

			var asyncResult = await processor.ProcessAsync(null, testErrorInfo);
			ClassicAssert.IsNull(asyncResult);

			ClassicAssert.AreEqual(0, count);
		}

		[Test]
		public void Should_InnerExceptionChainErrorProcessor_Mid_Chain_Throw_Propagates_Unwrapped_NotSync()
		{
			var outer = CreateChain(out var middle, out var inner);
			var visited = new List<Exception>();

			async Task func(Exception ex, ProcessingErrorInfo _)
			{
				visited.Add(ex);
				await Task.Delay(1);
				if (ReferenceEquals(ex, middle))
					throw new InvalidOperationException("Delegate failure");
			}

			var processor = new InnerExceptionChainErrorProcessor(func);

			Assert.ThrowsAsync<InvalidOperationException>(async () => await processor.ProcessAsync(outer, testErrorInfo));

			Assert.That(visited, Is.EqualTo(new[] { outer, middle }));
			Assert.That(visited, Has.No.Member(inner));
		}

		[Test]
		[TestCase(false)]
		[TestCase(true)]
		public void Should_InnerExceptionChainErrorProcessor_Stop_Chain_On_Cancellation_Sync_Action(bool preCanceled)
		{
			var outer = CreateChain(out _, out _);
			var count = 0;

			using (var cts = new CancellationTokenSource())
			{
				var processor = new InnerExceptionChainErrorProcessor((_, __, ___) =>
				{
					count++;
					if (!preCanceled)
						cts.Cancel();
				});

				if (preCanceled)
					cts.Cancel();

				Assert.Catch<OperationCanceledException>(() => processor.Process(outer, testErrorInfo, cts.Token));
				ClassicAssert.AreEqual(preCanceled ? 0 : 1, count);
			}
		}

		[Test]
		[TestCase(false)]
		[TestCase(true)]
		public void Should_InnerExceptionChainErrorProcessor_Stop_Chain_On_Cancellation_Async_Func(bool preCanceled)
		{
			var outer = CreateChain(out _, out _);
			var count = 0;

			using (var cts = new CancellationTokenSource())
			{
				Task func(Exception _, ProcessingErrorInfo __, CancellationToken ___)
				{
					count++;
					if (!preCanceled)
						cts.Cancel();
					return Task.CompletedTask;
				}

				if (preCanceled)
					cts.Cancel();

				var processor = new InnerExceptionChainErrorProcessor(func);

				Assert.CatchAsync<OperationCanceledException>(async () => await processor.ProcessAsync(outer, testErrorInfo, false, cts.Token));
				ClassicAssert.AreEqual(preCanceled ? 0 : 1, count);
			}
		}

		[Test]
		public void Should_InnerExceptionChainErrorProcessor_All_Constructors_Throw_On_Null_Delegate()
		{
			Assert.Throws<ArgumentNullException>(() => new InnerExceptionChainErrorProcessor((Action<Exception, ProcessingErrorInfo>)null));
			Assert.Throws<ArgumentNullException>(() => new InnerExceptionChainErrorProcessor((Action<Exception, ProcessingErrorInfo, CancellationToken>)null));
			Assert.Throws<ArgumentNullException>(() => new InnerExceptionChainErrorProcessor((Action<Exception, ProcessingErrorInfo>)null, CancellationType.Cancelable));
			Assert.Throws<ArgumentNullException>(() => new InnerExceptionChainErrorProcessor((Func<Exception, ProcessingErrorInfo, Task>)null));
			Assert.Throws<ArgumentNullException>(() => new InnerExceptionChainErrorProcessor((Func<Exception, ProcessingErrorInfo, CancellationToken, Task>)null));
			Assert.Throws<ArgumentNullException>(() => new InnerExceptionChainErrorProcessor(null, CancellationType.Cancelable));
		}

		[Test]
		[TestCase(CancellationType.Precancelable)]
		[TestCase(CancellationType.Cancelable)]
		public async Task Should_InnerExceptionChainErrorProcessor_With_Action_CancellationType_Invoke_Chain(CancellationType cancellationType)
		{
			var outer = CreateChain(out _, out _);
			var count = 0;
			var processor = new InnerExceptionChainErrorProcessor((_, __) => count++, cancellationType);

			processor.Process(outer, testErrorInfo);
			ClassicAssert.AreEqual(3, count);

			await processor.ProcessAsync(outer, testErrorInfo);
			ClassicAssert.AreEqual(6, count);
		}

		[Test]
		[TestCase(CancellationType.Precancelable)]
		[TestCase(CancellationType.Cancelable)]
		public async Task Should_InnerExceptionChainErrorProcessor_With_Func_CancellationType_Invoke_Chain(CancellationType cancellationType)
		{
			var outer = CreateChain(out _, out _);
			var count = 0;
			Task func(Exception _, ProcessingErrorInfo __)
			{
				count++;
				return Task.CompletedTask;
			}
			var processor = new InnerExceptionChainErrorProcessor(func, cancellationType);

			await processor.ProcessAsync(outer, testErrorInfo);
			ClassicAssert.AreEqual(3, count);

			processor.Process(outer, testErrorInfo);
			ClassicAssert.AreEqual(6, count);
		}

		[Test]
		public void Should_InnerExceptionChainErrorProcessor_Visit_Only_First_Inner_Of_AggregateException()
		{
			var firstInner = new Exception("First inner");
			var secondInner = new Exception("Second inner");
			var aggregate = new AggregateException(firstInner, secondInner);
			var outer = new Exception("Outer exception", aggregate);

			var visited = new List<Exception>();
			var processor = new InnerExceptionChainErrorProcessor((ex, _) => visited.Add(ex));

			processor.Process(outer, testErrorInfo);

			Assert.That(visited, Is.EqualTo(new[] { outer, aggregate, firstInner }));
			Assert.That(visited, Has.No.Member(secondInner));
		}

		[Test]
		public void Should_InnerExceptionChainErrorProcessor_Invoked_For_Entire_Chain_Via_SimplePolicy()
		{
			var outer = CreateChain(out _, out _);
			var visited = new List<Exception>();

			var policy = new SimplePolicy().WithErrorProcessor(new InnerExceptionChainErrorProcessor((ex, _) => visited.Add(ex)));
			policy.Handle(() => throw outer);

			ClassicAssert.AreEqual(3, visited.Count);
		}

		private static Exception CreateChain(out Exception middle, out Exception inner)
		{
			inner = new InvalidOperationException("Inner exception");
			middle = new ArgumentException("Middle exception", inner);
			return new Exception("Outer exception", middle);
		}
	}
}
