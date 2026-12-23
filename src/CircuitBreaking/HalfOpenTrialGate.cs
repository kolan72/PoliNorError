namespace PoliNorError
{
	/// <summary>
	/// Tracks the single in-flight trial that admits execution while a breaker is half-open.
	/// </summary>
	/// <remarks>
	/// The first entry after the break duration elapses starts the trial; further entries are denied
	/// until the trial completes. Not thread-safe on its own — callers must hold their breaker's lock.
	/// </remarks>
	internal sealed class HalfOpenTrialGate
	{
		private bool _trialInFlight;

		/// <summary>
		/// Gets a value indicating whether a trial attempt is currently in flight.
		/// </summary>
		public bool IsTrialInFlight => _trialInFlight;

		/// <summary>
		/// Starts the trial if none is in flight.
		/// </summary>
		/// <returns><see langword="true"/> when the trial was started; <see langword="false"/> when one is already in flight.</returns>
		public bool TryStartTrial()
		{
			if (_trialInFlight)
			{
				return false;
			}
			_trialInFlight = true;
			return true;
		}

		/// <summary>
		/// Marks the in-flight trial as completed.
		/// </summary>
		public void CompleteTrial()
		{
			_trialInFlight = false;
		}
	}
}
