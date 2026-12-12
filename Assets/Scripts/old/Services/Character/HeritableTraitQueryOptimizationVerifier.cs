#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using DungeonStory.Foundation;
using Newtonsoft.Json;
using UnityEngine;
using Unity.Profiling;

public static class HeritableTraitQueryOptimizationVerifier
{
    private static readonly CharacterId ActorId = new("character:qa-heritable-query");
    private static long consumed;

    internal static Action CreateEmptyMultiplierProbe(ICharacterNarrativeQuery narratives,
        IGameContentCatalog content, IHeritableTraitEffectQuery current,
        IReadOnlyList<CharacterId> actors, out string report)
    {
        int controlledComparisons = 0;
        using (var catalog = new FixtureCatalog(0))
        {
            var runtime = new CharacterNarrativeRuntime(new DungeonRuntimeAggregateRootStore(), catalog);
            var fixtureContent = ContentPort.Create(catalog.HeritableTraits);
            var reference = new HeritableTraitEffectQueryReference(runtime, fixtureContent);
            var query = new HeritableTraitEffectQuery(runtime, fixtureContent);
            foreach (var ids in new[] { Array.Empty<string>(), new[] { "heritable:qa-0" },
                new[] { "heritable:qa-0", "heritable:qa-1" }, new[] { "heritable:qa-2", "heritable:qa-3" },
                new[] { "heritable:qa-0", "heritable:qa-2" }, Array.Empty<string>() })
            {
                runtime.PublishRestore(runtime.PrepareRestore(Save(catalog, 0, ids)));
                CompareAll(reference, query, new[] { ActorId, default, new CharacterId("character:missing") }, ref controlledComparisons);
            }
        }
        string actual = VerifyActual(narratives, content, current, actors);
        var counts = actors.Select(id => narratives.TryGetExpressedHeritableTraitIds(id, out var ids) ? ids.Count : -1).ToArray();
        var definitions = content.GetAll<HeritableTraitDefinitionSO>().Where(value => value != null)
            .ToDictionary(value => value.traitId, StringComparer.Ordinal);
        string[] targets = { "joints", "dexterity", "mobility" };
        foreach (var actor in actors) foreach (string target in targets)
            Require(BitConverter.SingleToInt32Bits(Before(actor, target)) == BitConverter.SingleToInt32Bits(
                current.GetMultiplier(actor, HeritableTraitConsequenceKind.AnatomyCapacity, target)), "Empty hereditary multiplier changed.");
        report = JsonConvert.SerializeObject(new { status = "PASS_EMPTY_HEREDITARY_MULTIPLIER",
            controlledComparisons, actual = JsonConvert.DeserializeObject(actual), actualTraitCounts = counts,
            restoreTransition = "empty/single/positive clamp/negative clamp/cancellation/empty; existing targets and invalid/missing consumers",
            benchmarkScope = "Same actual actors; previous narrow entry kernel versus current; five repeats of three physical targets per actor; no whole-game claim." }, Formatting.Indented);
        var before = new ProfilerMarker("Audit.HereditaryEmpty.Before");
        var after = new ProfilerMarker("Audit.HereditaryEmpty.After");
        bool reverse = false;
        for (int warm = 0; warm < 2; warm++) { Sample(false); Sample(true); }
        return () =>
        {
            for (int order = 0; order < 2; order++)
                if ((order == 0) == reverse) { using (after.Auto()) Sample(true); }
                else { using (before.Auto()) Sample(false); }
            reverse = !reverse;
        };
        void Sample(bool fast)
        {
            for (int repeat = 0; repeat < 5; repeat++) foreach (var actor in actors) foreach (string target in targets)
                consumed += BitConverter.SingleToInt32Bits(fast
                    ? current.GetMultiplier(actor, HeritableTraitConsequenceKind.AnatomyCapacity, target) : Before(actor, target));
        }
        float Before(CharacterId actor, string target)
        {
            const HeritableTraitConsequenceKind kind = HeritableTraitConsequenceKind.AnatomyCapacity;
            if (!HeritableTraitConsequence.TargetsFor(kind).Contains(target, StringComparer.Ordinal))
                throw new ArgumentException($"Unknown hereditary consumer '{kind}:{target}'.", "targetId");
            if (!actor.IsValid || !narratives.TryGetExpressedHeritableTraitIds(actor, out var ids)) return 1f;
            var expressed = ids.Where(definitions.ContainsKey).Select(id => definitions[id]).ToArray();
            return 1f + HeritableTraitModifierResolver.ResolveCappedDelta(expressed, kind, target);
        }
    }

