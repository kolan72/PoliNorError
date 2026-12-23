using NUnit.Framework;
using System;

namespace PoliNorError.Tests
{
	[TestFixture]
	public class CircuitBreakerResultTests
	{
		[Test]
		public void Should_Permitted_HaveNoRetryAfter()
		{
			var result = CircuitBreakerResult.Permitted;

			Assert.That(result.IsPermitted, Is.True);
			Assert.That(result.RetryAfter, Is.Null);
		}

		[Test]
		public void Should_Denied_WithoutRetryAfter_DefaultToUnknownWait()
		{
			var result = CircuitBreakerResult.Denied();

			Assert.That(result.IsPermitted, Is.False);
			Assert.That(result.RetryAfter, Is.Null);
		}

		[Test]
		public void Should_Denied_WithRetryAfter_PreserveValue()
		{
			var retryAfter = TimeSpan.FromSeconds(2);
			var result = CircuitBreakerResult.Denied(retryAfter);

			Assert.That(result.IsPermitted, Is.False);
			Assert.That(result.RetryAfter, Is.EqualTo(retryAfter));
		}

		[Test]
		public void Should_Denied_ThrowArgumentOutOfRange_WhenRetryAfterIsNegative()
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => CircuitBreakerResult.Denied(TimeSpan.FromMilliseconds(-1)));
		}

		[Test]
		public void Should_BeEqual_When_SameState()
		{
			var retryAfter = TimeSpan.FromSeconds(1);

			Assert.That(CircuitBreakerResult.Permitted, Is.EqualTo(CircuitBreakerResult.Permitted));
			Assert.That(CircuitBreakerResult.Denied(retryAfter), Is.EqualTo(CircuitBreakerResult.Denied(retryAfter)));
			Assert.That(CircuitBreakerResult.Denied() == CircuitBreakerResult.Denied(null), Is.True);
		}

		[Test]
		public void Should_NotBeEqual_When_StateDiffers()
		{
			Assert.That(CircuitBreakerResult.Permitted != CircuitBreakerResult.Denied(), Is.True);
			Assert.That(CircuitBreakerResult.Denied(TimeSpan.FromSeconds(1)), Is.Not.EqualTo(CircuitBreakerResult.Denied(TimeSpan.FromSeconds(2))));
			Assert.That(CircuitBreakerResult.Denied(TimeSpan.FromSeconds(1)), Is.Not.EqualTo(CircuitBreakerResult.Denied()));
		}

		[Test]
		public void Should_DefaultBehaveAsDeniedWithUnknownWait()
		{
			var result = default(CircuitBreakerResult);

			Assert.That(result.IsPermitted, Is.False);
			Assert.That(result.RetryAfter, Is.Null);
			Assert.That(result, Is.EqualTo(CircuitBreakerResult.Denied()));
		}

		[Test]
		public void Should_HaveConsistentGetHashCode_ForEqualValues()
		{
			var retryAfter = TimeSpan.FromSeconds(3);

			Assert.That(CircuitBreakerResult.Denied(retryAfter).GetHashCode(), Is.EqualTo(CircuitBreakerResult.Denied(retryAfter).GetHashCode()));
			Assert.That(CircuitBreakerResult.Permitted.GetHashCode(), Is.EqualTo(CircuitBreakerResult.Permitted.GetHashCode()));
		}
	}
}
