#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using DungeonStory.Foundation;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;
using VContainer;

internal static class ExposureReadContinuationVerifier
{
    internal const string BeforeName = "Audit.ExposureRead.Before", AfterName = "Audit.ExposureRead.After";
    private static readonly ProfilerMarker Before = new(BeforeName), After = new(AfterName), Setup = new("Audit.ExposureRead.Setup");
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly string[] Targets = { GameplayEffectTargetIds.MaximumMana, GameplayEffectTargetIds.BluntDamageReceived,
        GameplayEffectTargetIds.AirExposure, GameplayEffectTargetIds.RuneTuningSpeed, GameplayEffectTargetIds.LowLightPenalty };
    private static long consumed;

    internal static Action CreateOffsetBatchProbe(IObjectResolver services, IReadOnlyList<CharacterActor> population, out string report)
    {
        var shared = services.Resolve<ICharacterPerformanceQuery>() as ICharacterPerformanceReadProjectionQuery
            ?? throw new InvalidOperationException("Offset batch requires the actual shared-read backend.");
        var actors = population.Where(actor => actor != null && actor.Stats != null && !actor.IsDead).ToArray();
        Require(actors.Length >= 2, "Offset batch needs actual actors.");
        string[] targets = { CharacterThermalGameplayEffectProjection.ComfortMinimumOffsetTarget,
            CharacterThermalGameplayEffectProjection.SafeMinimumOffsetTarget };
        int batches = 0;
        foreach (var actor in actors.Take(2))
        {
            string owner = JsonConvert.SerializeObject(actor.Stats.CaptureMoodDeliveryTransactionState());
            foreach (var group in new[] { targets, new[] { GameplayEffectTargetIds.MaximumMana, targets[0] } })
                foreach (float basis in new[] { 0f, 1f })
                {
                    var read = shared.CreateReadProjection(actor);
                    float[] expected = group.Select(target => actor.Stats.ProjectDetailedStatForRead(target, basis,
                        read, includeTrace: false).Value).ToArray();
                    float[] actual = actor.Stats.ProjectDetailedStatValuesForRead(group, basis, shared.CreateReadProjection(actor));
                    Require(expected.SequenceEqual(actual), "Shared effect context changed ordinary/hereditary values.");
                    batches++;
                }
            Require(owner == JsonConvert.SerializeObject(actor.Stats.CaptureMoodDeliveryTransactionState()),
                "Offset batch changed the Stats transaction owner.");
        }
        var first = actors[0]; var ownRead = shared.CreateReadProjection(first);
        void Reject<T>(Action action) where T : Exception
        {
            bool rejected = false; try { action(); } catch (T) { rejected = true; }
            Require(rejected, "Offset batch lost input/actor ownership rejection.");
        }
        Reject<ArgumentNullException>(() => first.Stats.ProjectDetailedStatValuesForRead(null, 0f, ownRead));
        Reject<ArgumentNullException>(() => first.Stats.ProjectDetailedStatValuesForRead(targets, 0f, null));
        Reject<ArgumentException>(() => first.Stats.ProjectDetailedStatValuesForRead(new[] { "" }, 0f, ownRead));
        Reject<ArgumentOutOfRangeException>(() => first.Stats.ProjectDetailedStatValuesForRead(targets, float.NaN, ownRead));
        Reject<ArgumentException>(() => first.Stats.ProjectDetailedStatValuesForRead(targets, 0f, shared.CreateReadProjection(actors[1])));
        Require(first.Stats.ProjectDetailedStatValuesForRead(Array.Empty<string>(), 0f, ownRead).Length == 0,
            "Empty offset batch did not remain empty.");
        report = $"PASS_OFFSET_BATCH; actualActors={actors.Length}; comparedActors=2; batches={batches}; ordinary/hereditary fields=equal; invalid5/empty=PASS; Stats transaction owner=unchanged";
        var before = new ProfilerMarker("Audit.OffsetBatch.SeparateContexts");
        var after = new ProfilerMarker("Audit.OffsetBatch.SharedContext");
        return () => {
            float oldValue = 0f, newValue = 0f;
            using (before.Auto())
                foreach (var actor in actors)
                {
                    var read = shared.CreateReadProjection(actor);
                    foreach (string target in targets)
                        oldValue += actor.Stats.ProjectDetailedStatForRead(target, 0f, read, includeTrace: false).Value;
                }
            using (after.Auto())
                foreach (var actor in actors)
                    foreach (float value in actor.Stats.ProjectDetailedStatValuesForRead(targets, 0f, shared.CreateReadProjection(actor)))
                        newValue += value;
            Require(oldValue == newValue, "Paired actual offset batches disagree.");
        };
    }

