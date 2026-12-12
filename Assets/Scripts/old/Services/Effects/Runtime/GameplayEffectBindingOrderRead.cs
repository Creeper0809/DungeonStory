using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Unity.Profiling;

// Owned only by one synchronous captured read. Binding values remain live.
internal sealed class GameplayEffectBindingOrderRead
{
    private static readonly ProfilerMarker CaptureMarker = new("CharacterEffects.RevisionKey.BindingOrder.Capture");
    private static readonly ProfilerMarker ReuseMarker = new("CharacterEffects.RevisionKey.BindingOrder.Reuse");
    private static readonly ProfilerMarker SmallMarker = new("CharacterEffects.RevisionKey.BindingOrder.Small");
    private static readonly ProfilerMarker UnsharedMarker = new("CharacterEffects.RevisionKey.BindingOrder.Unshared");
    private readonly Entry[] entries;

    internal GameplayEffectBindingOrderRead(int sourceCount) => entries = new Entry[sourceCount];

    internal IEnumerable<GameplayEffectBinding> GetOrderedBindings(
        int sourceIndex, IReadOnlyList<GameplayEffectBinding> effects)
    {
        Type type = effects.GetType();
        if (type != typeof(GameplayEffectBinding[]) && type != typeof(List<GameplayEffectBinding>))
        {
            entries[sourceIndex] = null;
            using var observation = UnsharedMarker.Auto();
            return Sort(effects);
        }

        int count = effects.Count;
        if (count <= 1)
        {
            entries[sourceIndex] = null;
            using var observation = SmallMarker.Auto();
            GameplayEffectBinding only = count == 0 ? null : effects[0];
            // A live List enumerator would introduce mutation exceptions during append.
            return only == null ? Array.Empty<GameplayEffectBinding>()
                : Array.AsReadOnly(new[] { only });
        }

        Entry prior = entries[sourceIndex];
        if (prior != null && prior.Matches(effects, count))
        {
            using var observation = ReuseMarker.Auto();
            return prior.Ordered;
        }

        using (CaptureMarker.Auto())
        {
            var next = new Entry(effects, count);
            entries[sourceIndex] = next;
            return next.Ordered;
        }
    }

    private static IOrderedEnumerable<GameplayEffectBinding> Sort(IEnumerable<GameplayEffectBinding> effects) =>
        effects.Where(item => item != null).OrderBy(item => item.bindingId, StringComparer.Ordinal);

    private sealed class Entry
    {
        private readonly IReadOnlyList<GameplayEffectBinding> collection;
        private readonly ProofRow[] rows;
        internal readonly ReadOnlyCollection<GameplayEffectBinding> Ordered;

        internal Entry(IReadOnlyList<GameplayEffectBinding> effects, int count)
        {
            collection = effects;
            rows = new ProofRow[count];
            int included = 0;
            for (int i = 0; i < count; i++)
            {
                GameplayEffectBinding binding = effects[i];
                rows[i] = new ProofRow(binding);
                if (binding != null) included++;
            }
            var indices = new int[included];
            for (int i = 0, next = 0; i < count; i++)
                if (rows[i].Binding != null) indices[next++] = i;
            // Original indices make equal IDs a total order with the same stable ties.
            Array.Sort(indices, new OriginalOrderComparer(rows));
            var ordered = new GameplayEffectBinding[included];
            for (int i = 0; i < included; i++) ordered[i] = rows[indices[i]].Binding;
            Ordered = Array.AsReadOnly(ordered);
        }

        internal bool Matches(IReadOnlyList<GameplayEffectBinding> effects, int count)
        {
            if (!ReferenceEquals(collection, effects) || rows.Length != count) return false;
            for (int i = 0; i < count; i++)
                if (!ReferenceEquals(rows[i].Binding, effects[i])
                    || !string.Equals(rows[i].Id, effects[i]?.bindingId, StringComparison.Ordinal)) return false;
            return true;
        }

        private readonly struct ProofRow
        {
            internal readonly GameplayEffectBinding Binding;
            internal readonly string Id;
            internal ProofRow(GameplayEffectBinding binding) { Binding = binding; Id = binding?.bindingId; }
        }

        private sealed class OriginalOrderComparer : IComparer<int>
        {
            private readonly ProofRow[] rows;
            internal OriginalOrderComparer(ProofRow[] rows) => this.rows = rows;
            public int Compare(int left, int right)
            {
                int compared = StringComparer.Ordinal.Compare(rows[left].Id, rows[right].Id);
                return compared != 0 ? compared : left.CompareTo(right);
            }
        }
    }
}