    internal const string WorkerBeforeName = "Audit.WorkerQualification.FullSnapshot";
    internal const string WorkerAfterName = "Audit.WorkerQualification.Narrow";

    internal static string VerifyWorkerQualification()
    {
        using var catalog = new FixtureCatalog(0);
        var runtime = new CharacterNarrativeRuntime(new DungeonRuntimeAggregateRootStore(), catalog);
        var save = Save(catalog, 0, new[] { "heritable:qa-0" });
        var xp = save.characters[0].skillExperience[0];
        xp.currentMilliExperience = 1999; xp.lifetimeMilliExperience = 1999;
        runtime.PublishRestore(runtime.PrepareRestore(save));
        ICharacterNarrativeQuery full = new WorkerSnapshotReference(runtime);
        var worker = new WorkerNarrativeQualificationQuery(runtime, new EmptyWorkerWorld());
        void Check()
        {
            string before = JsonConvert.SerializeObject(runtime.Capture()); int version = runtime.Version;
            foreach (var id in new[] { ActorId, default, new CharacterId("character:missing") })
            foreach (var skill in new[] { xp.proficiencyId, " " + xp.proficiencyId + " ", "proficiency:missing", "", null })
                Require(runtime.GetStoredSkillExperience(id, skill) == full.GetStoredSkillExperience(id, skill)
                    && worker.GetSkillExperience(id.Value, skill) == full.GetStoredSkillExperience(id, skill),
                    "Stored worker XP or caller differs from snapshot projection.");
            Require(before == JsonConvert.SerializeObject(runtime.Capture()) && runtime.Version == version,
                "Stored worker XP read settled decay or changed save/version.");
        }
        Check(); Require(runtime.GetStoredSkillExperience(ActorId, xp.proficiencyId) == 1, "Fractional XP did not floor.");
        Require(worker.HasTrait(" " + ActorId.Value + " ", " heritable:qa-0 ")
            && !worker.HasTrait(ActorId.Value, "heritable:qa-1"), "Worker expressed-trait query differs.");
        runtime.AddDirectExperience(ActorId, new CharacterProficiencyId(xp.proficiencyId), 1f, 0L, false);
        Check(); Require(runtime.GetStoredSkillExperience(ActorId, xp.proficiencyId) == 2, "Award was not visible to stored XP query.");
        xp.currentMilliExperience = xp.lifetimeMilliExperience = 3001;
        save.characters[0].expressedHeritableTraitIds = new List<string> { "heritable:qa-1" };
        runtime.PublishRestore(runtime.PrepareRestore(save));
        Check(); Require(runtime.GetStoredSkillExperience(ActorId, xp.proficiencyId) == 3, "Restore was not visible to stored XP query.");
        Require(!worker.HasTrait(ActorId.Value, "heritable:qa-0") && worker.HasTrait(ActorId.Value, "heritable:qa-1"),
            "Restored traits were not visible to the existing worker query.");
        return "PASS_WORKER_STORED_XP; fractional/missing/invalid/trim; snapshot default and direct owner equal; reads preserve save/version; award/restore visible";
    }

