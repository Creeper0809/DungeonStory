using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using UnityEditor;
using UnityEngine;
using VContainer;

/// <summary>Controlled real-adapter test, not a natural AI or whole-world restore test.</summary>
public static class Wim004LightAdaptationRuntimeDebugScenarios
{
    public static void RunVisualRiskForBatch(IObjectResolver services, string output)
    {
        VerifyRouteProjection(services, "Assets/Resources/SO/Character/ExpandedSpecies/Customer_Human.asset", false, output);
        VerifyRouteProjection(services, "Assets/Resources/SO/Character/Customer_Vampire.asset", true, output);
        Debug.Log("ENVIRONMENT_VISUAL_WORK_RISK=PASS; general vs precision; legacy agreement; physical lethal guard; owner strain retained");
    }

    public static void RunRouteProjectionForBatch(IObjectResolver services)
    {
        Require(Application.isBatchMode, "Route projection validation requires isolated batch execution.");
        VerifyRouteProjection(services, "Assets/Resources/SO/Character/ExpandedSpecies/Customer_Human.asset", false);
        VerifyRouteProjection(services, "Assets/Resources/SO/Character/Customer_Vampire.asset", true);
        Debug.Log("ENVIRONMENT_ROUTE_PROJECTION=PASS; mixed cells; fresh protection; species light; lethal rejection");
    }

