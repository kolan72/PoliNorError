using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	/// <summary>
	/// Builder interface for constructing asynchronous pipeline functions.
	/// </summary>
	/// <typeparam name="TIn">The input type for the pipeline.</typeparam>
	/// <typeparam name="TOut">The output type for the pipeline.</typeparam>
	public interface IAsyncPipelineFuncBuilder<TIn, TOut>
	{
		/// <summary>
		/// Adds an asynchronous function to the pipeline that transforms the output using a specified policy.
		/// </summary>
		/// <typeparam name="TNext">The type of the next step's output.</typeparam>
		/// <param name="fNext">The asynchronous function to add to the pipeline.</param>
		/// <param name="policy">The policy to use for error handling. If null, a SimplePolicy will be created.</param>
		/// <returns>A step builder for the next pipeline stage.</returns>
		IAsyncPipelineFuncStepBuilder<TIn, TOut, TNext> AddFunc<TNext>(Func<TOut, CancellationToken, Task<TNext>> fNext, IPolicyBase policy);

		/// <summary>
		/// Builds the asynchronous pipeline function.
		/// </summary>
		/// <returns>A function that executes the complete asynchronous pipeline.</returns>
		Func<TIn, CancellationToken, Task<PipelineResult<TOut>>> Build();
	}
}