    internal static Action CreateWorkerQualificationProbe(ICharacterNarrativeQuery source,
        ICharacterWorldQuery world, out string report)
    {
        var reference = new WorkerNarrativeQualificationQuery(new WorkerSnapshotReference(source), world);
        var current = new WorkerNarrativeQualificationQuery(source, world);
        var cases = new List<(CharacterActor Actor, string Skill, string Trait)>();
        foreach (var actor in world.Characters.Where(a => a != null && a.Identity != null).Take(2))
        {
            Require(source.TryGet(CharacterPersistentIdentity.Require(actor), out var snapshot), "Worker narrative missing.");
            string trait = snapshot.ExpressedHeritableTraitIds.FirstOrDefault() ?? "heritable:missing";
            foreach (string skill in snapshot.SkillExperienceById.Keys.Take(2).Concat(new[] { "proficiency:missing" }))
                cases.Add((actor, skill, trait));
        }
        Require(cases.Count == 6, "Worker probe needs two actual actors with two skills each.");
        int version = source.Version;
        long Exercise(IWorkerNarrativeQualificationQuery query)
        {
            long result = 0;
            foreach (var sample in cases)
            {
                string id = sample.Actor.Identity.PersistentId;
                result += query.GetSkillExperience(id, sample.Skill);
                result += (int)query.GetCareerRank(id, sample.Skill);
                result += query.HasTrait(id, sample.Trait) ? 1 : 0;
            }
            return result;
        }
        foreach (var sample in cases)
        {
            string id = sample.Actor.Identity.PersistentId;
            Require(reference.GetSkillExperience(id, sample.Skill) == current.GetSkillExperience(id, sample.Skill)
                && reference.GetCareerRank(id, sample.Skill) == current.GetCareerRank(id, sample.Skill)
                && reference.HasTrait(id, sample.Trait) == current.HasTrait(id, sample.Trait), "Actual worker qualification differs.");
            foreach (WorkerSelectionMode mode in Enum.GetValues(typeof(WorkerSelectionMode)))
            foreach (WorkerRequirementMatchMode match in Enum.GetValues(typeof(WorkerRequirementMatchMode)))
            {
                var policy = new WorkerSelectionPolicySaveData { mode = mode, matchMode = match,
                    minimumSkillId = sample.Skill, minimumSkillExperience = 1,
                    requiredTraitIds = new List<string> { sample.Trait } };
                bool expected = WorkerSelectionPolicyRules.IsEligible(policy, sample.Actor, reference, out string oldReason);
                Require(expected == WorkerSelectionPolicyRules.IsEligible(policy, sample.Actor, current, out string reason)
                    && oldReason == reason, "Worker policy verdict/reason differs.");
            }
        }
        long expectedChecksum = Exercise(reference); Require(expectedChecksum == Exercise(current), "Worker checksum differs.");
        Require(source.Version == version, "Worker queries changed narrative version.");
        report = "PASS_ACTUAL_WORKER_QUALIFICATION; actors=2; cases=6; XP/rank/trait/policy modes+match/reasons equal; narrative version unchanged";
        var beforeMarker = new ProfilerMarker(WorkerBeforeName); var afterMarker = new ProfilerMarker(WorkerAfterName);
        int remaining = 6, order = 0;
        return () =>
        {
            if (remaining-- <= 0) return;
            int queryVersion = source.Version;
            long oldValue, newValue;
            if ((order++ & 1) == 0)
            { using (beforeMarker.Auto()) oldValue = Exercise(reference); using (afterMarker.Auto()) newValue = Exercise(current); }
            else
            { using (afterMarker.Auto()) newValue = Exercise(current); using (beforeMarker.Auto()) oldValue = Exercise(reference); }
            Require(oldValue == newValue && source.Version == queryVersion, "Worker probe values or owner version changed.");
            consumed += oldValue + newValue;
        };
    }

    private sealed class EmptyWorkerWorld : ICharacterWorldQuery
    {
        public int CharacterVersion => 0;
        public IReadOnlyList<CharacterActor> Characters => Array.Empty<CharacterActor>();
    }

    private sealed class WorkerSnapshotReference : ICharacterNarrativeQuery
    {
        private readonly ICharacterNarrativeQuery source;
        internal WorkerSnapshotReference(ICharacterNarrativeQuery source) => this.source = source;
        public int Version => source.Version;
        public IReadOnlyCollection<CharacterNarrativeSnapshot> All => source.All;
        public bool TryGet(CharacterId id, out CharacterNarrativeSnapshot snapshot) => source.TryGet(id, out snapshot);
        public bool TryGetExpressedHeritableTraitIds(CharacterId id, out IReadOnlyList<string> traits)
        { bool found = source.TryGet(id, out var snapshot); traits = found ? snapshot.ExpressedHeritableTraitIds : null; return found; }
        public bool CanPerformPractice(CharacterId id, string practice, int day, out int next) => source.CanPerformPractice(id, practice, day, out next);
        public bool TryPreviewAmbitionProgress(CharacterId id, int amount, out AmbitionProgressPreview preview) => source.TryPreviewAmbitionProgress(id, amount, out preview);
    }

