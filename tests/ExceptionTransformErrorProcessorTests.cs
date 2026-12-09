using NUnit.Framework;
using NUnit.Framework.Legacy;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	public class ExceptionTransformErrorProcessorTests
	{
		private readonly Exception testException = new Exception("Test exception");
		private readonly ProcessingErrorInfo testErrorInfo = new ProcessingErrorInfo(new ProcessingErrorContext());

		[Test]
		public void Should_ExceptionTransformErrorProcessor_All_Constructors_Throw_On_Null_Delegate()
		{
			Assert.Throws<ArgumentNullException>(() => new ExceptionTransformErrorProcessor((Func<Exception, ProcessingErrorInfo, CancellationToken, Exception>)null));
			Assert.Throws<ArgumentNullException>(() => new ExceptionTransformErrorProcessor((Func<Exception, ProcessingErrorInfo, CancellationToken, Task<Exception>>)null));
			Assert.Throws<ArgumentNullException>(() => new ExceptionTransformErrorProcessor((Func<Exception, ProcessingErrorInfo, Exception>)null));
			Assert.Throws<ArgumentNullException>(() => new ExceptionTransformErrorProcessor((Func<Exception, ProcessingErrorInfo, Task<Exception>>)null));
		}

		[Test]
		public void Should_ExceptionTransformErrorProcessor_Sync_Func_Process_Returns_Transformed_Exception()
		{
			var mapped = new InvalidOperationException("Mapped exception");
			ProcessingErrorInfo receivedInfo = null;
			var receivedToken = default(CancellationToken);

			var processor = new ExceptionTransformErrorProcessor((Exception _, ProcessingErrorInfo info, CancellationToken token) =>
			{
				receivedInfo = info;
				receivedToken = token;
				return mapped;
			});

			using (var cts = new CancellationTokenSource())
			{
				var result = processor.Process(testException, testErrorInfo, cts.Token);

				Assert.That(result, Is.SameAs(mapped));
				Assert.That(receivedInfo, Is.SameAs(testErrorInfo));
				Assert.That(receivedToken, Is.EqualTo(cts.Token));
			}
		}

		[Test]
		public async Task Should_ExceptionTransformErrorProcessor_Sync_Func_ProcessAsync_Returns_Transformed_Exception()
		{
			var mapped = new InvalidOperationException("Mapped exception");
			ProcessingErrorInfo receivedInfo = null;

			var processor = new ExceptionTransformErrorProcessor((Exception _, ProcessingErrorInfo info) =>
			{
				receivedInfo = info;
				return mapped;
			});

			using (var cts = new CancellationTokenSource())
			{
				var result = await processor.ProcessAsync(testException, testErrorInfo, false, cts.Token);

				Assert.That(result, Is.SameAs(mapped));
				Assert.That(receivedInfo, Is.SameAs(testErrorInfo));
			}
		}

		[Test]
		public async Task Should_ExceptionTransformErrorProcessor_Async_Func_ProcessAsync_Returns_Transformed_Exception()
		{
			var mapped = new InvalidOperationException("Mapped exception");
			ProcessingErrorInfo receivedInfo = null;
			var receivedToken = default(CancellationToken);

			var processor = new ExceptionTransformErrorProcessor((Exception _, ProcessingErrorInfo info, CancellationToken token) =>
			{
				receivedInfo = info;
				receivedToken = token;
				return Task.FromResult<Exception>(mapped);
			});

			using (var cts = new CancellationTokenSource())
			{
				var result = await processor.ProcessAsync(testException, testErrorInfo, false, cts.Token);

				Assert.That(result, Is.SameAs(mapped));
				Assert.That(receivedInfo, Is.SameAs(testErrorInfo));
				Assert.That(receivedToken, Is.EqualTo(cts.Token));
			}
		}

		[Test]
		public void Should_ExceptionTransformErrorProcessor_Async_Func_Sync_Process_Returns_Transformed_Exception()
		{
			var mapped = new InvalidOperationException("Mapped exception");
			ProcessingErrorInfo receivedInfo = null;
			var receivedToken = default(CancellationToken);

			var processor = new ExceptionTransformErrorProcessor((Exception _, ProcessingErrorInfo info, CancellationToken token) =>
			{
				receivedInfo = info;
				receivedToken = token;
				return Task.FromResult<Exception>(mapped);
			});

			using (var cts = new CancellationTokenSource())
			{
				var result = processor.Process(testException, testErrorInfo, cts.Token);

				Assert.That(result, Is.SameAs(mapped));
				Assert.That(receivedInfo, Is.SameAs(testErrorInfo));
				Assert.That(receivedToken, Is.EqualTo(cts.Token));
			}
		}

		[Test]
		[TestCase(true)]
		[TestCase(false)]
		public async Task Should_ExceptionTransformErrorProcessor_Null_Transform_Result_Returns_Incoming_Exception(bool useSyncDelegate)
		{
			ExceptionTransformErrorProcessor processor;
			if (useSyncDelegate)
				processor = new ExceptionTransformErrorProcessor((Func<Exception, ProcessingErrorInfo, Exception>)((_, __) => null));
			else
				processor = new ExceptionTransformErrorProcessor((Func<Exception, ProcessingErrorInfo, Task<Exception>>)((_, __) => Task.FromResult<Exception>(null)));

			var syncResult = processor.Process(testException, testErrorInfo);
			Assert.That(syncResult, Is.SameAs(testException));

			var asyncResult = await processor.ProcessAsync(testException, testErrorInfo);
			Assert.That(asyncResult, Is.SameAs(testException));
		}

		[Test]
		public void Should_ExceptionTransformErrorProcessor_Transformed_Exception_Visible_To_Subsequent_Processor()
		{
			var original = new InvalidOperationException("Original exception");
			var mapped = new InvalidOperationException("Mapped exception");

			var bulkProcessor = new BulkErrorProcessor();
			bulkProcessor.AddProcessor(new ExceptionTransformErrorProcessor((_, __) => mapped));
			var recorder = new RecordingErrorProcessor();
			bulkProcessor.AddProcessor(recorder);

			var result = bulkProcessor.Process(original);

			Assert.That(recorder.ProcessedException, Is.SameAs(mapped));
			Assert.That(result.HandlingError, Is.SameAs(original));
			Assert.That(result.ProcessErrors, Is.Empty);
		}

		[Test]
		public void Should_ExceptionTransformErrorProcessor_Delegate_Fault_Propagates()
		{
			var processor = new ExceptionTransformErrorProcessor(FailingAsyncTransform);

			Assert.ThrowsAsync<InvalidOperationException>(async () => await processor.ProcessAsync(testException, testErrorInfo));
			Assert.Throws<AggregateException>(() => processor.Process(testException, testErrorInfo));
		}

		[Test]
		public void Should_ExceptionTransformErrorProcessor_Invoked_Via_SimplePolicy()
		{
			var count = 0;
			var mapped = new InvalidOperationException("Mapped exception");

			var policy = new SimplePolicy().WithErrorProcessor(new ExceptionTransformErrorProcessor((_, __) =>
			{
				count++;
				return mapped;
			}));
			policy.Handle(() => throw testException);

			ClassicAssert.AreEqual(1, count);
		}

		private static async Task<Exception> FailingAsyncTransform(Exception _, ProcessingErrorInfo __, CancellationToken ___)
		{
			await Task.Delay(1);
			throw new InvalidOperationException("Delegate failure");
		}

		private class RecordingErrorProcessor : IErrorProcessor
		{
			public Exception ProcessedException { get; private set; }

			public Exception Process(Exception error, ProcessingErrorInfo catchBlockProcessErrorInfo = null, CancellationToken cancellationToken = default)
			{
				ProcessedException = error;
				return error;
			}

			public Task<Exception> ProcessAsync(Exception error, ProcessingErrorInfo catchBlockProcessErrorInfo = null, bool configAwait = false, CancellationToken cancellationToken = default)
				=> Task.FromResult(Process(error, catchBlockProcessErrorInfo, cancellationToken));
		}
	}
}
