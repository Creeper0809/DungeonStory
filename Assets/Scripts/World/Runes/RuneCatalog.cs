using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace DungeonStory.World.Runes
{
    // Authoring projects combat rules into hints. Only the combat owner can actually apply a reaction.
    public sealed class RuneReactionHint
    {
        public string Previous { get; }
        public string Incoming { get; }
        public string Label { get; }
        public bool IsAntiSynergy { get; }

        public RuneReactionHint(string previous, string incoming, string label, bool isAntiSynergy = false)
        {
            Previous = RuneRules.Key(previous);
            Incoming = RuneRules.Key(incoming);
            Label = RuneRules.Key(label);
            IsAntiSynergy = isAntiSynergy;
        }
    }

    public sealed class RuneCatalog
    {
        public IReadOnlyDictionary<string, RuneDefinition> Runes { get; }
        public IReadOnlyDictionary<string, CircuitPatternDefinition> Patterns { get; }
        public IReadOnlyDictionary<string, MaterialItemDescriptor> Materials { get; }
        public RuneEngravingPolicy EngravingPolicy { get; }
        public RuneStarterKitDefinition StarterKit { get; }
        public IReadOnlyList<RuneReactionHint> ReactionHints { get; }
        internal readonly IReadOnlyList<string> SortedRuneIds;

        public RuneCatalog(IEnumerable<RuneDefinition> runes, IEnumerable<CircuitPatternDefinition> patterns,
            IEnumerable<MaterialItemDescriptor> materials = null, RuneEngravingPolicy engravingPolicy = null,
            RuneStarterKitDefinition starterKit = null, IEnumerable<RuneReactionHint> reactionHints = null)
        {
            Runes = Index(runes, r => r.Id);
            Patterns = Index(patterns, p => p.Id);
            Materials = Index(materials ?? Array.Empty<MaterialItemDescriptor>(), m => m.ItemId);
            EngravingPolicy = engravingPolicy ?? new RuneEngravingPolicy();
            StarterKit = starterKit ?? new RuneStarterKitDefinition(null, null);
            foreach (string id in StarterKit.RuneIds)
                if (!Runes.ContainsKey(id)) throw new ArgumentException("Unknown starter rune " + id);
            foreach (string id in StarterKit.PatternIds)
                if (!Patterns.ContainsKey(id)) throw new ArgumentException("Unknown starter pattern " + id);
            var hints = new List<RuneReactionHint>(reactionHints ?? Array.Empty<RuneReactionHint>());
            if (hints.Contains(null)) throw new ArgumentException("Empty reaction hint.");
            ReactionHints = hints.AsReadOnly();
            var ids = new List<string>(Runes.Keys);
            ids.Sort(StringComparer.Ordinal);
            SortedRuneIds = ids.AsReadOnly();
        }

        private static IReadOnlyDictionary<string, T> Index<T>(IEnumerable<T> source, Func<T, string> key) where T : class
        {
            var items = new Dictionary<string, T>(StringComparer.Ordinal);
            foreach (var item in source ?? throw new ArgumentNullException(nameof(source)))
            {
                if (item == null) throw new ArgumentException("Empty catalog entry.");
                items.Add(key(item), item);
            }
            return new ReadOnlyDictionary<string, T>(items);
        }
    }
}
