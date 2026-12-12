using System;
using System.Collections.Generic;
using DungeonStory.World.Encounters;

namespace DungeonStory.World.Content
{
    public sealed class EncounterConfiguration
    {
        public FactionRelations Relations { get; }
        public IReadOnlyList<EncounterPartyPolicy> Policies { get; }
        internal EncounterConfiguration(FactionRelations relations, EncounterPartyPolicy[] policies)
        {
            Relations = relations;
            Policies = Array.AsReadOnly((EncounterPartyPolicy[])policies.Clone());
        }
    }

    public static partial class CampaignContentCompiler
    {
        public static EncounterConfiguration CompileEncounters(EncounterSettingsSO settings, Func<string, IEncounterAction> resolver)
        {
            RequireSource(settings);
            if (!settings.Relations || settings.Policies == null)
                throw new ArgumentException("Missing encounter relations or policies on " + settings.name);
            var relations = settings.Relations.Compile();
            var context = new EncounterCompilation(resolver);
            var policies = new EncounterPartyPolicy[settings.Policies.Count];
            var parties = new TravelPartySO[policies.Length];
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < policies.Length; i++)
            {
                var source = settings.Policies[i];
                if (!source || !source.Party) throw new ArgumentException($"Missing encounter policy or party at {i} on {settings.name}.");
                if (!ids.Add(source.Party.Id)) throw new ArgumentException("Duplicate encounter party policy: " + source.Party.Id);
                parties[i] = source.Party;
                policies[i] = source.Compile(context);
            }
            CompileTravelParties(parties);
            return new EncounterConfiguration(relations, policies);
        }
    }

    internal sealed class EncounterCompilation
    {
        private readonly Func<string, IEncounterAction> resolver;
        private readonly Dictionary<string, EncounterActionSO> actionSources = new(StringComparer.Ordinal);
        private readonly Dictionary<string, IEncounterAction> actions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, EncounterRuleSO> ruleSources = new(StringComparer.Ordinal);
        private readonly Dictionary<string, EncounterRule> rules = new(StringComparer.Ordinal);
        internal EncounterCompilation(Func<string, IEncounterAction> resolver) { this.resolver = resolver; }
        internal IEncounterAction Action(EncounterActionSO source)
        {
            string id = source.Id;
            if (actionSources.TryGetValue(id, out var previous) && previous != source)
                throw new ArgumentException("Conflicting encounter action ID " + id + " on " + source.name);
            if (!actions.TryGetValue(id, out var action))
            {
                action = source.Compile(resolver) ?? throw new ArgumentException("Action compiled to null on " + source.name);
                if (action.Id != id) throw new ArgumentException("Compiled encounter action ID differs on " + source.name);
                actionSources.Add(id, source); actions.Add(id, action);
            }
            return action;
        }
        internal EncounterRule Rule(EncounterRuleSO source)
        {
            string id = source.Id;
            if (ruleSources.TryGetValue(id, out var previous) && previous != source)
                throw new ArgumentException("Conflicting encounter rule ID " + id + " on " + source.name);
            if (!rules.TryGetValue(id, out var rule))
            {
                rule = source.Compile(this);
                ruleSources.Add(id, source); rules.Add(id, rule);
            }
            return rule;
        }
    }
}
