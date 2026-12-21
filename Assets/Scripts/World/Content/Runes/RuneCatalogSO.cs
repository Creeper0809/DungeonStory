using System;
using System.Collections.Generic;
using DungeonStory.World.Combat;
using DungeonStory.World.Runes;
using UnityEngine;

namespace DungeonStory.World.Content
{
    internal static class RuneRelations
    {
        internal static string Require<T>(T value, Func<T, string> resolve, string owner) where T : ScriptableObject
        {
            if (!value || resolve == null)
                throw new ArgumentException($"Missing {typeof(T).Name} or resolver on {owner}.");
            string key = resolve(value);
            if (string.IsNullOrWhiteSpace(key) || key.Trim() != key)
                throw new ArgumentException($"Unregistered {typeof(T).Name} {value.name} on {owner}.");
            return key;
        }

        internal static string[] Tags(WorldTagSO[] tags, Func<WorldTagSO, string> resolve, string owner) =>
            Array.ConvertAll(tags ?? throw new ArgumentException("Missing tags on " + owner),
                tag => Require(tag, resolve, owner));
    }

    [CreateAssetMenu(menuName = "DungeonStory/World/Runes/Catalog")]
    public sealed class RuneCatalogSO : ScriptableObject
    {
        [SerializeField] private RuneDefinitionSO[] runes = Array.Empty<RuneDefinitionSO>();
        [SerializeField] private CircuitPatternSO[] patterns = Array.Empty<CircuitPatternSO>();
        [SerializeField] private RuneMaterialProfileSO[] materials = Array.Empty<RuneMaterialProfileSO>();
        [SerializeField] private RuneEngravingPolicySO engravingPolicy;
        [SerializeField] private RuneStarterKitSO starterKit;
        [SerializeField] private CombatReactionCatalogSO combatReactions;
        [SerializeField] private Preview[] previews = Array.Empty<Preview>();

        [Serializable]
        private sealed class Preview
        {
            [SerializeField] private CombatReactionSO reaction;
            [SerializeField] private WorldTagSO previous;
            [SerializeField] private string label;
            [SerializeField] private bool antiSynergy;

            internal void Register(Dictionary<string, Preview> byReaction, Func<CombatStatusSO, string> status,
                Func<WorldTagSO, string> tag, Func<EnvironmentChannelSO, string> channel)
            {
                if (!reaction) throw new ArgumentException("Missing preview reaction.");
                string id = reaction.Compile(status, tag, channel).Id;
                byReaction.Add(id, this);
            }

            internal RuneReactionHint Hint(CombatReactionDefinition definition, Func<WorldTagSO, string> tag) =>
                new(RuneRelations.Require(previous, tag, definition.Id), definition.EventTag, label, antiSynergy);
        }

        public RuneCatalog Compile(Func<WorldItemSO, string> resolveItem, Func<WorldTagSO, string> resolveTag,
            Func<EnvironmentChannelSO, string> resolveChannel, IEnumerable<WorldItemSO> allWorldItems = null)
        {
            if (!combatReactions || !engravingPolicy || !starterKit || runes == null || runes.Length == 0 ||
                patterns == null || patterns.Length == 0 || materials == null || previews == null)
                throw new ArgumentException("Incomplete rune catalog on " + name);

            string Tag(WorldTagSO tag) => RuneRelations.Require(tag, resolveTag, name);
            string Channel(EnvironmentChannelSO channel) => RuneRelations.Require(channel, resolveChannel, name);
            combatReactions.Compile(Tag, Channel, out var statuses, out var reactions);
            var statusIds = new HashSet<string>(Array.ConvertAll(statuses, s => s.Id), StringComparer.Ordinal);
            string Status(CombatStatusSO status)
            {
                string key = Tag(status.Tag);
                if (!statusIds.Contains(key)) throw new ArgumentException("Unregistered combat status " + key);
                return key;
            }

            var custom = new Dictionary<string, Preview>(StringComparer.Ordinal);
            foreach (var preview in previews)
                (preview ?? throw new ArgumentException("Missing preview on " + name)).Register(custom, Status, Tag, Channel);
            var hints = new List<RuneReactionHint>();
            foreach (var reaction in reactions)
            {
                if (custom.TryGetValue(reaction.Id, out var preview))
                {
                    hints.Add(preview.Hint(reaction, Tag));
                    custom.Remove(reaction.Id);
                }
                else if (reaction.EventTag != null)
                {
                    // Only consumed statuses are observable here. Unexposed conditions need a preview relation.
                    foreach (var cost in reaction.Costs)
                        hints.Add(new RuneReactionHint(cost.Status, reaction.EventTag, reaction.Id));
                }
            }
            if (custom.Count != 0) throw new ArgumentException("Unregistered preview reaction " + string.Join(", ", custom.Keys));

            var compiledMaterials = new List<MaterialItemDescriptor>(materials.Length);
            var registeredIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var m in materials)
            {
                var desc = m ? m.Compile(resolveItem, Tag, Status) : throw new ArgumentException("Missing material on " + name);
                compiledMaterials.Add(desc);
                registeredIds.Add(desc.ItemId);
            }
            if (allWorldItems != null)
            {
                foreach (var worldItem in allWorldItems)
                {
                    if (!worldItem) continue;
                    string itemId = resolveItem != null ? resolveItem(worldItem) : null;
                    if (string.IsNullOrWhiteSpace(itemId) || !registeredIds.Add(itemId)) continue;
                    var compiled = worldItem.Compile(t => t != null && resolveTag != null && !string.IsNullOrWhiteSpace(resolveTag(t)));
                    compiledMaterials.Add(new MaterialItemDescriptor(itemId, worldItem.DisplayName,
                        compiled.unitMassGrams, compiled.tags));
                }
            }

            var kit = starterKit.Compile(r => Array.IndexOf(runes, r) >= 0 ? r.Id : null,
                p => Array.IndexOf(patterns, p) >= 0 ? p.Id : null);
            return new RuneCatalog(
                Array.ConvertAll(runes, r => r ? r.Compile(Tag, Status) : throw new ArgumentException("Missing rune on " + name)),
                Array.ConvertAll(patterns, p => p ? p.Compile() : throw new ArgumentException("Missing pattern on " + name)),
                compiledMaterials,
                engravingPolicy.Compile(resolveItem), kit, hints);
        }
    }
}
