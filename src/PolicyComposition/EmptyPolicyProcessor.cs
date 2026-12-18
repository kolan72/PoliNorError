using System.Collections;
using System.Collections.Generic;
using System.Linq;
using static PoliNorError.PolicyProcessor;

namespace PoliNorError
{
	internal sealed class EmptyPolicyProcessor : IPolicyProcessor
	{
		internal static readonly EmptyPolicyProcessor Instance = new EmptyPolicyProcessor();

		private EmptyPolicyProcessor() { }

		public ExceptionFilter ErrorFilter => new ExceptionFilter();

		public void AddErrorProcessor(IErrorProcessor newErrorProcessor) { }

		public IEnumerator<IErrorProcessor> GetEnumerator() => Enumerable.Empty<IErrorProcessor>().GetEnumerator();

		IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
	}
}
