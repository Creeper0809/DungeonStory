using System;
using System.Collections.Generic;

namespace DungeonStory.World.Industry
{
    internal sealed class FacilityCatalog
    {
        private readonly Func<string, bool, bool> canIntroduceItem;
        private readonly Predicate<string> hasEnvironmentChannel;

        internal FacilityCatalog(Func<string, bool, bool> canIntroduceItem, Predicate<string> hasEnvironmentChannel)
        {
            this.canIntroduceItem = canIntroduceItem;
            this.hasEnvironmentChannel = hasEnvironmentChannel;
            RequiresIdentity = individualItems.Contains;
            Definitions = definitions.AsReadOnly();
            ItemIds = itemIds.AsReadOnly();
        }

        private readonly List<FacilityDefinition> definitions = new List<FacilityDefinition>();
        private readonly Dictionary<string, FacilityDefinition> additional = new Dictionary<string, FacilityDefinition>(StringComparer.Ordinal);
        internal IReadOnlyList<FacilityDefinition> Definitions { get; }

        private readonly Dictionary<string, string[]> itemTags = new Dictionary<string, string[]>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> itemMass = new Dictionary<string, int>(StringComparer.Ordinal);
        internal int GetItemMassGrams(string item) => item != null && itemMass.TryGetValue(item, out int grams) ? grams :
            throw new ArgumentException("Unregistered item mass: " + item);
        private readonly HashSet<string> individualItems = new HashSet<string>(StringComparer.Ordinal);
        internal Predicate<string> RequiresIdentity { get; }
        internal bool AcceptsCountedItem(string item) => item != null && itemTags.ContainsKey(item) && !individualItems.Contains(item);
        private readonly List<string> itemIds = new List<string>();
        internal IReadOnlyList<string> ItemIds { get; }
        internal bool IsRegisteredCountedItem(string item) => AcceptsCountedItem(item);
        internal bool MatchesItem(string item, string filter)
        {
            if (string.IsNullOrEmpty(item) || string.IsNullOrEmpty(filter)) return false;
            if (!itemTags.TryGetValue(item, out var tags)) return false;
            return filter[0] != '#' ? item == filter : Array.IndexOf(tags, filter) >= 0;
        }
        internal bool TryRegisterItem(string item, IReadOnlyList<string> tags, int unitMassGrams, bool requiresIdentity)
        {
            if (unitMassGrams <= 0 || string.IsNullOrWhiteSpace(item) || item[0] == '#' || itemTags.ContainsKey(item)) return false;
            if (!canIntroduceItem(item, requiresIdentity)) return false;
            if (requiresIdentity)
            {
                // Counted consumption cannot be reinterpreted as an instance. Storage filters and
                // general production outputs support either handling; existing cargo is checked above.
                foreach (var definition in definitions) if (UsesCountedItem(definition, item)) return false;
            }
            var copy = new string[tags?.Count ?? 0];
            for (int i = 0; i < copy.Length; i++)
            {
                string tag = tags[i];
                if (string.IsNullOrWhiteSpace(tag) || tag.Length < 2 || tag[0] != '#' || Array.IndexOf(copy, tag) >= 0) return false;
                copy[i] = tag;
            }
            itemTags.Add(item, copy);
            itemMass.Add(item, unitMassGrams);
            if (requiresIdentity) individualItems.Add(item);
            if (!itemIds.Contains(item)) itemIds.Add(item);
            return true;
        }

        internal bool TryGetDefinition(string id, out FacilityDefinition definition)
        {
            definition = null;
            return id != null && additional.TryGetValue(id, out definition);
        }

        internal bool TryRegisterDefinition(FacilityDefinition definition)
        {
            if (definition == null || TryGetDefinition(definition.Id, out _)) return false;
            foreach (var item in definition.CountedItems) if (!IsRegisteredCountedItem(item)) return false;
            foreach (var target in definition.ReplenishmentTargets) if (!itemTags.ContainsKey(target.item)) return false;
            foreach (var interaction in definition.Interactions)
                if (interaction.Kind == FacilityInteractionKind.Shelf && !itemTags.ContainsKey(interaction.Item)) return false;
            foreach (var service in definition.ItemServices)
            {
                if (!individualItems.Contains(service.Item) || !definition.AllowsItem(service.Item)) return false;
                for (int i = 0; i < service.Inputs.StackCount; i++) if (!IsRegisteredCountedItem(service.Inputs.StackAt(i).item) || !definition.AllowsItem(service.Inputs.StackAt(i).item)) return false;
                for (int i = 0; i < service.Outputs.StackCount; i++) if (!IsRegisteredCountedItem(service.Outputs.StackAt(i).item) || !definition.AllowsItem(service.Outputs.StackAt(i).item)) return false;
            }
            foreach (var item in individualItems) if (UsesCountedItem(definition, item)) return false;
            foreach (var emission in definition.Emissions)
            {
                if (!hasEnvironmentChannel(emission.Channel)) return false;
            }
            additional.Add(definition.Id, definition);
            definitions.Add(definition);
            return true;
        }

        private static bool UsesCountedItem(FacilityDefinition definition, string item)
        {
            foreach (var reference in definition.CountedItems) if (reference == item) return true;
            return false;
        }

        internal void CopyDefinitionsTo(FacilityCatalog other)
        {
            foreach (var item in itemTags)
            {
                if (!other.TryRegisterItem(item.Key, item.Value, GetItemMassGrams(item.Key), individualItems.Contains(item.Key)))
                    throw new ArgumentException("Cannot restore item definition: " + item.Key);
            }
            foreach (var definition in additional.Values)
            {
                if (!other.TryRegisterDefinition(definition))
                    throw new ArgumentException("Cannot restore facility definition: " + definition.Id);
            }
        }
    }
}
