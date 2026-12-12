using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public readonly struct ResidentWorkDefinition
    {
        public readonly string Id, DisplayName;
        public readonly int DefaultPriority;

        internal ResidentWorkDefinition(string id, string displayName, int defaultPriority)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(displayName) ||
                defaultPriority < 0 || defaultPriority > ResidentWorkKinds.MaximumPriority)
                throw new ArgumentException("Invalid resident work definition: " + id);
            Id = id; DisplayName = displayName; DefaultPriority = defaultPriority;
        }
    }

    // One immutable index per simulation, shared by its residents and its UI queries.
    internal sealed class ResidentWorkCatalog
    {
        private readonly ResidentWorkDefinition[] definitions;
        private readonly Dictionary<string, int> indices = new(StringComparer.Ordinal);
        private readonly FieldWork[] fields;
        internal IReadOnlyList<ResidentWorkDefinition> Definitions { get; }
        internal int Count => definitions.Length;
        internal ResidentWorkDefinition At(int index) => definitions[index];
        internal FieldWork FieldAt(int index) => fields[index];
        internal int IndexOf(string kind) => kind != null && indices.TryGetValue(kind, out int index) ? index : -1;

        internal ResidentWorkCatalog(IReadOnlyList<(string kind, StationDutyOptions options)> duties)
        {
            var rows = new List<ResidentWorkDefinition>(ResidentWorkKinds.BuiltIn);
            for (int i = 0; i < rows.Count; i++) indices.Add(rows[i].Id, i);
            var registered = new HashSet<string>(StringComparer.Ordinal);
            foreach (var duty in duties)
            {
                if (string.IsNullOrWhiteSpace(duty.kind) || !registered.Add(duty.kind) ||
                    ResidentWorkKinds.FieldFor(duty.kind) != FieldWork.None || string.IsNullOrWhiteSpace(duty.options.Phase))
                    throw new ArgumentException("Invalid or repeated station work registration: " + duty.kind);
                bool known = indices.TryGetValue(duty.kind, out int index);
                string label = duty.options.DisplayName ?? (known ? rows[index].DisplayName : null);
                var definition = new ResidentWorkDefinition(duty.kind, label, duty.options.DefaultPriority);
                if (known) rows[index] = definition;
                else { indices.Add(duty.kind, rows.Count); rows.Add(definition); }
            }
            definitions = rows.ToArray();
            fields = new FieldWork[definitions.Length];
            for (int i = 0; i < fields.Length; i++) fields[i] = ResidentWorkKinds.FieldFor(definitions[i].Id);
            Definitions = Array.AsReadOnly(definitions);
        }
    }
}
