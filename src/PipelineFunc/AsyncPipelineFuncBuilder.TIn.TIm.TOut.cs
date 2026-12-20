using System;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError
{
	/// <summary>
	/// Concrete implementation of an asynchronous pipeline function builder.
	/// </summary>
	/// <typeparam name="TIn">The input type for the pipeline.</typeparam>
	/// <typeparam name="TIm">The intermediate type at this step.</typeparam>
	/// <typeparam name="TOut">The output type for the pipeline.</typeparam>
	public class AsyncPipelineFuncBuilder<TIn, TIm, TOut> : IAsyncPipelineFuncStepBuilder<TIn, TIm, TOut>
	{
		private readonly Func<TIn, CancellationToken, Task<PipelineResult<TOut>>> _composed;
		private readonly IPolicyProcessor _tailPolicyProcessor;

		/// <summary>
		/// Initializes a new instance of the <see cref="AsyncPipelineFuncBuilder{TIn, TIm, TOut}"/> class.
		/// </summary>
		/// <param name="composed">The function that executes the asynchronous pipeline composed so far.</param>
		/// <param name="tailPolicy">The policy of the last step added to the pipeline.</param>
		internal AsyncPipelineFuncBuilder(
			Func<TIn, CancellationToken, Task<PipelineResult<TOut>>> composed,
			IPolicyBase tailPolicy)
		{
			_composed = composed;
			_tailPolicyProcessor = tailPolicy.PolicyProcessor;
		}

		/// <inheritdoc/>
		public IAsyncPipelineFuncBuilder<TIn, TOut> ConfigureErrorProcessors(Action<PipelineErrorProcessors<TIm>> configure)
		{
			var processors = new PipelineErrorProcessors<TIm>();
			configure(processors);
			foreach(var processor in processors)
			{
				_tailPolicyProcessor.WithErrorProcessor(processor);
			}
			return this;
		}

		/// <summary>
		/// Builds the asynchronous pipeline function.
		/// </summary>
		/// <returns>A function that executes the complete asynchronous pipeline.</returns>
		public Func<TIn, CancellationToken, Task<PipelineResult<TOut>>> Build() => _composed;

		/// <summary>
		/// Adds an asynchronous function to the pipeline that transforms the output using a specified policy.
		/// </summary>
		/// <typeparam name="TNext">The type of the next step's output.</typeparam>
		/// <param name="fNext">The asynchronous function to add to the pipeline.</param>
		/// <param name="policy">The policy to use for error handling. If null, a SimplePolicy will be created.</param>
		/// <returns>A step builder for the next pipeline stage.</returns>
		public IAsyncPipelineFuncStepBuilder<TIn, TOut, TNext> AddFunc<TNext>(Func<TOut, CancellationToken, Task<TNext>> fNext, IPolicyBase policy)
		{
			var tailPolicy = policy ?? new SimplePolicy();
			var composed = _composed.BindAsync(fNext.ToPipelineFuncAsync(tailPolicy));
			return new AsyncPipelineFuncBuilder<TIn, TOut, TNext>(composed, tailPolicy);
		}
	}
}
