using System;

namespace PoliNorError
{
	internal static class FallbackBehaviorExtensions
	{
		internal static FallbackPolicy ToValidatedFallbackPolicy<T>(this FallbackBehavior<T> fallbackBehavior, ErrorProcessorParam policyParams = null)
		{
			if (fallbackBehavior == null)
			{
				throw new ArgumentNullException(nameof(fallbackBehavior));
			}
			if (fallbackBehavior.ExecutionMode == FallbackExecutionMode.None)
			{
				throw new InvalidOperationException($"A {nameof(FallbackBehavior<T>)} with {nameof(FallbackExecutionMode.None)} execution mode has no fallback delegates to add.");
			}
			return (FallbackPolicy)policyParams.GetValueOrDefault().ConfigurePolicy(fallbackBehavior.ToFallbackPolicy());
		}
	}
}