    internal static string VerifyRatePruning(IObjectResolver services, IReadOnlyList<CharacterActor> actors)
    {
        var query = services.Resolve<ICharacterPerformanceQuery>();
        var protection = services.Resolve<ICharacterEnvironmentProtectionResolver>();
        var species = services.Resolve<ICharacterSpeciesEnvironmentCatalog>();
        var field = services.Resolve<IEnvironmentalFieldQuery>();
        int thermalCases = 0, airCases = 0, zeroRates = 0, hazardRates = 0, actualActors = 0;
        var actualCells = new JArray();
        foreach (var actor in actors.Take(2))
        {
            string beforeOwner = JsonConvert.SerializeObject(actor.Stats.CaptureMoodDeliveryTransactionState());
            Require(field.TryGetCell(actor.GetNowXY(), out var cell), "Actual exposure cell unavailable.");
            var baseThermal = species.GetRequiredThermalProfile(new CharacterSpeciesId(actor.SpeciesTag));
            var resolved = protection.Resolve(actor);
            actualCells.Add(new JObject { ["temperature"] = cell.TemperatureC, ["airQuality"] = cell.AirQuality });
            foreach (bool altered in new[] { false, true })
            {
                var template = resolved.Clone();
                if (altered)
                {
                    template.comfortMinimumOffset += 5f; template.comfortMaximumOffset -= 3f;
                    template.safeMinimumOffset += 2f; template.safeMaximumOffset -= 2f;
                    template.coldExposureMultiplier = 0.25f; template.heatExposureMultiplier = 0.5f;
                }
                var edgeProfile = template.Clone();
                CharacterThermalGameplayEffectProjection.ApplyForRead(actor, edgeProfile, query);
                var edges = baseThermal.Apply(edgeProfile);
                float middle = (edges.ComfortMinimum + edges.ComfortMaximum) * 0.5f;
                foreach (float temperature in new[] { middle, edges.ComfortMinimum - 0.01f, edges.ComfortMinimum + 0.01f,
                    edges.ComfortMaximum - 0.01f, edges.ComfortMaximum + 0.01f, edges.SafeMinimum - 0.01f,
                    edges.SafeMaximum + 0.01f, edges.LethalMinimum - 1f, edges.LethalMaximum + 1f, cell.TemperatureC })
                {
                    var full = template.Clone(); var selected = template.Clone();
                    CharacterThermalGameplayEffectProjection.ApplyForRead(actor, full, query);
                    CharacterThermalGameplayEffectProjection.ApplyForRead(actor, selected, query, baseThermal, temperature);
                    CharacterEnvironmentUnityAdapter.CalculateTemperatureRates(temperature, baseThermal.Apply(full), full,
                        out float oldCold, out float oldHeat, out bool oldLethal);
                    CharacterEnvironmentUnityAdapter.CalculateTemperatureRates(temperature, baseThermal.Apply(selected), selected,
                        out float newCold, out float newHeat, out bool newLethal);
                    Require(oldCold == newCold && oldHeat == newHeat && oldLethal == newLethal,
                        "Demand thermal projection changed a rate or lethal classification.");
                    if (oldCold == 0f && oldHeat == 0f) zeroRates++; else hazardRates++;
                    thermalCases++;
                }
                var fullRead = CharacterThermalGameplayEffectProjection.ApplyForRead(actor, template.Clone(), query);
                var selectedRead = CharacterThermalGameplayEffectProjection.ApplyForRead(actor, template.Clone(), query, baseThermal, middle);
                foreach (float airQuality in new[] { 1f, EnvironmentalThresholdRules.NormalAirQuality, 0.5f, 0.1f })
                {
                    float expected = CharacterEnvironmentUnityAdapter.CalculateAirExposureRate(airQuality)
                        * (fullRead == null ? actor.Stats.ProjectDetailedStat(GameplayEffectTargetIds.AirExposure, 1f)
                            : actor.Stats.ProjectDetailedStatForRead(GameplayEffectTargetIds.AirExposure, 1f, fullRead, includeTrace: false)).Value;
                    float actual = CharacterEnvironmentUnityAdapter.CalculateAirExposureRateForRead(actor, airQuality, selectedRead);
                    Require(expected == actual, "Demand air projection changed the exposure rate.");
                    airCases++;
                }
            }
            Require(beforeOwner == JsonConvert.SerializeObject(actor.Stats.CaptureMoodDeliveryTransactionState()),
                "Demand exposure reads changed the actor owner.");
            actualActors++;
        }
        Require(actualActors == 2 && zeroRates > 0 && hazardRates > 0, "Exposure rate boundary coverage incomplete.");
        return new JObject { ["status"] = "PASS_EXPOSURE_RATE_PRUNING", ["actualActors"] = actualActors,
            ["thermalCases"] = thermalCases, ["zeroRates"] = zeroRates, ["hazardRates"] = hazardRates,
            ["airCases"] = airCases, ["actualCells"] = actualCells, ["actorOwner"] = "unchanged" }.ToString();
    }

    internal static string VerifyValueOnlyExposure(IObjectResolver services, IReadOnlyList<CharacterActor> actors)
    {
        var query = services.Resolve<ICharacterPerformanceQuery>();
        var shared = query as ICharacterPerformanceReadProjectionQuery
            ?? throw new InvalidOperationException("Actual thermal shared-read authority unavailable.");
        string[] formulas = { "performance:survival:cold-exposure", "performance:survival:heat-exposure" };
        int batches = 0, details = 0, contexts = 0, actualActors = 0;
        var effects = services.Resolve<CharacterDerivedStatsSnapshotProjector>();
        foreach (var actor in actors.Take(2))
        {
            string beforeState = JsonConvert.SerializeObject(actor.Stats.CaptureMoodDeliveryTransactionState());
            foreach (float factor in new[] { 0f, 1f, 1.5f, float.NaN })
            {
                var context = new CharacterPerformanceEvaluationContext { ContextFactor = factor };
                string full = Capture(() => JsonConvert.SerializeObject(query.EvaluateManyValues(actor, formulas, context)));
                string selected = Capture(() => JsonConvert.SerializeObject(shared.EvaluateManyValuesForRead(
                    actor, formulas, shared.CreateReadProjection(actor), context)));
                Require(full == selected, "Selected thermal capacity inputs changed formula fields/failure.");
                batches++;
            }
            foreach (string target in Targets)
                foreach (float input in new[] { -1f, 0f, 1f, float.NaN })
                {
                    string full = Capture(() => BitConverter.SingleToInt32Bits(actor.Stats.ProjectDetailedStat(target, input).Value));
                    string numeric = Capture(() =>
                    {
                        var result = actor.Stats.ProjectDetailedStatForRead(target, input,
                            shared.CreateReadProjection(actor), includeTrace: false);
                        Require(result.Contributions.Count == 0, "Numeric-only detailed read retained display contributions.");
                        return BitConverter.SingleToInt32Bits(result.Value);
                    });
                    Require(full == numeric, "Numeric detailed value/failure changed.");
                    details++;
                }
            foreach (var effectContext in new[] { null, new GameplayEffectContext(),
                new GameplayEffectContext(new[] { "temperature:cold" }) })
            {
                string target = CharacterThermalGameplayEffectProjection.ComfortMinimumOffsetTarget;
                float full = effects.ProjectValue(actor, target, 1f, effectContext).Value;
                float numeric = shared.CreateReadProjection(actor).ProjectNumericValue(target, 1f, effectContext);
                Require(BitConverter.SingleToInt32Bits(full) == BitConverter.SingleToInt32Bits(numeric),
                    "Numeric context changed null/empty/explicit-condition values.");
                contexts++;
            }
            Require(beforeState == JsonConvert.SerializeObject(actor.Stats.CaptureMoodDeliveryTransactionState()),
                "Thermal/air numeric queries changed the mood owner.");
            actualActors++;
        }
        Require(actualActors == 2, "Exposure values require two actual actors.");
        return $"PASS_EXPOSURE_VALUES; actual_actors={actualActors}; thermal_batch_fields/failures={batches}; detailed_value_bits/failures={details}; null/empty/explicit_contexts={contexts}; mood_owner=unchanged; reference=public full reads";
    }

