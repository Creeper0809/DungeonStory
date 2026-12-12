#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor.Profiling;

// Synchronous read of one raw frame. The result owns managed values only;
// neither the collector nor its result retains a native RawFrameDataView.
internal static class GameplayQueryCostCollector
{
    internal const string CalibrationName = "Audit.QueryCost.Calibration";
    internal static readonly string[] Names = {
        "CharacterAi.EmergencyDecision", "CharacterAi.EmergencyDecision.Prepare", "CharacterAi.EmergencyDecision.Relief", "CharacterAi.EmergencyDecision.Context", "CharacterAi.EmergencyDecision.Selection",
        "CharacterAi.RoutineDecision", "CharacterAi.DomainSelection", "CharacterAi.DomainSelection.Rank", "CharacterAi.DomainSelection.Evaluate", "CharacterAi.DomainSelection.Commit", "CharacterAi.RunSelectedAction",
        "CharacterAi.ActionScoring", "CharacterAi.ActionPrepare", "CharacterAi.ActionConsiderations", "CharacterAi.ActionCanStart", "CharacterAi.ActionResolveDestination",
        "CharacterAi.CanStart.AIPrimitiveFieldMeal", "CharacterAi.CanStart.AIPrimitiveFloorRest", "CharacterAi.CanStart.AIDrink", "CharacterAi.CanStart.AIWork", "CharacterAi.CanStart.AIRest",
        "Building.VisitEligibility.Total", "Building.VisitEligibility.Definition", "Building.VisitEligibility.Role", "Building.VisitEligibility.Capacity", "Building.VisitEligibility.Stock", "Building.VisitEligibility.Paid",
        "Audit.GridStorage.Sparse", "Audit.GridStorage.Dense",
        "CharacterBodyHealthRuntime.Tick", "CharacterBodyHealthRuntime.ActorTick", "Anatomy.StateRules.PhysicalCapacity", "Anatomy.Runtime.InstalledPartNodes",
        "CharacterStats.EnsureDefaults", "CharacterStats.Mood.ValueUpdate", "CharacterStats.Mood.SnapshotUpdate",
        "CharacterNeeds.Forecast.Single", "CharacterNeeds.Forecast.Hunger", "CharacterNeeds.Forecast.Thirst",
        "AcquiredTrait.Tick", "AcquiredTrait.Evaluate", "AcquiredTrait.StaleOwner", "AcquiredTrait.StaleEvidence", "AcquiredTrait.CaptureState", "AcquiredTrait.CapturePendingValidation",
        HarnessSingleSnapshotVerifier.FilteredReadNames[0], HarnessSingleSnapshotVerifier.FilteredReadNames[1],
        HarnessSingleSnapshotVerifier.FilteredReadNames[2], HarnessSingleSnapshotVerifier.FilteredReadNames[3],
        "GridPath.Search.Filter", "GridPath.Search.Steps",
        OperationalPopulationEditorChecks.RouteBufferMarkerNames[0], OperationalPopulationEditorChecks.RouteBufferMarkerNames[1],
        OperationalPopulationEditorChecks.RouteBufferMarkerNames[2], OperationalPopulationEditorChecks.RouteBufferMarkerNames[3],
        OperationalPopulationEditorChecks.RouteSpeedMarkerNames[0], OperationalPopulationEditorChecks.RouteSpeedMarkerNames[1],
        ProductionPreparedOutputRoutingAuthorityDebugScenarios.ScopedQueryMarkers[0], ProductionPreparedOutputRoutingAuthorityDebugScenarios.ScopedQueryMarkers[1],
        ProductionPreparedOutputRoutingAuthorityDebugScenarios.ScopedQueryMarkers[2], ProductionPreparedOutputRoutingAuthorityDebugScenarios.ScopedQueryMarkers[3],
        ProductionPreparedOutputRoutingAuthorityDebugScenarios.ReadValidationMarkers[0], ProductionPreparedOutputRoutingAuthorityDebugScenarios.ReadValidationMarkers[1],
        MealCultureQueryVerifier.BeforeName, MealCultureQueryVerifier.AfterName,
        CharacterConsumablesEffectPublicationDebugScenarios.FieldMealRankedMarkerName,
        CharacterConsumablesEffectPublicationDebugScenarios.FieldMealAvailableMarkerName,
        CharacterConsumablesEffectPublicationDebugScenarios.MealBufferRankedMarkerName,
        CharacterConsumablesEffectPublicationDebugScenarios.MealBufferAvailableMarkerName,
        CharacterConsumablesEffectPublicationDebugScenarios.MealWithDeliveryMarkerName,
        CharacterConsumablesEffectPublicationDebugScenarios.MealImmediateMarkerName,
        CharacterMoodPersistenceDebugScenarios.MealMoodBeforeName, CharacterMoodPersistenceDebugScenarios.MealMoodAfterName,
        OperationalPopulationEditorChecks.EffectConditionsBeforeName, OperationalPopulationEditorChecks.EffectConditionsAfterName,
        OperationalPopulationEditorChecks.BusyApproachMarkerName,
        OperationalPopulationEditorChecks.HaulWakeFullMarkerName, OperationalPopulationEditorChecks.HaulWakePriorityMarkerName,
        "Audit.Tick.ProductionDistributionRuntime", "ProductionDistribution.Waiting", "ProductionDistribution.Policies", "ProductionDistribution.Facility",
        "ProductionDistribution.Demand.ConstructionMaterial", "ProductionDistribution.Demand.RecipeInput",
        "SafeRelief.Plan", "SafeRelief.StackCandidates", "SafeRelief.Approach", "SafeRelief.DirectPath", "SafeRelief.ExactPath", "SafeRelief.Environment", "SafeRelief.PendingDiagnostics",
        "GridPath.IncrementalCreate", "GridPath.IncrementalAdvance", "GridPath.IncrementalResult",
        "GridPath.Walkability", "ChildSafety.Hazard.Get", "ChildSafety.Traversal.CanTraverse", "ChildSafety.Traversal.GetCost",
        "WorldItems.HaulPlanning.Stacks", "WorldItems.HaulPlanning.Quantity", "WorldItems.HaulPlanning.Eligibility",
        "WorldItems.HaulPlanning.Warehouse", "WorldItems.HaulPlanning.Reserve",
        "WorldItems.HaulPlanning.Warehouse.Registry", "WorldItems.HaulPlanning.Warehouse.Candidate", "WorldItems.HaulPlanning.Warehouse.Admission", "WorldItems.HaulPlanning.Warehouse.Utilization",
        "Warehouse.Stock.DefinitionMass", "Warehouse.Stock.RebuildMass",
        "PhysicalMass.Adapter.Apparel.Decode", "PhysicalMass.Adapter.Apparel.ComponentFingerprint", "PhysicalMass.Adapter.Apparel.ReservationFingerprint",
        "PhysicalMass.Adapter.Create", "PhysicalMass.Adapter.ComponentSelection", "PhysicalMass.Adapter.Equipment.Decode", "PhysicalMass.Adapter.Equipment.Validate", "PhysicalMass.Adapter.Equipment.ReservationFingerprint", "PhysicalMass.Adapter.Equipment.ComponentFingerprint", "PhysicalMass.Adapter.Apparel",
        "RuntimeWorkCapability.Types", "RuntimeWorkCapability.Supports",
        "CharacterAi.WorkTargetSelection", "GetComponentNullErrorMessage",
        "CharacterAi.WorkTarget.Urgency", "CharacterAi.WorkTarget.ActorStats", "CharacterAi.WorkTarget.Spatial",
        "CharacterAi.WorkTarget.Spatial.Distance", "CharacterAi.WorkTarget.Spatial.Room", "CharacterAi.WorkTarget.Spatial.FacilityState",
        "CharacterAi.WorkTarget.Spatial.Role", "CharacterAi.WorkTarget.WorldSignal", "CharacterAi.WorkTarget.Memory",
        "CharacterAi.WorkTarget.Evaluate", "CharacterAi.WorkTarget.WorkerAssignment", "CharacterAi.WorkTarget.WorkType",
        "CharacterAi.WorkTarget.Policy", "CharacterAi.WorkTarget.TypeStatus", "CharacterAi.WorkTarget.RestockSupply",
        "CharacterAi.WorkTarget.Environment.Estimate", "CharacterAi.WorkTarget.Environment.Route",
        "FacilityEvolution.Work.HasPending", "FacilityEvolution.Work.IsRelocating",
        "GridPath.Search.ResultArrays", "GridPath.Search.Traverse", "GridPath.Search.Visitability", "ChildSafety.Filth.GetAt",
        "WorldItems.HaulAvailability.Search", "WorldItems.HaulAvailability.CarryInputs", "WorldItems.HaulAvailability.Core",
        "WorldItems.HaulAvailability.CacheHit", "WorldItems.HaulAvailability.QuantityCarryInputs",
        InputOwnerQueryCostVerifier.MarkerNames[0], InputOwnerQueryCostVerifier.MarkerNames[1], InputOwnerQueryCostVerifier.MarkerNames[2], InputOwnerQueryCostVerifier.MarkerNames[3], InputOwnerQueryCostVerifier.MarkerNames[4], InputOwnerQueryCostVerifier.MarkerNames[5], InputOwnerQueryCostVerifier.MarkerNames[6], InputOwnerQueryCostVerifier.MarkerNames[7], InputOwnerQueryCostVerifier.MarkerNames[8], InputOwnerQueryCostVerifier.MarkerNames[9], InputOwnerQueryCostVerifier.MarkerNames[10], InputOwnerQueryCostVerifier.MarkerNames[11], InputOwnerQueryCostVerifier.MarkerNames[12], InputOwnerQueryCostVerifier.MarkerNames[13], InputOwnerQueryCostVerifier.MarkerNames[14],
        FacilityPresentationIdleVerifier.MarkerName,
        DurableLifecycleQueryVerifier.MarkerNames[0], DurableLifecycleQueryVerifier.MarkerNames[1], DurableLifecycleQueryVerifier.MarkerNames[2], DurableLifecycleQueryVerifier.MarkerNames[3], DurableLifecycleQueryVerifier.MarkerNames[4],
        IncidentPendingQueryVerifier.MarkerNames[0], IncidentPendingQueryVerifier.MarkerNames[1], IncidentPendingQueryVerifier.MarkerNames[2], IncidentPendingQueryVerifier.MarkerNames[3], IncidentPendingQueryVerifier.MarkerNames[4], IncidentPendingQueryVerifier.MarkerNames[5],
        ManaLightningBuildingReadVerifier.MarkerNames[0], ManaLightningBuildingReadVerifier.MarkerNames[1], ManaLightningBuildingReadVerifier.MarkerNames[2], ManaLightningBuildingReadVerifier.MarkerNames[3],
        IncidentPendingQueryVerifier.LookupMarkerNames[0], IncidentPendingQueryVerifier.LookupMarkerNames[1], IncidentPendingQueryVerifier.LookupMarkerNames[2], IncidentPendingQueryVerifier.LookupMarkerNames[3], IncidentPendingQueryVerifier.LookupMarkerNames[4], IncidentPendingQueryVerifier.LookupMarkerNames[5], IncidentPendingQueryVerifier.LookupMarkerNames[6], IncidentPendingQueryVerifier.LookupMarkerNames[7],
        IncidentPendingQueryVerifier.FactionMarkerNames[0], IncidentPendingQueryVerifier.FactionMarkerNames[1], IncidentPendingQueryVerifier.FactionMarkerNames[2], IncidentPendingQueryVerifier.FactionMarkerNames[3], IncidentPendingQueryVerifier.FactionMarkerNames[4], IncidentPendingQueryVerifier.FactionMarkerNames[5],
        IncidentPendingQueryVerifier.ListMarkerNames[0], IncidentPendingQueryVerifier.ListMarkerNames[1], IncidentPendingQueryVerifier.ListMarkerNames[2], IncidentPendingQueryVerifier.ListMarkerNames[3], IncidentPendingQueryVerifier.ListMarkerNames[4], IncidentPendingQueryVerifier.ListMarkerNames[5], IncidentPendingQueryVerifier.ListMarkerNames[6], IncidentPendingQueryVerifier.ListMarkerNames[7], IncidentPendingQueryVerifier.ListMarkerNames[8], IncidentPendingQueryVerifier.ListMarkerNames[9], IncidentPendingQueryVerifier.ListMarkerNames[10], IncidentPendingQueryVerifier.ListMarkerNames[11],
        ActivationReadinessVerifier.MarkerNames[0], ActivationReadinessVerifier.MarkerNames[1], ActivationReadinessVerifier.MarkerNames[2], ActivationReadinessVerifier.MarkerNames[3], ActivationReadinessVerifier.MarkerNames[4],
        ActivationReadinessVerifier.DirtyMarkerNames[0], ActivationReadinessVerifier.DirtyMarkerNames[1], ActivationReadinessVerifier.DirtyMarkerNames[2], ActivationReadinessVerifier.DirtyMarkerNames[3], ActivationReadinessVerifier.DirtyMarkerNames[4],
        OffenseMemberCountVerifier.BeforeName, OffenseMemberCountVerifier.AfterName,
        "CharacterPerformance.FunctionalCapacities", "CharacterEffects.CollectSources",
        "CharacterEffects.Resolve", "CharacterEffects.Resolve.Empty",
        GameplayEffectEmptyProjectionVerifier.BeforeName, GameplayEffectEmptyProjectionVerifier.AfterName,
        "CharacterEffects.BuildRevisionKey", "CharacterStats.BuildEffectContext",
        "CharacterEffects.RevisionKey.Identity", "CharacterEffects.RevisionKey.SourceHeader",
        "CharacterEffects.RevisionKey.BindingSegment", "CharacterEffects.RevisionKey.ContextSegment",
        "CharacterEffects.RevisionKey.BaseValuesSegment", "CharacterEffects.RevisionKey.FinalText",
        RevisionKeyLengthPrefixVerifier.BeforeName, RevisionKeyLengthPrefixVerifier.AfterName,
        RevisionKeyLengthPrefixVerifier.CoreBeforeName, RevisionKeyLengthPrefixVerifier.CoreAfterName,
        "CharacterEffects.Cache.ProjectCaptured", "CharacterEffects.Cache.Lookup", "CharacterEffects.Cache.Hit",
        "CharacterEffects.Cache.Miss", "CharacterEffects.Cache.Clear",
        RevisionKeyCacheOutcomeVerifier.HitName, RevisionKeyCacheOutcomeVerifier.MissName,
        RevisionKeyCacheElisionVerifier.HitBeforeName, RevisionKeyCacheElisionVerifier.HitAfterName,
        RevisionKeyCacheElisionVerifier.MissBeforeName, RevisionKeyCacheElisionVerifier.MissAfterName,
        RevisionKeyCacheElisionVerifier.MixedBeforeName, RevisionKeyCacheElisionVerifier.MixedAfterName,
        "CharacterHeritable.GetMultiplier", CalibrationName,
        "CharacterPerformance.Capacities.AnatomyInput",
        "CharacterPerformance.Capacities.Profile",
        "CharacterPerformance.Capacities.NodeIndex",
        "CharacterPerformance.Capacities.BaseValues",
        "CharacterPerformance.Capacities.EffectProjection",
        "CharacterPerformance.Capacities.Apply",
        "CharacterPerformance.Capacities.Assemble",
        "Anatomy.Runtime.ActorSnapshot",
        "Anatomy.Runtime.GetForQuery",
        "Anatomy.StateRules.EnsureParts",
        "Anatomy.StateRules.EnsureAnatomy",
        "Anatomy.StateRules.BuildSnapshot",
        "Anatomy.StateRules.BuildSnapshot.Profile",
        "Anatomy.StateRules.BuildSnapshot.NodeIndex",
        "Anatomy.StateRules.BuildSnapshot.Numbers",
        "Anatomy.StateRules.BuildSnapshot.CloneNodes",
        "Anatomy.StateRules.BuildSnapshot.Assemble",
        "Environment.CharacterExposure.Tick",
        "CharacterAiScheduler.ProcessAiBudget",
        "Environment.CharacterExposure.TickTotal",
        "Environment.CharacterExposure.AdvanceOutcomes",
        "Environment.CharacterExposure.AutoApparel",
        "Environment.CharacterExposure.ApparelCondition",
        "Environment.CharacterExposure.PendingLookup",
        "Environment.CharacterExposure.Protection",
        "Environment.CharacterExposure.ThermalEffects",
        "Environment.CharacterExposure.SpeciesLight",
        "Environment.CharacterExposure.AirStat",
        "Environment.CharacterExposure.VisualStat",
        "Environment.CharacterExposure.ComfortOffset",
        "Environment.CharacterExposure.SafeOffset",
        "Environment.CharacterExposure.ColdHeatFormulas",
        RevisionKeyBufferOptimizationVerifier.BeforeName, RevisionKeyBufferOptimizationVerifier.AfterName,
        RevisionKeyNumericOptimizationVerifier.BeforeName, RevisionKeyNumericOptimizationVerifier.AfterName,
        ThermalReadProjectionOptimizationVerifier.BeforeName, ThermalReadProjectionOptimizationVerifier.AfterName,
        WorkMoveValueQueryOptimizationVerifier.WorkBeforeName, WorkMoveValueQueryOptimizationVerifier.WorkAfterName,
        WorkMoveValueQueryOptimizationVerifier.MoveBeforeName, WorkMoveValueQueryOptimizationVerifier.MoveAfterName,
        WorkMoveValueQueryOptimizationVerifier.CapacityBeforeName, WorkMoveValueQueryOptimizationVerifier.CapacityAfterName,
        "CharacterPerformance.Value.Single", "CharacterPerformance.Value.Work", "CharacterPerformance.Value.Capacities",
        CarryValueQueryOptimizationVerifier.BeforeName, CarryValueQueryOptimizationVerifier.AfterName,
        "AcquiredTrait.Definition.DrawbackDescriptor", "AcquiredTrait.Definition.ModuleDescriptor",
        "NarrativeFormula.Capability.ToRuntime", "GameplayEffect.Binding.Validate", "CharacterCarry.HarnessLookup",
        "CharacterSkills.Catalog.ValidateDraft", SkillDraftCatalogValidationVerifier.BeforeName, SkillDraftCatalogValidationVerifier.AfterName,
        SkillDraftCatalogValidationVerifier.ColdName, SkillDraftCatalogValidationVerifier.ChangeName,
        "CharacterSkills.Policy.ReadDraft", SkillPolicyDraftValidationVerifier.BeforeName, SkillPolicyDraftValidationVerifier.AfterName,
        SkillPolicyDraftValidationVerifier.ColdName, SkillPolicyDraftValidationVerifier.ChangeName,
        ServiceRoomLinkOptimizationVerifier.BeforeName, ServiceRoomLinkOptimizationVerifier.AfterName,
        ApparelPolicyItemReadVerifier.BeforeName, ApparelPolicyItemReadVerifier.AfterName,
        "Apparel.Policy.Fingerprint", "Apparel.Policy.ItemRead", "Apparel.Policy.ItemCapture", "WorldItems.Snapshot.All", "WorldItems.Snapshot.BuildAll", "WorldItems.Snapshot.Filtered",
        "WorldItems.Snapshot.Filtered.Cached", "WorldItems.Snapshot.Filtered.Records",
        ExposureReadContinuationVerifier.BeforeName, ExposureReadContinuationVerifier.AfterName,
        "CharacterEffects.Resolve.Single", "CharacterEffects.Resolve.SuppressedOnly",
        EffectCardinalityOptimizationVerifier.Prefix + "Empty.Before", EffectCardinalityOptimizationVerifier.Prefix + "Empty.After",
        EffectCardinalityOptimizationVerifier.Prefix + "Suppressed.Before", EffectCardinalityOptimizationVerifier.Prefix + "Suppressed.After",
        EffectCardinalityOptimizationVerifier.Prefix + "Single.Before", EffectCardinalityOptimizationVerifier.Prefix + "Single.After",
        EffectCardinalityOptimizationVerifier.Prefix + "Multi.Before", EffectCardinalityOptimizationVerifier.Prefix + "Multi.After",
        EffectCardinalityOptimizationVerifier.Prefix + "Actual.Before", EffectCardinalityOptimizationVerifier.Prefix + "Actual.After",
        PendingContextReadOptimizationVerifier.Prefix + "Pending.Before", PendingContextReadOptimizationVerifier.Prefix + "Pending.After",
        PendingContextReadOptimizationVerifier.Prefix + "Active.Before", PendingContextReadOptimizationVerifier.Prefix + "Active.After",
        "AcquiredTrait.Pending.PublicContext.Capture", "AcquiredTrait.Pending.PublicContext.Reused",
        "Audit.Tick.FluidNetworkRuntime", "Audit.Tick.ProductionBillRuntime",
        "Fluid.InputOwner.Reconcile", "Production.SensorOwner.Project",
        "Production.Bills.Tick.PendingCommands", "Production.Bills.Tick.OutputAuthorities",
        "Production.Bills.Tick.StockSensors", "Production.Bills.Tick.FinishedOutputs",
        "Production.Bills.Tick.MissingFacilities", "Production.Bills.Tick.PassiveProcessing",
        "Production.Facility.HandleCapture", "Production.Bills.RetirementEligibility",
        "FacilityBuffer.Authority.Claims.Capture", "FacilityBuffer.Authority.Profiles.Capture",
        "WorldItems.Snapshot.ConsumableValues", "WorldItems.Snapshot.ConsumableAny", "Fluid.ManualWater.AvailabilityInputs",
        "SocialRumor.Spread", "SocialRumor.Hear", "Survival.WitnessMood",
        ConsumableSnapshotOptimizationVerifier.Prefix + "Warm.Before", ConsumableSnapshotOptimizationVerifier.Prefix + "Warm.After",
        ConsumableSnapshotOptimizationVerifier.Prefix + "Cold.Before", ConsumableSnapshotOptimizationVerifier.Prefix + "Cold.After",
        ConsumableSnapshotOptimizationVerifier.Prefix + "Actual.Before", ConsumableSnapshotOptimizationVerifier.Prefix + "Actual.After",
        ConsumableSnapshotOptimizationVerifier.SurvivalBeforeName, ConsumableSnapshotOptimizationVerifier.SurvivalAfterName,
        SurvivalDebugScenarios.ToxicitySelectionBeforeName, SurvivalDebugScenarios.ToxicitySelectionAfterName,
        "WorldItems.DeliveryAssignments.Read", "WorldItems.DeliveryAssignments.Build", "WorldItems.DeliveryAssignments.Lookup", "Research.Archive.Status",
        ResearchArchiveOptimizationVerifier.Prefix + "Warm.Before", ResearchArchiveOptimizationVerifier.Prefix + "Warm.After",
        ResearchArchiveOptimizationVerifier.Prefix + "Cold.Before", ResearchArchiveOptimizationVerifier.Prefix + "Cold.After",
        ResearchArchiveOptimizationVerifier.Prefix + "Actual.Before", ResearchArchiveOptimizationVerifier.Prefix + "Actual.After",
        "CharacterEffects.RevisionKey.BindingOrder.Capture", "CharacterEffects.RevisionKey.BindingOrder.Reuse",
        "CharacterEffects.RevisionKey.BindingOrder.Small", "CharacterEffects.RevisionKey.BindingOrder.Unshared",
        BindingOrderReadOptimizationVerifier.Prefix + "Once.Before", BindingOrderReadOptimizationVerifier.Prefix + "Once.After",
        BindingOrderReadOptimizationVerifier.Prefix + "Triple.Before", BindingOrderReadOptimizationVerifier.Prefix + "Triple.After",
        BindingOrderReadOptimizationVerifier.Prefix + "Miss.Before", BindingOrderReadOptimizationVerifier.Prefix + "Miss.After",
        BindingOrderReadOptimizationVerifier.Prefix + "Actual.Before", BindingOrderReadOptimizationVerifier.Prefix + "Actual.After",
        BindingOrderReadOptimizationVerifier.Prefix + "Two.Before", BindingOrderReadOptimizationVerifier.Prefix + "Two.After",
        BindingOrderReadOptimizationVerifier.Prefix + "Quad.Before", BindingOrderReadOptimizationVerifier.Prefix + "Quad.After",
        SourceArrayOwnershipVerifier.Prefix + "Once.Before", SourceArrayOwnershipVerifier.Prefix + "Once.After",
        SourceArrayOwnershipVerifier.Prefix + "Two.Before", SourceArrayOwnershipVerifier.Prefix + "Two.After",
        SourceArrayOwnershipVerifier.Prefix + "Triple.Before", SourceArrayOwnershipVerifier.Prefix + "Triple.After",
        SourceArrayOwnershipVerifier.Prefix + "Quad.Before", SourceArrayOwnershipVerifier.Prefix + "Quad.After",
        SourceArrayOwnershipVerifier.Prefix + "Direct.Before", SourceArrayOwnershipVerifier.Prefix + "Direct.After",
        SourceArrayOwnershipVerifier.Prefix + "Incremental.Before", SourceArrayOwnershipVerifier.Prefix + "Incremental.After",
        AcquiredContextLineageVerifier.Prefix + "PendingWarm.Before", AcquiredContextLineageVerifier.Prefix + "PendingWarm.After",
        AcquiredContextLineageVerifier.Prefix + "PendingCold.Before", AcquiredContextLineageVerifier.Prefix + "PendingCold.After",
        AcquiredContextLineageVerifier.Prefix + "ActiveWarm.Before", AcquiredContextLineageVerifier.Prefix + "ActiveWarm.After",
        AcquiredContextLineageVerifier.Prefix + "ActiveCold.Before", AcquiredContextLineageVerifier.Prefix + "ActiveCold.After",
        AcquiredContextLineageVerifier.Prefix + "ClonePending.Before", AcquiredContextLineageVerifier.Prefix + "ClonePending.After",
        AcquiredContextLineageVerifier.Prefix + "CloneActive.Before", AcquiredContextLineageVerifier.Prefix + "CloneActive.After",
        AcquiredContextLineageVerifier.Prefix + "ProjectionPending.Before", AcquiredContextLineageVerifier.Prefix + "ProjectionPending.After",
        AcquiredContextLineageVerifier.Prefix + "ProjectionActive.Before", AcquiredContextLineageVerifier.Prefix + "ProjectionActive.After",
        "AcquiredTrait.Pending.PublicContext.CacheCheck",
        "AcquiredTrait.Pending.PublicContext.CacheHit",
        "AcquiredTrait.Pending.PublicContext.CacheStore",
        "NarrativeFormula.Capability.ValidationRead",
        "WorldItems.SingleUnitSnapshot", HarnessSingleSnapshotVerifier.BeforeName, HarnessSingleSnapshotVerifier.AfterName,
        HarnessSingleSnapshotVerifier.CostNames[0], HarnessSingleSnapshotVerifier.CostNames[1],
        HarnessSingleSnapshotVerifier.CostNames[2], HarnessSingleSnapshotVerifier.CostNames[3],
        HarnessSingleSnapshotVerifier.CostNames[4], HarnessSingleSnapshotVerifier.CostNames[5],
        HarnessSingleSnapshotVerifier.CostNames[6], HarnessSingleSnapshotVerifier.CostNames[7],
        DefinitionValidationReuseVerifier.ActiveBeforeName, DefinitionValidationReuseVerifier.ActiveAfterName,
        DefinitionValidationReuseVerifier.PendingBeforeName, DefinitionValidationReuseVerifier.PendingAfterName,
        DefinitionValidationReuseVerifier.OriginalName, DefinitionValidationReuseVerifier.ColdName,
        DefinitionValidationReuseVerifier.HitName, DefinitionValidationReuseVerifier.ChangeName,
        CharacterCapacityBatchProjectionVerifier.SingleBeforeName, CharacterCapacityBatchProjectionVerifier.SingleAfterName,
        SkillDrawbackProjectionOptimizationVerifier.BeforeName, SkillDrawbackProjectionOptimizationVerifier.AfterName,
        "AcquiredTrait.Validate.Structural", "AcquiredTrait.Validate.Settings",
        "AcquiredTrait.Validate.ModuleDefinitions", "AcquiredTrait.Validate.Experience",
        "AcquiredTrait.Validate.Instances", "AcquiredTrait.Validate.Coexistence",
        "AcquiredTrait.Validate.Pending", "AcquiredTrait.Validate.PublicContext",
        "AcquiredTrait.Structural.Ledger",
        "AcquiredTrait.Structural.Identities",
        "AcquiredTrait.Structural.MeaningfulIds",
        "AcquiredTrait.Structural.Instances",
        "AcquiredTrait.Structural.Pending",
        "AcquiredTrait.Pending.PublicContext",
        "AcquiredTrait.Pending.EvidenceBindings",
        "AcquiredTrait.Pending.LocalFacts",
        "NarrativePublicContext.Restore",
        "NarrativePublicContext.Restore.Profile",
        "NarrativePublicContext.Restore.Entities",
        "NarrativePublicContext.Restore.Facts",
        "NarrativePublicContext.Restore.SelectionEvents",
        "NarrativePublicContext.Restore.RequestContext",
        "NarrativePublicContext.Restore.Material",
        "NarrativePublicContext.Restore.ReferenceChecks",
        "NarrativePublicContext.Material.ReferenceGroups",
        "NarrativePublicContext.SemanticHash",
        AcquiredTraitEffectValidationDebugScenarios.ActiveProbeName, AcquiredTraitEffectValidationDebugScenarios.PendingProbeName,
        PublicContextHashOptimizationVerifier.BeforeName, PublicContextHashOptimizationVerifier.AfterName,
        PublicFactTupleOptimizationVerifier.BeforeName, PublicFactTupleOptimizationVerifier.AfterName,
        PublicFactTupleOptimizationVerifier.TupleBeforeName, PublicFactTupleOptimizationVerifier.TupleAfterName,
        PerformanceValueQueryOptimizationVerifier.BeforeName, PerformanceValueQueryOptimizationVerifier.AfterName,
        PublicContextHashOptimizationVerifier.PrimitiveBeforeName, PublicContextHashOptimizationVerifier.PrimitiveAfterName,
        "CharacterEffects.Sources.SelectedTraits", "CharacterEffects.Sources.AcquiredCapture",
        "CharacterEffects.Sources.AcquiredSettings", "CharacterEffects.Sources.AcquiredLedger",
        "CharacterEffects.Sources.AcquiredModules", "CharacterEffects.Sources.AcquiredProject",
        "CharacterEffects.Sources.SkillDrawbacks", "CharacterEffects.Sources.Species",
        "CharacterEffects.Sources.Equipment", "CharacterEffects.Sources.SurgicalParts",
        "CharacterEffects.Sources.Status", "CharacterEffects.Sources.Research", "CharacterEffects.Sources.Sort",
        NumericGameplayProjectionVerifier.WarmBefore, NumericGameplayProjectionVerifier.WarmAfter,
        NumericGameplayProjectionVerifier.MissBefore, NumericGameplayProjectionVerifier.MissAfter,
        "CharacterEffects.Numeric.Value",
        MovementCapacityReuseVerifier.BeforeName, MovementCapacityReuseVerifier.AfterName,
        GameplayOutcomeLedgerDebugScenarios.IdleEvidenceBeforeName, GameplayOutcomeLedgerDebugScenarios.IdleEvidenceAfterName,
        VisitorBasicQueryVerifier.BasicBefore, VisitorBasicQueryVerifier.BasicAfter,
        VisitorBasicQueryVerifier.QueueBefore, VisitorBasicQueryVerifier.QueueAfter,
        PublicationIdleRetryVerifier.MarkerNames[0], PublicationIdleRetryVerifier.MarkerNames[1], PublicationIdleRetryVerifier.MarkerNames[2], PublicationIdleRetryVerifier.MarkerNames[3], PublicationIdleRetryVerifier.MarkerNames[4], PublicationIdleRetryVerifier.MarkerNames[5],
        CapacityMaterializationVerifier.MarkerNames[0], CapacityMaterializationVerifier.MarkerNames[1], CapacityMaterializationVerifier.MarkerNames[2], CapacityMaterializationVerifier.MarkerNames[3], CapacityMaterializationVerifier.MarkerNames[4], CapacityMaterializationVerifier.MarkerNames[5],
        EmptyAcquiredProjectionVerifier.MarkerNames[0], EmptyAcquiredProjectionVerifier.MarkerNames[1], EmptyAcquiredProjectionVerifier.MarkerNames[2], EmptyAcquiredProjectionVerifier.MarkerNames[3], EmptyAcquiredProjectionVerifier.MarkerNames[4], EmptyAcquiredProjectionVerifier.MarkerNames[5], EmptyAcquiredProjectionVerifier.MarkerNames[6], EmptyAcquiredProjectionVerifier.MarkerNames[7],
        MeaningfulFactIdVerifier.MarkerNames[0], MeaningfulFactIdVerifier.MarkerNames[1], MeaningfulFactIdVerifier.MarkerNames[2], MeaningfulFactIdVerifier.MarkerNames[3], MeaningfulFactIdVerifier.MarkerNames[4], MeaningfulFactIdVerifier.MarkerNames[5], MeaningfulFactIdVerifier.MarkerNames[6], MeaningfulFactIdVerifier.MarkerNames[7],
        StaffWorkPriorityReuseVerifier.MarkerNames[0], StaffWorkPriorityReuseVerifier.MarkerNames[1], StaffWorkPriorityReuseVerifier.MarkerNames[2], StaffWorkPriorityReuseVerifier.MarkerNames[3], StaffWorkPriorityReuseVerifier.MarkerNames[4], StaffWorkPriorityReuseVerifier.MarkerNames[5], StaffWorkPriorityReuseVerifier.MarkerNames[6], StaffWorkPriorityReuseVerifier.MarkerNames[7],
        "Audit.Tick.SettlementEmergencyReservePlanner", "EmergencyReserve.AccountingSnapshot", "EmergencyReserve.IdleResidents",
        "Consumables.AutoUse.Total", "Consumables.AutoUse.Actor", "Consumables.AutoUse.Definitions", "Consumables.AutoUse.Stacks", "Consumables.AutoUse.Availability",
        "Audit.Tick.ExtremeTraitLeaseClock",
        LeaseTraitLookupVerifier.MarkerNames[0], LeaseTraitLookupVerifier.MarkerNames[1], LeaseTraitLookupVerifier.MarkerNames[2], LeaseTraitLookupVerifier.MarkerNames[3], LeaseTraitLookupVerifier.MarkerNames[4], LeaseTraitLookupVerifier.MarkerNames[5], LeaseTraitLookupVerifier.MarkerNames[6], LeaseTraitLookupVerifier.MarkerNames[7], LeaseTraitLookupVerifier.MarkerNames[8], LeaseTraitLookupVerifier.MarkerNames[9],
        GridScratchRetentionVerifier.MarkerNames[0], GridScratchRetentionVerifier.MarkerNames[1], GridScratchRetentionVerifier.MarkerNames[2], GridScratchRetentionVerifier.MarkerNames[3], GridScratchRetentionVerifier.MarkerNames[4], GridScratchRetentionVerifier.MarkerNames[5]
    };
    private static readonly HashSet<string> Tracked = new(Names, StringComparer.Ordinal);

