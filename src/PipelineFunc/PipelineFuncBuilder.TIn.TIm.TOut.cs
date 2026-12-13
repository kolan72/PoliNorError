using System;
using System.Threading;

namespace PoliNorError
{
	/// <summary>
	/// Concrete implementation of a pipeline function builder.
	/// </summary>
	/// <typeparam name="TIn">The input type for the pipeline.</typeparam>
	/// <typeparam name="TIm">The intermediate type at this step.</typeparam>
	/// <typeparam name="TOut">The output type for the pipeline.</typeparam>
	public class PipelineFuncBuilder<TIn, TIm, TOut> : IPipelineFuncStepBuilder<TIn, TIm, TOut>
	{
		private readonly Func<TIn, CancellationToken, PipelineResult<TOut>> _composed;
		private readonly IPolicyProcessor _tailPolicyProcessor;

		/// <summary>
		/// Initializes a new instance of the <see cref="PipelineFuncBuilder{TIn, TIm, TOut}"/> class.
		/// </summary>
		/// <param name="composed">The function that executes the pipeline composed so far.</param>
		/// <param name="tailPolicy">The policy of the last step added to the pipeline.</param>
		internal PipelineFuncBuilder(
			Func<TIn, CancellationToken, PipelineResult<TOut>> composed,
			IPolicyBase tailPolicy)
		{
			_composed = composed;
			_tailPolicyProcessor = tailPolicy.PolicyProcessor;
		}

		/// <inheritdoc/>
		public IPipelineFuncBuilder<TIn, TOut> ConfigureErrorProcessors(Action<PipelineErrorProcessors<TIm>> configure)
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
		/// Builds the pipeline function.
		/// </summary>
		/// <returns>A function that executes the complete pipeline.</returns>
		public Func<TIn, CancellationToken, PipelineResult<TOut>> Build() => _composed;

		/// <summary>
		/// Adds a function to the pipeline that transforms the output using a specified policy.
		/// </summary>
		/// <typeparam name="TNext">The type of the next step's output.</typeparam>
		/// <param name="fNext">The function to add to the pipeline.</param>
		/// <param name="policy">The policy to use for error handling. If null, a SimplePolicy will be created.</param>
		/// <returns>A step builder for the next pipeline stage.</returns>
		public IPipelineFuncStepBuilder<TIn, TOut, TNext> AddFunc<TNext>(Func<TOut, TNext> fNext, IPolicyBase policy)
		{
			var tailPolicy = policy ?? new SimplePolicy();
			var composed = _composed.Bind(fNext.ToPipelineFunc(tailPolicy));
			return new PipelineFuncBuilder<TIn, TOut, TNext>(composed, tailPolicy);
		}
	}
}