    internal static string VerifySourcePreparation(IObjectResolver services)
    {
        var content = services.Resolve<IGameContentCatalog>();
        var profiles = new CharacterProgressionProfileProjector(content, services.Resolve<ICharacterRuntimeProfileFactory>());
        int origins = 0;
        void CheckOrigin(int version, CharacterTraitSelectionAuthorityOrigin origin)
        {
            var growth = new CharacterGrowthState { initialized = true,
                traitSelectionAuthorityVersion = version, traitSelectionAuthorityOrigin = origin };
            bool expected = version == CharacterGrowthState.CurrentTraitSelectionAuthorityVersion
                && Enum.IsDefined(typeof(CharacterTraitSelectionAuthorityOrigin), origin)
                && origin != CharacterTraitSelectionAuthorityOrigin.None;
            bool accepted;
            try { profiles.ResolveSelectedTraits(null, growth); accepted = true; }
            catch (InvalidOperationException error) when (error.Message.StartsWith("UnsupportedTraitSelectionAuthority:")) { accepted = false; }
            Require(accepted == expected, "Selected-trait origin/version acceptance changed.");
            origins++;
        }
        foreach (CharacterTraitSelectionAuthorityOrigin origin in Enum.GetValues(typeof(CharacterTraitSelectionAuthorityOrigin)))
            CheckOrigin(CharacterGrowthState.CurrentTraitSelectionAuthorityVersion, origin);
        CheckOrigin(CharacterGrowthState.CurrentTraitSelectionAuthorityVersion, (CharacterTraitSelectionAuthorityOrigin)99);
        CheckOrigin(0, CharacterTraitSelectionAuthorityOrigin.PreparedSelection);

        int proficiencyCases = 0;
        foreach (bool prepared in new[] { false, true })
        {
            var growth = new CharacterGrowthState
            {
                startingProfile = new CharacterStartingProfileState { prepared = prepared,
                    primaryProficiencyId = "proficiency:qa-primary", secondaryProficiencyId = "proficiency:qa-secondary" },
                startingProficiencies = new List<CharacterStartingProficiencyExperience> { null,
                    new() { proficiencyId = "proficiency:qa-primary", learningMultiplier = float.NaN },
                    new() { proficiencyId = "proficiency:qa-secondary", learningMultiplier = -1f },
                    new() { proficiencyId = "proficiency:qa-other", learningMultiplier = 1.1f } }
            };
            growth.EnsureCollections();
            Require(growth.startingProficiencies.Count == 4 && growth.startingProficiencies[0] == null
                && growth.startingProficiencies[1].learningMultiplier == (prepared ? 1.5f : 1f)
                && growth.startingProficiencies[2].learningMultiplier == (prepared ? 1.2f : 1f)
                && growth.startingProficiencies[3].learningMultiplier == (prepared ? 1f : 1.1f),
                "Prepared/serialized proficiency normalization or null membership changed.");
            proficiencyCases++;
        }

        int researchCases = VerifyResearchSourcePreparation(services);

        var actualResearch = services.Resolve<IBlueprintResearchStateService>();
        var transient = services.Resolve<ICharacterTransientGameplayEffectSourceQuery>();
        var projector = services.Resolve<CharacterDerivedStatsSnapshotProjector>();
        int actors = 0, emptyBurdens = 0;
        foreach (var actor in services.Resolve<ICharacterAiWorldRegistry>().Characters.Take(2))
        {
            Require(LegacyResearchSources(content, actualResearch).SequenceEqual(transient.GetCompletedResearchSources(actor)),
                "Actual research sources changed.");
            CharacterSpeciesId speciesId = actor.profile?.PhenotypeSpeciesId ?? default;
            var expectedSpecies = content.GetAll<CharacterSpeciesSO>().FirstOrDefault(value => value != null && value.DefinitionId.Equals(speciesId));
            var species = projector.CollectSources(actor).Where(value => value.SourceRef.Kind == GameplayEffectSourceKind.Species).ToArray();
            Require(species.SequenceEqual(expectedSpecies == null ? Array.Empty<IGameplayEffectSource>() : new IGameplayEffectSource[] { expectedSpecies }),
                "Actual phenotype species source changed.");
            if (actor.Progression.CaptureRuntimeStatDrawbackSkills().Count == 0)
            {
                Require(CharacterSkillDrawbackEffectSourceProjection.Project(actor.Progression).Count == 0, "Empty skill burdens created sources.");
                emptyBurdens++;
            }
            actors++;
        }
        Require(actors == 2, "Source preparation requires two actual actors.");
        return $"PASS_SOURCE_PREPARATION; origin/version_cases={origins}; research_completion_cases={researchCases}; proficiency_modes={proficiencyCases}; actual_actors={actors}; empty_burden_actors={emptyBurdens}; research/species=original selection";
    }

