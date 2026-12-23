namespace PoliNorError
{
	/// <summary>
	/// The observable state of a circuit breaker.
	/// </summary>
	/// <remarks>
	/// Exposed by the built-in breakers for diagnostics and tests; it is deliberately not part of
	/// <see cref="ICircuitBreaker"/> so custom implementations are free to model state differently.
	/// </remarks>
	public enum CircuitBreakerState
	{
		/// <summary>
		/// The circuit admits attempts; failures are counted against the trip condition.
		/// </summary>
		Closed,
		/// <summary>
		/// The circuit denies attempts until the break duration elapses.
		/// </summary>
		Open,
		/// <summary>
		/// The break duration elapsed; a single trial attempt is in flight and all other attempts are denied.
		/// </summary>
		HalfOpen
	}
}