    internal interface IReader
    {
        int Count { get; }
        Sample Read(int index);
    }

    internal readonly struct Sample
    {
        internal Sample(string name, int children, float milliseconds, long allocationBytes = -1)
        { Name = name; Children = children; Milliseconds = milliseconds; AllocationBytes = allocationBytes; }
        internal string Name { get; }
        internal int Children { get; }
        internal float Milliseconds { get; }
        // Only GC.Alloc interprets this value. -1 means unavailable metadata.
        internal long AllocationBytes { get; }
    }

    internal sealed class RawReader : IReader
    {
        private readonly RawFrameDataView view;
        private readonly int count;
        internal RawReader(RawFrameDataView view) { this.view = view; count = view.sampleCount; }
        public int Count => count;
        public Sample Read(int index)
        {
            string name = view.GetSampleName(index);
            long bytes = name == "GC.Alloc" && view.GetSampleMetadataCount(index) > 0
                ? view.GetSampleMetadataAsLong(index, 0) : -1;
            return new Sample(name, view.GetSampleChildrenCount(index), view.GetSampleTimeMs(index), bytes);
        }
    }

    [Serializable]
    internal sealed class Observation
    {
        public string name;
        public string path;
        public int calls;
        public double inclusiveMilliseconds;
        public long knownInclusiveAllocationBytes;
        public int missingAllocationMetadata;
        public bool allocationMeasured;
        public long inclusiveAllocationBytes;
    }