    internal static int VerifyResearchSourcePreparation(IObjectResolver services)
    {
        var content = services.Resolve<IGameContentCatalog>();
        var projects = new List<ResearchProjectSO>();
        int researchCases = 0;
        try
        {
            GameplayEffectBinding binding = content.GetAll<CharacterTraitSO>().SelectMany(trait => trait.Effects).First();
            ResearchProjectSO Make(string id, bool withEffect)
            {
                var project = ScriptableObject.CreateInstance<ResearchProjectSO>(); projects.Add(project);
                typeof(ResearchProjectSO).GetField("projectId", Fields).SetValue(project, id);
                if (withEffect) ((List<GameplayEffectBinding>)typeof(ResearchProjectSO).GetField("effects", Fields).GetValue(project)).Add(binding);
                return project;
            }
            var b = Make("research:qa-source-b", true); var a = Make("research:qa-source-a", true);
            var empty = Make("research:qa-source-empty", false);
            var definitions = new SourceResearchContent(new[] { b, null, empty, a });
            var state = new SourceResearchState();
            var query = new CharacterTransientGameplayEffectSourceQuery(definitions, state,
                services.Resolve<ICharacterCombatSpecialStatusQuery>());
            void CheckResearch()
            {
                Require(LegacyResearchSources(definitions, state).SequenceEqual(query.GetCompletedResearchSources(null)),
                    "Research source completion/filter/order changed.");
                researchCases++;
            }
            CheckResearch();
            state.State.Projects.Complete(empty.ProjectId); CheckResearch();
            state.State = new BlueprintResearchState();
            state.State.Projects.Complete(new ResearchProjectId("research:qa-source-absent")); CheckResearch();
            state.State = new BlueprintResearchState();
            state.State.Projects.Complete(b.ProjectId); CheckResearch();
            state.State.Projects.Complete(a.ProjectId); state.State.Projects.Complete(empty.ProjectId); CheckResearch();
            state.State = state.State.CreateSnapshot(); CheckResearch();
            state.State = new BlueprintResearchState(); CheckResearch();
            state.State.Projects.Complete(a.ProjectId); CheckResearch();
        }
        finally { foreach (var project in projects) UnityEngine.Object.DestroyImmediate(project); }
        return researchCases;
    }

    internal const string EmptySourcesAfterName = "Audit.EmptySources.Surgical.After";

