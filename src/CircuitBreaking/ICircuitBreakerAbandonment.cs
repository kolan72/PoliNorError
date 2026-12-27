namespace PoliNorError
{
	/// <summary>
	/// Optional capability for a breaker to release a permitted entry that ended without a
	/// success or failure verdict (canceled, excluded by the error filter, or thrown out of
	/// the policy processor). Implementing breakers release the half-open trial slot;
	/// non-half-open states are unaffected.
	/// </summary>
	public interface ICircuitBreakerAbandonment
	{
		/// <summary>
		/// Reports that a permitted attempt ended without a success or failure verdict.
		/// </summary>
		void OnAbandoned();
	}
}
