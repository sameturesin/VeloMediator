using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace VeloMediator.Generator
{
    /// <summary>An array with value equality, so the incremental pipeline can tell that nothing changed.</summary>
    internal readonly struct EquatableArray<T> : IEquatable<EquatableArray<T>>, IEnumerable<T> where T : IEquatable<T>
    {
        private readonly T[]? _items;
        public EquatableArray(IEnumerable<T> items) => _items = items.ToArray();
        public T[] Items => _items ?? Array.Empty<T>();
        public bool Equals(EquatableArray<T> other) => Items.AsSpan().SequenceEqual(other.Items);
        public override bool Equals(object? obj) => obj is EquatableArray<T> o && Equals(o);
        public override int GetHashCode() { var h = 17; foreach (var i in Items) h = unchecked(h * 31 + i.GetHashCode()); return h; }
        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)Items).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
