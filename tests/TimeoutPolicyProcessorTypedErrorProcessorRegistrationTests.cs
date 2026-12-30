using NUnit.Framework;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class TimeoutPolicyProcessorTypedErrorProcessorRegistrationTests
	{
		private static readonly TimeSpan LongTimeout = BlockingWorkload.LongTimeout;

		[Test]
		public void Should_Register_Action_Processor_For_Typed_Error()
		{
			InvalidOperationException handledError = null;
			ProcessingErrorInfo processingErrorInfo = null;
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);

			var registered = processor.WithTypedErrorProcessorOf<InvalidOperationException>((ex, info) =>
			{
				handledError = ex;
				processingErrorInfo = info;
			});

			var result = processor.Execute(() => throw new InvalidOperationException("typed"));

			Assert.That(registered, Is.SameAs(processor));
			Assert.That(handledError, Is.SameAs(result.Errors.FirstOrDefault()));
			Assert.That(handledError.Message, Is.EqualTo("typed"));
			Assert.That(processingErrorInfo, Is.Not.Null);
			Assert.That(result.NoError, Is.False);
		}

		[Test]
		public void Should_Register_Action_Processor_With_CancellationType_For_Typed_Error()
		{
			InvalidOperationException handledError = null;
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);

			var registered = processor.WithTypedErrorProcessorOf<InvalidOperationException>(
				(ex, info) => handledError = ex,
				CancellationType.Precancelable);

			var result = processor.Execute(() => throw new InvalidOperationException("typed"));

			Assert.That(registered, Is.SameAs(processor));
			Assert.That(handledError, Is.SameAs(result.Errors.FirstOrDefault()));
		}

		[Test]
		public void Should_Register_Action_Processor_With_Token_For_Typed_Error()
		{
			InvalidOperationException handledError = null;
			CancellationToken receivedToken = default;
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);

			using (var cts = new CancellationTokenSource())
			{
				var registered = processor.WithTypedErrorProcessorOf<InvalidOperationException>((ex, info, token) =>
				{
					handledError = ex;
					receivedToken = token;
				});

				var result = processor.Execute(() => throw new InvalidOperationException("typed"), cts.Token);

				Assert.That(registered, Is.SameAs(processor));
				Assert.That(handledError, Is.SameAs(result.Errors.FirstOrDefault()));
				Assert.That(receivedToken, Is.EqualTo(cts.Token));
			}
		}

		[Test]
		public async Task Should_Register_Async_Processor_For_Typed_Error()
		{
			InvalidOperationException handledError = null;
			ProcessingErrorInfo processingErrorInfo = null;
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);

			var registered = processor.WithTypedErrorProcessorOf<InvalidOperationException>(async (ex, info) =>
			{
				await Task.Delay(1);
				handledError = ex;
				processingErrorInfo = info;
			});

			var result = await processor.ExecuteAsync(async _ =>
			{
				await Task.Yield();
				throw new InvalidOperationException("typed");
			});

			Assert.That(registered, Is.SameAs(processor));
			Assert.That(handledError, Is.SameAs(result.Errors.FirstOrDefault()));
			Assert.That(processingErrorInfo, Is.Not.Null);
		}

		[Test]
		public async Task Should_Register_Async_Processor_With_Token_For_Typed_Error()
		{
			InvalidOperationException handledError = null;
			CancellationToken receivedToken = default;
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);

			using (var cts = new CancellationTokenSource())
			{
				var registered = processor.WithTypedErrorProcessorOf<InvalidOperationException>(async (ex, info, token) =>
				{
					await Task.Yield();
					handledError = ex;
					receivedToken = token;
				});

				var result = await processor.ExecuteAsync(async _ =>
				{
					await Task.Yield();
					throw new InvalidOperationException("typed");
				}, false, cts.Token);

				Assert.That(registered, Is.SameAs(processor));
				Assert.That(handledError, Is.SameAs(result.Errors.FirstOrDefault()));
				Assert.That(receivedToken, Is.EqualTo(cts.Token));
			}
		}

		[Test]
		public void Should_Register_DefaultTypedErrorProcessor_For_Typed_Error()
		{
			InvalidOperationException handledError = null;
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);
			var errorProcessor = new DefaultTypedErrorProcessor<InvalidOperationException>((ex, info) => handledError = ex);

			var registered = processor.WithTypedErrorProcessor(errorProcessor);

			var result = processor.Execute(() => throw new InvalidOperationException("typed"));

			Assert.That(registered, Is.SameAs(processor));
			Assert.That(handledError, Is.SameAs(result.Errors.FirstOrDefault()));
		}

		[Test]
		public void Should_Register_Typed_Error_Processor_On_Interface()
		{
			ITimeoutPolicyProcessor processor = TimeoutPolicyProcessor.CreateDefault(LongTimeout);
			InvalidOperationException handledError = null;

			var registered = processor.WithTypedErrorProcessorOf<InvalidOperationException>((ex, info) => handledError = ex);

			var result = processor.Execute(() => throw new InvalidOperationException("typed"));

			Assert.That(registered, Is.SameAs(processor));
			Assert.That(handledError, Is.SameAs(result.Errors.FirstOrDefault()));
		}

		[Test]
		public void Should_Register_Inner_Error_Processor()
		{
			InvalidOperationException innerHandled = null;
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);

			processor.WithInnerErrorProcessorOf<InvalidOperationException>(ex => innerHandled = ex);

			var inner = new InvalidOperationException("inner");
			var result = processor.Execute(() => throw new InvalidOperationException("outer", inner));

			Assert.That(innerHandled, Is.SameAs(inner));
			Assert.That(result.IsFailed, Is.True);
		}

		[Test]
		public void Should_Register_Inner_Error_Processor_On_Interface()
		{
			InvalidOperationException innerHandled = null;
			ITimeoutPolicyProcessor processor = TimeoutPolicyProcessor.CreateDefault(LongTimeout);

			processor.WithInnerErrorProcessorOf<InvalidOperationException>(ex => innerHandled = ex);

			var inner = new InvalidOperationException("inner");
			processor.Execute(() => throw new InvalidOperationException("outer", inner));

			Assert.That(innerHandled, Is.SameAs(inner));
		}

		[Test]
		public void Should_Include_And_Exclude_Errors_On_Interface()
		{
			ITimeoutPolicyProcessor processor = TimeoutPolicyProcessor.CreateDefault(LongTimeout);

			Assert.That(processor.IncludeError<InvalidOperationException>(), Is.SameAs(processor));
			Assert.That(processor.IncludeError(e => true), Is.SameAs(processor));
			Assert.That(processor.ExcludeError<ArgumentException>(), Is.SameAs(processor));
			Assert.That(processor.ExcludeError(e => false), Is.SameAs(processor));
			Assert.That(processor.IncludeInnerError<InvalidOperationException>(), Is.SameAs(processor));
			Assert.That(processor.ExcludeInnerError<ArgumentException>(), Is.SameAs(processor));
		}

		[Test]
		public void Should_Include_And_Exclude_Error_Sets_On_Interface()
		{
			ITimeoutPolicyProcessor processor = TimeoutPolicyProcessor.CreateDefault(LongTimeout);

			Assert.That(processor.IncludeErrorSet<InvalidOperationException, ArgumentException>(), Is.SameAs(processor));
			Assert.That(processor.ExcludeErrorSet<ArgumentException, FormatException>(), Is.SameAs(processor));
		}

		[Test]
		public void Should_AddErrorFilter_On_Concrete_Processor()
		{
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);

			Assert.That(processor.AddErrorFilter(new NonEmptyCatchBlockFilter()), Is.SameAs(processor));
			Assert.That(processor.AddErrorFilter(_ => new NonEmptyCatchBlockFilter()), Is.SameAs(processor));
		}

		[Test]
		public void Should_Register_WithErrorContextProcessor_On_Concrete_Processor()
		{
			ProcessingErrorInfo<int> captured = null;
			var processor = TimeoutPolicyProcessor.CreateFailingOnError(LongTimeout);

			Assert.That(processor.WithErrorContextProcessorOf<int>((ex, info) => captured = info), Is.SameAs(processor));
			Assert.That(processor.WithErrorContextProcessorOf<int>((ex, info) => captured = info, CancellationType.Precancelable), Is.SameAs(processor));
			Assert.That(processor.WithErrorContextProcessorOf<int>((ex, info, token) => captured = info), Is.SameAs(processor));
			Assert.That(processor.WithErrorContextProcessorOf<int>((ex, info) => Task.CompletedTask), Is.SameAs(processor));
			Assert.That(processor.WithErrorContextProcessorOf<int>((ex, info) => Task.CompletedTask, CancellationType.Precancelable), Is.SameAs(processor));
			Assert.That(processor.WithErrorContextProcessorOf<int>((ex, info, token) => Task.CompletedTask), Is.SameAs(processor));
			Assert.That(processor.WithErrorContextProcessor(new DefaultErrorProcessor<int>((ex, info) => captured = info)), Is.SameAs(processor));
		}
	}
}