    internal static Action CreateEmptySourceProbe(IObjectResolver services,
        IReadOnlyList<CharacterActor> population, out string report)
    {
        var content = services.Resolve<IGameContentDefinitionSource>();
        var research = services.Resolve<IBlueprintResearchStateService>();
        var transient = services.Resolve<ICharacterTransientGameplayEffectSourceQuery>();
        var surgical = services.Resolve<ICharacterSurgicalPartGameplayEffectSourceQuery>();
        var partRuntime = (Func<ISurgicalPartRuntime>)typeof(CharacterSurgicalPartGameplayEffectSourceQuery)
            .GetField("partRuntime", Fields).GetValue(surgical);
        var anatomy = (IAnatomyHealthRuntime)typeof(CharacterSurgicalPartGameplayEffectSourceQuery)
            .GetField("anatomy", Fields).GetValue(surgical);
        var actors = population.Where(actor => actor != null && actor.Stats != null && !actor.IsDead).ToArray();
        int researchCases = VerifyResearchSourcePreparation(services);
        string surgeryCases = SurgeryDebugScenarios.RunAuthoredInstalledEffectCompositionFocused();
        Require(research.GetState().Projects.CompletedProjectIds.Count == 0 && partRuntime().Parts.Count == 0,
            "Empty-source timing requires the actual empty research and surgical inventories.");
        foreach (var actor in actors)
        {
            Require(ResearchBefore(actor).SequenceEqual(transient.GetCompletedResearchSources(actor)),
                "Actual completed research sources changed.");
            Require(SurgicalBefore(actor).SequenceEqual(surgical.GetInstalledPartSources(actor)),
                "Actual empty surgical sources changed.");
        }
        report = $"PASS_EMPTY_EFFECT_SOURCES; actualActors={actors.Length}; researchDefinitions={content.GetAll<ResearchProjectSO>().Count}; effectfulResearchDefinitions={content.GetAll<ResearchProjectSO>().Count(project => project != null && project.Effects.Count > 0)}; completedResearch=0; surgicalInventory=0; installedNodes=0; researchCases={researchCases}; surgery={surgeryCases}; reference=previous research method and previous empty surgical branch, not nonempty surgical timing";
        var researchBefore = new ProfilerMarker("Audit.EmptySources.Research.Before");
        var researchAfter = new ProfilerMarker("Audit.EmptySources.Research.After");
        var surgeryBefore = new ProfilerMarker("Audit.EmptySources.Surgical.Before");
        var surgeryAfter = new ProfilerMarker(EmptySourcesAfterName);
        int calls = 0;
        return () =>
        {
            if (++calls > 6) return;
            if ((calls & 1) == 0) { Read(false); Read(true); }
            else { Read(true); Read(false); }
            void Read(bool current)
            {
                using ((current ? researchAfter : researchBefore).Auto())
                    foreach (var actor in actors)
                        consumed += (current ? transient.GetCompletedResearchSources(actor) : ResearchBefore(actor)).Count;
                using ((current ? surgeryAfter : surgeryBefore).Auto())
                    foreach (var actor in actors)
                        consumed += (current ? surgical.GetInstalledPartSources(actor) : SurgicalBefore(actor)).Count;
            }
        };

        IReadOnlyList<IGameplayEffectSource> ResearchBefore(
            CharacterActor actor)
        {
            IReadOnlyList<ResearchProjectSO> projects = content.GetAll<ResearchProjectSO>();
            BlueprintResearchState state = null;
            List<ResearchProjectSO> completed = null;
            for (int index = 0; index < projects.Count; index++)
            {
                ResearchProjectSO project = projects[index];
                if (project == null || !project.ProjectId.IsValid || project.Effects.Count == 0)
                    continue;
                state ??= research.GetState();
                if (state.Projects.IsCompleted(project.ProjectId))
                    (completed ??= new List<ResearchProjectSO>()).Add(project);
            }
            return completed == null ? Array.Empty<IGameplayEffectSource>()
                : completed.OrderBy(value => value.ProjectId.Value, StringComparer.Ordinal)
                    .Cast<IGameplayEffectSource>().ToArray();
        }

        IReadOnlyList<IGameplayEffectSource> SurgicalBefore(
            CharacterActor actor)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            string characterId = actor.Identity?.PersistentId?.Trim()
                ?? string.Empty;
            if (characterId.Length == 0)
                return Array.Empty<IGameplayEffectSource>();

            ISurgicalPartRuntime parts = partRuntime()
                ?? throw new InvalidOperationException(
                    "Installed surgical-part effect projection requires the surgical part runtime.");

            string profileId;
            AnatomyNodeHealthState[] installedNodes;
            if (anatomy is ICharacterInstalledPartAnatomyQuery installedQuery)
            {
                (profileId, installedNodes) = installedQuery.GetInstalledPartNodes(actor);
                if (installedNodes == null)
                    throw new InvalidOperationException(
                        $"Installed surgical-part projection has no anatomy nodes for '{characterId}'.");
            }
            else
            {
                AnatomyHealthSnapshot snapshot = anatomy.GetAnatomySnapshot(actor);
                profileId = snapshot.ProfileId;
                IReadOnlyList<AnatomyNodeHealthState> snapshotNodes = snapshot.Nodes
                    ?? throw new InvalidOperationException(
                        $"Installed surgical-part projection has no anatomy nodes for '{characterId}'.");
                installedNodes = snapshotNodes.Where(value => value != null
                    && !string.IsNullOrWhiteSpace(value.installedPartId)).ToArray();
            }
            IReadOnlyList<SurgicalPartInstance> runtimeParts = parts.Parts
                ?? throw new InvalidOperationException(
                    "Installed surgical-part effect projection requires the surgical part collection.");
            SurgicalPartInstance[] installedParts = runtimeParts.Where(value =>
                    value != null
                    && value.installed
                    && string.Equals(
                        value.installedSubjectId,
                        characterId,
                        StringComparison.Ordinal))
                .ToArray();
            if (installedNodes.Length == 0)
            {
                if (installedParts.Length != 0)
                {
                    throw new InvalidOperationException(
                        $"Installed surgical part '{installedParts[0].partInstanceId}' has no unique anatomy forward reference for '{characterId}'.");
                }
                return Array.Empty<IGameplayEffectSource>();
            }
            throw new InvalidOperationException("Empty-source benchmark requires no installed anatomy nodes.");
    }
        }

    private static IGameplayEffectSource[] LegacyResearchSources(IGameContentDefinitionSource content, IBlueprintResearchStateService research) =>
        content.GetAll<ResearchProjectSO>().Where(value => value != null && value.ProjectId.IsValid && value.Effects.Count > 0
            && research.GetState().Projects.IsCompleted(value.ProjectId)).OrderBy(value => value.ProjectId.Value, StringComparer.Ordinal)
            .Cast<IGameplayEffectSource>().ToArray();
    private sealed class SourceResearchContent : IGameContentDefinitionSource
    {
        private readonly ResearchProjectSO[] projects;
        internal SourceResearchContent(ResearchProjectSO[] projects) => this.projects = projects;
        public IReadOnlyList<T> GetAll<T>() where T : ScriptableObject => typeof(T) == typeof(ResearchProjectSO)
            ? (IReadOnlyList<T>)(object)projects : Array.Empty<T>();
        public T RequireSingle<T>() where T : ScriptableObject => throw new InvalidOperationException("No source-preparation singleton.");
    }
    private sealed class SourceResearchState : IBlueprintResearchStateService
    {
        internal BlueprintResearchState State = new();
        public BlueprintResearchState GetState() => State.CreateSnapshot();
        public BlueprintResearchState GetStateForDebug() => State;
    }

    internal static JObject VerifyControlled()
    {
        var host = new GameObject("Exposure read controlled actor"); host.SetActive(false);
        var otherHost = new GameObject("Exposure read other actor"); otherHost.SetActive(false);
        var definitions = new List<GameplayEffectDefinitionSO>();
        var condition = ScriptableObject.CreateInstance<GameplayEffectConditionDefinitionSO>();
        try
        {
            var actor = Initialize(host); var other = Initialize(otherHost);
            condition.Configure(1, "temperature:cold", "QA");
            var bindings = new List<GameplayEffectBinding>();
            foreach (string target in Targets)
            {
                var definition = ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>(); definitions.Add(definition);
                definition.Configure(1, "qa:exposure-read:" + definitions.Count, target, GameplayEffectOperation.AddFlat, default,
                    GameplayEffectSourceKind.Equipment, GameplayEffectStackingPolicy.StackAll, -100f, 100f);
                bindings.Add(new GameplayEffectBinding { bindingId = "b" + definitions.Count, definition = definition, condition = condition, value = 2f });
            }
            var equipment = new Equipment(bindings); var effects = Projector(equipment); var inherited = new Hereditary();
            var query = new CharacterPerformanceQuery(Unexpected<IAnatomyHealthRuntime>(), Unexpected<IAnatomyProfileCatalog>(), Unexpected<ICharacterProficiencyQuery>(),
                Unexpected<IGameCalendar>(), effects, new CharacterPerformanceFormulaCatalog(new EmptyContent()), inherited);
            var gate = new ContextGate(); var service = Service(effects, query, gate);
            var context = new CharacterStatsProjectionContext(actor, actor.Identity, 100f, 0f);
            int comparisons = 0, errors = 0;
            string Run(bool shared, string target, float input)
            {
                equipment.Calls = 0; inherited.Calls = 0; gate.Calls = 0;
                var read = effects.CreateReadProjection(actor); float first = float.NaN;
                return Capture(() => {
                    first = service.ProjectDetailedStatForRead(context, CharacterThermalGameplayEffectProjection.ComfortMinimumOffsetTarget, 0f, read).Value;
                    var result = shared ? service.ProjectDetailedStatForRead(context, target, input, read) : service.ProjectDetailedStat(context, target, input);
                    return BitConverter.SingleToInt32Bits(first) + "|" + View(result);
                });
            }
            foreach (string target in Targets)
                foreach (float value in new[] { -3f, -0f, 0f, .5f, 3f, float.NaN, float.PositiveInfinity })
                {
                    string before = Run(false, target, value); string after = Run(true, target, value);
                    Require(before == after, "Controlled inherited detailed value/trace/error changed."); comparisons++; if (before.StartsWith("error:")) errors++;
                    if (!before.StartsWith("error:"))
                    {
                        Require(equipment.Calls == 1 && gate.Calls == 2, "Air continuation skipped context or recollected sources.");
                        Require(inherited.Calls == (target == Targets[4] ? 0 : 1), "Hereditary multiplier was skipped or cached.");
                    }
                }
            foreach (float multiplier in new[] { .5f, 1f, 1.25f, 2f, 0f, float.NaN })
                foreach (string target in Targets.Take(4))
                {
                    inherited.Multiplier = multiplier; string before = Run(false, target, 3f), after = Run(true, target, 3f);
                    Require(before == after, "Nonneutral hereditary multiplier order/bits changed."); comparisons++;
                }
            inherited.Multiplier = 1.25f;
            foreach (int rejectOn in new[] { 1, 2 })
            { gate.RejectOn = rejectOn; string before = Run(false, GameplayEffectTargetIds.AirExposure, 1f); Require(before == Run(true, GameplayEffectTargetIds.AirExposure, 1f) && before.StartsWith("error:"), "Independent context failure changed."); comparisons++; errors++; }
            gate.RejectOn = 0; equipment.Reject = true;
            string rejected = Run(false, GameplayEffectTargetIds.AirExposure, 1f);
            Require(rejected == Run(true, GameplayEffectTargetIds.AirExposure, 1f) && rejected.StartsWith("error:"), "New source rejection was hidden."); comparisons++; errors++; equipment.Reject = false;
            inherited.Reject = true; rejected = Run(false, GameplayEffectTargetIds.AirExposure, 1f);
            Require(rejected == Run(true, GameplayEffectTargetIds.AirExposure, 1f) && rejected.StartsWith("error:"), "Hereditary failure changed."); comparisons++; errors++; inherited.Reject = false;
            foreach (string target in new[] { (string)null, "", " ", " " + GameplayEffectTargetIds.AirExposure + " " })
            { string before = Run(false, target, 1f); Require(before == Run(true, target, 1f), "Target validation/trim changed."); comparisons++; if (before.StartsWith("error:")) errors++; }
            var sharedQuery = (ICharacterPerformanceReadProjectionQuery)query;
            var explicitContext = new GameplayEffectContext(new[] { "temperature:cold" });
            var foreign = Projector(new Equipment(Array.Empty<GameplayEffectBinding>())).CreateReadProjection(actor);
            Require(View(query.ProjectGameplayEffectValue(actor, GameplayEffectTargetIds.AirExposure, 1f, explicitContext)) ==
                View(sharedQuery.ProjectGameplayEffectValueForRead(actor, GameplayEffectTargetIds.AirExposure, 1f, foreign, explicitContext)), "Alternate source owner changed hereditary authority."); comparisons++;
            Require(Capture(() => sharedQuery.ProjectGameplayEffectValueForRead(other, GameplayEffectTargetIds.AirExposure, 1f, effects.CreateReadProjection(actor))).StartsWith("error:System.ArgumentException|read|"), "Foreign actor accepted."); comparisons++; errors++;
            Require(Capture(() => sharedQuery.ProjectGameplayEffectValueForRead(actor, GameplayEffectTargetIds.AirExposure, 1f, null)).StartsWith("error:System.ArgumentNullException|read|"), "Missing read accepted."); comparisons++; errors++;
            Require(Run(false, GameplayEffectTargetIds.AirExposure, 3f) == Run(true, GameplayEffectTargetIds.AirExposure, 3f), "Final controlled state differs."); comparisons++;
            int currentSourceCalls = equipment.Calls; Run(false, GameplayEffectTargetIds.AirExposure, 3f); int oldSourceCalls = equipment.Calls;
            Require(currentSourceCalls == 1 && oldSourceCalls == 2, "Original/current source count not2/1.");
            return new JObject { ["status"] = "PASS_EXPOSURE_READ_CONTINUATION_CONTROLLED", ["comparisons"] = comparisons,
                ["matched_or_expected_errors"] = errors, ["original_source_calls"] = oldSourceCalls, ["shared_source_calls"] = currentSourceCalls,
                ["independent_contexts"] = 2, ["hereditary_four_targets_and_non_neutral_multiplier_preserved"] = true,
                ["contribution_values_order_and_float_bits"] = true, ["other_owner_original_authority"] = true,
                ["scope"] = "Controlled common read primer then detailed projection, all4hereditary targets plus ordinary target. Original public performance core source-equivalence separately pinned. Null/foreign actor/owner, invalid input, context/source/hereditary errors and trait-per-read behavior." };
        }
        finally { foreach (var value in definitions) UnityEngine.Object.DestroyImmediate(value); UnityEngine.Object.DestroyImmediate(condition); UnityEngine.Object.DestroyImmediate(host); UnityEngine.Object.DestroyImmediate(otherHost); }
    }

    internal static JObject VerifyActual(IObjectResolver services, IReadOnlyList<CharacterActor> actors)
    {
        var query = services.Resolve<ICharacterPerformanceQuery>(); int compared = 0;
        foreach (var actor in actors.Take(2))
        {
            string state = JsonConvert.SerializeObject(actor.Stats.CaptureMoodDeliveryTransactionState());
            foreach (float value in new[] { -2f, -0f, 0f, .5f, 1f, float.NaN, float.PositiveInfinity })
                foreach (float airBase in new[] { -1f, 0f, 1f, float.NaN })
                {
                    var first = new ThermalProtectionProfile { comfortMinimumOffset = value, safeMinimumOffset = -value,
                        coldExposureMultiplier = value, heatExposureMultiplier = -value };
                    var second = first.Clone(); string before = Complete(actor, query, first, airBase, false), after = Complete(actor, query, second, airBase, true);
                    Require(before == after, "Full thermal/air value/trace/partial profile/error differs from B54."); compared++;
                }
            Require(state == JsonConvert.SerializeObject(actor.Stats.CaptureMoodDeliveryTransactionState()), "Exposure projection changed stats/mood/rest owner.");
        }
        var firstActor = actors[0]; Action beforeCall = () => Consume(firstActor, query, false), afterCall = () => Consume(firstActor, query, true);
        for (int i = 0; i < 8; i++) { beforeCall(); afterCall(); }
        var cpu = new JArray();
        for (int pair = 0; pair < 8; pair++)
        {
            if ((pair & 1) == 0) { Measure(false); Measure(true); } else { Measure(true); Measure(false); }
            void Measure(bool current)
            { int gc = GC.CollectionCount(0); var watch = Stopwatch.StartNew(); for (int i = 0; i < 8; i++) { if (current) afterCall(); else beforeCall(); }
                watch.Stop(); cpu.Add(new JObject { ["pair"] = pair, ["variant"] = current ? "reuse" : "b54", ["calls"] = 8, ["ms"] = watch.Elapsed.TotalMilliseconds, ["gen0"] = GC.CollectionCount(0) - gc }); }
        }
        var result = VerifyControlled(); result["status"] = "PASS_EXPOSURE_READ_CONTINUATION_ACTUAL"; result["actual_comparisons"] = compared;
        result["actual_actors"] = Math.Min(2, actors.Count); result["stats_mood_rest_owner_unchanged"] = true; result["cpu"] = cpu;
        result["actual_scope"] = "Frozen B54 full thermal Apply then original public Air projection vs retained read; every public profile field plus float bits/result trace/errors. Full live Step consumer is verified by natural raw AirStat source count and existing game/save regression.";
        return result;
    }

    internal static Action CreateRawProbe(CharacterActor actor, ICharacterPerformanceQuery query)
    {
        bool reverse = false;
        return () =>
        {
            // Warm this frame's common cache in both variants before attribution.
            // Both measured variants must report zero cache misses.
            using (Setup.Auto()) { Consume(actor, query, false); Consume(actor, query, true); }
            if (reverse) { Run(true); Run(false); } else { Run(false); Run(true); } reverse = !reverse;
            void Run(bool current) { using ((current ? After : Before).Auto()) for (int i = 0; i < 5; i++) Consume(actor, query, current); }
        };
    }
    private static void Consume(CharacterActor actor, ICharacterPerformanceQuery query, bool current)
    {
        var profile = new ThermalProtectionProfile(); GameplayEffectProjectionResult air;
        if (current)
        { var read = CharacterThermalGameplayEffectProjection.ApplyForRead(actor, profile, query);
            air = read == null ? actor.Stats.ProjectDetailedStat(GameplayEffectTargetIds.AirExposure, 1f) : actor.Stats.ProjectDetailedStatForRead(GameplayEffectTargetIds.AirExposure, 1f, read); }
        else { ExposureReadB54Reference.Apply(actor, profile, query); air = actor.Stats.ProjectDetailedStat(GameplayEffectTargetIds.AirExposure, 1f); }
        consumed = unchecked(consumed + BitConverter.SingleToInt32Bits(air.Value) + BitConverter.SingleToInt32Bits(profile.comfortMinimumOffset));
    }
    private static string Complete(CharacterActor actor, ICharacterPerformanceQuery query, ThermalProtectionProfile profile, float airBase, bool current)
    {
        return Capture(() => {
            GameplayEffectProjectionResult air;
            if (current) { var read = CharacterThermalGameplayEffectProjection.ApplyForRead(actor, profile, query); air = read == null ? actor.Stats.ProjectDetailedStat(GameplayEffectTargetIds.AirExposure, airBase) : actor.Stats.ProjectDetailedStatForRead(GameplayEffectTargetIds.AirExposure, airBase, read); }
            else { ExposureReadB54Reference.Apply(actor, profile, query); air = actor.Stats.ProjectDetailedStat(GameplayEffectTargetIds.AirExposure, airBase); }
            return View(air);
        }) + "|" + JsonConvert.SerializeObject(profile) + "|" + string.Join(",", typeof(ThermalProtectionProfile).GetFields(BindingFlags.Instance | BindingFlags.Public)
            .Where(f => f.FieldType == typeof(float)).OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => BitConverter.SingleToInt32Bits((float)f.GetValue(profile))));
    }
    private static string View(GameplayEffectProjectionResult result) => JsonConvert.SerializeObject(new { bits = BitConverter.SingleToInt32Bits(result.Value), result.Contributions });
    private static string Capture(Func<object> action) { try { return "value:" + action(); } catch (Exception error) { return "error:" + error.GetType().FullName + "|" + (error as ArgumentException)?.ParamName + "|" + error.Message; } }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static CharacterActor Initialize(GameObject host) => (CharacterActor)typeof(PhysicalItemDebugScenarios).GetMethod("InitializeFixtureActor", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { host });
    private static T Unexpected<T>() where T : class
    { T port = DispatchProxy.Create<T, ApparelPolicyItemReadVerifier.PortProxy>(); ((ApparelPolicyItemReadVerifier.PortProxy)(object)port).Handler = (m, a) => throw new InvalidOperationException("Unexpected exposure dependency: " + m.Name); return port; }
    private static CharacterStatsProjectionService Service(CharacterDerivedStatsSnapshotProjector effects, ICharacterPerformanceQuery performance, ContextGate gate)
    {
        var service = (CharacterStatsProjectionService)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(CharacterStatsProjectionService));
        typeof(CharacterStatsProjectionService).GetField("sharedEffects", Fields).SetValue(service, effects);
        typeof(CharacterStatsProjectionService).GetField("performance", Fields).SetValue(service, performance);
        typeof(CharacterStatsProjectionService).GetField("environmentStatus", Fields).SetValue(service, gate);
        return service;
    }
    private static CharacterDerivedStatsSnapshotProjector Projector(Equipment equipment) => new(new EmptyContent(), equipment, new Transient(), new ExtremeTraitRuntime(new CharacterIdentityStateStore()), new Clock());
    private sealed class Equipment : ICharacterEquipmentGameplayEffectSourceQuery, IGameplayEffectSource
    {
        internal int Calls; internal bool Reject;
        internal Equipment(IReadOnlyList<GameplayEffectBinding> effects) => Effects = effects;
        public GameplayEffectSourceRef SourceRef => new(GameplayEffectSourceKind.Equipment, "qa:exposure-read");
        public IReadOnlyList<GameplayEffectBinding> Effects { get; }
        public IReadOnlyList<IGameplayEffectSource> GetEquipmentSources(CharacterActor actor)
        { Calls++; if (Reject) throw new InvalidOperationException("qa:exposure-source-rejected"); return new IGameplayEffectSource[] { this }; }
    }
    private sealed class Hereditary : IHeritableTraitEffectQuery
    {
        internal int Calls; internal float Multiplier = 1.25f; internal bool Reject;
        public float GetMultiplier(CharacterId id, HeritableTraitConsequenceKind kind, string target)
        { Calls++; if (Reject) throw new InvalidOperationException("qa:hereditary-rejected"); return Multiplier; }
    }
    private sealed class ContextGate : ICharacterEnvironmentStatusQuery
    {
        internal int Calls, RejectOn;
        public CharacterEnvironmentExposure GetExposure(CharacterId id)
        { Calls++; if (Calls == RejectOn) throw new InvalidOperationException("qa:exposure-context-rejected"); return new CharacterEnvironmentExposure { coldExposure = Calls >= 2 ? 1f : 0f }; }
        public bool TryGetLightAdaptation(CharacterId id, out CharacterLightAdaptationSnapshot snapshot) { snapshot = default; return false; }
        public EnvironmentalExposureBand GetPhysiologicalBand(CharacterId id) => default;
        public EnvironmentalExposureBand GetVisualBand(CharacterId id) => default;
        public float GetWorkSpeedMultiplier(CharacterId id) => 1f;
        public float GetPrecisionWorkSpeedMultiplier(CharacterId id) => 1f;
        public float GetMoveSpeedMultiplier(CharacterId id) => 1f;
        public float GetAccuracyPenaltyPoints(CharacterId id) => 0f;
    }
    private sealed class EmptyContent : IGameContentDefinitionSource
    { public IReadOnlyList<T> GetAll<T>() where T : ScriptableObject => Array.Empty<T>(); public T RequireSingle<T>() where T : ScriptableObject => throw new InvalidOperationException("No exposure fixture singleton."); }
    private sealed class Transient : ICharacterTransientGameplayEffectSourceQuery
    { public IReadOnlyList<IGameplayEffectSource> GetStatusSources(CharacterActor actor) => Array.Empty<IGameplayEffectSource>(); public IReadOnlyList<IGameplayEffectSource> GetCompletedResearchSources(CharacterActor actor) => Array.Empty<IGameplayEffectSource>(); }
    private sealed class Clock : IGameClock
    { public float DeltaTime => 0f; public float Time => 0f; public int FrameCount => 0; public bool IsPaused => false; }
}
#endif