    public static string Verify()
    {
        using var catalog = new FixtureCatalog();
        IGameContentCatalog content = ContentPort.Create(catalog.HeritableTraits);
        int comparisons = 0, rejectedRestores = 0;
        var measurements = new List<object>();
        foreach (int additionalProficiencies in new[] { 0, 1000 })
        foreach (var expression in new[] { Array.Empty<string>(), new[] { "heritable:qa-0" },
            new[] { "heritable:qa-0", "heritable:qa-1" }, new[] { "heritable:qa-2", "heritable:qa-1", "heritable:qa-3" } })
        {
            var root = new DungeonRuntimeAggregateRootStore();
            var runtime = new CharacterNarrativeRuntime(root, catalog);
            var save = Save(catalog, additionalProficiencies, expression);
            runtime.PublishRestore(runtime.PrepareRestore(save));
            var oldQuery = new HeritableTraitEffectQueryReference(runtime, content);
            var current = new HeritableTraitEffectQuery(runtime, content);
            string before = JsonConvert.SerializeObject(runtime.Capture());
            int version = runtime.Version;
            CompareAll(oldQuery, current, new[] { ActorId, default, new CharacterId("character:missing") }, ref comparisons);
            Require(runtime.TryGet(ActorId, out var full), "Controlled narrative character is missing.");
            Require(runtime.TryGetExpressedHeritableTraitIds(ActorId, out var ids)
                && full.ExpressedHeritableTraitIds.SequenceEqual(ids, StringComparer.Ordinal), "Owner narrow/full trait order differs.");
            if (ids.Count > 0)
            {
                ((string[])ids)[0] = "external-narrow-mutation";
                ((string[])full.ExpressedHeritableTraitIds)[0] = "external-full-mutation";
                Require(runtime.TryGetExpressedHeritableTraitIds(ActorId, out var fresh)
                    && fresh.SequenceEqual(expression, StringComparer.Ordinal), "Trait query exposes owner storage.");
            }
            Require(!runtime.TryGetExpressedHeritableTraitIds(new CharacterId("character:missing"), out var absent) && absent == null,
                "Missing character must preserve false/null.");
            Require(before == JsonConvert.SerializeObject(runtime.Capture()) && runtime.Version == version,
                "Read query changed narrative save state/version.");
            foreach (Action<CharacterNarrativeWorldSaveData> corrupt in new Action<CharacterNarrativeWorldSaveData>[] {
                x => x.version = -1,
                x => x.characters[0].expressedHeritableTraitIds.Add("heritable:unknown"),
                x => x.characters[0].expressedHeritableTraitIds = catalog.HeritableTraits.Select(t => t.traitId).ToList(),
                x => x.characters[0].skillExperience.Clear(),
                x => x.characters[0].skillExperience[0].learningMultiplier = 1.13f })
            {
                var invalid = Clone(save); corrupt(invalid);
                RequireThrows(() => runtime.PrepareRestore(invalid), "Malformed narrative restore was accepted.");
                Require(before == JsonConvert.SerializeObject(runtime.Capture()) && runtime.Version == version,
                    "Rejected restore changed live narrative state/version.");
                rejectedRestores++;
            }
            if (expression.Length == 2)
                measurements.Add(new { proficiencyCount = 9 + additionalProficiencies, callsPerSample = 100,
                    timing = Measure(oldQuery, current) });
        }
        VerifyRootTransitions(catalog, content, ref comparisons);
        VerifyControlledPorts(content, ref comparisons);
        return JsonConvert.SerializeObject(new { result = "PASS", comparisons, rejectedRestores,
            allocationMeasured = false, allocationBytes = -1, measurements, checksum = consumed,
            scope = "Detached owners and controlled definitions; full TryGet oracle; query copies, target errors, restore rejection and staged root publish/rollback." }, Formatting.Indented);
    }