    [Serializable]
    internal sealed class Availability
    {
        public string name;
        public bool markerAvailable;
        public int observedCalls;
    }

    [Serializable]
    internal sealed class FrameReport
    {
        public int profilerFrameIndex;
        public int sampleCount;
        public Observation[] observations;
        public Availability[] availability;
        public int calibrationCalls;
        public long calibrationKnownBytes;
        public int calibrationMissingMetadata;
        public bool calibrationPassed;
    }

    [Serializable]
    internal sealed class Report
    {
        public string profileId;
        public string scope = "Main thread raw samples, no duration/top-N cutoff. Parent/child inclusive CPU and bytes overlap. Availability=false and metadata-missing are not measured zero.";
        public FrameReport[] frames;
    }

    internal sealed class Result
    {
        internal readonly Dictionary<string, long> AllocationPaths = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, Observation> ByPath = new(StringComparer.Ordinal);
        internal int SamplesRead;
        internal Observation[] Ordered()
        {
            foreach (var value in ByPath.Values)
            {
                value.allocationMeasured = value.missingAllocationMetadata == 0;
                value.inclusiveAllocationBytes = value.allocationMeasured ? value.knownInclusiveAllocationBytes : -1;
            }
            return ByPath.Values.OrderBy(value => value.path, StringComparer.Ordinal).ToArray();
        }
    }

