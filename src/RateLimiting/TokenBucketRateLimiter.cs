using System;
using System.Diagnostics;

namespace PoliNorError
{
	/// <summary>
	/// A rate limiter that grants permits from a bucket refilled continuously at a fixed rate.
	/// </summary>
	/// <remarks>
	/// The bucket starts with a configurable number of tokens. The two-argument constructor starts the bucket full,
	/// while other overloads allow starting empty or partially filled. The refill clock starts at construction, so time
	/// elapsed between construction and the first acquisition counts toward refilling the bucket.
	/// When the bucket starts with fewer than one token, acquisitions are denied until enough tokens accrue.
	/// </remarks>
	public sealed class TokenBucketRateLimiter : RateLimiterBase
	{
		private readonly double _capacity;
		private readonly double _refillRatePerSecond;
		private readonly Func<long> _timestampProvider;

		private double _tokens;
		private long _lastTimestamp;

		/// <summary>
		/// Initializes a new instance of the <see cref="TokenBucketRateLimiter"/> class.
		/// The bucket starts full.
		/// </summary>
		/// <param name="capacity">The maximum number of tokens; must be a finite number greater than or equal to 1.</param>
		/// <param name="refillRatePerSecond">The number of tokens added per second; must be a finite number greater than zero.</param>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is NaN, infinite or less than 1, or <paramref name="refillRatePerSecond"/> is NaN, infinite or not positive.</exception>
		public TokenBucketRateLimiter(double capacity, double refillRatePerSecond)
			: this(capacity, refillRatePerSecond, capacity)
		{
		}

		/// <summary>
		/// Initializes a new instance of the <see cref="TokenBucketRateLimiter"/> class with the specified initial number of tokens.
		/// </summary>
		/// <param name="capacity">The maximum number of tokens; must be a finite number greater than or equal to 1.</param>
		/// <param name="refillRatePerSecond">The number of tokens added per second; must be a finite number greater than zero.</param>
		/// <param name="initialTokens">The number of tokens the bucket starts with; must be a finite number in the range [0, <paramref name="capacity"/>].</param>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is NaN, infinite or less than 1, <paramref name="refillRatePerSecond"/> is NaN, infinite or not positive, or <paramref name="initialTokens"/> is NaN, infinite, negative or greater than <paramref name="capacity"/>.</exception>
		public TokenBucketRateLimiter(double capacity, double refillRatePerSecond, double initialTokens)
			: this(capacity, refillRatePerSecond, initialTokens, null)
		{
		}

		internal TokenBucketRateLimiter(double capacity, double refillRatePerSecond, Func<long> timestampProvider)
			: this(capacity, refillRatePerSecond, capacity, timestampProvider)
		{
		}

		internal TokenBucketRateLimiter(double capacity, double refillRatePerSecond, double initialTokens, Func<long> timestampProvider)
		{
			if (double.IsNaN(capacity) || double.IsInfinity(capacity) || capacity < 1)
			{
				throw new ArgumentOutOfRangeException(nameof(capacity), capacity, $"{nameof(capacity)} must be a finite number greater than or equal to 1.");
			}
			if (double.IsNaN(refillRatePerSecond) || double.IsInfinity(refillRatePerSecond) || refillRatePerSecond <= 0)
			{
				throw new ArgumentOutOfRangeException(nameof(refillRatePerSecond), refillRatePerSecond, $"{nameof(refillRatePerSecond)} must be a finite number greater than zero.");
			}
			if (double.IsNaN(initialTokens) || double.IsInfinity(initialTokens) || initialTokens < 0 || initialTokens > capacity)
			{
				throw new ArgumentOutOfRangeException(nameof(initialTokens), initialTokens, $"{nameof(initialTokens)} must be a finite number greater than or equal to 0 and less than or equal to {nameof(capacity)}.");
			}

			_capacity = capacity;
			_refillRatePerSecond = refillRatePerSecond;
			_timestampProvider = timestampProvider ?? Stopwatch.GetTimestamp;
			_tokens = initialTokens;
			_lastTimestamp = _timestampProvider();
		}

		/// <summary>
		/// Attempts to acquire one token from the bucket while holding the internal lock.
		/// </summary>
		/// <returns>
		/// A permitted <see cref="RateLimitResult"/> when at least one token is available, otherwise a denied result whose
		/// <see cref="RateLimitResult.RetryAfter"/> is the time needed to accumulate one token,
		/// or <see langword="null"/> when that delay cannot be represented as a <see cref="TimeSpan"/>.
		/// </returns>
		protected override RateLimitResult TryAcquireCore()
		{
			var now = _timestampProvider();
			Refill(now);

			if (_tokens >= 1)
			{
				_tokens -= 1;
				return RateLimitResult.Permitted;
			}

			return RateLimitResult.Denied(GetRetryAfter());
		}

		private TimeSpan? GetRetryAfter()
		{
			var ticksUntilToken = (1 - _tokens) / _refillRatePerSecond * TimeSpan.TicksPerSecond;

			// A very low refill rate can produce an infinite or unrepresentable delay.
			// Check before converting to long so an unchecked conversion cannot create a bogus delay.
			// (>= : TimeSpan.MaxValue.Ticks widens to 2^63 as double; equality must be rejected too.)
			if (double.IsNaN(ticksUntilToken) || double.IsInfinity(ticksUntilToken) ||
				ticksUntilToken < 0 || ticksUntilToken >= TimeSpan.MaxValue.Ticks)
			{
				return null;
			}

			return TimeSpan.FromTicks((long)Math.Ceiling(ticksUntilToken));
		}

		private void Refill(long now)
		{
			var elapsedSeconds = (now - _lastTimestamp) / (double)Stopwatch.Frequency;
			if (elapsedSeconds <= 0)
			{
				_lastTimestamp = now;
				return;
			}
			_tokens = Math.Min(_capacity, _tokens + elapsedSeconds * _refillRatePerSecond);
			_lastTimestamp = now;
		}
	}
}