    public static string VerifyActual(ICharacterNarrativeQuery narratives, IGameContentCatalog content,
        IHeritableTraitEffectQuery current, IReadOnlyList<CharacterId> actors)
    {
        var reference = new HeritableTraitEffectQueryReference(narratives, content);
        int comparisons = 0;
        int version = narratives.Version;
        var before = actors.Select(id => narratives.TryGet(id, out var value) ? JsonConvert.SerializeObject(value) : null).ToArray();
        CompareAll(reference, current, actors, ref comparisons);
        for (int i = 0; i < actors.Count; i++)
        {
            string after = narratives.TryGet(actors[i], out var value) ? JsonConvert.SerializeObject(value) : null;
            Require(before[i] == after, "Actual hereditary queries changed narrative snapshot.");
        }
        Require(narratives.Version == version, "Actual hereditary queries changed narrative version.");
        return JsonConvert.SerializeObject(new { result = "PASS", comparisons, actors = actors.Count, scope = "Actual paused actors; all registered consequence targets and full-snapshot reference; no state/trait mutation." });
    }

    private static void CompareAll(IHeritableTraitEffectQuery reference, IHeritableTraitEffectQuery current,
        IReadOnlyList<CharacterId> actors, ref int comparisons)
    {
        foreach (CharacterId actor in actors)
        foreach (HeritableTraitConsequenceKind kind in Enum.GetValues(typeof(HeritableTraitConsequenceKind)))
        foreach (string target in HeritableTraitConsequence.TargetsFor(kind).Concat(new[] { "", "unknown-target", (string)null }))
        {
            string expected = Capture(() => reference.GetMultiplier(actor, kind, target));
            string actual = Capture(() => current.GetMultiplier(actor, kind, target));
            Require(expected == actual, $"Hereditary scalar differs for {actor.Value}/{kind}/{target}: {expected} vs {actual}");
            comparisons++;
        }
    }

    private static void VerifyRootTransitions(FixtureCatalog catalog, IGameContentCatalog content, ref int comparisons)
    {
        var root = new DungeonRuntimeAggregateRootStore();
        var runtime = new CharacterNarrativeRuntime(root, catalog);
        var saveA = Save(catalog, 0, new[] { "heritable:qa-0" });
        var saveB = Save(catalog, 0, new[] { "heritable:qa-2" });
        runtime.PublishRestore(runtime.PrepareRestore(saveA));
        var reference = new HeritableTraitEffectQueryReference(runtime, content);
        var current = new HeritableTraitEffectQuery(runtime, content);
        int transitionComparisons = 0;
        void Check() => CompareAll(reference, current, new[] { ActorId }, ref transitionComparisons);
        int versionA = runtime.Version;
        string original = JsonConvert.SerializeObject(runtime.Capture());
        root.Replace(runtime.PrepareRestore(saveB)); // Same Version, different owner root.
        Check(); Require(runtime.Version == versionA, "Same-version fixture unexpectedly changed version.");
        Require(current.GetMultiplier(ActorId, HeritableTraitConsequenceKind.AnatomyCapacity, "joints") < 1f,
            "Read query retained the previous root's trait IDs.");
        root.Replace(runtime.PrepareRestore(saveA)); Check();
        RootCall(root, "BeginRestoreStaging"); runtime.BeginRestoreCandidate();
        runtime.PublishRestore(runtime.PrepareRestore(saveB)); Check();
        runtime.PublishRestoreCandidate(); Check();
        runtime.RollbackPublishedRestoreCandidate(); RootCall(root, "DiscardRestoreStaging"); Check();
        Require(runtime.Version == versionA && JsonConvert.SerializeObject(runtime.Capture()) == original,
            "Controlled late-publication rollback did not restore root/version.");
        RootCall(root, "BeginRestoreStaging"); runtime.BeginRestoreCandidate();
        runtime.PublishRestore(runtime.PrepareRestore(saveB)); Check();
        runtime.PublishRestoreCandidate(); RootCall(root, "PublishRestoreStaging"); runtime.CompleteRestoreCandidate(); Check();
        Require(runtime.Version == unchecked(versionA + 1)
            && current.GetMultiplier(ActorId, HeritableTraitConsequenceKind.AnatomyCapacity, "joints") < 1f,
            "Published restore did not expose its current traits.");
        comparisons += transitionComparisons;
    }

    private static void VerifyControlledPorts(IGameContentCatalog content, ref int comparisons)
    {
        foreach (var ids in new IReadOnlyList<string>[] { Array.Empty<string>(), new[] { "heritable:unknown" },
            new[] { "heritable:qa-0", "heritable:qa-0", "heritable:qa-1" }, new[] { (string)null }, null })
        {
            var port = new ControlledNarratives { Snapshot = new CharacterNarrativeSnapshot { CharacterId = ActorId, ExpressedHeritableTraitIds = ids } };
            CompareAll(new HeritableTraitEffectQueryReference(port, content), new HeritableTraitEffectQuery(port, content), new[] { ActorId, default }, ref comparisons);
            Require(port.FullReads == port.NarrowReads, "Target/invalid-character guards changed query call counts.");
        }
    }

