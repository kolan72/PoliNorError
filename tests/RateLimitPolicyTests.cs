using NUnit.Framework;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class RateLimitPolicyTests
	{
		[Test]
		public void Should_Execute_Delegate_And_Consume_One_Permit_When_Permitted()
		{
			int acquired = 0;
			var limiter = new DelegateRateLimiter(() =>
			{
				acquired++;
				return RateLimitResult.Permitted;
			});
			var policy = new RateLimitPolicy(limiter);

			bool ran = false;
			var result = policy.Handle(() => ran = true);

			Assert.That(ran, Is.True);
			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.NoError, Is.True);
			Assert.That(result.IsFailed, Is.False);
			Assert.That(acquired, Is.EqualTo(1));
		}

		[Test]
		public void Should_Return_FailedExecutionDeniedResult_When_Denied()
		{
			var retryAfter = TimeSpan.FromMilliseconds(250);
			var limiter = new DelegateRateLimiter(() => RateLimitResult.Denied(retryAfter));
			var policy = new RateLimitPolicy(limiter);

			bool handlerRan = false;
			policy.AddPolicyResultHandler<bool>(_ => handlerRan = true);

			bool ran = false;
			var result = policy.Handle(() => ran = true);

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
			Assert.That(result.IsExecutionDenied(), Is.True);
			Assert.That(result.GetRetryAfter(), Is.EqualTo(retryAfter));
			Assert.That(result.IsSuccess, Is.False);
			Assert.That(result.NoError, Is.False);
			Assert.That(result.PolicyName, Is.EqualTo("RateLimitPolicy"));
			Assert.That(handlerRan, Is.True);

			Assert.That(result.LastError, Is.TypeOf<RateLimitException>());
			Assert.That(result.UnprocessedError, Is.TypeOf<RateLimitException>());
			Assert.That(((RateLimitException)result.LastError).RetryAfter, Is.EqualTo(retryAfter));
			Assert.That(result.Errors.OfType<RateLimitException>().Any(), Is.True);
		}

		[Test]
		public void Should_Return_DefaultResult_When_GenericHandleIsDenied()
		{
			var limiter = new DelegateRateLimiter(() => RateLimitResult.Denied(TimeSpan.FromSeconds(1)));
			var policy = new RateLimitPolicy(limiter);

			bool ran = false;
			var result = policy.Handle(() =>
			{
				ran = true;
				return 42;
			});

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsExecutionDenied(), Is.True);
			Assert.That(result.Result, Is.EqualTo(default(int)));
		}

		[Test]
		public void Should_Execute_GenericDelegate_When_Permitted()
		{
			var limiter = new DelegateRateLimiter(() => RateLimitResult.Permitted);
			var policy = new RateLimitPolicy(limiter);

			var result = policy.Handle(() => 42);

			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.Result, Is.EqualTo(42));
		}

		[Test]
		public void Should_Return_DelegateIsNull_And_NoPermitConsumed_When_DelegateIsNull()
		{
			int acquired = 0;
			var limiter = new DelegateRateLimiter(() =>
			{
				acquired++;
				return RateLimitResult.Permitted;
			});
			var policy = new RateLimitPolicy(limiter);

			var result = policy.Handle((Action)null);

			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.DelegateIsNull));
			Assert.That(acquired, Is.Zero);
		}

		[Test]
		public void Should_Return_CanceledEarly_And_NoPermitConsumed_When_TokenPreCanceled()
		{
			int acquired = 0;
			var limiter = new DelegateRateLimiter(() =>
			{
				acquired++;
				return RateLimitResult.Permitted;
			});
			var policy = new RateLimitPolicy(limiter);

			using (var cts = new CancellationTokenSource())
			{
				cts.Cancel();

				bool ran = false;
				var result = policy.Handle(() => ran = true, cts.Token);

				Assert.That(ran, Is.False);
				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.NoError, Is.True);
				Assert.That(result.IsExecutionDenied(), Is.False);
				Assert.That(acquired, Is.Zero);
			}
		}

		[Test]
		public void Should_Return_CanceledResult_When_LimiterThrowsOCE_WithCanceledToken()
		{
			using (var cts = new CancellationTokenSource())
			{
				Func<CancellationToken, RateLimitResult> acquire = token =>
				{
					cts.Cancel();
					throw new OperationCanceledException(token);
				};
				var policy = new RateLimitPolicy(new DelegateRateLimiter(acquire));

				bool ran = false;
				var result = policy.Handle(() => ran = true, cts.Token);

				Assert.That(ran, Is.False);
				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.IsFailed, Is.False);
				Assert.That(result.IsExecutionDenied(), Is.False);
			}
		}

		[Test]
		public void Should_Return_PolicyProcessorFailed_When_LimiterThrowsOtherException()
		{
			var limiter = new DelegateRateLimiter(
				(Func<CancellationToken, RateLimitResult>)(token => throw new InvalidOperationException("limiter failure")));
			var policy = new RateLimitPolicy(limiter);

			bool ran = false;
			var result = policy.Handle(() => ran = true);

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsExecutionDenied(), Is.False);
			Assert.That(result.LastError, Is.TypeOf<InvalidOperationException>());
		}

		[Test]
		public void Should_Return_PolicyProcessorFailed_When_LimiterThrowsOCE_WithUnrelatedToken()
		{
			using (var otherCts = new CancellationTokenSource())
			using (var cts = new CancellationTokenSource())
			{
				Func<CancellationToken, RateLimitResult> acquire =
					token => throw new OperationCanceledException(otherCts.Token);
				var policy = new RateLimitPolicy(new DelegateRateLimiter(acquire));

				var result = policy.Handle(() => { }, cts.Token);

				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
				Assert.That(result.IsCanceled, Is.False);
				Assert.That(result.IsExecutionDenied(), Is.False);
			}
		}

		[Test]
		public async Task Should_Execute_AsyncDelegate_When_Permitted()
		{
			int acquired = 0;
			var limiter = new DelegateRateLimiter((Func<CancellationToken, Task<RateLimitResult>>)(token =>
			{
				acquired++;
				return Task.FromResult(RateLimitResult.Permitted);
			}));
			var policy = new RateLimitPolicy(limiter);

			bool ran = false;
			var result = await policy.HandleAsync(ct =>
			{
				ran = true;
				return Task.CompletedTask;
			});

			Assert.That(ran, Is.True);
			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.NoError, Is.True);
			Assert.That(acquired, Is.EqualTo(1));
		}

		[Test]
		public async Task Should_Return_FailedExecutionDeniedResult_Async_When_Denied()
		{
			var retryAfter = TimeSpan.FromMilliseconds(120);
			var limiter = new DelegateRateLimiter(
				(Func<CancellationToken, Task<RateLimitResult>>)(token => Task.FromResult(RateLimitResult.Denied(retryAfter))));
			var policy = new RateLimitPolicy(limiter);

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
			Assert.That(result.IsExecutionDenied(), Is.True);
			Assert.That(result.GetRetryAfter(), Is.EqualTo(retryAfter));
			Assert.That(result.UnprocessedError, Is.TypeOf<RateLimitException>());
			Assert.That(result.NoError, Is.False);
			Assert.That(handlerRan, Is.True);
		}

		[Test]
		public async Task Should_Return_DefaultResult_Async_When_GenericHandleIsDenied()
		{
			var limiter = new DelegateRateLimiter(
				(Func<CancellationToken, Task<RateLimitResult>>)(token => Task.FromResult(RateLimitResult.Denied())));
			var policy = new RateLimitPolicy(limiter);

			bool ran = false;
			var result = await policy.HandleAsync(ct =>
			{
				ran = true;
				return Task.FromResult(42);
			});

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsExecutionDenied(), Is.True);
			Assert.That(result.Result, Is.EqualTo(default(int)));
		}

		[Test]
		public async Task Should_Return_DelegateIsNull_Async_And_NoPermitConsumed_When_DelegateIsNull()
		{
			int acquired = 0;
			var limiter = new DelegateRateLimiter(() =>
			{
				acquired++;
				return RateLimitResult.Permitted;
			});
			var policy = new RateLimitPolicy(limiter);

			var result = await policy.HandleAsync((Func<CancellationToken, Task>)null);

			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.DelegateIsNull));
			Assert.That(acquired, Is.Zero);
		}

		[Test]
		public async Task Should_Return_CanceledEarly_Async_And_NoPermitConsumed_When_TokenPreCanceled()
		{
			int acquired = 0;
			var limiter = new DelegateRateLimiter(() =>
			{
				acquired++;
				return RateLimitResult.Permitted;
			});
			var policy = new RateLimitPolicy(limiter);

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
				Assert.That(acquired, Is.Zero);
			}
		}

		[Test]
		public void Should_ThrowArgumentNullException_When_LimiterIsNull()
		{
			Assert.Throws<ArgumentNullException>(() => new RateLimitPolicy(null));
		}

		[Test]
		public void Should_ExposeHelpers_OnNonExecutionDeniedResult()
		{
			var limiter = new DelegateRateLimiter(() => RateLimitResult.Permitted);
			var policy = new RateLimitPolicy(limiter);

			var result = policy.Handle(() => { });

			Assert.That(result.IsExecutionDenied(), Is.False);
			Assert.That(result.GetRetryAfter(), Is.Null);
		}

		[Test]
		public void Should_Return_FailedPolicyProcessorResult_With_ProcessedError_When_Permitted_Delegate_Throws()
		{
			int processedCount = 0;
			var limiter = new DelegateRateLimiter(() => RateLimitResult.Permitted);
			var processor = new BulkErrorProcessor().WithErrorProcessorOf((Exception _) => processedCount++);
			var policy = new RateLimitPolicy(limiter, processor);

			var result = policy.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsExecutionDenied(), Is.False);
			Assert.That(result.IsCanceled, Is.False);
			Assert.That(result.IsSuccess, Is.False);
			Assert.That(result.NoError, Is.False);
			Assert.That(result.Errors.Count(), Is.EqualTo(1));
			Assert.That(result.LastError, Is.TypeOf<InvalidOperationException>());
			Assert.That(processedCount, Is.EqualTo(1));
		}

		[Test]
		public void Should_Return_FailedGenericResult_When_Permitted_GenericDelegate_Throws()
		{
			var policy = new RateLimitPolicy(new DelegateRateLimiter(() => RateLimitResult.Permitted));

			var result = policy.Handle<int>(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsExecutionDenied(), Is.False);
			Assert.That(result.IsSuccess, Is.False);
			Assert.That(result.Result, Is.EqualTo(default(int)));
			Assert.That(result.LastError, Is.TypeOf<InvalidOperationException>());
		}

		[Test]
		public async Task Should_Return_FailedResult_Async_When_Permitted_Delegate_Throws()
		{
			int processedCount = 0;
			var limiter = new DelegateRateLimiter(
				_ => Task.FromResult(RateLimitResult.Permitted));
			var processor = new BulkErrorProcessor().WithErrorProcessorOf((Exception _) => processedCount++);
			var policy = new RateLimitPolicy(limiter, processor);

			Func<CancellationToken, Task> func = _ => throw new InvalidOperationException("boom");
			var result = await policy.HandleAsync(func);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsExecutionDenied(), Is.False);
			Assert.That(result.IsCanceled, Is.False);
			Assert.That(result.IsSuccess, Is.False);
			Assert.That(result.NoError, Is.False);
			Assert.That(result.Errors.Count(), Is.EqualTo(1));
			Assert.That(processedCount, Is.EqualTo(1));
		}

		[Test]
		public async Task Should_Return_FailedGenericResult_Async_When_Permitted_GenericDelegate_Throws()
		{
			var policy = new RateLimitPolicy(new DelegateRateLimiter(
				_ => Task.FromResult(RateLimitResult.Permitted)));

			Func<CancellationToken, Task<int>> func = _ => throw new InvalidOperationException("boom");
			var result = await policy.HandleAsync(func);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsSuccess, Is.False);
			Assert.That(result.Result, Is.EqualTo(default(int)));
			Assert.That(result.LastError, Is.TypeOf<InvalidOperationException>());
		}

		[Test]
		public void Should_Execute_ParamDelegate_And_Consume_One_Permit_When_Permitted()
		{
			int acquired = 0;
			var limiter = new DelegateRateLimiter(() =>
			{
				acquired++;
				return RateLimitResult.Permitted;
			});
			var policy = new RateLimitPolicy(limiter);

			var result = policy.Handle(i => i.ToString(), 42);

			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.Result, Is.EqualTo("42"));
			Assert.That(acquired, Is.EqualTo(1));
		}

		[Test]
		public void Should_Return_DefaultResult_When_ParamHandleIsDenied()
		{
			var limiter = new DelegateRateLimiter(() => RateLimitResult.Denied(TimeSpan.FromSeconds(1)));
			var policy = new RateLimitPolicy(limiter);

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
		}

		[Test]
		public void Should_Return_DelegateIsNull_And_NoPermitConsumed_When_ParamDelegateIsNull()
		{
			int acquired = 0;
			var limiter = new DelegateRateLimiter(() =>
			{
				acquired++;
				return RateLimitResult.Permitted;
			});
			var policy = new RateLimitPolicy(limiter);

			var result = policy.Handle((Func<int, string>)null, 42);

			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.DelegateIsNull));
			Assert.That(acquired, Is.Zero);
		}

		[Test]
		public void Should_Return_CanceledEarly_And_NoPermitConsumed_When_ParamTokenPreCanceled()
		{
			int acquired = 0;
			var limiter = new DelegateRateLimiter(() =>
			{
				acquired++;
				return RateLimitResult.Permitted;
			});
			var policy = new RateLimitPolicy(limiter);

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
				Assert.That(acquired, Is.Zero);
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

			var policy = new RateLimitPolicy(new DelegateRateLimiter(() => RateLimitResult.Permitted));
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
		}

		[Test]
		public void Should_NotInvoke_TypedErrorProcessor_When_NonParamHandle_Throws()
		{
			bool invoked = false;
			var processors = new PipelineErrorProcessors<int>();
			processors.Add((Exception _, ProcessingErrorInfo<int> __) => invoked = true);

			var policy = new RateLimitPolicy(new DelegateRateLimiter(() => RateLimitResult.Permitted));
			foreach (var processor in processors)
			{
				policy.PolicyProcessor.WithErrorProcessor(processor);
			}

			var result = policy.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(invoked, Is.False);
		}

		[Test]
		public async Task Should_Return_CanceledResult_Async_When_LimiterThrowsOCE_WithCanceledToken()
		{
			using (var cts = new CancellationTokenSource())
			{
				Task<RateLimitResult> acquire(CancellationToken token)
				{
					cts.Cancel();
					throw new OperationCanceledException(token);
				}
				var policy = new RateLimitPolicy(new DelegateRateLimiter(acquire));

				bool ran = false;
				var result = await policy.HandleAsync(_ =>
				{
					ran = true;
					return Task.CompletedTask;
				}, token: cts.Token);

				Assert.That(ran, Is.False);
				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.IsFailed, Is.False);
				Assert.That(result.IsExecutionDenied(), Is.False);
			}
		}

		[Test]
		public async Task Should_Return_PolicyProcessorFailed_Async_When_LimiterThrowsOtherException()
		{
			var limiter = new DelegateRateLimiter(
				(Func<CancellationToken, Task<RateLimitResult>>)(token => throw new InvalidOperationException("limiter failure")));
			var policy = new RateLimitPolicy(limiter);

			bool ran = false;
			var result = await policy.HandleAsync(_ =>
			{
				ran = true;
				return Task.CompletedTask;
			});

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsExecutionDenied(), Is.False);
			Assert.That(result.LastError, Is.TypeOf<InvalidOperationException>());
		}

		[Test]
		public void Should_Invoke_ResultHandler_When_LimiterFails()
		{
			bool handlerRan = false;
			var limiter = new DelegateRateLimiter(
				(Func<CancellationToken, RateLimitResult>)(_ => throw new InvalidOperationException("limiter failure")));
			var policy = new RateLimitPolicy(limiter);
			policy.AddPolicyResultHandler<bool>(_ => handlerRan = true);

			bool ran = false;
			var result = policy.Handle(() => ran = true);

			Assert.That(ran, Is.False);
			Assert.That(handlerRan, Is.True);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
		}

		[Test]
		public async Task Should_Execute_AsyncParamDelegate_And_Consume_One_Permit_When_Permitted()
		{
			int acquired = 0;
			var limiter = new DelegateRateLimiter(_ =>
			{
				acquired++;
				return Task.FromResult(RateLimitResult.Permitted);
			});
			var policy = new RateLimitPolicy(limiter);

			var result = await policy.HandleAsync(async (i, _) =>
			{
				await Task.Delay(1);
				return i.ToString();
			}, 42, CancellationToken.None);

			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.Result, Is.EqualTo("42"));
			Assert.That(acquired, Is.EqualTo(1));
		}

		[TestCase(true)]
		[TestCase(false)]
		public async Task Should_Execute_AsyncParamDelegate_WithConfigureAwait_And_Consume_One_Permit_When_Permitted(bool configureAwait)
		{
			int acquired = 0;
			var limiter = new DelegateRateLimiter(_ =>
			{
				acquired++;
				return Task.FromResult(RateLimitResult.Permitted);
			});
			var policy = new RateLimitPolicy(limiter);

			var result = await policy.HandleAsync(async (i, _) =>
			{
				await Task.Delay(1);
				return i.ToString();
			}, 42, configureAwait, CancellationToken.None);

			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.Result, Is.EqualTo("42"));
			Assert.That(acquired, Is.EqualTo(1));
		}

		[Test]
		public async Task Should_Return_DefaultResult_Async_When_ParamHandleIsDenied()
		{
			var limiter = new DelegateRateLimiter(
				_ => Task.FromResult(RateLimitResult.Denied(TimeSpan.FromSeconds(1))));
			var policy = new RateLimitPolicy(limiter);

			bool ran = false;
			var result = await policy.HandleAsync(async (i, _) =>
			{
				await Task.Delay(1);
				ran = true;
				return i.ToString();
			}, 42, CancellationToken.None);

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
			Assert.That(result.IsExecutionDenied(), Is.True);
			Assert.That(result.Result, Is.EqualTo(default(string)));
		}

		[Test]
		public async Task Should_Return_DelegateIsNull_Async_And_NoPermitConsumed_When_ParamDelegateIsNull()
		{
			int acquired = 0;
			var limiter = new DelegateRateLimiter(() =>
			{
				acquired++;
				return RateLimitResult.Permitted;
			});
			var policy = new RateLimitPolicy(limiter);

			var result = await policy.HandleAsync((Func<int, CancellationToken, Task<string>>)null, 42, CancellationToken.None);

			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.DelegateIsNull));
			Assert.That(acquired, Is.Zero);
		}

		[Test]
		public async Task Should_Return_CanceledEarly_Async_And_NoPermitConsumed_When_ParamTokenPreCanceled()
		{
			int acquired = 0;
			var limiter = new DelegateRateLimiter(() =>
			{
				acquired++;
				return RateLimitResult.Permitted;
			});
			var policy = new RateLimitPolicy(limiter);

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
				Assert.That(acquired, Is.Zero);
			}
		}

		[Test]
		public async Task Should_Pass_Param_To_TypedErrorProcessor_When_AsyncParamHandle_Throws()
		{
			bool invoked = false;
			int? capturedParam = null;
			var processors = new PipelineErrorProcessors<int>();
			processors.Add((Exception _, ProcessingErrorInfo<int> pi) =>
			{
				invoked = true;
				capturedParam = pi.Param;
			});

			var policy = new RateLimitPolicy(new DelegateRateLimiter(
				_ => Task.FromResult(RateLimitResult.Permitted)));
			foreach (var processor in processors)
			{
				policy.PolicyProcessor.WithErrorProcessor(processor);
			}

			async Task<string> func(int _, CancellationToken __)
			{
				await Task.Delay(1);
				throw new InvalidOperationException("boom");
			}

			var result = await policy.HandleAsync(func, 42, CancellationToken.None);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.NoError, Is.False);
			Assert.That(invoked, Is.True);
			Assert.That(capturedParam, Is.EqualTo(42));
		}

		[Test]
		public void Should_Return_FailedResult_With_ErrorFilterUnsatisfied_When_Permitted_Delegate_Throws_And_Filter_Excludes()
		{
			int processedCount = 0;
			var thrown = new InvalidOperationException("boom");
			var limiter = new DelegateRateLimiter(() => RateLimitResult.Permitted);
			var processor = new BulkErrorProcessor().WithErrorProcessorOf((Exception _) => processedCount++);
			var policy = new RateLimitPolicy(limiter, processor).ExcludeError<InvalidOperationException>();

			bool handlerRan = false;
			policy.AddPolicyResultHandler(_ => handlerRan = true);

			var result = policy.Handle(() => throw thrown);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.ErrorFilterUnsatisfied, Is.True);
			Assert.That(result.IsExecutionDenied(), Is.False);
			Assert.That(result.LastError, Is.SameAs(thrown));
			Assert.That(result.UnprocessedError, Is.SameAs(thrown));
			Assert.That(processedCount, Is.Zero);
			Assert.That(handlerRan, Is.True);
		}

		[Test]
		public async Task Should_Return_FailedResult_With_ErrorFilterUnsatisfied_Async_When_Permitted_Delegate_Throws_And_Filter_Excludes()
		{
			int processedCount = 0;
			var thrown = new InvalidOperationException("boom");
			var limiter = new DelegateRateLimiter(_ => Task.FromResult(RateLimitResult.Permitted));
			var processor = new BulkErrorProcessor().WithErrorProcessorOf((Exception _) => processedCount++);
			var policy = new RateLimitPolicy(limiter, processor).ExcludeError<InvalidOperationException>();

			bool handlerRan = false;
			policy.AddPolicyResultHandler(_ => handlerRan = true);

			Func<CancellationToken, Task> func = _ => throw thrown;
			var result = await policy.HandleAsync(func);

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.ErrorFilterUnsatisfied, Is.True);
			Assert.That(result.IsExecutionDenied(), Is.False);
			Assert.That(result.LastError, Is.SameAs(thrown));
			Assert.That(result.UnprocessedError, Is.SameAs(thrown));
			Assert.That(processedCount, Is.Zero);
			Assert.That(handlerRan, Is.True);
		}

		[Test]
		public void Should_Consume_Permit_And_Not_Refund_When_Permitted_Delegate_Throws()
		{
			var limiter = new FixedWindowRateLimiter(1, TimeSpan.FromMinutes(1), () => 0);
			var policy = new RateLimitPolicy(limiter);

			var first = policy.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(first.IsFailed, Is.True);
			Assert.That(first.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));

			bool ran = false;
			var second = policy.Handle(() => ran = true);

			Assert.That(second.IsExecutionDenied(), Is.True);
			Assert.That(ran, Is.False);
		}

		[Test]
		public void Should_Consume_Permit_And_Not_Refund_When_Permitted_Delegate_Is_Canceled()
		{
			var limiter = new FixedWindowRateLimiter(1, TimeSpan.FromMinutes(1), () => 0);
			var policy = new RateLimitPolicy(limiter);

			using (var cts = new CancellationTokenSource())
			{
				var first = policy.Handle(() =>
				{
					cts.Cancel();
					throw new OperationCanceledException(cts.Token);
				}, cts.Token);

				Assert.That(first.IsCanceled, Is.True);

				bool ran = false;
				var second = policy.Handle(() => ran = true, CancellationToken.None);

				Assert.That(second.IsExecutionDenied(), Is.True);
				Assert.That(ran, Is.False);
			}
		}

		[Test]
		public async Task Should_Consume_Permit_And_Not_Refund_When_Permitted_Async_Delegate_Throws()
		{
			var limiter = new FixedWindowRateLimiter(1, TimeSpan.FromMinutes(1), () => 0);
			var policy = new RateLimitPolicy(limiter);

			Func<CancellationToken, Task> func = _ => throw new InvalidOperationException("boom");
			var first = await policy.HandleAsync(func);

			Assert.That(first.IsFailed, Is.True);
			Assert.That(first.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));

			bool ran = false;
			var second = await policy.HandleAsync(ct =>
			{
				ran = true;
				return Task.CompletedTask;
			});

			Assert.That(second.IsExecutionDenied(), Is.True);
			Assert.That(ran, Is.False);
		}

		[Test]
		public async Task Should_Consume_Permit_And_Not_Refund_When_Permitted_Async_Delegate_Is_Canceled()
		{
			var limiter = new FixedWindowRateLimiter(1, TimeSpan.FromMinutes(1), () => 0);
			var policy = new RateLimitPolicy(limiter);

			using (var cts = new CancellationTokenSource())
			{
				Func<CancellationToken, Task> func = _ =>
				{
					cts.Cancel();
					throw new OperationCanceledException(cts.Token);
				};
				var first = await policy.HandleAsync(func, token: cts.Token);

				Assert.That(first.IsCanceled, Is.True);

				bool ran = false;
				var second = await policy.HandleAsync(ct =>
				{
					ran = true;
					return Task.CompletedTask;
				}, token: CancellationToken.None);

				Assert.That(second.IsExecutionDenied(), Is.True);
				Assert.That(ran, Is.False);
			}
		}

		[Test]
		public void Should_Consume_Permit_And_Not_Refund_When_Error_Filter_Is_Unsatisfied()
		{
			var limiter = new FixedWindowRateLimiter(1, TimeSpan.FromMinutes(1), () => 0);
			var policy = new RateLimitPolicy(limiter).ExcludeError<InvalidOperationException>();

			var first = policy.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(first.IsFailed, Is.True);
			Assert.That(first.ErrorFilterUnsatisfied, Is.True);

			bool ran = false;
			var second = policy.Handle(() => ran = true);

			Assert.That(second.IsExecutionDenied(), Is.True);
			Assert.That(ran, Is.False);
		}

		[Test]
		public void Should_Share_Permit_Budget_When_Policies_Share_Limiter_Concurrently()
		{
			const int permitLimit = 5;
			const int callsPerPolicy = 4;
			var limiter = new FixedWindowRateLimiter(permitLimit, TimeSpan.FromMinutes(1), () => 0L);
			var policies = new[]
			{
				new RateLimitPolicy(limiter),
				new RateLimitPolicy(limiter)
			};
			var executions = 0;
			var denied = 0;
			var errors = 0;

			using (var startSignal = new ManualResetEventSlim(false))
			{
				var threads = new Thread[policies.Length];
				for (var i = 0; i < policies.Length; i++)
				{
					var policy = policies[i];
					threads[i] = new Thread(() =>
					{
						startSignal.Wait();
						for (var j = 0; j < callsPerPolicy; j++)
						{
							try
							{
								var result = policy.Handle(() => { Interlocked.Increment(ref executions); });
								if (result.IsExecutionDenied())
								{
									Interlocked.Increment(ref denied);
								}
							}
							catch (Exception)
							{
								Interlocked.Increment(ref errors);
							}
						}
					});
					threads[i].Start();
				}

				startSignal.Set();
				foreach (var thread in threads)
				{
					Assert.That(thread.Join(TimeSpan.FromSeconds(10)), Is.True, "worker thread did not finish");
				}
			}

			Assert.That(errors, Is.Zero);
			Assert.That(executions, Is.EqualTo(permitLimit));
			Assert.That(denied, Is.EqualTo(policies.Length * callsPerPolicy - permitLimit));
		}

		[Test]
		public void Should_Process_Delegate_Exception_Without_ErrorFilterUnsatisfied_When_Permitted_Filter_Includes()
		{
			int processedCount = 0;
			var limiter = new DelegateRateLimiter(() => RateLimitResult.Permitted);
			var processor = new BulkErrorProcessor().WithErrorProcessorOf((Exception _) => processedCount++);
			var policy = new RateLimitPolicy(limiter, processor).IncludeError<InvalidOperationException>();

			var result = policy.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.ErrorFilterUnsatisfied, Is.False);
			Assert.That(processedCount, Is.EqualTo(1));
		}
	}
}
