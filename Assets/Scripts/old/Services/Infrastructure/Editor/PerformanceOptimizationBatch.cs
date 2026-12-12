#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using DungeonStory.Foundation;
using UnityEditor;
using UnityEngine;

public static class PerformanceOptimizationBatch
{
    private enum Scope { Combined, GlobalCanonical, HeritableQuery, QueryCosts, RevisionKeys, PageMaterialization, SourceHash }
    public static void RunForBatch() => Run(Scope.Combined);
    public static void RunGlobalCanonicalForBatch() => Run(Scope.GlobalCanonical);
    public static void RunHeritableQueryForBatch() => Run(Scope.HeritableQuery);
    public static void RunQueryCostForBatch()
    {
        if (NumericGameplayProjectionVerifier.IsFocused) NumericGameplayProjectionVerifier.RunForBatch();
        else Run(Scope.QueryCosts);
    }
    public static void RunRevisionKeysForBatch() => Run(Scope.RevisionKeys);
    public static void RunPageMaterializationForBatch() => Run(Scope.PageMaterialization);
    public static void RunSourceHashForBatch() => Run(Scope.SourceHash);

    private static void Run(Scope scope)
    {
        string output = Path.GetDirectoryName(DungeonPersistencePaths.Root);
        try
        {
            if (!Application.isBatchMode || !DungeonPersistencePaths.IsIsolatedVerification)
                throw new InvalidOperationException("Optimization verification requires isolated batch persistence.");
            Directory.CreateDirectory(output);
            string source = V27CurrentSourceEvidenceDigest.ComputeAllScriptsDigest();
            WriteNew(Path.Combine(output, "optimization-source.txt"), source);
            if (scope == Scope.GlobalCanonical)
                WriteNew(Path.Combine(output, "global-canonical-query.txt"), GameplayOutcomeLedgerDebugScenarios.VerifyGlobalCanonicalQueryOptimization());
            else if (scope == Scope.HeritableQuery)
                WriteNew(Path.Combine(output, "heritable-query.txt"), HeritableTraitQueryOptimizationVerifier.Verify());
            else if (scope == Scope.QueryCosts)
            {
                WriteNew(Path.Combine(output, "query-cost-collector.txt"), GameplayQueryCostCollector.VerifyControlled());
                WriteNew(Path.Combine(output, "revision-key-buffer.txt"), RevisionKeyBufferOptimizationVerifier.Verify());
                WriteNew(Path.Combine(output, "revision-key-numeric.json"), RevisionKeyNumericOptimizationVerifier.Verify());
                WriteNew(Path.Combine(output, "revision-key-length-controlled.json"), RevisionKeyLengthPrefixVerifier.VerifyControlled().ToString());
                WriteNew(Path.Combine(output, "revision-key-cache-elision-controlled.json"), RevisionKeyCacheElisionVerifier.VerifyControlled().ToString());
                WriteNew(Path.Combine(output, "public-fact-tuple-controlled.json"), PublicFactTupleOptimizationVerifier.Verify().ToString());
                WriteNew(Path.Combine(output, "skill-draft-catalog-controlled.json"), SkillDraftCatalogValidationVerifier.VerifyControlled().ToString());
                WriteNew(Path.Combine(output, "skill-policy-draft-controlled.json"), SkillPolicyDraftValidationVerifier.VerifyControlled().ToString());
                WriteNew(Path.Combine(output, "service-link-grid-check-controlled.json"), ServiceRoomLinkOptimizationVerifier.VerifyControlled().ToString());
                WriteNew(Path.Combine(output, "apparel-policy-item-read-controlled.json"), ApparelPolicyItemReadVerifier.VerifyControlled().ToString());
                WriteNew(Path.Combine(output, "exposure-read-continuation-controlled.json"), ExposureReadContinuationVerifier.VerifyControlled().ToString());
                WriteNew(Path.Combine(output, "effect-cardinality-controlled.json"), EffectCardinalityOptimizationVerifier.VerifyControlled().ToString());
                WriteNew(Path.Combine(output, "pending-context-read-controlled.json"), PendingContextReadOptimizationVerifier.VerifyControlled().ToString());
                WriteNew(Path.Combine(output, "consumable-values-controlled.json"), ConsumableSnapshotOptimizationVerifier.VerifyControlled().ToString());
                WriteNew(Path.Combine(output, "research-archive-controlled.json"), ResearchArchiveOptimizationVerifier.VerifyControlled().ToString());
                WriteNew(Path.Combine(output, "binding-order-read-controlled.json"), BindingOrderReadOptimizationVerifier.VerifyControlled().ToString());
                WriteNew(Path.Combine(output, "source-array-ownership-controlled.json"), SourceArrayOwnershipVerifier.VerifyControlled().ToString());
                WriteNew(Path.Combine(output, "acquired-context-lineage-controlled.json"), AcquiredContextLineageVerifier.VerifyControlled().ToString());
                WriteNew(Path.Combine(output, "acquired-formula-descriptor.txt"), AcquiredFormulaDescriptorOptimizationVerifier.Verify());
                WriteNew(Path.Combine(output, "thermal-read-controlled.json"), ThermalReadProjectionOptimizationVerifier.VerifyControlled().ToString());
                WriteNew(Path.Combine(output, "work-move-routes.json"), WorkMoveNumericRouteDebugScenarios.VerifyForBatch().ToString());
                WriteNew(Path.Combine(output, "carry-value-controlled.json"), CarryValueQueryOptimizationVerifier.VerifyControlled().ToString());
                WriteNew(Path.Combine(output, "definition-validation-reuse-controlled.json"), DefinitionValidationReuseVerifier.VerifyControlled().ToString());
                WriteNew(Path.Combine(output, "harness-single-snapshot-controlled.json"), HarnessSingleSnapshotVerifier.VerifyControlled().ToString());
            }
            else if (scope == Scope.PageMaterialization)
                WriteNew(Path.Combine(output, "page-materialization.txt"), GameplayOutcomeLedgerDebugScenarios.VerifyPageMaterializationOptimization());
            else if (scope == Scope.SourceHash)
                WriteNew(Path.Combine(output, "source-hash-streaming.txt"), V27SourceHashOptimizationVerifier.Verify());
            else if (scope == Scope.RevisionKeys)
            {
                WriteNew(Path.Combine(output, "revision-key-buffer.txt"), RevisionKeyBufferOptimizationVerifier.Verify());
                WriteNew(Path.Combine(output, "revision-key-numeric.json"), RevisionKeyNumericOptimizationVerifier.Verify());
                WriteNew(Path.Combine(output, "query-cost-collector.txt"), GameplayQueryCostCollector.VerifyControlled());
            }
            else
            {
                WriteNew(Path.Combine(output, "anatomy-normalization.txt"), CharacterAnatomyNormalizationVerifier.Verify());
                WriteNew(Path.Combine(output, "memory-erasure-idle.txt"), MemoryErasureIdleRecoveryVerifier.Verify());
                WriteNew(Path.Combine(output, "skill-request-lifetime.txt"), CharacterSkillRequestLifetimeVerifier.Verify());
                WriteNew(Path.Combine(output, "llm-idle-state.txt"), LocalLlmIdleRequestStateVerifier.Verify());
                WriteNew(Path.Combine(output, "acquired-effect-input.txt"), AcquiredEffectInputOptimizationVerifier.Verify());
                WriteNew(Path.Combine(output, "global-canonical-query.txt"), GameplayOutcomeLedgerDebugScenarios.VerifyGlobalCanonicalQueryOptimization());
                WriteNew(Path.Combine(output, "heritable-query.txt"), HeritableTraitQueryOptimizationVerifier.Verify());
                WriteNew(Path.Combine(output, "query-cost-collector.txt"), GameplayQueryCostCollector.VerifyControlled());
                WriteNew(Path.Combine(output, "production-stock-scalar.txt"), PhysicalStockQueryV18DebugScenarios.VerifyProductionScalarOptimization());
                WriteNew(Path.Combine(output, "anatomy-projection.txt"), CharacterAnatomyProjectionVerifier.Verify());
                WriteNew(Path.Combine(output, "quality-probability.txt"), CraftQualityProbabilityOptimizationVerification.Verify());
                WriteNew(Path.Combine(output, "feature-surface-ui.txt"), UiRefreshOptimizationVerification.RunForBatch());
                WriteNew(Path.Combine(output, "production-sensor.txt"), ProductionEconomyDebugScenarios.VerifyStockSensorOptimization());
            }
            if (source != V27CurrentSourceEvidenceDigest.ComputeAllScriptsDigest())
                throw new InvalidOperationException("Source changed while verifying optimization.");
            WriteNew(Path.Combine(output, "optimization-result.txt"), "OPTIMIZATION_BATCH=PASS\nsource=" + source
                + "\nscope=" + scope);
            Debug.Log("OPTIMIZATION_BATCH=PASS");
            EditorApplication.Exit(0);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            try
            {
                if (Application.isBatchMode && DungeonPersistencePaths.IsIsolatedVerification)
                {
                    Directory.CreateDirectory(output);
                    WriteNew(Path.Combine(output, "optimization-failure.txt"), exception.ToString());
                }
            }
            finally { EditorApplication.Exit(1); }
        }
    }

    private static void WriteNew(string path, string value)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(value);
    }
}
#endif
