using NUnit.Framework;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class TimeoutPolicyTests
	{
		private static readonly TimeSpan ShortTimeout = BlockingWorkload.ShortTimeout;
		private static readonly TimeSpan LongTimeout = BlockingWorkload.LongTimeout;
		private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(10);

		private static TimeoutPolicy CreatePolicyWithOpenGate(FakeStopwatchClock clock, TimeSpan? openDuration = null)
		{
			var policy = new TimeoutPolicy(ShortTimeout, openDuration ?? Cooldown, clock.Provider);
			using (var work = new BlockingWorkload())
			{
				policy.Handle(work.SyncAction);
			}
			return policy;
		}

		[Test]
		public void Should_Execute_Delegate_And_Not_Open_Gate_When_Within_Budget()
		{
			var policy = new TimeoutPolicy(LongTimeout, Cooldown);
			bool ran = false;

			var result = policy.Handle(() => ran = true);

			Assert.That(ran, Is.True);
			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.NoError, Is.True);
			Assert.That(result.IsFailed, Is.False);
			Assert.That(result.IsTimeoutOpen(), Is.False);
			Assert.That(result.GetTimeoutRetryAfter(), Is.Null);
		}

		[Test]
		public void Should_Open_Gate_After_Breach_And_Deny_Next_Execution()
		{
			var policy = new TimeoutPolicy(ShortTimeout, Cooldown);

			bool firstRan = false;
			PolicyResult breachResult;
			using (var work = new BlockingWorkload())
			{
				breachResult = policy.Handle(() => { firstRan = true; work.SyncAction(); });
			}

			Assert.That(firstRan, Is.True);
			Assert.That(breachResult.IsFailed, Is.True);
			Assert.That(breachResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(breachResult.IsTimeoutOpen(), Is.False);
			Assert.That(breachResult.IsCanceled, Is.False);
			Assert.That(breachResult.LastError, Is.TypeOf<TimeoutPolicyException>());
			Assert.That(breachResult.Errors.OfType<TimeoutPolicyException>().Count(), Is.EqualTo(1));

			bool secondRan = false;
			var deniedResult = policy.Handle(() => secondRan = true);

			Assert.That(secondRan, Is.False);
			Assert.That(deniedResult.IsFailed, Is.True);
			Assert.That(deniedResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
			Assert.That(deniedResult.IsTimeoutOpen(), Is.True);
			Assert.That(deniedResult.GetTimeoutRetryAfter(), Is.Not.Null);
			Assert.That(deniedResult.LastError, Is.TypeOf<TimeoutOpenException>());
			Assert.That(deniedResult.UnprocessedError, Is.TypeOf<TimeoutOpenException>());
		}

		[Test]
		public void Should_Return_FailedExecutionDeniedResult_When_GateIsOpen()
		{
			var clock = new FakeStopwatchClock();
			var policy = CreatePolicyWithOpenGate(clock, TimeSpan.FromSeconds(3));

			bool handlerRan = false;
			policy.AddPolicyResultHandler<bool>(_ => handlerRan = true);

			bool ran = false;
			var result = policy.Handle(() => ran = true);

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
			Assert.That(result.IsTimeoutOpen(), Is.True);
			Assert.That(result.GetTimeoutRetryAfter(), Is.EqualTo(TimeSpan.FromSeconds(3)));
			Assert.That(result.IsSuccess, Is.False);
			Assert.That(result.NoError, Is.False);
			Assert.That(result.PolicyName, Is.EqualTo("TimeoutPolicy"));
			Assert.That(handlerRan, Is.True);

			Assert.That(result.LastError, Is.TypeOf<TimeoutOpenException>());
			Assert.That(result.UnprocessedError, Is.TypeOf<TimeoutOpenException>());
			Assert.That(((TimeoutOpenException)result.LastError).RetryAfter, Is.EqualTo(TimeSpan.FromSeconds(3)));
			Assert.That(result.Errors.OfType<TimeoutOpenException>().Any(), Is.True);
		}

		[Test]
		public void Should_NotBeAffected_By_ItsOwnExcludeError_When_GateIsOpen()
		{
			var clock = new FakeStopwatchClock();
			var policy = CreatePolicyWithOpenGate(clock);
			policy.ExcludeError<TimeoutOpenException>();

			bool ran = false;
			var result = policy.Handle(() => ran = true);

			Assert.That(ran, Is.False);
			Assert.That(result.IsTimeoutOpen(), Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.ExecutionDenied));
		}

		[Test]
		public void Should_Return_DefaultResult_When_GenericHandleIsDenied()
		{
			var clock = new FakeStopwatchClock();
			var policy = CreatePolicyWithOpenGate(clock);

			bool ran = false;
			var result = policy.Handle(() =>
			{
				ran = true;
				return 42;
			});

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsTimeoutOpen(), Is.True);
			Assert.That(result.Result, Is.EqualTo(default(int)));
		}

		[Test]
		public void Should_Execute_GenericDelegate_When_Permitted()
		{
			var policy = new TimeoutPolicy(LongTimeout, Cooldown);

			var result = policy.Handle(() => 42);

			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.Result, Is.EqualTo(42));
		}

		[Test]
		public void Should_Return_DelegateIsNull_And_NotConsultGate_When_DelegateIsNull()
		{
			var clock = new FakeStopwatchClock();
			var policy = CreatePolicyWithOpenGate(clock);

			var result = policy.Handle((Action)null);

			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.DelegateIsNull));
			Assert.That(result.IsTimeoutOpen(), Is.False);
			Assert.That(result.PolicyName, Is.EqualTo("TimeoutPolicy"));
		}

		[Test]
		public void Should_Return_CanceledEarly_And_NotConsultGate_When_TokenPreCanceled()
		{
			var clock = new FakeStopwatchClock();
			var policy = CreatePolicyWithOpenGate(clock);

			using (var cts = new CancellationTokenSource())
			{
				cts.Cancel();

				bool ran = false;
				var result = policy.Handle(() => ran = true, cts.Token);

				Assert.That(ran, Is.False);
				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.NoError, Is.True);
				Assert.That(result.IsTimeoutOpen(), Is.False);
				Assert.That(result.FailedReason, Is.Not.EqualTo(PolicyResultFailedReason.ExecutionDenied));
			}
		}

		[Test]
		public void Should_Close_Gate_After_OpenDuration()
		{
			var clock = new FakeStopwatchClock();
			var openDuration = TimeSpan.FromSeconds(1);
			var policy = CreatePolicyWithOpenGate(clock, openDuration);

			Assert.That(policy.Handle(() => { }).IsTimeoutOpen(), Is.True);

			clock.Advance(openDuration);

			bool ran = false;
			var result = policy.Handle(() => ran = true);

			Assert.That(ran, Is.True);
			Assert.That(result.IsTimeoutOpen(), Is.False);
			Assert.That(result.IsSuccess, Is.True);
		}

		[Test]
		public void Should_Compute_RetryAfter_From_Remaining_Cooldown()
		{
			var clock = new FakeStopwatchClock();
			var openDuration = TimeSpan.FromSeconds(1);
			var policy = CreatePolicyWithOpenGate(clock, openDuration);

			Assert.That(policy.Handle(() => { }).GetTimeoutRetryAfter(), Is.EqualTo(TimeSpan.FromSeconds(1)));

			clock.Advance(TimeSpan.FromMilliseconds(400));
			Assert.That(policy.Handle(() => { }).GetTimeoutRetryAfter(), Is.EqualTo(TimeSpan.FromMilliseconds(600)).Within(TimeSpan.FromMilliseconds(1)));
		}

		[Test]
		public void Should_Not_Open_Gate_When_Breach_Is_FilterExcluded()
		{
			var clock = new FakeStopwatchClock();
			var policy = new TimeoutPolicy(ShortTimeout, Cooldown, clock.Provider)
				.ExcludeError<TimeoutPolicyException>();

			PolicyResult result;
			using (var work = new BlockingWorkload())
			{
				result = policy.Handle(work.SyncAction);
			}

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.ErrorFilterUnsatisfied, Is.True);
			Assert.That(result.LastError, Is.TypeOf<TimeoutPolicyException>());

			bool ran = false;
			var next = policy.Handle(() => ran = true);
			Assert.That(ran, Is.True);
			Assert.That(next.IsSuccess, Is.True);
		}

		[Test]
		public void Should_Open_Gate_When_Breach_Is_Explicitly_Included()
		{
			var clock = new FakeStopwatchClock();
			var policy = new TimeoutPolicy(ShortTimeout, Cooldown, clock.Provider)
				.IncludeError<TimeoutPolicyException>();

			using (var work = new BlockingWorkload())
			{
				var breach = policy.Handle(work.SyncAction);
				Assert.That(breach.ErrorFilterUnsatisfied, Is.False);
				Assert.That(breach.LastError, Is.TypeOf<TimeoutPolicyException>());
			}

			Assert.That(policy.Handle(() => { }).IsTimeoutOpen(), Is.True);
		}

		[Test]
		public void Should_Not_Open_Gate_When_Delegate_Throws()
		{
			var policy = new TimeoutPolicy(LongTimeout, Cooldown);

			var result = policy.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.IsTimeoutOpen(), Is.False);
			Assert.That(result.LastError, Is.TypeOf<InvalidOperationException>());

			bool ran = false;
			var next = policy.Handle(() => ran = true);
			Assert.That(ran, Is.True);
			Assert.That(next.IsSuccess, Is.True);
		}

		[Test]
		public void Should_Not_Open_Gate_When_Delegate_Exception_Is_FilterExcluded()
		{
			var policy = new TimeoutPolicy(LongTimeout, Cooldown)
				.ExcludeError<InvalidOperationException>();

			var result = policy.Handle(() => throw new InvalidOperationException("excluded"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.ErrorFilterUnsatisfied, Is.True);

			bool ran = false;
			var next = policy.Handle(() => ran = true);
			Assert.That(ran, Is.True);
			Assert.That(next.IsSuccess, Is.True);
		}

		[Test]
		public void Should_Not_Open_Gate_When_Canceled_During_Execution()
		{
			var policy = new TimeoutPolicy(LongTimeout, Cooldown);

			using (var cts = new CancellationTokenSource())
			{
				var result = policy.Handle(() =>
				{
					cts.Cancel();
					throw new OperationCanceledException(cts.Token);
				}, cts.Token);

				Assert.That(result.IsCanceled, Is.True);
				Assert.That(result.IsFailed, Is.True);
				Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			}

			bool ran = false;
			var next = policy.Handle(() => ran = true);
			Assert.That(ran, Is.True);
			Assert.That(next.IsSuccess, Is.True);
		}

		[Test]
		public void Should_Run_Error_Processors_On_Breach()
		{
			Exception processed = null;
			var bulk = new BulkErrorProcessor().WithErrorProcessorOf((Exception ex) => processed = ex);
			var policy = new TimeoutPolicy(ShortTimeout, Cooldown, bulk);

			PolicyResult result;
			using (var work = new BlockingWorkload())
			{
				result = policy.Handle(work.SyncAction);
			}

			Assert.That(processed, Is.TypeOf<TimeoutPolicyException>());
			Assert.That(processed, Is.SameAs(result.LastError));
		}

		[Test]
		public void Should_Run_Error_Processors_On_Delegate_Exception()
		{
			Exception processed = null;
			var bulk = new BulkErrorProcessor().WithErrorProcessorOf((Exception ex) => processed = ex);
			var policy = new TimeoutPolicy(LongTimeout, Cooldown, bulk);

			var result = policy.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(processed, Is.TypeOf<InvalidOperationException>());
			Assert.That(processed, Is.SameAs(result.LastError));
		}

		[Test]
		public void Should_Not_Run_Error_Processors_On_Denial()
		{
			int processedCount = 0;
			var bulk = new BulkErrorProcessor().WithErrorProcessorOf((Exception _) => processedCount++);
			var clock = new FakeStopwatchClock();
			var policy = new TimeoutPolicy(ShortTimeout, Cooldown, clock.Provider, bulk);
			using (var work = new BlockingWorkload())
			{
				policy.Handle(work.SyncAction);
			}
			var afterBreach = processedCount;

			var denied = policy.Handle(() => { });

			Assert.That(denied.IsTimeoutOpen(), Is.True);
			Assert.That(processedCount, Is.EqualTo(afterBreach));
		}

		[Test]
		public void Should_Invoke_Result_Handlers_On_Breach_And_Denial()
		{
			var clock = new FakeStopwatchClock();
			var policy = new TimeoutPolicy(ShortTimeout, Cooldown, clock.Provider);
			int handlerCount = 0;
			policy.AddPolicyResultHandler(_ => handlerCount++);

			using (var work = new BlockingWorkload())
			{
				policy.Handle(work.SyncAction);
			}
			Assert.That(handlerCount, Is.EqualTo(1));

			policy.Handle(() => { });
			Assert.That(handlerCount, Is.EqualTo(2));
		}

		[Test]
		public void Should_Use_Custom_PolicyName_In_Results()
		{
			var policy = new TimeoutPolicy(LongTimeout, Cooldown)
			{
				PolicyName = "MyTimeout"
			};

			var result = policy.Handle(() => { });

			Assert.That(result.PolicyName, Is.EqualTo("MyTimeout"));

			var nullResult = policy.Handle((Action)null);
			Assert.That(nullResult.PolicyName, Is.EqualTo("MyTimeout"));
			Assert.That(nullResult.LastError.Message, Does.Contain("MyTimeout"));
		}

		[Test]
		public void Should_Throw_When_Arguments_Are_Not_Positive()
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => new TimeoutPolicy(TimeSpan.Zero, TimeSpan.FromSeconds(1)));
			Assert.Throws<ArgumentOutOfRangeException>(() => new TimeoutPolicy(TimeSpan.FromSeconds(1), TimeSpan.Zero));
			Assert.Throws<ArgumentOutOfRangeException>(() => new TimeoutPolicy(TimeSpan.FromSeconds(-1), TimeSpan.FromSeconds(1)));
			Assert.Throws<ArgumentOutOfRangeException>(() => new TimeoutPolicy(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(-1)));
			Assert.Throws<ArgumentOutOfRangeException>(() => new TimeoutPolicy(TimeSpan.Zero, TimeSpan.FromSeconds(1), new BulkErrorProcessor()));
			Assert.Throws<ArgumentOutOfRangeException>(() => new TimeoutPolicy(TimeSpan.FromSeconds(1), TimeSpan.Zero, new BulkErrorProcessor()));
		}

		[Test]
		public void Should_Not_Open_Gate_When_Processor_Throws()
		{
			var throwingProcessor = new ThrowingBulkErrorProcessor(new InvalidOperationException("processor failure"));
			var policy = new TimeoutPolicy(LongTimeout, Cooldown, throwingProcessor);

			var result = policy.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
			Assert.That(result.LastError.Message, Is.EqualTo("processor failure"));

			bool ran = false;
			var next = policy.Handle(() => ran = true);
			Assert.That(ran, Is.True);
		}

		[Test]
		public void Should_Open_Gate_On_Breach_And_Allow_TParam_FastPath()
		{
			var clock = new FakeStopwatchClock();
			var policy = new TimeoutPolicy(LongTimeout, Cooldown, clock.Provider);

			var result = policy.Handle<int, int>(p => p * 2, 21);

			Assert.That(result.IsSuccess, Is.True);
			Assert.That(result.Result, Is.EqualTo(42));

			var breach = new TimeoutPolicy(ShortTimeout, Cooldown, clock.Provider);
			using (var work = new BlockingWorkload())
			{
				var breachResult = breach.Handle<int, int>(p => { work.SyncAction(); return p; }, 7);
				Assert.That(breachResult.IsFailed, Is.True);
				Assert.That(breachResult.FailedReason, Is.EqualTo(PolicyResultFailedReason.PolicyProcessorFailed));
				Assert.That(breachResult.LastError, Is.TypeOf<TimeoutPolicyException>());
			}

			bool ran = false;
			var denied = breach.Handle<int, int>(p => { ran = true; return p; }, 7);
			Assert.That(ran, Is.False);
			Assert.That(denied.IsFailed, Is.True);
			Assert.That(denied.IsTimeoutOpen(), Is.True);
			Assert.That(denied.Result, Is.EqualTo(default(int)));
		}

		[Test]
		public void Should_Return_DefaultResult_When_TParam_FastPath_Denied()
		{
			var clock = new FakeStopwatchClock();
			var policy = CreatePolicyWithOpenGate(clock);

			bool ran = false;
			var result = policy.Handle<int, int>(p => { ran = true; return p; }, 7);

			Assert.That(ran, Is.False);
			Assert.That(result.IsFailed, Is.True);
			Assert.That(result.IsTimeoutOpen(), Is.True);
			Assert.That(result.Result, Is.EqualTo(default(int)));
		}

		[Test]
		public void Should_Deny_Concurrent_Entries_While_Gate_Is_Open()
		{
			var clock = new FakeStopwatchClock();
			var policy = CreatePolicyWithOpenGate(clock);
			int ranCount = 0;

			var tasks = Enumerable.Range(0, 50)
				.Select(_ => Task.Run(() =>
				{
					var r = policy.Handle(() => Interlocked.Increment(ref ranCount));
					Assert.That(r.IsTimeoutOpen(), Is.True);
				}))
				.ToArray();

			Task.WaitAll(tasks);

			Assert.That(ranCount, Is.Zero);
		}

		[Test]
		public void Should_Register_Typed_Error_Processor_On_Policy_Processor()
		{
			int processedCount = 0;
			var policy = new TimeoutPolicy(LongTimeout, Cooldown);
			((ITimeoutPolicyProcessor)policy.PolicyProcessor)
				.WithTypedErrorProcessorOf<InvalidOperationException>((ex, info) => processedCount++);

			var result = policy.Handle(() => throw new InvalidOperationException("boom"));

			Assert.That(result.IsFailed, Is.True);
			Assert.That(processedCount, Is.EqualTo(1));
		}
	}
}