    private readonly struct Totals
    {
        internal Totals(long known, int missing) { Known = known; Missing = missing; }
        internal long Known { get; }
        internal int Missing { get; }
    }

    internal static Result Collect(IReader reader) => Collect(reader, Tracked);

    internal static Result Collect(IReader reader, ISet<string> tracked)
    {
        if (reader == null) throw new ArgumentNullException(nameof(reader));
        if (tracked == null) throw new ArgumentNullException(nameof(tracked));
        var result = new Result();
        var path = new List<string>();
        int cursor = 0;
        while (cursor < reader.Count) Visit(reader, ref cursor, path, result, tracked);
        return result;
    }

    private static Totals Visit(IReader reader, ref int cursor, List<string> path, Result result, ISet<string> tracked)
    {
        if (cursor >= reader.Count) throw new InvalidOperationException("Profiler child samples exceed the frame boundary.");
        Sample sample = reader.Read(cursor++);
        result.SamplesRead++;
        if (sample.Name == null || sample.Children < 0 || !float.IsFinite(sample.Milliseconds) || sample.Milliseconds < 0f)
            throw new InvalidOperationException("Profiler sample has invalid name, child count or duration.");
        bool allocation = sample.Name == "GC.Alloc";
        long known = allocation && sample.AllocationBytes >= 0 ? sample.AllocationBytes : 0;
        int missing = allocation && sample.AllocationBytes < 0 ? 1 : 0;
        if (allocation && sample.AllocationBytes >= 0)
        {
            string key = string.Join(" > ", path.Skip(Math.Max(0, path.Count - 8)));
            result.AllocationPaths.TryGetValue(key, out long previous);
            result.AllocationPaths[key] = checked(previous + known);
        }
        bool include = !allocation && sample.Name != "PlayerLoop" && sample.Name != "Main Thread";
        if (include) path.Add(sample.Name);
        for (int child = 0; child < sample.Children; child++)
        {
            Totals nested = Visit(reader, ref cursor, path, result, tracked);
            known = checked(known + nested.Known);
            missing = checked(missing + nested.Missing);
        }
        if (tracked.Contains(sample.Name))
        {
            string key = string.Join(" > ", path);
            if (!result.ByPath.TryGetValue(key, out Observation observation))
            {
                observation = new Observation { name = sample.Name, path = key };
                result.ByPath.Add(key, observation);
            }
            observation.calls = checked(observation.calls + 1);
            observation.inclusiveMilliseconds += sample.Milliseconds;
            observation.knownInclusiveAllocationBytes = checked(observation.knownInclusiveAllocationBytes + known);
            observation.missingAllocationMetadata = checked(observation.missingAllocationMetadata + missing);
        }
        if (include) path.RemoveAt(path.Count - 1);
        return new Totals(known, missing);
    }

