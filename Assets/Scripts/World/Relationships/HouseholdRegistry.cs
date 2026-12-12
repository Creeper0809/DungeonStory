using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;

namespace DungeonStory.World.Relationships
{
    public sealed class HouseholdRegistry
    {
        private sealed class Household
        {
            internal readonly List<string> Members;
            internal readonly ReadOnlyCollection<string> View;
            internal Household(List<string> members) { Members = members; View = members.AsReadOnly(); }
        }

        private readonly Dictionary<string, Household> households = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> byMember = new(StringComparer.Ordinal);
        private long nextId = 1;
        public int Count => households.Count;

        internal HouseholdRegistry() { }

        public bool TryReadHousehold(string residentId, out string householdId)
        {
            householdId = null;
            return residentId != null && byMember.TryGetValue(residentId, out householdId);
        }

        public IReadOnlyList<string> GetMembers(string householdId) =>
            householdId != null && households.TryGetValue(householdId, out var home) ? home.View : Array.Empty<string>();

        internal bool TryAddMember(string householdId, string residentId)
        {
            if (string.IsNullOrWhiteSpace(residentId) || householdId == null ||
                !households.TryGetValue(householdId, out var home) || !byMember.TryAdd(residentId, householdId)) return false;
            home.Members.Add(residentId);
            return true;
        }

        public bool TryForm(string first, string second)
        {
            if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second) || first == second ||
                byMember.ContainsKey(first) || byMember.ContainsKey(second)) return false;
            string id;
            do { id = "household:" + (nextId++).ToString(CultureInfo.InvariantCulture); }
            while (households.ContainsKey(id));
            Add(id, new List<string> { first, second });
            return true;
        }

        public void Visit(Action<string, IReadOnlyList<string>> visitor)
        {
            foreach (var entry in households) visitor(entry.Key, entry.Value.View);
        }

        public void Restore(string id, string[] members)
        {
            if (string.IsNullOrWhiteSpace(id) || households.ContainsKey(id) || members == null || members.Length == 0)
                throw new ArgumentException("Missing or duplicate household: " + id);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string member in members)
                if (string.IsNullOrWhiteSpace(member) || byMember.ContainsKey(member) || !seen.Add(member))
                    throw new ArgumentException($"Invalid or duplicate member '{member}' in household '{id}'.");
            Add(id, new List<string>(members));
        }

        private void Add(string id, List<string> members)
        {
            households.Add(id, new Household(members));
            foreach (string member in members) byMember.Add(member, id);
        }
    }
}