    private static object Measure(IHeritableTraitEffectQuery reference, IHeritableTraitEffectQuery current)
    {
        double[] before = new double[8], after = new double[8];
        Time(reference); Time(current);
        for (int i = 0; i < 8; i++)
            if ((i & 1) == 0) { before[i] = Time(reference); after[i] = Time(current); }
            else { after[i] = Time(current); before[i] = Time(reference); }
        return new { beforeMs = before, afterMs = after };
    }
    private static double Time(IHeritableTraitEffectQuery query)
    {
        var timer = Stopwatch.StartNew();
        for (int i = 0; i < 100; i++) consumed += BitConverter.SingleToInt32Bits(query.GetMultiplier(ActorId, HeritableTraitConsequenceKind.AnatomyCapacity, "joints"));
        timer.Stop(); return timer.Elapsed.TotalMilliseconds;
    }
    private static string Capture(Func<float> read)
    {
        try { return "value:" + BitConverter.SingleToInt32Bits(read()); }
        catch (Exception e) { return e.GetType().FullName + ":" + (e as ArgumentException)?.ParamName + ":" + e.Message; }
    }
    private static void RequireThrows(Action action, string message)
    {
        try { action(); } catch (InvalidOperationException) { return; }
        throw new InvalidOperationException(message);
    }
    private static void RootCall(DungeonRuntimeAggregateRootStore root, string name) =>
        typeof(DungeonRuntimeAggregateRootStore).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(root, null);
    private static CharacterNarrativeWorldSaveData Clone(CharacterNarrativeWorldSaveData data) =>
        JsonConvert.DeserializeObject<CharacterNarrativeWorldSaveData>(JsonConvert.SerializeObject(data));

    private static CharacterNarrativeWorldSaveData Save(FixtureCatalog catalog, int additional, IReadOnlyList<string> expressed)
    {
        var row = new CharacterNarrativeSaveData { characterId = ActorId.Value, phenotypeSpeciesId = "Human",
            backgroundId = catalog.Backgrounds[0].StableId, cultureId = catalog.Cultures[0].StableId,
            expressedHeritableTraitIds = expressed.ToList() };
        foreach (var id in BuiltInCharacterProficiencyIds.All.Select(x => x.Value).Concat(Enumerable.Range(0, additional).Select(i => "proficiency:qa-heritable-" + i)))
            row.skillExperience.Add(new NarrativeSkillExperienceSaveData { proficiencyId = id, currentMilliExperience = 1000, lifetimeMilliExperience = 2000 });
        return new CharacterNarrativeWorldSaveData { characters = new List<CharacterNarrativeSaveData> { row } };
    }