    internal static FrameReport Describe(RawFrameDataView view, int frameIndex, Result result)
    {
        Observation[] observations = result.Ordered();
        var calibration = observations.Where(value => value.name == CalibrationName).ToArray();
        int calls = calibration.Sum(value => value.calls);
        long bytes = calibration.Sum(value => value.knownInclusiveAllocationBytes);
        int missing = calibration.Sum(value => value.missingAllocationMetadata);
        var report = new FrameReport {
            profilerFrameIndex = frameIndex, sampleCount = result.SamplesRead, observations = observations,
            availability = Names.Select(name => new Availability {
                name = name, markerAvailable = view.GetMarkerId(name) != FrameDataView.invalidMarkerId,
                observedCalls = observations.Where(value => value.name == name).Sum(value => value.calls)
            }).ToArray(),
            calibrationCalls = calls, calibrationKnownBytes = bytes, calibrationMissingMetadata = missing,
            calibrationPassed = calls == 5 && bytes >= 4096 && missing == 0
        };
        return report;
    }

    internal static string VerifyControlled()
    {
        string capacity = Names[0], sources = Names[1], context = Names[3];
        var reader = new ArrayReader(new[] {
            new Sample("PlayerLoop", 3, 20),
            new Sample(capacity, 2, 5), new Sample(sources, 1, 2), new Sample("GC.Alloc", 0, 0, 96), new Sample("GC.Alloc", 0, 0, 32),
            new Sample(capacity, 1, 7), new Sample("GC.Alloc", 0, 0, 64),
            new Sample(context, 1, 3), new Sample("GC.Alloc", 0, 0, -1)
        });
        Result result = Collect(reader);
        Observation[] rows = result.Ordered();
        Observation cap = rows.Single(value => value.name == capacity);
        Observation src = rows.Single(value => value.name == sources);
        Observation ctx = rows.Single(value => value.name == context);
        Require(cap.calls == 2 && cap.inclusiveMilliseconds == 12 && cap.inclusiveAllocationBytes == 192
            && src.calls == 1 && src.inclusiveAllocationBytes == 96, "Repeated/nested inclusive query totals differ.");
        Require(ctx.calls == 1 && !ctx.allocationMeasured && ctx.inclusiveAllocationBytes == -1
            && ctx.knownInclusiveAllocationBytes == 0 && ctx.missingAllocationMetadata == 1, "Missing metadata was interpreted as measured zero.");
        Require(result.AllocationPaths.Values.Sum() == 192 && reader.Reads == reader.Count && result.SamplesRead == reader.Count,
            "Raw nodes were skipped/duplicated or parent bytes double-counted in leaf allocation paths.");
        Result zero = Collect(new ArrayReader(new[] { new Sample(sources, 0, .0001f) }));
        Require(zero.Ordered().Single().calls == 1 && zero.Ordered().Single().inclusiveAllocationBytes == 0,
            "Short zero-allocation calls were dropped.");
        Result nestedSame = Collect(new ArrayReader(new[] { new Sample(sources, 1, 4), new Sample(sources, 1, 2), new Sample("GC.Alloc", 0, 0, 16) }));
        Require(nestedSame.ByPath.Count == 2 && nestedSame.Ordered().Sum(value => value.calls) == 2
            && nestedSame.Ordered().Sum(value => value.inclusiveAllocationBytes) == 32
            && nestedSame.AllocationPaths.Values.Sum() == 16, "Recursive marker paths lost their inclusive semantics.");
        Require(Collect(new ArrayReader(Array.Empty<Sample>())).SamplesRead == 0, "Empty raw frame was changed.");
        RequireThrows(() => Collect(new ArrayReader(new[] { new Sample("parent", 1, 0) })), "Child boundary was accepted.");
        RequireThrows(() => Collect(new ArrayReader(new[] { new Sample("parent", -1, 0) })), "Negative child count was accepted.");
        RequireThrows(() => Collect(new ArrayReader(new[] { new Sample("parent", 0, float.NaN) })), "Invalid duration was accepted.");
        return "QUERY_COST_COLLECTOR=PASS; repeated/nested/recursive markers; all samples including short/zero; inclusive bytes; missing metadata; empty frame; child/duration rejection. Raw engine calibration is separate.";
    }

    private sealed class ArrayReader : IReader
    {
        private readonly Sample[] samples;
        internal ArrayReader(Sample[] samples) => this.samples = samples;
        internal int Reads;
        public int Count => samples.Length;
        public Sample Read(int index) { Reads++; return samples[index]; }
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static void RequireThrows(Action action, string message)
    { try { action(); } catch (InvalidOperationException) { return; } throw new InvalidOperationException(message); }
}
#endif