    private static void VerifyRouteProjection(IObjectResolver services, string assetPath, bool lightAdapted, string visualRiskOutput = null)
    {
        GameObject obj = new("Route projection witness");
        try
        {
            CharacterActor actor = obj.AddComponent<CharacterActor>();
            actor.PrepareForComposition();
            CharacterAiEditorTestDependencies.Inject(obj);
            actor.data = AssetDatabase.LoadAssetAtPath<CharacterSO>(assetPath);
            Require(actor.data != null, "Route projection character missing: " + assetPath);
            actor.characterType = CharacterType.NPC;
            actor.RefreshAbilityCache();
            actor.EnsureRuntimeState();
            actor.Identity.SetPersistentId(new CharacterId("character:qa:route-projection"));
            actor.SetLifecycleState(CharacterLifecycleState.Active);
            ProjectionStatus status = new();
            ProjectionProtection protection = new();
            ControlledField field = new();
            field.Cells.Add(new Vector2Int(1, 0), new EnvironmentalCellSnapshot(new Vector2Int(1, 0), -8f, 90f, 0f));
            field.Cells.Add(new Vector2Int(2, 0), new EnvironmentalCellSnapshot(new Vector2Int(2, 0), 38f, 55f, 0f));
            field.Cells.Add(new Vector2Int(3, 0), new EnvironmentalCellSnapshot(new Vector2Int(3, 0), 20f, 100f, 0f));
            EnvironmentWorkPolicyUnityAdapter policy = new(field, status, protection,
                services.Resolve<IEnvironmentalWorkwearQuery>(), services.Resolve<IEnvironmentalWorkwearCommand>(),
                services.Resolve<ICharacterSpeciesEnvironmentCatalog>(), services.Resolve<ICharacterPerformanceQuery>());
            GridMoveStep[] route = Enumerable.Range(1, 3).Select(x => new GridMoveStep(
                new Vector2Int(x - 1, 0), new Vector2Int(x, 0), null, null, GridMoveType.Walk)).ToArray();

            EnvironmentExposureProjection CheckRoute()
            {
                float cold = status.Exposure.coldExposure;
                float heat = status.Exposure.heatExposure;
                float air = status.Exposure.airborneExposure;
                float visual = status.Exposure.visualStrain;
                foreach (GridMoveStep step in route)
                {
                    var one = policy.AssessStart(actor, step.To, new[] { step }, 0f,
                        EnvironmentalWorkKind.Precision, forced: true).Projection;
                    cold = Mathf.Clamp(cold + one.Cold.RouteEnd - status.Exposure.coldExposure, 0f, 100f);
                    heat = Mathf.Clamp(heat + one.Heat.RouteEnd - status.Exposure.heatExposure, 0f, 100f);
                    air = Mathf.Clamp(air + one.Air.RouteEnd - status.Exposure.airborneExposure, 0f, 100f);
                    visual = Mathf.Clamp(visual + one.Visual.RouteEnd - status.Exposure.visualStrain, 0f, 100f);
                }
                var combined = policy.AssessStart(actor, new Vector2Int(4, 0), route, 0f,
                    EnvironmentalWorkKind.Precision, forced: true).Projection;
                Require(Near(combined.Cold.RouteEnd, cold) && Near(combined.Heat.RouteEnd, heat)
                    && Near(combined.Air.RouteEnd, air) && Near(combined.Visual.RouteEnd, visual),
                    "Mixed route differs from independently queried per-cell exposure increments.");
                return combined;
            }

            EnvironmentExposureProjection before = CheckRoute();
            Require(lightAdapted ? Near(before.Visual.RouteEnd, 0f) : before.Visual.RouteEnd > 0f,
                "Route projection lost species-specific darkness handling.");
            protection.ColdMultiplier = 0.25f;
            EnvironmentExposureProjection after = CheckRoute();
            Require(after.Cold.RouteEnd < before.Cold.RouteEnd,
                "A subsequent prediction reused stale thermal protection.");
            status.Exposure.coldExposure = 0f;
            field.Cells.Add(new Vector2Int(5, 0), new EnvironmentalCellSnapshot(new Vector2Int(5, 0), 100f, 0f, 0f));
            var lethal = policy.AssessStart(actor, new Vector2Int(5, 0), Array.Empty<GridMoveStep>(),
                1f, EnvironmentalWorkKind.General, forced: false);
            Require(!lethal.CanStart && lethal.Projection.HasLethalChannel,
                "Lethal environment was accepted after rate-input reuse.");
            if (visualRiskOutput != null)
            {
                status.Exposure.coldExposure = status.Exposure.heatExposure = status.Exposure.airborneExposure = 0f;
                status.Exposure.physiologicalBand = EnvironmentalExposureBand.Stable;
                status.Exposure.visualStrain = 100f;
                status.Exposure.visualBand = EnvironmentalExposureBand.Collapse;
                var destination = new Vector2Int(3, 0);
                var general = policy.AssessStart(actor, destination, Array.Empty<GridMoveStep>(), 1f,
                    EnvironmentalWorkKind.General, forced: false);
                var precision = policy.AssessStart(actor, destination, Array.Empty<GridMoveStep>(), 1f,
                    EnvironmentalWorkKind.Precision, forced: false);
                var legacy = (WorkEnvironmentAssessment)typeof(EnvironmentWorkPolicyUnityAdapter)
                    .GetMethod("AssessLegacy", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(policy, new object[] { actor, destination, 1f, EnvironmentalWorkKind.General, false });
                System.IO.File.WriteAllText(System.IO.Path.Combine(visualRiskOutput,
                    lightAdapted ? "visual-risk-adapted.json" : "visual-risk-ordinary.json"),
                    Newtonsoft.Json.JsonConvert.SerializeObject(new { general = general.CanStart,
                        precision = precision.CanStart, legacyGeneral = legacy.CanStart,
                        generalBand = general.Projection.WorstBand.ToString(),
                        visual = general.Projection.Visual.WorkEnd, ownerVisual = status.Exposure.visualStrain },
                        Newtonsoft.Json.Formatting.Indented));
                Require(legacy.CanStart && general.CanStart && !precision.CanStart,
                    "Accumulated visual strain must block precision work while preserving general work, as in the live and legacy policies.");
                var active = policy.RecheckActive(actor, destination, 1f, EnvironmentalWorkKind.General, forced: false);
                var surgery = policy.AssessStart(actor, destination, Array.Empty<GridMoveStep>(), 1f,
                    EnvironmentalWorkKind.Surgery, forced: false);
                var hazardous = policy.AssessStart(actor, new Vector2Int(5, 0), Array.Empty<GridMoveStep>(), 1f,
                    EnvironmentalWorkKind.General, forced: false);
                Require(active.CanStart && !surgery.CanStart && !hazardous.CanStart
                    && hazardous.Projection.HasLethalChannel && status.Exposure.visualStrain == 100f,
                    "Work-kind selection changed active checks, physical danger or the owned visual strain.");
            }
        }
        finally { UnityEngine.Object.DestroyImmediate(obj); }
    }

    private sealed class ProjectionProtection : ICharacterEnvironmentProtectionResolver
    {
        internal float ColdMultiplier = 1f;
        public ThermalProtectionProfile Resolve(CharacterActor actor) =>
            new() { coldExposureMultiplier = ColdMultiplier };
    }

    private sealed class ProjectionStatus : ICharacterEnvironmentStatusQuery
    {
        internal readonly CharacterEnvironmentExposure Exposure = new()
        { coldExposure = 30f, heatExposure = 30f, airborneExposure = 30f };
        public CharacterEnvironmentExposure GetExposure(CharacterId id) => Exposure;
        public bool TryGetLightAdaptation(CharacterId id, out CharacterLightAdaptationSnapshot value)
        { value = default; return false; }
        public EnvironmentalExposureBand GetPhysiologicalBand(CharacterId id) => Exposure.physiologicalBand;
        public EnvironmentalExposureBand GetVisualBand(CharacterId id) => Exposure.visualBand;
        public float GetWorkSpeedMultiplier(CharacterId id) => 1f;
        public float GetPrecisionWorkSpeedMultiplier(CharacterId id) => 1f;
        public float GetMoveSpeedMultiplier(CharacterId id) => 1f;
        public float GetAccuracyPenaltyPoints(CharacterId id) => 0f;
    }

    public static void RunProtectedPlay(DungeonRuntimeLifetimeScope scope)
    {
        Require(EditorApplication.isPlaying && Time.timeScale == 0f,
            "Run only in the paused, autosave-disabled protected Play session.");
        Require(scope != null && scope.Container != null, "Live composition root missing.");
        IObjectResolver services = scope.Container;
        RunSpecies(services, "Assets/Resources/SO/Character/Customer_Vampire.asset", 35f);
        RunSpecies(services, "Assets/Resources/SO/Character/ExpandedSpecies/Customer_Myconid.asset", 55f);
        System.IO.Directory.CreateDirectory("Artifacts/QA/wim-implementation");
        System.IO.File.WriteAllLines("Artifacts/QA/wim-implementation/wim-004-light-adaptation-runtime.txt", new[]
        {
            "scope=protected-play;controlled-field-and-clock;real-live-and-predictive-adapters",
            "authored-vampire-myconid-live-query-mood-work=PASS",
            "repeated-tick-single-mood-factor-and-comfort-removal=PASS",
            "no-new-low-light-visual-strain-live-and-prediction=PASS",
            "current-format-exposure-roundtrip-retains-legacy-strain-and-recovers-gradually=PASS",
            "light-query-read-only-and-no-movement-accuracy-penalty=PASS",
            "actual-status-presenter-refresh-without-carry-capability=PASS",
            "not-covered=natural-ai;whole-world-save-restore;natural-player-click",
            "result=PASS"
        });
    }

    private static void RunSpecies(IObjectResolver services, string assetPath, float maximum)
    {
        GameObject obj = new GameObject("WIM004 controlled light witness");
        try
        {
            obj.AddComponent<AbilityWork>();
            CharacterActor actor = obj.AddComponent<CharacterActor>();
            actor.PrepareForComposition();
            CharacterAiEditorTestDependencies.Inject(obj);
            actor.data = AssetDatabase.LoadAssetAtPath<CharacterSO>(assetPath);
            Require(actor.data != null, "Authored test character missing: " + assetPath);
            actor.characterType = CharacterType.NPC;
            actor.RefreshAbilityCache();
            actor.EnsureRuntimeState();
            actor.Identity.SetPersistentId(new CharacterId("character:wim004:light-witness"));
            actor.SetLifecycleState(CharacterLifecycleState.Active);
            // The local WitnessWorld owns this test subject. Publishing it into
            // the live registry would create unrelated apparel policy state.
            Require(actor.IsUnpublishedComposition, "Witness unexpectedly entered the live registry.");
            foreach (CharacterCondition condition in Enum.GetValues(typeof(CharacterCondition)))
                actor.stats[condition] = 100f;
            CharacterId id = CharacterPersistentIdentity.Require(actor);
            Require(id.Value == "character:wim004:light-witness"
                && actor.SpeciesTag == (maximum == 35f ? "Vampire" : "Myconid"),
                "Fixture identity/species was not composed from the intended authored character.");
            ControlledField field = new() { Light = maximum + 20f };
            ControlledClock clock = new();
            WitnessWorld world = new(actor, services.Resolve<ICharacterLifetimeQuery>());
            ICharacterSpeciesEnvironmentCatalog species =
                services.Resolve<ICharacterSpeciesEnvironmentCatalog>();
            ICharacterEnvironmentProtectionResolver protection =
                services.Resolve<ICharacterEnvironmentProtectionResolver>();
            ICharacterPerformanceQuery performance = services.Resolve<ICharacterPerformanceQuery>();
            CharacterEnvironmentUnityAdapter runtime = new(
                field, world, world, species, protection,
                services.Resolve<IEnvironmentalWorkwearPersistence>(),
                services.Resolve<ICharacterApparelPersistence>(),
                services.Resolve<ICharacterApparelCommand>(),
                services.Resolve<IApparelWorkOrderPersistence>(),
                services.Resolve<ICharacterBodyHealthQuery>(),
                services.Resolve<ICharacterBodyHealthCommand>(), clock,
                new CharacterEnvironmentAggregateStateStore(new DungeonRuntimeAggregateRootStore()),
                performance,
                // Scope condition updates to the same unpublished witness world.
                // It owns no equipped items; never advance the live party here.
                new ApparelConditionRuntime(field, world,
                    services.Resolve<ICharacterApparelQuery>(),
                    services.Resolve<IWorldItemStackRuntime>(),
                    services.Resolve<IClimateQuery>(),
                    services.Resolve<IClimateDefinitionCatalog>(),
                    services.Resolve<IGridSystemProvider>(),
                     services.Resolve<IApparelDefinitionCatalog>(),
                     services.Resolve<ITextileMaterialCatalog>(),
                     services.Resolve<IApparelMaterialProjector>(),
                     services.Resolve<IAnatomyAttachmentQuery>()),
                services.Resolve<IGameCalendar>(),
                services.Resolve<DungeonStory.Foundation.Facts.IDomainFactPublisher>());
            EnvironmentWorkPolicyUnityAdapter policy = new(
                field, runtime, protection,
                services.Resolve<IEnvironmentalWorkwearQuery>(),
                services.Resolve<IEnvironmentalWorkwearCommand>(), species, performance);

            runtime.SetWorkContext(id, EnvironmentalWorkKind.Precision);
            clock.Advance();
            runtime.Tick();
            string stateBeforeQuery = JsonUtility.ToJson(runtime.Capture());
            for (int i = 0; i < 3; i++)
            {
                Require(runtime.TryGetLightAdaptation(id, out CharacterLightAdaptationSnapshot value)
                    && value.Enabled && Near(value.ComfortableMaximum, maximum)
                    && Near(value.Discomfort, 0.5f) && Near(value.MoodContribution, -1.5f)
                    && Near(value.WorkSpeedMultiplier, 0.975f), "Live authored light projection differs.");
            }
            Require(stateBeforeQuery == JsonUtility.ToJson(runtime.Capture()),
                "Readonly light query changed environment/apparel state.");
            Require(Near(runtime.GetWorkSpeedMultiplier(id), 0.975f)
                && Near(runtime.GetPrecisionWorkSpeedMultiplier(id), 0.975f),
                "General/precision work did not project the same light cost once.");
            Require(Near(runtime.GetMoveSpeedMultiplier(id), 1f)
                && Near(runtime.GetAccuracyPenaltyPoints(id), 0f),
                "Light adaptation leaked to movement/accuracy.");
            VerifyMood(actor, -1.5f);
            VerifyStatusPresenter(services, runtime, actor, maximum, maximum + 20f, 50f, -1.5f, -2.5f);
            for (int i = 0; i < 3; i++) { clock.Advance(); runtime.Tick(); }
            VerifyMood(actor, -1.5f);

            field.Light = 0f;
            runtime.SetWorkContext(id, EnvironmentalWorkKind.Precision);
            WorkEnvironmentAssessment forecast = policy.AssessStart(actor, actor.GetNowXY(),
                Array.Empty<GridMoveStep>(), 30f, EnvironmentalWorkKind.Precision, false);
            Require(Near(forecast.Projection.Visual.WorkEnd, 0f),
                "Predictive precision route added generic darkness strain to an adapted species.");
            clock.Advance();
            runtime.Tick();
            Require(Near(runtime.GetExposure(id).visualStrain, 0f)
                && Near(runtime.GetPrecisionWorkSpeedMultiplier(id), 1f),
                "Live darkness did not respect species comfort.");
            VerifyMood(actor, 0f);
            VerifyStatusPresenter(services, runtime, actor, maximum, 0f, 0f, 0f, 0f);

            // Author a valid CURRENT-format legacy exposure; do not modify live aggregates.
            DungeonCharacterEnvironmentSaveData captured = runtime.Capture();
            CharacterEnvironmentExposure legacy = captured.exposures.Single(e => e.characterId == id.Value);
            legacy.visualStrain = 60f;
            legacy.visualBand = EnvironmentalExposureBand.Impaired;
            DungeonCharacterEnvironmentSaveData serialized = JsonUtility.FromJson<DungeonCharacterEnvironmentSaveData>(
                JsonUtility.ToJson(captured));
            runtime.PublishRestoreCandidate(runtime.BuildRestoreCandidate(serialized));
            Require(Near(runtime.GetExposure(id).visualStrain, 60f)
                && runtime.GetVisualBand(id) == EnvironmentalExposureBand.Impaired,
                "Restore erased pre-existing visual strain.");
            string roundTrip = JsonUtility.ToJson(runtime.Capture());
            runtime.PublishRestoreCandidate(runtime.BuildRestoreCandidate(
                JsonUtility.FromJson<DungeonCharacterEnvironmentSaveData>(roundTrip)));
            Require(JsonUtility.ToJson(runtime.Capture()) == roundTrip,
                "Current-format repeat restore changed captured exposure/apparel state.");
            runtime.SetWorkContext(id, EnvironmentalWorkKind.Precision);
            clock.Advance();
            runtime.Tick();
            Require(Near(runtime.GetExposure(id).visualStrain, 58.5f),
                "Existing strain was cleared abruptly or failed to recover by 1.5 in one second.");
            Require(runtime.GetPrecisionWorkSpeedMultiplier(id) < 1f,
                "Legacy strain penalty disappeared before recovery.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(obj);
        }
    }

    private static void VerifyStatusPresenter(
        IObjectResolver services, ICharacterEnvironmentStatusQuery runtime,
        CharacterActor actor, float maximum, float light, float discomfort,
        float mood, float work)
    {
        GameObject textObject = new("WIM004 profile projection", typeof(RectTransform),
            typeof(TMPro.TextMeshProUGUI));
        try
        {
            TMPro.TMP_Text text = textObject.GetComponent<TMPro.TMP_Text>();
            CharacterSummaryStatusPresenter presenter = new(
                services.Resolve<IDungeonItemCatalogProvider>(),
                services.Resolve<IItemHaulingSettingsProvider>(),
                services.Resolve<ISurvivalFoodQuery>(), runtime,
                services.Resolve<CharacterSummaryPopulationPresenter>(),
                services.Resolve<ICharacterApparelQuery>(),
                services.Resolve<ICharacterApparelCommand>());
            presenter.Bind(text, null, null);
            presenter.RefreshProfileAndVitals(actor, actor.Stats);
            string expected = CharacterSummaryHealthStatusTextFormatter.Get(
                "CharacterSummary.Status.LightAdaptation.Row", light, 0f, maximum,
                discomfort, mood, work);
            Require(!expected.Contains("CharacterSummary.Status.LightAdaptation.Row")
                && text.text.Contains(expected),
                "Actual profile presenter missed the localized, independently expected light values.");
        }
        finally { UnityEngine.Object.DestroyImmediate(textObject); }
    }

    private static void VerifyMood(CharacterActor actor, float expected)
    {
        CharacterMoodFactorSnapshot[] factors = actor.Mood.Factors
            .Where(f => f.Id == "environment:light-adaptation").ToArray();
        Require(expected == 0f ? factors.Length == 0
            : factors.Length == 1 && Near(factors[0].Value, expected),
            "Light mood factor duplicated, stale, or has the wrong value.");
    }

    private static bool Near(float actual, float expected) => Mathf.Abs(actual - expected) < 0.00001f;
    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException("WIM004: " + reason);
    }

    private sealed class WitnessWorld : ICharacterWorldQuery, ICharacterLifetimeQuery
    {
        internal WitnessWorld(CharacterActor actor, ICharacterLifetimeQuery live)
        {
            Characters = new[] { actor };
            AllCharacters = live.AllCharacters.Concat(Characters).Distinct().ToArray();
        }
        public int CharacterVersion => 1;
        public int LifetimeCharacterVersion => 1;
        public IReadOnlyList<CharacterActor> Characters { get; }
        public IReadOnlyList<CharacterActor> AllCharacters { get; }
    }

    private sealed class ControlledClock : IGameClock
    {
        public float DeltaTime => 1f;
        public float Time { get; private set; }
        public int FrameCount { get; private set; }
        public bool IsPaused => false;
        internal void Advance() { Time += 1f; FrameCount++; }
    }

    private sealed class ControlledField : IEnvironmentalFieldQuery
    {
        internal float Light;
        internal readonly Dictionary<Vector2Int, EnvironmentalCellSnapshot> Cells = new();
        public int Version => 1;
        public bool IsInitialized => true;
        public bool TryGetCell(Vector2Int position, out EnvironmentalCellSnapshot snapshot)
        {
            if (Cells.TryGetValue(position, out snapshot)) return true;
            snapshot = new EnvironmentalCellSnapshot(position, 20f, 100f, Light);
            return true;
        }
        public bool TryGetAverage(IReadOnlyList<Vector2Int> cells, out EnvironmentalCellSnapshot snapshot)
            => TryGetCell(cells.Count == 0 ? Vector2Int.zero : cells[0], out snapshot);
        public float GetFoodSpoilageMultiplier(Vector2Int position) => 1f;
        public bool IsOrganPreservationSafe(Vector2Int position) => false;
        public bool TryGetTargetTemperature(Vector2Int position, out float value)
        { value = 0f; return false; }
    }
}
