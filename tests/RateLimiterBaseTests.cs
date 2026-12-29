using NUnit.Framework;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class RateLimiterBaseTests
	{
		[Test]
		[NonParallelizable] // lock-contention test: coordinates two threads on the limiter's internal lock
		public void Should_Serialize_Concurrent_Acquisitions()
		{
			int calls = 0;
			Exception threadAFailure = null;
			Exception threadBFailure = null;
			var resultB = default(RateLimitResult);

			using (var aInsideCore = new ManualResetEventSlim(false))
			using (var releaseA = new ManualResetEventSlim(false))
			using (var secondEntered = new ManualResetEventSlim(false))
			{
				var limiter = new TestRateLimiter(() =>
				{
					var call = Interlocked.Increment(ref calls);
					if (call == 1)
					{
						aInsideCore.Set();
						releaseA.Wait();
					}
					else
					{
						secondEntered.Set();
					}
					return RateLimitResult.Permitted;
				});

				var threadA = new Thread(() =>
				{
					try
					{
						limiter.TryAcquire();
					}
					catch (Exception ex)
					{
						threadAFailure = ex;
					}
				});

				Thread threadB = null;
				try
				{
					threadA.Start();
					Assert.That(aInsideCore.Wait(TimeSpan.FromSeconds(10)), Is.True,
						"thread A never entered the core");

					threadB = new Thread(() =>
					{
						try
						{
							resultB = limiter.TryAcquire();
						}
						catch (Exception ex)
						{
							threadBFailure = ex;
						}
					});
					threadB.Start();

					Assert.That(secondEntered.Wait(TimeSpan.FromMilliseconds(200)), Is.False,
						"the second acquisition entered the core while the first was still inside");
				}
				finally
				{
					releaseA.Set();
				}

				Assert.That(threadA.Join(TimeSpan.FromSeconds(10)), Is.True, "thread A did not finish");
				Assert.That(threadB.Join(TimeSpan.FromSeconds(10)), Is.True, "thread B did not finish");
			}

			Assert.That(threadAFailure, Is.Null);
			Assert.That(threadBFailure, Is.Null);
			Assert.That(resultB.IsPermitted, Is.True);
			Assert.That(calls, Is.EqualTo(2));
		}

		[Test]
		public void Should_ThrowOperationCanceled_Without_CallingCore_When_TokenAlreadyCanceled()
		{
			int calls = 0;
			var limiter = new TestRateLimiter(() =>
			{
				Interlocked.Increment(ref calls);
				return RateLimitResult.Permitted;
			});

			using (var cts = new CancellationTokenSource())
			{
				cts.Cancel();

				Assert.Throws<OperationCanceledException>(() => limiter.TryAcquire(cts.Token));
			}

			Assert.That(calls, Is.Zero);
		}

		[Test]
		[NonParallelizable] // lock-contention test: coordinates two threads on the limiter's internal lock
		public void Should_Not_ConsumePermit_When_CancellationHappens_While_WaitingForLock()
		{
			int calls = 0;
			Exception threadAFailure = null;
			Exception threadBFailure = null;

			using (var aInsideCore = new ManualResetEventSlim(false))
			using (var releaseA = new ManualResetEventSlim(false))
			{
				var limiter = new TestRateLimiter(() =>
				{
					var call = Interlocked.Increment(ref calls);
					if (call == 1)
					{
						aInsideCore.Set();
						releaseA.Wait();
					}
					return RateLimitResult.Permitted;
				});

				using (var cts = new CancellationTokenSource())
				{
					var threadA = new Thread(() =>
					{
						try
						{
							limiter.TryAcquire();
						}
						catch (Exception ex)
						{
							threadAFailure = ex;
						}
					});
					threadA.Start();

					Thread threadB = null;
					try
					{
						Assert.That(aInsideCore.Wait(TimeSpan.FromSeconds(10)), Is.True,
							"thread A never entered the core");

						threadB = new Thread(() =>
						{
							try
							{
								limiter.TryAcquire(cts.Token);
							}
							catch (Exception ex)
							{
								threadBFailure = ex;
							}
						});
						threadB.Start();

						Thread.Sleep(TimeSpan.FromSeconds(1));
						cts.Cancel();
					}
					finally
					{
						releaseA.Set();
					}

					Assert.That(threadA.Join(TimeSpan.FromSeconds(10)), Is.True, "thread A did not finish");
					Assert.That(threadB.Join(TimeSpan.FromSeconds(10)), Is.True, "thread B did not finish");
				}
			}

			Assert.That(threadAFailure, Is.Null);
			Assert.That(threadBFailure, Is.InstanceOf<OperationCanceledException>());
			Assert.That(calls, Is.EqualTo(1), "the canceled acquisition must not enter the core");
		}

		[Test]
		public void Should_ReleaseLock_When_CoreThrows()
		{
			int calls = 0;
			var limiter = new TestRateLimiter(() =>
			{
				if (Interlocked.Increment(ref calls) == 1)
				{
					throw new InvalidOperationException("boom");
				}
				return RateLimitResult.Permitted;
			});

			Assert.Throws<InvalidOperationException>(() => limiter.TryAcquire());

			Assert.That(limiter.TryAcquire().IsPermitted, Is.True);
			Assert.That(calls, Is.EqualTo(2));
		}

		[Test]
		public async Task Should_Bridge_TryAcquireAsync_Through_Base()
		{
			int calls = 0;
			var limiter = new TestRateLimiter(() =>
			{
				calls++;
				return calls == 1 ? RateLimitResult.Permitted : RateLimitResult.Denied(TimeSpan.FromSeconds(1));
			});

			var first = await limiter.TryAcquireAsync();
			var second = await limiter.TryAcquireAsync();

			Assert.That(first.IsPermitted, Is.True);
			Assert.That(second.IsPermitted, Is.False);
			Assert.That(second.RetryAfter, Is.EqualTo(TimeSpan.FromSeconds(1)));
			Assert.That(calls, Is.EqualTo(2));

			using (var cts = new CancellationTokenSource())
			{
				cts.Cancel();

				Assert.That(() => limiter.TryAcquireAsync(cts.Token), Throws.InstanceOf<OperationCanceledException>());
			}

			Assert.That(calls, Is.EqualTo(2));
		}

		[Test]
		public async Task Should_Allow_Override_Of_TryAcquireAsync()
		{
			var limiter = new AsyncNativeTestRateLimiter();

			var asyncResult = await limiter.TryAcquireAsync();

			Assert.That(asyncResult.IsPermitted, Is.False);
			Assert.That(limiter.AsyncCalls, Is.EqualTo(1));
			Assert.That(limiter.CoreCalls, Is.Zero);

			var syncResult = limiter.TryAcquire();

			Assert.That(syncResult.IsPermitted, Is.True);
			Assert.That(limiter.CoreCalls, Is.EqualTo(1));
			Assert.That(limiter.AsyncCalls, Is.EqualTo(1));
		}

		private sealed class TestRateLimiter : RateLimiterBase
		{
			private readonly Func<RateLimitResult> _core;

			public TestRateLimiter(Func<RateLimitResult> core = null)
			{
				_core = core ?? (() => RateLimitResult.Permitted);
			}

			protected override RateLimitResult TryAcquireCore() => _core();
		}

		private sealed class AsyncNativeTestRateLimiter : RateLimiterBase
		{
			public int CoreCalls;
			public int AsyncCalls;

			protected override RateLimitResult TryAcquireCore()
			{
				Interlocked.Increment(ref CoreCalls);
				return RateLimitResult.Permitted;
			}

			public override Task<RateLimitResult> TryAcquireAsync(CancellationToken token = default)
			{
				Interlocked.Increment(ref AsyncCalls);
				return Task.FromResult(RateLimitResult.Denied());
			}
		}
	}
}
