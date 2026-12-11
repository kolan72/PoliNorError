using NUnit.Framework;
using NUnit.Framework.Legacy;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	public class AggregateExceptionFlattenErrorProcessorTests
	{
		private readonly ProcessingErrorInfo testErrorInfo = new ProcessingErrorInfo(new ProcessingErrorContext());

#pragma warning disable RCS1194 // Implement exception constructors.
#pragma warning disable S3871 // Exception types should be "public"
		private class TestAggregateException : AggregateException
		{
			public TestAggregateException(params Exception[] innerExceptions) : base("Test aggregate", innerExceptions) { }
		}
#pragma warning restore S3871 // Exception types should be "public"
#pragma warning restore RCS1194 // Implement exception constructors.

		[Test]
		public void Should_AggregateExceptionFlattenErrorProcessor_Action_Sync_Walk_All_Flattened_Items()
		{
			var (e1, e2, e3) = CreateNestedAggregate(out var aggregate);
			var visited = new List<Exception>();
			var infos = new List<ProcessingErrorInfo>();
			var tokens = new List<CancellationToken>();

			using (var cts = new CancellationTokenSource())
			{
				var processor = new AggregateExceptionFlattenErrorProcessor((ex, info, token) =>
				{
					visited.Add(ex);
					infos.Add(info);
					tokens.Add(token);
				});

				var result = processor.Process(aggregate, testErrorInfo, cts.Token);

				Assert.That(result, Is.SameAs(aggregate));
				Assert.That(visited, Is.EqualTo(new[] { e1, e2, e3 }));
				Assert.That(infos, Has.All.SameAs(testErrorInfo));
				Assert.That(tokens, Has.All.EqualTo(cts.Token));
			}
		}

		[Test]
		public async Task Should_AggregateExceptionFlattenErrorProcessor_Action_ProcessAsync_Runs_Synchronously()
		{
			var (e1, e2, e3) = CreateNestedAggregate(out var aggregate);
			var visited = new List<Exception>();
			var infos = new List<ProcessingErrorInfo>();

			var processor = new AggregateExceptionFlattenErrorProcessor((ex, info) =>
			{
				visited.Add(ex);
				infos.Add(info);
			});

			var task = processor.ProcessAsync(aggregate, testErrorInfo);
			Assert.That(task.IsCompleted, Is.True);

			var result = await task;

			Assert.That(result, Is.SameAs(aggregate));
			Assert.That(visited, Is.EqualTo(new[] { e1, e2, e3 }));
			Assert.That(infos, Has.All.SameAs(testErrorInfo));
		}

		[Test]
		public async Task Should_AggregateExceptionFlattenErrorProcessor_Func_ProcessAsync_Awaits_Every_Flattened_Item()
		{
			var (e1, e2, e3) = CreateNestedAggregate(out var aggregate);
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
				var processor = new AggregateExceptionFlattenErrorProcessor(func);

				var result = await processor.ProcessAsync(aggregate, testErrorInfo, false, cts.Token);

				Assert.That(result, Is.SameAs(aggregate));
				Assert.That(visited, Is.EqualTo(new[] { e1, e2, e3 }));
				Assert.That(infos, Has.All.SameAs(testErrorInfo));
				Assert.That(tokens, Has.All.EqualTo(cts.Token));
				ClassicAssert.AreEqual(3, awaitedCount);
			}
		}

		[Test]
		public void Should_AggregateExceptionFlattenErrorProcessor_Func_Sync_Process_Walk_All_Flattened_Items()
		{
			CreateNestedAggregate(out var aggregate);
			var count = 0;

			async Task func(Exception _, ProcessingErrorInfo __)
			{
				await Task.Delay(1);
				count++;
			}

			var processor = new AggregateExceptionFlattenErrorProcessor(func);

			var result = processor.Process(aggregate, testErrorInfo);

			Assert.That(result, Is.SameAs(aggregate));
			ClassicAssert.AreEqual(3, count);
		}

		[Test]
		public void Should_AggregateExceptionFlattenErrorProcessor_Non_Aggregate_Exception_No_Invocation()
		{
			var count = 0;
			var processor = new AggregateExceptionFlattenErrorProcessor((_, __) => count++);
			var notAggregate = new InvalidOperationException("Not an aggregate");

			var syncResult = processor.Process(notAggregate, testErrorInfo);
			Assert.That(syncResult, Is.SameAs(notAggregate));

			var asyncResult = processor.ProcessAsync(notAggregate, testErrorInfo).GetAwaiter().GetResult();
			Assert.That(asyncResult, Is.SameAs(notAggregate));

			ClassicAssert.AreEqual(0, count);
		}

		[Test]
		public async Task Should_AggregateExceptionFlattenErrorProcessor_Null_Error_No_Invocation()
		{
			var count = 0;
			var processor = new AggregateExceptionFlattenErrorProcessor((_, __) => count++);

			var syncResult = processor.Process(null, testErrorInfo);
			ClassicAssert.IsNull(syncResult);

			var asyncResult = await processor.ProcessAsync(null, testErrorInfo);
			ClassicAssert.IsNull(asyncResult);

			ClassicAssert.AreEqual(0, count);
		}

		[Test]
		public void Should_AggregateExceptionFlattenErrorProcessor_Flatten_Nested_Aggregates()
		{
			var inner1 = new Exception("Inner 1");
			var inner2 = new Exception("Inner 2");
			var sibling = new Exception("Sibling");
			var innerAggregate = new AggregateException(inner1, inner2);
			var aggregate = new AggregateException(innerAggregate, sibling);
			var visited = new List<Exception>();

			var processor = new AggregateExceptionFlattenErrorProcessor((ex, _) => visited.Add(ex));

			processor.Process(aggregate, testErrorInfo);

			Assert.That(visited, Is.EquivalentTo(new[] { inner1, inner2, sibling }));
			Assert.That(visited, Has.No.Member(aggregate));
			Assert.That(visited, Has.No.Member(innerAggregate));
		}

		[Test]
		public void Should_AggregateExceptionFlattenErrorProcessor_Empty_Aggregate_No_Invocation()
		{
			var count = 0;
			var aggregate = new AggregateException();
			var processor = new AggregateExceptionFlattenErrorProcessor((_, __) => count++);

			var result = processor.Process(aggregate, testErrorInfo);

			Assert.That(result, Is.SameAs(aggregate));
			ClassicAssert.AreEqual(0, count);
		}

		[Test]
		public void Should_AggregateExceptionFlattenErrorProcessor_Never_Passes_Aggregate_Itself()
		{
			var inner = new Exception("Inner");
			var aggregate = new AggregateException(inner);
			var visited = new List<Exception>();

			var processor = new AggregateExceptionFlattenErrorProcessor((ex, _) => visited.Add(ex));

			processor.Process(aggregate, testErrorInfo);

			Assert.That(visited, Is.EqualTo(new[] { inner }));
			Assert.That(visited, Has.No.Member(aggregate));
		}

		[Test]
		public void Should_AggregateExceptionFlattenErrorProcessor_Not_Follow_InnerException_Links_Of_Leaves()
		{
			var chainInner = new Exception("Chain inner");
			var leaf = new Exception("Leaf", chainInner);
			var aggregate = new AggregateException(leaf);
			var visited = new List<Exception>();

			var processor = new AggregateExceptionFlattenErrorProcessor((ex, _) => visited.Add(ex));

			processor.Process(aggregate, testErrorInfo);

			Assert.That(visited, Is.EqualTo(new[] { leaf }));
			ClassicAssert.AreEqual(1, visited.Count);
		}

		[Test]
		public void Should_AggregateExceptionFlattenErrorProcessor_Mid_Loop_Throw_Sync_Propagates_And_Skips_Rest()
		{
			var (e1, e2, e3) = CreateNestedAggregate(out var aggregate);
			var visited = new List<Exception>();

			var processor = new AggregateExceptionFlattenErrorProcessor((ex, _) =>
			{
				visited.Add(ex);
				if (ReferenceEquals(ex, e2))
					throw new InvalidOperationException("Delegate failure");
			});

			Assert.Throws<InvalidOperationException>(() => processor.Process(aggregate, testErrorInfo));

			Assert.That(visited, Is.EqualTo(new[] { e1, e2 }));
			Assert.That(visited, Has.No.Member(e3));
		}

		[Test]
		public void Should_AggregateExceptionFlattenErrorProcessor_Mid_Loop_Throw_Async_Propagates_And_Skips_Rest()
		{
			var (e1, e2, e3) = CreateNestedAggregate(out var aggregate);
			var visited = new List<Exception>();

			async Task func(Exception ex, ProcessingErrorInfo _)
			{
				visited.Add(ex);
				await Task.Delay(1);
				if (ReferenceEquals(ex, e2))
					throw new InvalidOperationException("Delegate failure");
			}

			var processor = new AggregateExceptionFlattenErrorProcessor(func);

			Assert.ThrowsAsync<InvalidOperationException>(async () => await processor.ProcessAsync(aggregate, testErrorInfo));

			Assert.That(visited, Is.EqualTo(new[] { e1, e2 }));
			Assert.That(visited, Has.No.Member(e3));
		}

		[Test]
		[TestCase(false)]
		[TestCase(true)]
		public void Should_AggregateExceptionFlattenErrorProcessor_Stop_Loop_On_Cancellation_Sync_Action(bool preCanceled)
		{
			var aggregate = CreateFlatAggregate();
			var count = 0;

			using (var cts = new CancellationTokenSource())
			{
				var processor = new AggregateExceptionFlattenErrorProcessor((_, __, ___) =>
				{
					count++;
					if (!preCanceled)
						cts.Cancel();
				});

				if (preCanceled)
					cts.Cancel();

				Assert.Catch<OperationCanceledException>(() => processor.Process(aggregate, testErrorInfo, cts.Token));
				ClassicAssert.AreEqual(preCanceled ? 0 : 1, count);
			}
		}

		[Test]
		[TestCase(false)]
		[TestCase(true)]
		public void Should_AggregateExceptionFlattenErrorProcessor_Stop_Loop_On_Cancellation_Async_Func(bool preCanceled)
		{
			var aggregate = CreateFlatAggregate();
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

				var processor = new AggregateExceptionFlattenErrorProcessor(func);

				Assert.CatchAsync<OperationCanceledException>(async () => await processor.ProcessAsync(aggregate, testErrorInfo, false, cts.Token));
				ClassicAssert.AreEqual(preCanceled ? 0 : 1, count);
			}
		}

		[Test]
		public void Should_AggregateExceptionFlattenErrorProcessor_All_Constructors_Throw_On_Null_Delegate()
		{
			Assert.Throws<ArgumentNullException>(() => new AggregateExceptionFlattenErrorProcessor((Action<Exception, ProcessingErrorInfo>)null));
			Assert.Throws<ArgumentNullException>(() => new AggregateExceptionFlattenErrorProcessor((Action<Exception, ProcessingErrorInfo, CancellationToken>)null));
			Assert.Throws<ArgumentNullException>(() => new AggregateExceptionFlattenErrorProcessor((Action<Exception, ProcessingErrorInfo>)null, CancellationType.Cancelable));
			Assert.Throws<ArgumentNullException>(() => new AggregateExceptionFlattenErrorProcessor((Func<Exception, ProcessingErrorInfo, Task>)null));
			Assert.Throws<ArgumentNullException>(() => new AggregateExceptionFlattenErrorProcessor((Func<Exception, ProcessingErrorInfo, CancellationToken, Task>)null));
			Assert.Throws<ArgumentNullException>(() => new AggregateExceptionFlattenErrorProcessor((Func<Exception, ProcessingErrorInfo, Task>)null, CancellationType.Cancelable));
		}

		[Test]
		[TestCase(CancellationType.Precancelable)]
		[TestCase(CancellationType.Cancelable)]
		public async Task Should_AggregateExceptionFlattenErrorProcessor_With_Action_CancellationType_Invoke_All_Items(CancellationType cancellationType)
		{
			var aggregate = CreateFlatAggregate();
			var count = 0;
			var processor = new AggregateExceptionFlattenErrorProcessor((_, __) => count++, cancellationType);

			processor.Process(aggregate, testErrorInfo);
			ClassicAssert.AreEqual(3, count);

			await processor.ProcessAsync(aggregate, testErrorInfo);
			ClassicAssert.AreEqual(6, count);
		}

		[Test]
		[TestCase(CancellationType.Precancelable)]
		[TestCase(CancellationType.Cancelable)]
		public async Task Should_AggregateExceptionFlattenErrorProcessor_With_Func_CancellationType_Invoke_All_Items(CancellationType cancellationType)
		{
			var aggregate = CreateFlatAggregate();
			var count = 0;
			Task func(Exception _, ProcessingErrorInfo __)
			{
				count++;
				return Task.CompletedTask;
			}
			var processor = new AggregateExceptionFlattenErrorProcessor(func, cancellationType);

			await processor.ProcessAsync(aggregate, testErrorInfo);
			ClassicAssert.AreEqual(3, count);

			processor.Process(aggregate, testErrorInfo);
			ClassicAssert.AreEqual(6, count);
		}

		[Test]
		public void Should_AggregateExceptionFlattenErrorProcessor_Accept_AggregateException_Subclass()
		{
			var inner = new Exception("Inner");
			var aggregate = new TestAggregateException(inner);
			var visited = new List<Exception>();
			var processor = new AggregateExceptionFlattenErrorProcessor((ex, _) => visited.Add(ex));

			processor.Process(aggregate, testErrorInfo);

			Assert.That(visited, Is.EqualTo(new[] { inner }));
		}

		[Test]
		public void Should_AggregateExceptionFlattenErrorProcessor_Invoked_For_All_Flattened_Items_Via_SimplePolicy()
		{
			var inner1 = new Exception("Inner 1");
			var inner2 = new Exception("Inner 2");
			var aggregate = new AggregateException(inner1, inner2);
			var visited = new List<Exception>();

			var policy = new SimplePolicy().WithErrorProcessor(new AggregateExceptionFlattenErrorProcessor((ex, _) => visited.Add(ex)));
			policy.Handle(() => throw aggregate);

			Assert.That(visited, Is.EqualTo(new[] { inner1, inner2 }));
		}

		private static (Exception, Exception, Exception) CreateNestedAggregate(out AggregateException aggregate)
		{
			var e1 = new Exception("First");
			var e2 = new Exception("Second");
			var e3 = new Exception("Third");
			// Breadth-first Flatten() order for this shape is e1, e2, e3.
			aggregate = new AggregateException(e1, new AggregateException(e2, e3));
			return (e1, e2, e3);
		}

		private static AggregateException CreateFlatAggregate()
			=> new AggregateException(new Exception("First"), new Exception("Second"), new Exception("Third"));
	}
}