    private sealed class FixtureCatalog : ICharacterNarrativeCatalog, IDisposable
    {
        private readonly List<UnityEngine.Object> owned = new();
        private readonly Dictionary<string, ProficiencyDefinitionSO> proficiencies = new(StringComparer.Ordinal);
        public FixtureCatalog(int additionalProficiencyCount = 1000)
        {
            var background = Make<CharacterBackgroundDefinitionSO>("background:qa-heritable");
            var culture = Make<SpeciesCultureDefinitionSO>("culture:qa-heritable"); culture.defaultSpeciesId = "Human";
            Backgrounds = new[] { background }; Cultures = new[] { culture };
            float[] deltas = { .18f, .17f, -.45f, .02f, .03f };
            HeritableTraits = deltas.Select((delta, i) => {
                var trait = ScriptableObject.CreateInstance<HeritableTraitDefinitionSO>(); owned.Add(trait);
                trait.traitId = "heritable:qa-" + i; trait.displayName = trait.traitId;
                trait.consequences.Add(new HeritableTraitConsequence { kind = HeritableTraitConsequenceKind.AnatomyCapacity, targetId = "joints", multiplierDelta = delta });
                return trait;
            }).ToArray();
            foreach (string id in BuiltInCharacterProficiencyIds.All.Select(x => x.Value).Concat(Enumerable.Range(0, additionalProficiencyCount).Select(i => "proficiency:qa-heritable-" + i)))
                proficiencies.Add(id, Make<ProficiencyDefinitionSO>(id));
        }
        private T Make<T>(string id) where T : V20AuthoredContentSO
        { var value = ScriptableObject.CreateInstance<T>(); value.ConfigureMetadata(id, id, "controlled query fixture", 1, "QA"); owned.Add(value); return value; }
        public IReadOnlyList<CharacterBackgroundDefinitionSO> Backgrounds { get; }
        public IReadOnlyList<SpeciesCultureDefinitionSO> Cultures { get; }
        public IReadOnlyList<HeritableTraitDefinitionSO> HeritableTraits { get; }
        public IReadOnlyList<ProficiencyDefinitionSO> Proficiencies => proficiencies.Values.ToArray();
        public IReadOnlyList<CharacterAmbitionDefinitionSO> Ambitions => Array.Empty<CharacterAmbitionDefinitionSO>();
        public IReadOnlyList<LifeEventDefinitionSO> LifeEvents => Array.Empty<LifeEventDefinitionSO>();
        public IReadOnlyList<CulturalPracticeDefinitionSO> Practices => Array.Empty<CulturalPracticeDefinitionSO>();
        public CharacterBackgroundDefinitionSO Require(CharacterBackgroundId id) => Backgrounds.Single(x => x.StableId == id.Value);
        public SpeciesCultureDefinitionSO Require(SpeciesCultureId id) => Cultures.Single(x => x.StableId == id.Value);
        public SpeciesCultureDefinitionSO RequireDefaultCulture(string speciesId) => Cultures.Single(x => x.defaultSpeciesId == speciesId);
        public HeritableTraitDefinitionSO RequireHeritable(string id) => HeritableTraits.FirstOrDefault(x => x.traitId == id)
            ?? throw new InvalidOperationException("Unknown controlled hereditary trait: " + id);
        public ProficiencyDefinitionSO Require(CharacterProficiencyId id) => proficiencies.TryGetValue(id.Value, out var value)
            ? value : throw new InvalidOperationException("Unknown controlled proficiency: " + id.Value);
        public CharacterAmbitionDefinitionSO Require(CharacterAmbitionId id) => throw new InvalidOperationException("No ambition in controlled fixture.");
        public LifeEventDefinitionSO Require(NarrativeEventId id) => throw new InvalidOperationException("No event in controlled fixture.");
        public void Dispose() { foreach (var value in owned) UnityEngine.Object.DestroyImmediate(value); }
    }

    public class ContentPort : DispatchProxy
    {
        private IReadOnlyList<HeritableTraitDefinitionSO> traits;
        public static IGameContentCatalog Create(IReadOnlyList<HeritableTraitDefinitionSO> values)
        { var port = DispatchProxy.Create<IGameContentCatalog, ContentPort>(); ((ContentPort)(object)port).traits = values; return port; }
        protected override object Invoke(MethodInfo method, object[] args) =>
            method.Name == "GetAll" && method.IsGenericMethod && method.GetGenericArguments()[0] == typeof(HeritableTraitDefinitionSO)
                ? traits : throw new InvalidOperationException("Unexpected controlled content read: " + method.Name);
    }
    private sealed class ControlledNarratives : ICharacterNarrativeQuery
    {
        public CharacterNarrativeSnapshot Snapshot;
        public int FullReads, NarrowReads;
        public int Version => 1;
        public IReadOnlyCollection<CharacterNarrativeSnapshot> All => new[] { Snapshot };
        public bool TryGet(CharacterId id, out CharacterNarrativeSnapshot value) { FullReads++; value = Snapshot; return true; }
        public bool TryGetExpressedHeritableTraitIds(CharacterId id, out IReadOnlyList<string> ids) { NarrowReads++; ids = Snapshot.ExpressedHeritableTraitIds; return true; }
        public bool CanPerformPractice(CharacterId id, string practice, int day, out int next) => throw new InvalidOperationException("Unexpected practice read.");
        public bool TryPreviewAmbitionProgress(CharacterId id, int amount, out AmbitionProgressPreview preview) => throw new InvalidOperationException("Unexpected ambition read.");
    }
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
#endif
