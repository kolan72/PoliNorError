using NUnit.Framework;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class CircuitBreakerPolicyTests
	{
		[Test]
		public void Should_Execute_Delegate_And_Enter_Circuit_When_Permitted()
		{
			int entered = 0;
			var breaker = new FakeCircuitBreaker(() =>
			{
				entered++;
				return CircuitBreakerResult.Permitted;
			});
			var policy = new CircuitBreakerPolicy(breaker);

			bool ran = false;
			var result = policy.Handle(() => ran = true);

			Assert.That(ran, Is.True);
			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.NoError, Is.True);
			Assert.That(result.IsFailed, Is.False);
			Assert.That(entered, Is.EqualTo(1));
			Assert.That(breaker.SuccessCount, Is.EqualTo(1));
			Assert.That(breaker.FailureCount, Is.Zero);
		}

		[Test]
		public void Should_Return_FailedExecutionDeniedResult_When_CircuitIsOpen()
		{
			var retryAfter = TimeSpan.FromMilliseconds(250);
			var breaker = FakeCircuitBreaker.Denied(retryAfter);
			var policy = new CircuitBreakerPolicy(breaker);

			bool handlerRan = false;
			policy.AddPolicyResultHandler<bool>(_ => handlerRan = true);

			bool ran = false;
			var result = policy.Handle(() => ran = true);

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
			Assert.That(result.IsCircuitBreakerOpen(), Is.True);
			Assert.That(result.GetCircuitBreakerRetryAfter(), Is.EqualTo(retryAfter));
			Assert.That(result.IsSuccess, Is.False);
			Assert.That(result.NoError, Is.False);
			Assert.That(result.PolicyName, Is.EqualTo("CircuitBreakerPolicy"));
			Assert.That(handlerRan, Is.True);

			Assert.That(result.LastError, Is.TypeOf<CircuitBreakerOpenException>());
			Assert.That(result.UnprocessedError, Is.TypeOf<CircuitBreakerOpenException>());
			Assert.That(((CircuitBreakerOpenException)result.LastError).RetryAfter, Is.EqualTo(retryAfter));
			Assert.That(result.Errors.OfType<CircuitBreakerOpenException>().Any(), Is.True);

			Assert.That(breaker.EnterCount, Is.EqualTo(1));
			Assert.That(breaker.SuccessCount, Is.Zero);
			Assert.That(breaker.FailureCount, Is.Zero);
		}

		[Test]
		public void Should_NotBeAffected_By_ItsOwnExcludeError_When_CircuitIsOpen()
		{
			var breaker = FakeCircuitBreaker.Denied();
			var policy = new CircuitBreakerPolicy(breaker).ExcludeError<CircuitBreakerOpenException>();

			bool ran = false;
			var result = policy.Handle(() => ran = true);

			Assert.That(ran, Is.False);
			Assert.That(result.IsCircuitBreakerOpen(), Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
		}

		[Test]
		public void Should_Return_DefaultResult_When_GenericHandleIsDenied()
		{
			var breaker = FakeCircuitBreaker.Denied(TimeSpan.FromSeconds(1));
			var policy = new CircuitBreakerPolicy(breaker);

			bool ran = false;
			var result = policy.Handle(() =>
			{
				ran = true;
				return 42;
			});

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsCircuitBreakerOpen(), Is.True);
			Assert.That(result.Result, Is.EqualTo(default(int)));
		}

		[Test]
		public void Should_Execute_GenericDelegate_When_Permitted()
		{
			var breaker = FakeCircuitBreaker.Permitted();
			var policy = new CircuitBreakerPolicy(breaker);

			var result = policy.Handle(() => 42);

			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.Result, Is.EqualTo(42));
			Assert.That(breaker.SuccessCount, Is.EqualTo(1));
		}

		[Test]
		public void Should_Return_DelegateIsNull_And_NoEntryConsumed_When_DelegateIsNull()
		{
			var breaker = FakeCircuitBreaker.Permitted();
			var policy = new CircuitBreakerPolicy(breaker);

			var result = policy.Handle((Action)null);

			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.DelegateIsNull));
			Assert.That(breaker.EnterCount, Is.Zero);
			Assert.That(breaker.SuccessCount, Is.Zero);
		}

		[Test]
		public void Should_Return_CanceledEarly_And_NoEntryConsumed_When_TokenPreCanceled()
		{
			var breaker = FakeCircuitBreaker.Permitted();
			var policy = new CircuitBreakerPolicy(breaker);

			using (var cts = new CancellationTokenSource())
			{
				cts.Cancel();

				bool ran = false;
				var result = policy.Handle(() => ran = true, cts.Token);

				Assert.That(ran, Is.False);
				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.NoError, Is.True);
				Assert.That(result.IsCircuitBreakerOpen(), Is.False);
				Assert.That(breaker.EnterCount, Is.Zero);
			}
		}

		[Test]
		public void Should_Return_CanceledResult_When_BreakerThrowsOCE_WithCanceledToken()
		{
			using (var cts = new CancellationTokenSource())
			{
				var breaker = new FakeCircuitBreaker(token =>
				{
					cts.Cancel();
					throw new OperationCanceledException(token);
				});
				var policy = new CircuitBreakerPolicy(breaker);

				bool ran = false;
				var result = policy.Handle(() => ran = true, cts.Token);

				Assert.That(ran, Is.False);
				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.IsFailed, Is.False);
				Assert.That(result.IsCircuitBreakerOpen(), Is.False);
			}
		}

		[Test]
		public void Should_Return_PolicyProcessorFailed_When_BreakerThrowsOtherException()
		{
			var breaker = new FakeCircuitBreaker(
				(Func<CancellationToken, CircuitBreakerResult>)(token => throw new InvalidOperationException("breaker failure")));
			var policy = new CircuitBreakerPolicy(breaker);

			bool ran = false;
			var result = policy.Handle(() => ran = true);

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsCircuitBreakerOpen(), Is.False);
			Assert.That(result.LastError, Is.TypeOf<InvalidOperationException>());
		}

		[Test]
		public void Should_Return_PolicyProcessorFailed_When_BreakerThrowsOCE_WithUnrelatedToken()
		{
			using (var otherCts = new CancellationTokenSource())
			using (var cts = new CancellationTokenSource())
			{
				var breaker = new FakeCircuitBreaker(
					(Func<CancellationToken, CircuitBreakerResult>)(_ => throw new OperationCanceledException(otherCts.Token)));
				var policy = new CircuitBreakerPolicy(breaker);

				var result = policy.Handle(() => { }, cts.Token);

				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
				Assert.That(result.IsCanceled, Is.False);
				Assert.That(result.IsCircuitBreakerOpen(), Is.False);
			}
		}

		[Test]
		public async Task Should_Execute_AsyncDelegate_When_Permitted()
		{
			int entered = 0;
			var breaker = new FakeCircuitBreaker(() =>
			{
				entered++;
				return CircuitBreakerResult.Permitted;
			});
			var policy = new CircuitBreakerPolicy(breaker);

			bool ran = false;
			var result = await policy.HandleAsync(ct =>
			{
				ran = true;
				return Task.CompletedTask;
			});

			Assert.That(ran, Is.True);
			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.NoError, Is.True);
			Assert.That(entered, Is.EqualTo(1));
			Assert.That(breaker.SuccessCount, Is.EqualTo(1));
		}

		[Test]
		public async Task Should_Return_FailedExecutionDeniedResult_Async_When_CircuitIsOpen()
		{
			var retryAfter = TimeSpan.FromMilliseconds(120);
			var breaker = FakeCircuitBreaker.Denied(retryAfter);
			var policy = new CircuitBreakerPolicy(breaker);

			bool handlerRan = false;
			policy.AddPolicyResultHandler(_ => handlerRan = true);

			bool ran = false;
			var result = await policy.HandleAsync(ct =>
			{
				ran = true;
				return Task.CompletedTask;
			});

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
			Assert.That(result.IsCircuitBreakerOpen(), Is.True);
			Assert.That(result.GetCircuitBreakerRetryAfter(), Is.EqualTo(retryAfter));
			Assert.That(result.UnprocessedError, Is.TypeOf<CircuitBreakerOpenException>());
			Assert.That(result.NoError, Is.False);
			Assert.That(handlerRan, Is.True);
			Assert.That(breaker.SuccessCount, Is.Zero);
			Assert.That(breaker.FailureCount, Is.Zero);
		}

		[Test]
		public async Task Should_Return_DefaultResult_Async_When_GenericHandleIsDenied()
		{
			var breaker = FakeCircuitBreaker.Denied();
			var policy = new CircuitBreakerPolicy(breaker);

			bool ran = false;
			var result = await policy.HandleAsync(ct =>
			{
				ran = true;
				return Task.FromResult(42);
			});

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsCircuitBreakerOpen(), Is.True);
			Assert.That(result.Result, Is.EqualTo(default(int)));
		}

		[Test]
		public async Task Should_Return_DelegateIsNull_Async_And_NoEntryConsumed_When_DelegateIsNull()
		{
			var breaker = FakeCircuitBreaker.Permitted();
			var policy = new CircuitBreakerPolicy(breaker);

			var result = await policy.HandleAsync((Func<CancellationToken, Task>)null);

			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.DelegateIsNull));
			Assert.That(breaker.EnterCount, Is.Zero);
		}

		[Test]
		public async Task Should_Return_CanceledEarly_Async_And_NoEntryConsumed_When_TokenPreCanceled()
		{
			var breaker = FakeCircuitBreaker.Permitted();
			var policy = new CircuitBreakerPolicy(breaker);

			using (var cts = new CancellationTokenSource())
			{
				cts.Cancel();

				bool ran = false;
				var result = await policy.HandleAsync(ct =>
				{
					ran = true;
					return Task.CompletedTask;
				}, token: cts.Token);

				Assert.That(ran, Is.False);
				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.NoError, Is.True);
				Assert.That(breaker.EnterCount, Is.Zero);
			}
		}

		[Test]
		public void Should_ThrowArgumentNullException_When_BreakerIsNull()
		{
			Assert.Throws<ArgumentNullException>(() => new CircuitBreakerPolicy(null));
		}

		[Test]
		public void Should_ExposeHelpers_OnNonOpenResult()
		{
			var breaker = FakeCircuitBreaker.Permitted();
			var policy = new CircuitBreakerPolicy(breaker);

			var result = policy.Handle(() => { });

			Assert.That(result.IsCircuitBreakerOpen(), Is.False);
			Assert.That(result.GetCircuitBreakerRetryAfter(), Is.Null);
		}

		[Test]
		public void Should_Return_FailedPolicyProcessorResult_With_ProcessedError_When_Permitted_Delegate_Throws()
		{
			int processedCount = 0;
			var breaker = FakeCircuitBreaker.Permitted();
			var processor = new BulkErrorProcessor().WithErrorProcessorOf((Exception _) => processedCount++);
			var policy = new CircuitBreakerPolicy(breaker, processor);

			var result = policy.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsCircuitBreakerOpen(), Is.False);
			Assert.That(result.IsCanceled, Is.False);
			Assert.That(result.IsSuccess, Is.False);
			Assert.That(result.NoError, Is.False);
			Assert.That(result.Errors.Count(), Is.EqualTo(1));
			Assert.That(result.LastError, Is.TypeOf<InvalidOperationException>());
			Assert.That(processedCount, Is.EqualTo(1));
			Assert.That(breaker.FailureCount, Is.EqualTo(1));
			Assert.That(breaker.SuccessCount, Is.Zero);
		}

		[Test]
		public void Should_Return_FailedGenericResult_When_Permitted_GenericDelegate_Throws()
		{
			var breaker = FakeCircuitBreaker.Permitted();
			var policy = new CircuitBreakerPolicy(breaker);

			var result = policy.Handle<int>(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsCircuitBreakerOpen(), Is.False);
			Assert.That(result.IsSuccess, Is.False);
			Assert.That(result.Result, Is.EqualTo(default(int)));
			Assert.That(result.LastError, Is.TypeOf<InvalidOperationException>());
			Assert.That(breaker.FailureCount, Is.EqualTo(1));
		}

		[Test]
		public async Task Should_Return_FailedResult_Async_When_Permitted_Delegate_Throws()
		{
			int processedCount = 0;
			var breaker = FakeCircuitBreaker.Permitted();
			var processor = new BulkErrorProcessor().WithErrorProcessorOf((Exception _) => processedCount++);
			var policy = new CircuitBreakerPolicy(breaker, processor);

			Func<CancellationToken, Task> func = _ => throw new InvalidOperationException("boom");
			var result = await policy.HandleAsync(func);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsCircuitBreakerOpen(), Is.False);
			Assert.That(result.IsCanceled, Is.False);
			Assert.That(result.IsSuccess, Is.False);
			Assert.That(result.NoError, Is.False);
			Assert.That(result.Errors.Count(), Is.EqualTo(1));
			Assert.That(processedCount, Is.EqualTo(1));
			Assert.That(breaker.FailureCount, Is.EqualTo(1));
		}

		[Test]
		public async Task Should_Return_FailedGenericResult_Async_When_Permitted_GenericDelegate_Throws()
		{
			var breaker = FakeCircuitBreaker.Permitted();
			var policy = new CircuitBreakerPolicy(breaker);

			Func<CancellationToken, Task<int>> func = _ => throw new InvalidOperationException("boom");
			var result = await policy.HandleAsync(func);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsSuccess, Is.False);
			Assert.That(result.Result, Is.EqualTo(default(int)));
			Assert.That(result.LastError, Is.TypeOf<InvalidOperationException>());
			Assert.That(breaker.FailureCount, Is.EqualTo(1));
		}

		[Test]
		public void Should_Record_Neither_Outcome_When_Delegate_Cancels()
		{
			using (var cts = new CancellationTokenSource())
			{
				var breaker = FakeCircuitBreaker.Permitted();
				var policy = new CircuitBreakerPolicy(breaker);

				var result = policy.Handle(() =>
				{
					cts.Cancel();
					throw new OperationCanceledException(cts.Token);
				}, cts.Token);

				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.IsFailed, Is.True);
				Assert.That(breaker.SuccessCount, Is.Zero);
				Assert.That(breaker.FailureCount, Is.Zero);
			}
		}

		[Test]
		public void Should_NotRecord_FilterUnsatisfied_Failure_And_NotTrip_Circuit()
		{
			var breaker = new ConsecutiveFailureCircuitBreaker(1, TimeSpan.FromMinutes(1));
			var policy = new CircuitBreakerPolicy(breaker).ExcludeError<InvalidOperationException>();

			var result = policy.Handle(() => throw new InvalidOperationException("excluded"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.ErrorFilterUnsatisfied, Is.True);
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Closed));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);
		}

		[Test]
		public void Should_Return_FailedFilterUnsatisfied_Result_Without_Recording_When_ExceptionExcluded()
		{
			var breaker = FakeCircuitBreaker.Permitted();
			bool handlerRan = false;
			var policy = new CircuitBreakerPolicy(breaker, new BulkErrorProcessor())
				.ExcludeError<InvalidOperationException>();
			policy.AddPolicyResultHandler(_ => handlerRan = true);

			var exception = new InvalidOperationException("boom");
			var result = policy.Handle(() => throw exception);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.ErrorFilterUnsatisfied, Is.True);
			Assert.That(result.LastError, Is.SameAs(exception));
			Assert.That(handlerRan, Is.True);
			Assert.That(breaker.EnterCount, Is.EqualTo(1));
			Assert.That(breaker.SuccessCount, Is.Zero);
			Assert.That(breaker.FailureCount, Is.Zero);
			Assert.That(breaker.AbandonedCount, Is.EqualTo(1));
		}

		[Test]
		public void Should_Execute_ParamDelegate_And_Enter_Circuit_When_Permitted()
		{
			int entered = 0;
			var breaker = new FakeCircuitBreaker(() =>
			{
				entered++;
				return CircuitBreakerResult.Permitted;
			});
			var policy = new CircuitBreakerPolicy(breaker);

			var result = policy.Handle(i => i.ToString(), 42);

			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.Result, Is.EqualTo("42"));
			Assert.That(entered, Is.EqualTo(1));
			Assert.That(breaker.SuccessCount, Is.EqualTo(1));
		}

		[Test]
		public void Should_Return_DefaultResult_When_ParamHandleIsDenied()
		{
			var breaker = FakeCircuitBreaker.Denied(TimeSpan.FromSeconds(1));
			var policy = new CircuitBreakerPolicy(breaker);

			bool ran = false;
			var result = policy.Handle(i =>
			{
				ran = true;
				return i.ToString();
			}, 42);

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
			Assert.That(result.Result, Is.EqualTo(default(string)));
			Assert.That(breaker.SuccessCount, Is.Zero);
			Assert.That(breaker.FailureCount, Is.Zero);
		}

		[Test]
		public void Should_Return_DelegateIsNull_And_NoEntryConsumed_When_ParamDelegateIsNull()
		{
			var breaker = FakeCircuitBreaker.Permitted();
			var policy = new CircuitBreakerPolicy(breaker);

			var result = policy.Handle((Func<int, string>)null, 42);

			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.DelegateIsNull));
			Assert.That(breaker.EnterCount, Is.Zero);
		}

		[Test]
		public void Should_Return_CanceledEarly_And_NoEntryConsumed_When_ParamTokenPreCanceled()
		{
			var breaker = FakeCircuitBreaker.Permitted();
			var policy = new CircuitBreakerPolicy(breaker);

			using (var cts = new CancellationTokenSource())
			{
				cts.Cancel();

				bool ran = false;
				var result = policy.Handle(i =>
				{
					ran = true;
					return i.ToString();
				}, 42, cts.Token);

				Assert.That(ran, Is.False);
				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.NoError, Is.True);
				Assert.That(breaker.EnterCount, Is.Zero);
			}
		}

		[Test]
		public void Should_Pass_Param_To_TypedErrorProcessor_When_ParamHandle_Throws()
		{
			bool invoked = false;
			int? capturedParam = null;
			var processors = new PipelineErrorProcessors<int>
			{
				(Exception _, ProcessingErrorInfo<int> pi) =>
				{
					invoked = true;
					capturedParam = pi.Param;
				}
			};

			var breaker = FakeCircuitBreaker.Permitted();
			var policy = new CircuitBreakerPolicy(breaker);
			foreach (var processor in processors)
			{
				policy.PolicyProcessor.WithErrorProcessor(processor);
			}

			var result = policy.Handle<int, string>(_ => throw new InvalidOperationException("boom"), 42);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.NoError, Is.False);
			Assert.That(invoked, Is.True);
			Assert.That(capturedParam, Is.EqualTo(42));
			Assert.That(breaker.FailureCount, Is.EqualTo(1));
		}

		[Test]
		public async Task Should_Pass_Param_To_TypedErrorProcessor_When_ParamHandleAsync_Throws()
		{
			bool invoked = false;
			int? capturedParam = null;
			var processors = new PipelineErrorProcessors<int>
			{
				(Exception _, ProcessingErrorInfo<int> pi) =>
				{
					invoked = true;
					capturedParam = pi.Param;
				}
			};

			var breaker = FakeCircuitBreaker.Permitted();
			var policy = new CircuitBreakerPolicy(breaker);
			foreach (var processor in processors)
			{
				policy.PolicyProcessor.WithErrorProcessor(processor);
			}

			var result = await policy.HandleAsync((Func<int, CancellationToken, Task<string>>)((i, _) => { throw new InvalidOperationException("boom"); }), 42, CancellationToken.None);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.NoError, Is.False);
			Assert.That(invoked, Is.True);
			Assert.That(capturedParam, Is.EqualTo(42));
			Assert.That(breaker.FailureCount, Is.EqualTo(1));
		}

		[Test]
		public async Task Should_Execute_AsyncParamDelegate_And_Enter_Circuit_When_Permitted()
		{
			int entered = 0;
			var breaker = new FakeCircuitBreaker(() =>
			{
				entered++;
				return CircuitBreakerResult.Permitted;
			});
			var policy = new CircuitBreakerPolicy(breaker);

			var result = await policy.HandleAsync(async (i, _) =>
			{
				await Task.Delay(1);
				return i.ToString();
			}, 42, CancellationToken.None);

			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.Result, Is.EqualTo("42"));
			Assert.That(entered, Is.EqualTo(1));
			Assert.That(breaker.SuccessCount, Is.EqualTo(1));
		}

		[TestCase(true)]
		[TestCase(false)]
		public async Task Should_Execute_AsyncParamDelegate_WithConfigureAwait_And_Enter_Circuit_When_Permitted(bool configureAwait)
		{
			int entered = 0;
			var breaker = new FakeCircuitBreaker(() =>
			{
				entered++;
				return CircuitBreakerResult.Permitted;
			});
			var policy = new CircuitBreakerPolicy(breaker);

			var result = await policy.HandleAsync(async (i, _) =>
			{
				await Task.Delay(1);
				return i.ToString();
			}, 42, configureAwait, CancellationToken.None);

			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.Result, Is.EqualTo("42"));
			Assert.That(entered, Is.EqualTo(1));
		}

		[Test]
		public async Task Should_Return_DefaultResult_Async_When_ParamHandleIsDenied()
		{
			var breaker = FakeCircuitBreaker.Denied(TimeSpan.FromSeconds(1));
			var policy = new CircuitBreakerPolicy(breaker);

			bool ran = false;
			var result = await policy.HandleAsync(async (i, _) =>
			{
				await Task.Delay(1);
				ran = true;
				return i.ToString();
			}, 42, CancellationToken.None);

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsCircuitBreakerOpen(), Is.True);
			Assert.That(result.Result, Is.EqualTo(default(string)));
		}

		[Test]
		public async Task Should_Return_DelegateIsNull_Async_And_NoEntryConsumed_When_ParamDelegateIsNull()
		{
			var breaker = FakeCircuitBreaker.Permitted();
			var policy = new CircuitBreakerPolicy(breaker);

			var result = await policy.HandleAsync((Func<int, CancellationToken, Task<string>>)null, 42, CancellationToken.None);

			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.DelegateIsNull));
			Assert.That(breaker.EnterCount, Is.Zero);
		}

		[Test]
		public async Task Should_Return_CanceledEarly_Async_And_NoEntryConsumed_When_ParamTokenPreCanceled()
		{
			var breaker = FakeCircuitBreaker.Permitted();
			var policy = new CircuitBreakerPolicy(breaker);

			using (var cts = new CancellationTokenSource())
			{
				cts.Cancel();

				bool ran = false;
				var result = await policy.HandleAsync(async (i, _) =>
				{
					await Task.Delay(1);
					ran = true;
					return i.ToString();
				}, 42, cts.Token);

				Assert.That(ran, Is.False);
				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.NoError, Is.True);
				Assert.That(breaker.EnterCount, Is.Zero);
			}
		}

		[Test]
		public async Task Should_Return_CanceledResult_Async_When_BreakerThrowsOCE_WithCanceledToken()
		{
			using (var cts = new CancellationTokenSource())
			{
				Task<CircuitBreakerResult> enter(CancellationToken token)
				{
					cts.Cancel();
					throw new OperationCanceledException(token);
				}
				var breaker = new FakeCircuitBreaker(tryEnterAsync: enter);
				var policy = new CircuitBreakerPolicy(breaker);

				bool ran = false;
				var result = await policy.HandleAsync(_ =>
				{
					ran = true;
					return Task.CompletedTask;
				}, token: cts.Token);

				Assert.That(ran, Is.False);
				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.IsFailed, Is.False);
				Assert.That(result.IsCircuitBreakerOpen(), Is.False);
			}
		}

		[Test]
		public async Task Should_Return_PolicyProcessorFailed_Async_When_BreakerThrowsOtherException()
		{
			var breaker = new FakeCircuitBreaker(
				tryEnter: null,
				tryEnterAsync: (Func<CancellationToken, Task<CircuitBreakerResult>>)(token => throw new InvalidOperationException("breaker failure")));
			var policy = new CircuitBreakerPolicy(breaker);

			bool ran = false;
			var result = await policy.HandleAsync(_ =>
			{
				ran = true;
				return Task.CompletedTask;
			});

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsCircuitBreakerOpen(), Is.False);
			Assert.That(result.LastError, Is.TypeOf<InvalidOperationException>());
		}

		[Test]
		public void Should_Invoke_ResultHandler_When_BreakerFails()
		{
			bool handlerRan = false;
			var breaker = new FakeCircuitBreaker(
				(Func<CancellationToken, CircuitBreakerResult>)(_ => throw new InvalidOperationException("breaker failure")));
			var policy = new CircuitBreakerPolicy(breaker);
			policy.AddPolicyResultHandler<bool>(_ => handlerRan = true);

			bool ran = false;
			var result = policy.Handle(() => ran = true);

			Assert.That(ran, Is.False);
			Assert.That(handlerRan, Is.True);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
		}

		[Test]
		public void Should_Trip_RealBreaker_After_FilterAccepted_Failures()
		{
			var breaker = new ConsecutiveFailureCircuitBreaker(2, TimeSpan.FromMinutes(1));
			var policy = new CircuitBreakerPolicy(breaker);

			policy.Handle(() => throw new InvalidOperationException("boom"));
			policy.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));

			bool ran = false;
			var result = policy.Handle(() => ran = true);

			Assert.That(ran, Is.False);
			Assert.That(result.IsCircuitBreakerOpen(), Is.True);
		}

		[Test]
		public void Should_Record_Failure_When_ErrorFilterThrows_DuringEvaluation()
		{
			var breaker = FakeCircuitBreaker.Permitted();
			var policy = new CircuitBreakerPolicy(breaker)
				.IncludeError<InvalidOperationException>(_ => throw new InvalidOperationException("filter bug"));

			var result = policy.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.ErrorFilterUnsatisfied, Is.False);
			Assert.That(result.CatchBlockErrors.Any(ce => ce.ExceptionSource == CatchBlockExceptionSource.ErrorFilter), Is.True);
			Assert.That(breaker.EnterCount, Is.EqualTo(1));
			Assert.That(breaker.SuccessCount, Is.Zero);
			Assert.That(breaker.FailureCount, Is.EqualTo(1));
		}

		[Test]
		public void Should_Record_Neither_Outcome_When_TokenCanceledAfterPermittedEntry()
		{
			using (var cts = new CancellationTokenSource())
			{
				var breaker = new FakeCircuitBreaker(_ => { cts.Cancel(); return CircuitBreakerResult.Permitted; });
				var policy = new CircuitBreakerPolicy(breaker);

				bool ran = false;
				var result = policy.Handle(() => ran = true, cts.Token);

				Assert.That(ran, Is.False);
				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.NoError, Is.True);
				Assert.That(breaker.EnterCount, Is.EqualTo(1));
				Assert.That(breaker.SuccessCount, Is.Zero);
				Assert.That(breaker.FailureCount, Is.Zero);
			}
		}

		[Test]
		public async Task Should_Record_Neither_Outcome_Async_When_TokenCanceledAfterPermittedEntry()
		{
			using (var cts = new CancellationTokenSource())
			{
				var breaker = new FakeCircuitBreaker(_ => { cts.Cancel(); return CircuitBreakerResult.Permitted; });
				var policy = new CircuitBreakerPolicy(breaker);

				bool ran = false;
				var result = await policy.HandleAsync(_ => { ran = true; return Task.CompletedTask; }, token: cts.Token);

				Assert.That(ran, Is.False);
				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.NoError, Is.True);
				Assert.That(breaker.EnterCount, Is.EqualTo(1));
				Assert.That(breaker.SuccessCount, Is.Zero);
				Assert.That(breaker.FailureCount, Is.Zero);
			}
		}

		[Test]
		public void Should_Report_Abandon_When_A_Permitted_Outcome_Has_No_Verdict()
		{
			var canceledBreaker = FakeCircuitBreaker.Permitted();
			var canceledPolicy = new CircuitBreakerPolicy(canceledBreaker);
			using (var cts = new CancellationTokenSource())
			{
				var canceledResult = canceledPolicy.Handle(() =>
				{
					cts.Cancel();
					throw new OperationCanceledException(cts.Token);
				}, cts.Token);
				Assert.That(canceledResult.IsCanceled, Is.True);
			}
			Assert.That(canceledBreaker.AbandonedCount, Is.EqualTo(1));
			Assert.That(canceledBreaker.SuccessCount, Is.Zero);
			Assert.That(canceledBreaker.FailureCount, Is.Zero);

			var filterBreaker = FakeCircuitBreaker.Permitted();
			var filterPolicy = new CircuitBreakerPolicy(filterBreaker).ExcludeError<InvalidOperationException>();
			var filterResult = filterPolicy.Handle(() => throw new InvalidOperationException("excluded"));
			Assert.That(filterResult.ErrorFilterUnsatisfied, Is.True);
			Assert.That(filterBreaker.AbandonedCount, Is.EqualTo(1));
			Assert.That(filterBreaker.SuccessCount, Is.Zero);
			Assert.That(filterBreaker.FailureCount, Is.Zero);

			var escapeBreaker = FakeCircuitBreaker.Permitted();
			var escapePolicy = new CircuitBreakerPolicy(
				escapeBreaker,
				new ThrowingBulkErrorProcessor(new InvalidOperationException("processor failure")));
			var escapeResult = escapePolicy.Handle(() => throw new InvalidOperationException("boom"));
			Assert.That(escapeResult.IsFailed, Is.True);
			Assert.That(escapeResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(escapeResult.LastError.Message, Is.EqualTo("processor failure"));
			Assert.That(escapeBreaker.AbandonedCount, Is.EqualTo(1));
			Assert.That(escapeBreaker.SuccessCount, Is.Zero);
			Assert.That(escapeBreaker.FailureCount, Is.Zero);
		}

		[Test]
		public void Should_Release_Trial_Slot_When_Trial_Cancels()
		{
			var clock = new FakeStopwatchClock();
			var breaker = new ConsecutiveFailureCircuitBreaker(1, TimeSpan.FromSeconds(1), clock.Provider);
			var policy = new CircuitBreakerPolicy(breaker);

			breaker.OnFailure();
			clock.Advance(TimeSpan.FromSeconds(1));

			using (var cts = new CancellationTokenSource())
			{
				var result = policy.Handle(() =>
				{
					cts.Cancel();
					cts.Token.ThrowIfCancellationRequested();
				}, cts.Token);

				Assert.That(result.IsCanceled, Is.True);
			}

			// The canceled trial carried no verdict: the slot is released for an immediate re-trial.
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);
		}

		[Test]
		public void Should_Release_Trial_Slot_When_Trial_Failure_Is_Excluded_By_ErrorFilter()
		{
			var clock = new FakeStopwatchClock();
			var breaker = new ConsecutiveFailureCircuitBreaker(1, TimeSpan.FromSeconds(1), clock.Provider);
			var policy = new CircuitBreakerPolicy(breaker).ExcludeError<InvalidOperationException>();

			breaker.OnFailure();
			clock.Advance(TimeSpan.FromSeconds(1));

			var result = policy.Handle(() => throw new InvalidOperationException("excluded"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.ErrorFilterUnsatisfied, Is.True);
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);
		}

		[Test]
		public void Should_Release_Trial_Slot_When_Processor_Rethrows_During_Trial()
		{
			var clock = new FakeStopwatchClock();
			var breaker = new ConsecutiveFailureCircuitBreaker(1, TimeSpan.FromSeconds(1), clock.Provider);
			var policy = new CircuitBreakerPolicy(
				breaker,
				new ThrowingBulkErrorProcessor(new InvalidOperationException("processor failure")));

			breaker.OnFailure();
			clock.Advance(TimeSpan.FromSeconds(1));

			var result = policy.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.LastError.Message, Is.EqualTo("processor failure"));
			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Open));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);
		}

		[Test]
		public void Should_Leave_Circuit_Closed_When_Canceled_Outcome_Abandons_While_Closed()
		{
			var breaker = new ConsecutiveFailureCircuitBreaker(1, TimeSpan.FromMinutes(1));
			var policy = new CircuitBreakerPolicy(breaker);

			using (var cts = new CancellationTokenSource())
			{
				var result = policy.Handle(() =>
				{
					cts.Cancel();
					throw new OperationCanceledException(cts.Token);
				}, cts.Token);

				Assert.That(result.IsCanceled, Is.True);
			}

			Assert.That(breaker.State, Is.EqualTo(CircuitBreakerState.Closed));
			Assert.That(breaker.TryEnter().IsPermitted, Is.True);
		}

		[Test]
		public void Should_Contain_OnSuccess_Exception_And_Return_Failed_Result()
		{
			var callbackException = new InvalidOperationException("success callback failure");
			var breaker = new FakeCircuitBreaker(
				() => CircuitBreakerResult.Permitted,
				onSuccess: () => throw callbackException);
			bool handlerRan = false;
			var policy = new CircuitBreakerPolicy(breaker);
			policy.AddPolicyResultHandler(_ => handlerRan = true);

			var result = policy.Handle(() => { });

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.LastError, Is.SameAs(callbackException));
			Assert.That(result.Errors.Contains(callbackException), Is.True);
			Assert.That(handlerRan, Is.True);
			Assert.That(breaker.SuccessCount, Is.EqualTo(1));
			Assert.That(breaker.FailureCount, Is.Zero);
			Assert.That(breaker.AbandonedCount, Is.EqualTo(1));
		}

		[Test]
		public async Task Should_Contain_OnSuccess_Exception_Async_And_Return_Failed_Result()
		{
			var callbackException = new InvalidOperationException("success callback failure");
			var breaker = new FakeCircuitBreaker(
				() => CircuitBreakerResult.Permitted,
				onSuccess: () => throw callbackException);
			bool handlerRan = false;
			var policy = new CircuitBreakerPolicy(breaker);
			policy.AddPolicyResultHandler(_ => handlerRan = true);

			var result = await policy.HandleAsync(_ => Task.CompletedTask);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.LastError, Is.SameAs(callbackException));
			Assert.That(result.Errors.Contains(callbackException), Is.True);
			Assert.That(handlerRan, Is.True);
			Assert.That(breaker.SuccessCount, Is.EqualTo(1));
			Assert.That(breaker.FailureCount, Is.Zero);
			Assert.That(breaker.AbandonedCount, Is.EqualTo(1));
		}

		[Test]
		public void Should_Contain_OnFailure_Exception_After_Delegate_Failure()
		{
			var delegateException = new InvalidOperationException("delegate failure");
			var callbackException = new InvalidOperationException("failure callback failure");
			var breaker = new FakeCircuitBreaker(
				() => CircuitBreakerResult.Permitted,
				onFailure: () => throw callbackException);
			var policy = new CircuitBreakerPolicy(breaker);

			var result = policy.Handle(() => throw delegateException);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.LastError, Is.SameAs(callbackException));
			Assert.That(result.Errors.Contains(delegateException), Is.True);
			Assert.That(result.Errors.Contains(callbackException), Is.True);
			Assert.That(breaker.FailureCount, Is.EqualTo(1));
			Assert.That(breaker.SuccessCount, Is.Zero);
			Assert.That(breaker.AbandonedCount, Is.EqualTo(1));
		}

		[Test]
		public async Task Should_Contain_OnFailure_Exception_After_Delegate_Failure_Async()
		{
			var delegateException = new InvalidOperationException("delegate failure");
			var callbackException = new InvalidOperationException("failure callback failure");
			var breaker = new FakeCircuitBreaker(
				() => CircuitBreakerResult.Permitted,
				onFailure: () => throw callbackException);
			var policy = new CircuitBreakerPolicy(breaker);

			var result = await policy.HandleAsync((Func<CancellationToken, Task>)(_ => throw delegateException));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.LastError, Is.SameAs(callbackException));
			Assert.That(result.Errors.Contains(delegateException), Is.True);
			Assert.That(result.Errors.Contains(callbackException), Is.True);
			Assert.That(breaker.FailureCount, Is.EqualTo(1));
			Assert.That(breaker.SuccessCount, Is.Zero);
			Assert.That(breaker.AbandonedCount, Is.EqualTo(1));
		}

		[Test]
		public void Should_Contain_OnAbandoned_Exception_On_Canceled_Path()
		{
			using (var cts = new CancellationTokenSource())
			{
				var breaker = new FakeCircuitBreaker(
					_ => { cts.Cancel(); return CircuitBreakerResult.Permitted; },
					onAbandoned: () => throw new InvalidOperationException("abandon callback failure"));
				var policy = new CircuitBreakerPolicy(breaker);

				var result = policy.Handle(() => { }, cts.Token);

				Assert.That(result.IsCanceled, Is.True);
				Assert.That(breaker.AbandonedCount, Is.EqualTo(1));
			}
		}

		[Test]
		public async Task Should_Contain_OnAbandoned_Exception_On_Canceled_Path_Async()
		{
			using (var cts = new CancellationTokenSource())
			{
				var breaker = new FakeCircuitBreaker(
					_ => { cts.Cancel(); return CircuitBreakerResult.Permitted; },
					onAbandoned: () => throw new InvalidOperationException("abandon callback failure"));
				var policy = new CircuitBreakerPolicy(breaker);

				var result = await policy.HandleAsync(_ => Task.CompletedTask, token: cts.Token);

				Assert.That(result.IsCanceled, Is.True);
				Assert.That(breaker.AbandonedCount, Is.EqualTo(1));
			}
		}

		[Test]
		public void Should_Contain_OnAbandoned_Exception_On_FilterUnsatisfied_Path()
		{
			var breaker = new FakeCircuitBreaker(
				() => CircuitBreakerResult.Permitted,
				onAbandoned: () => throw new InvalidOperationException("abandon callback failure"));
			var policy = new CircuitBreakerPolicy(breaker).ExcludeError<InvalidOperationException>();

			var result = policy.Handle(() => throw new InvalidOperationException("excluded"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.ErrorFilterUnsatisfied, Is.True);
			Assert.That(breaker.AbandonedCount, Is.EqualTo(1));
			Assert.That(breaker.SuccessCount, Is.Zero);
			Assert.That(breaker.FailureCount, Is.Zero);
		}

		[Test]
		public void Should_Contain_OnAbandoned_Exception_On_ProcessorEscape_Path()
		{
			var processorException = new InvalidOperationException("processor failure");
			var breaker = new FakeCircuitBreaker(
				() => CircuitBreakerResult.Permitted,
				onAbandoned: () => throw new InvalidOperationException("abandon callback failure"));
			var policy = new CircuitBreakerPolicy(breaker, new ThrowingBulkErrorProcessor(processorException));

			var result = policy.Handle(() => throw new InvalidOperationException("delegate failure"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.LastError, Is.SameAs(processorException));
			Assert.That(breaker.AbandonedCount, Is.EqualTo(1));
		}

		[Test]
		public async Task Should_Contain_OnAbandoned_Exception_On_ProcessorEscape_Path_Async()
		{
			var processorException = new InvalidOperationException("processor failure");
			var breaker = new FakeCircuitBreaker(
				() => CircuitBreakerResult.Permitted,
				onAbandoned: () => throw new InvalidOperationException("abandon callback failure"));
			var policy = new CircuitBreakerPolicy(breaker, new ThrowingBulkErrorProcessor(processorException));

			var result = await policy.HandleAsync((Func<CancellationToken, Task>)(_ => throw new InvalidOperationException("delegate failure")));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.LastError, Is.SameAs(processorException));
			Assert.That(breaker.AbandonedCount, Is.EqualTo(1));
		}

		[Test]
		public void Should_Not_Set_ErrorFilterUnsatisfied_When_Processor_Fault_Exception_Carries_Marker()
		{
			var processorException = new InvalidOperationException("processor failure");
			processorException.Data[PolinorErrorConsts.EXCEPTION_DATA_ERRORFILTERUNSATISFIED_KEY] = true;
			var breaker = FakeCircuitBreaker.Permitted();
			var policy = new CircuitBreakerPolicy(breaker, new ThrowingBulkErrorProcessor(processorException));

			var result = policy.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.LastError, Is.SameAs(processorException));
			Assert.That(result.ErrorFilterUnsatisfied, Is.False);
			Assert.That(breaker.AbandonedCount, Is.EqualTo(1));
			Assert.That(breaker.SuccessCount, Is.Zero);
			Assert.That(breaker.FailureCount, Is.Zero);
		}

		[Test]
		public async Task Should_Not_Set_ErrorFilterUnsatisfied_When_Processor_Fault_Exception_Carries_Marker_Async()
		{
			var processorException = new InvalidOperationException("processor failure");
			processorException.Data[PolinorErrorConsts.EXCEPTION_DATA_ERRORFILTERUNSATISFIED_KEY] = true;
			var breaker = FakeCircuitBreaker.Permitted();
			var policy = new CircuitBreakerPolicy(breaker, new ThrowingBulkErrorProcessor(processorException));

			var result = await policy.HandleAsync(
				(Func<CancellationToken, Task>)(_ => throw new InvalidOperationException("delegate failure")));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.LastError, Is.SameAs(processorException));
			Assert.That(result.ErrorFilterUnsatisfied, Is.False);
			Assert.That(breaker.AbandonedCount, Is.EqualTo(1));
			Assert.That(breaker.SuccessCount, Is.Zero);
			Assert.That(breaker.FailureCount, Is.Zero);
		}
	}
}
