using System;
using System.Collections;
using System.Collections.Generic;

namespace DungeonStory.World
{
    // The list follows membership changes. Every indexed value captures one instant.
    public sealed class SnapshotList<TEntity, TValue> : IReadOnlyList<TValue>
    {
        private readonly IReadOnlyList<TEntity> source;
        private readonly Func<TEntity, TValue> read;
        public SnapshotList(IReadOnlyList<TEntity> source, Func<TEntity, TValue> read)
        { this.source = source; this.read = read; }

        public int Count => source.Count;
        public TValue this[int index] => read(source[index]);
        public IEnumerator<TValue> GetEnumerator()
        {
            for (int i = 0; i < Count; i++) yield return this[i];
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
