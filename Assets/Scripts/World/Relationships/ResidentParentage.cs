using System;
using System.Collections.Generic;

namespace DungeonStory.World.Relationships
{
    [Serializable] public sealed class SavedParents
    {
        public string child, parent, otherParent;
    }

    public sealed partial class RelationshipLedger
    {
        private readonly Dictionary<string, (string parent, string other)> parents = new(StringComparer.Ordinal);

        public bool TryReadParents(string child, out string parent, out string other)
        {
            parent = other = null;
            if (child == null || !parents.TryGetValue(child, out var pair)) return false;
            (parent, other) = pair;
            return true;
        }

        public bool AreImmediateFamily(string first, string second)
        {
            bool hasFirst = parents.TryGetValue(first, out var a);
            bool hasSecond = parents.TryGetValue(second, out var b);
            return (hasFirst && (a.parent == second || a.other == second)) ||
                (hasSecond && (b.parent == first || b.other == first)) ||
                (hasFirst && hasSecond && (a.parent == b.parent || a.parent == b.other || a.other == b.parent || a.other == b.other));
        }

        public void RecordBirth(string child, string parent, string other)
        {
            if (string.IsNullOrEmpty(child) || string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(other) ||
                child == parent || child == other || parent == other || parents.ContainsKey(child) ||
                Households.TryReadHousehold(child, out _)) throw new InvalidOperationException("Invalid newborn family.");
            if (!Households.TryReadHousehold(parent, out var home) &&
                TryReadPartnership(parent, out var partner, out _) && partner == other)
            {
                if (Households.TryReadHousehold(other, out home)) Households.TryAddMember(home, parent);
                else if (Households.TryForm(parent, other)) Households.TryReadHousehold(parent, out home);
            }
            bool housed = home != null ? Households.TryAddMember(home, child) : Households.TryForm(parent, child);
            if (!housed) throw new InvalidOperationException("Cannot register newborn household.");
            parents.Add(child, (parent, other));
            Revision++;
        }

        public SavedParents[] CaptureParentage()
        {
            if (parents.Count == 0) return null;
            var rows = new SavedParents[parents.Count];
            int i = 0;
            foreach (var entry in parents) rows[i++] = new SavedParents
                { child = entry.Key, parent = entry.Value.parent, otherParent = entry.Value.other };
            return rows;
        }

        public void RestoreParentage(SavedParents[] rows, Predicate<string> known)
        {
            if (rows == null) return;
            foreach (var row in rows)
                if (row == null || !known(row.child) || !known(row.parent) || !known(row.otherParent) ||
                    row.child == row.parent || row.child == row.otherParent || row.parent == row.otherParent ||
                    !parents.TryAdd(row.child, (row.parent, row.otherParent)))
                    throw new ArgumentException("Invalid saved parentage.");
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var active = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows) Visit(row.child);
            void Visit(string id)
            {
                if (visited.Contains(id) || !parents.TryGetValue(id, out var pair)) return;
                if (!active.Add(id)) throw new ArgumentException("Cycle in saved parentage.");
                Visit(pair.parent); Visit(pair.other);
                active.Remove(id); visited.Add(id);
            }
        }
    }
}
