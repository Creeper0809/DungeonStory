#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Foundation;
using Newtonsoft.Json;
using Unity.Profiling;
using UnityEngine;
using VContainer;

internal static class MealCultureQueryVerifier
{
    internal const string BeforeName = "Audit.MealCulture.Snapshot";
    internal const string AfterName = "Audit.MealCulture.Owner";
    private static long consumed;

    internal static Action Verify(IObjectResolver services, CharacterActor actor, string output)
    {
        var source = services.Resolve<ICharacterNarrativeQuery>();
        var catalog = services.Resolve<ICharacterNarrativeCatalog>();
        var current = services.Resolve<ICharacterConsumablesWorldPort>();
        var snapshot = new SnapshotQuery(source);
        var previous = Ports(snapshot);
        CharacterId actorId = CharacterPersistentIdentity.Require(actor);
        Require(source.TryGetCultureId(actorId, out var initialCulture), "Actual actor has no culture.");
        var itemId = new ConsumableItemDefinitionId(catalog.Require(initialCulture).preferredItemIds.FirstOrDefault()
            ?? "item:meal-culture-neutral");
        int comparisons = 0;
        CheckQueries(source, snapshot, actorId);
        CheckQueries(source, snapshot, default);
        CheckQueries(source, snapshot, new CharacterId("character:meal-culture-missing"));
        Require(current.GetCultureMealPreference(actorId, itemId) == previous.GetCultureMealPreference(actorId, itemId),
            "Actual application port changed cultural preference.");

        // A separate owner exercises culture changes without changing the measured residents.
        var local = new CharacterNarrativeRuntime(new DungeonRuntimeAggregateRootStore(), catalog);
        var registered = local.Register(actorId, actor.profile.PhenotypeSpeciesId, Array.Empty<string>(), Array.Empty<string>());
        var savedCulture = registered.CultureId;
        var saved = local.Capture();
        var localProjection = new SnapshotQuery(local);
        var localPort = Ports(local);
        Require(catalog.Cultures.Count > 1, "Culture transition fixture needs two authored cultures.");
        int transitions = 0;
        foreach (var definition in catalog.Cultures)
        {
            var target = new SpeciesCultureId(definition.StableId);
            Require(local.TryGetCultureId(actorId, out var prior), "Registered culture is missing.");
            if (!prior.Equals(target))
            {
                local.BeginAssimilation(actorId, target);
                for (int day = 0; day < 119; day++) local.AdvanceAssimilationDay(actorId);
                Require(local.TryGetCultureId(actorId, out var pending) && pending.Equals(prior),
                    "Culture changed before the authored assimilation duration.");
                local.AdvanceAssimilationDay(actorId);
                transitions++;
            }
            CheckQueries(local, localProjection, actorId);
            Require(local.TryGetCultureId(actorId, out var actual) && actual.Equals(target),
                "Completed assimilation was not visible to the narrow query.");
            foreach (string id in definition.preferredItemIds.Concat(definition.forbiddenItemIds)
                .Append("item:meal-culture-neutral").Distinct(StringComparer.Ordinal))
            {
                var expected = definition.forbiddenItemIds.Contains(id, StringComparer.Ordinal)
                    ? CharacterCultureMealPreference.Forbidden
                    : definition.preferredItemIds.Contains(id, StringComparer.Ordinal)
                        ? CharacterCultureMealPreference.Preferred : CharacterCultureMealPreference.Neutral;
                Require(localPort.GetCultureMealPreference(actorId, new ConsumableItemDefinitionId(id)) == expected,
                    "Application preference differs from the current authored culture.");
                comparisons++;
            }
        }
        local.PublishRestore(local.PrepareRestore(saved));
        CheckQueries(local, localProjection, actorId);
        Require(local.TryGetCultureId(actorId, out var restored) && restored.Equals(savedCulture),
            "Restored culture was not visible to the narrow query.");
        foreach (var id in new[] { default(CharacterId), new CharacterId("character:meal-culture-missing") })
            Require(localPort.GetCultureMealPreference(id, itemId) == CharacterCultureMealPreference.Neutral,
                "Missing actor no longer returns the existing neutral preference.");
        Require(localPort.GetCultureMealPreference(actorId, default) == CharacterCultureMealPreference.Neutral,
            "Invalid item no longer returns the existing neutral preference.");

        File.WriteAllText(Path.Combine(output, "meal-culture-query.json"), JsonConvert.SerializeObject(new {
            status = "PASS", comparisons, transitions, actorId = actorId.Value,
            checks = "actual owner vs snapshot-only compatibility projection; invalid/missing actor; authored preferred/forbidden/neutral; assimilation day119/120; restore; read-only version",
            nativeScope = "Same actual actor and item; existing application preference query with snapshot-only query versus direct owner; 20 calls per marker, warmed, alternating order; no whole-game FPS claim"
        }, Formatting.Indented));
        Debug.Log("MEAL_CULTURE_QUERY=PASS; comparisons=" + comparisons + "; transitions=" + transitions);
        var before = new ProfilerMarker(BeforeName);
        var after = new ProfilerMarker(AfterName);
        for (int warm = 0; warm < 10; warm++) { Read(previous); Read(current); }
        bool reverse = false;
        return () => {
            if (reverse) { Sample(after, current); Sample(before, previous); }
            else { Sample(before, previous); Sample(after, current); }
            reverse = !reverse;
        };

        CharacterConsumablesApplicationPorts Ports(ICharacterNarrativeQuery query) => new(
            services.Resolve<IItemDefinitionCatalog>(), services.Resolve<IWorldItemStackRuntime>(),
            services.Resolve<ICharacterAiWorldRegistry>(), services.Resolve<IGameEventBus>(),
            services.Resolve<ICharacterCombatStanceQuery>(), services.Resolve<ICharacterPerformanceQuery>(), query, catalog);
        void CheckQueries(ICharacterNarrativeQuery owner, ICharacterNarrativeQuery projection, CharacterId id)
        {
            int version = owner.Version;
            bool expected = projection.TryGetCultureId(id, out var full);
            bool found = owner.TryGetCultureId(id, out var narrow);
            Require(expected == found && full.Equals(narrow) && owner.Version == version,
                "Culture query differs from snapshot or mutates the owner.");
            comparisons++;
        }
        void Read(ICharacterConsumablesWorldPort port) => consumed += (int)port.GetCultureMealPreference(actorId, itemId);
        void Sample(ProfilerMarker marker, ICharacterConsumablesWorldPort port)
        {
            using (marker.Auto()) for (int repeat = 0; repeat < 20; repeat++) Read(port);
        }
    }

    // Deliberately uses the interface's snapshot projection to retain the old read path.
    private sealed class SnapshotQuery : ICharacterNarrativeQuery
    {
        private readonly ICharacterNarrativeQuery source;
        internal SnapshotQuery(ICharacterNarrativeQuery source) => this.source = source;
        public int Version => source.Version;
        public IReadOnlyCollection<CharacterNarrativeSnapshot> All => source.All;
        public bool TryGet(CharacterId id, out CharacterNarrativeSnapshot snapshot) => source.TryGet(id, out snapshot);
        public bool TryGetExpressedHeritableTraitIds(CharacterId id, out IReadOnlyList<string> ids) => source.TryGetExpressedHeritableTraitIds(id, out ids);
        public bool CanPerformPractice(CharacterId id, string practice, int day, out int next) => source.CanPerformPractice(id, practice, day, out next);
        public bool TryPreviewAmbitionProgress(CharacterId id, int amount, out AmbitionProgressPreview preview) => source.TryPreviewAmbitionProgress(id, amount, out preview);
    }

    private static void Require(bool condition, string failure)
    { if (!condition) throw new InvalidOperationException("Meal culture: " + failure); }
}
#endif
