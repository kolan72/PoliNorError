using System.Collections;
using System.Collections.Generic;

namespace PoliNorError
{
	internal class FlexSyncEnumerable<T> : FlexSyncEnumerable<T>.IWrapper
	{
		private readonly IWrapper _inner;

		public FlexSyncEnumerable(bool forAsync = false, int capacity = 0)
		{
			_inner = !forAsync ? new ListWrapper(capacity) : (IWrapper)new SynchronizedListWrapper(capacity);
		}

		// Makes LINQ Count() O(1) at call sites (e.g. PolicyDelegateCollectionHandler).
		public int Count => _inner.Count;

		public void Add(T t)
		{
			_inner.Add(t);
		}

		public void AddRange(IEnumerable<T> collection)
		{
			_inner.AddRange(collection);
		}

		// Replaces the first occurrence of <paramref name="expected"/> with <paramref name="replacement"/>.
		// Returns false (a no-op) when the expected value is not present.
		public bool Replace(T expected, T replacement)
		{
			return _inner.Replace(expected, replacement);
		}

		public IEnumerator<T> GetEnumerator() => _inner.GetEnumerator();
		IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

		private sealed class ListWrapper : IWrapper
		{
			private readonly List<T> _inner;
			public ListWrapper(int capacity = 0)
			{
				_inner = new List<T>(capacity);
			}

			public int Count => _inner.Count;
			public void Add(T t) => _inner.Add(t);
			public void AddRange(IEnumerable<T> collection) => _inner.AddRange(collection);
			public bool Replace(T expected, T replacement)
			{
				var index = _inner.IndexOf(expected);
				if (index < 0)
				{
					return false;
				}
				_inner[index] = replacement;
				return true;
			}
			public IEnumerator<T> GetEnumerator() => _inner.GetEnumerator();
			IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
		}

		private sealed class SynchronizedListWrapper : IWrapper
		{
			private readonly SynchronizedList<T> _inner;
			public SynchronizedListWrapper(int capacity = 0)
			{
				_inner = new SynchronizedList<T>(capacity);
			}

			public int Count => _inner.Count;
			public void Add(T t) => _inner.Add(t);
			public void AddRange(IEnumerable<T> collection) => _inner.AddRange(collection);
			public bool Replace(T expected, T replacement)
			{
				var list = (IList<T>)_inner;
				var index = list.IndexOf(expected);
				if (index < 0)
				{
					return false;
				}
				list[index] = replacement;
				return true;
			}
			public IEnumerator<T> GetEnumerator() => ((IList<T>)_inner).GetEnumerator();
			IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
		}

		internal interface IWrapper : ICanAddOneAndRange, IReadOnlyCollection<T>
		{
			bool Replace(T expected, T replacement);
		}

		internal interface ICanAddOneAndRange
		{
			void AddRange(IEnumerable<T> collection);
			void Add(T t);
		}
	}
}
