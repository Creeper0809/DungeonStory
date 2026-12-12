using System.Collections.Generic;

/// <summary>
/// Application-facing anatomy ports. Actor components remain outside the
/// immutable DungeonStory.Medical definition assembly.
/// </summary>
// Detached installed-node read. Other anatomy backends retain their full snapshot.
internal interface ICharacterInstalledPartAnatomyQuery
{
    (string ProfileId, AnatomyNodeHealthState[] Nodes) GetInstalledPartNodes(CharacterActor actor);
}

// Numeric capacities from the same profile catalog, without detached node rows.
internal interface ICharacterAnatomyCapacityQuery
{
    bool IsOwnedBy(IAnatomyProfileCatalog profiles);
    AnatomyHealthSnapshot GetAnatomyCapacitySnapshot(CharacterActor actor);
}

public interface IAnatomyHealthRuntime
{
    // Conservative optimization: backends without a scalar read keep the full
    // snapshot path. False rules out present-node risk at these thresholds.
    bool MayHaveNodeHealthRisk(CharacterActor actor, float minimumBleeding,
        float minimumInfection, float maximumHealthRatio) => true;
    AnatomyHealthSnapshot GetAnatomySnapshot(CharacterActor actor);
    AnatomyHealthSnapshot GetAnatomySnapshot(string characterId);
    bool TryDamageNode(
        CharacterActor actor,
        string nodeId,
        float damage,
        float bleeding,
        string reason);
    bool TryDamageNodeWithCause(
        CharacterActor actor,
        string nodeId,
        float damage,
        float bleeding,
        CharacterDeathCauseCode deathCause,
        string reasonCode);
    bool TryHealNode(
        CharacterActor actor,
        string nodeId,
        float health,
        float infectionReduction);
    bool TryStopBleeding(
        CharacterActor actor,
        string nodeId,
        out DomainFailure failure);
    PartRecoveryPolicy GetRecoveryPolicy(
        CharacterActor actor,
        string nodeId);
    bool CanRecoverNaturally(
        CharacterActor actor,
        string nodeId);
    bool TryMaintainNode(
        CharacterActor actor,
        string nodeId,
        float durability,
        float contaminationReduction,
        out DomainFailure failure);
    bool TryRemoveNode(
        CharacterActor actor,
        string nodeId,
        out AnatomyNodeHealthState removedNode,
        out DomainFailure failure);
    bool TryInstallPart(
        CharacterActor actor,
        string nodeId,
        string partInstanceId,
        SurgicalPartKind partKind,
        float efficiency,
        float restoredCurrentHealth,
        bool preserveRestoredHealth,
        out DomainFailure failure);
    bool TryReplaceNodePart(
        CharacterActor actor,
        string nodeId,
        string expectedPartInstanceId,
        float expectedCurrentHealth,
        float expectedMaxHealth,
        string partInstanceId,
        SurgicalPartKind partKind,
        float efficiency,
        float restoredCurrentHealth,
        bool preserveRestoredHealth,
        out AnatomyNodeHealthState replacedNode,
        out DomainFailure failure);
    bool TryAddNodeBurden(
        CharacterActor actor,
        string nodeId,
        float rejection,
        float mutation,
        float infection,
        out DomainFailure failure);
    bool TryReduceNodeBurden(
        CharacterActor actor,
        string nodeId,
        float rejection,
        float mutation,
        float infection,
        out DomainFailure failure);
}

public interface IWildlifeAnatomyHealthRuntime
{
    AnatomyHealthSnapshot GetAnatomySnapshot(WildlifeActor actor);
    bool TryHealNode(
        WildlifeActor actor,
        string nodeId,
        float health,
        float infectionReduction);
    bool TryStopBleeding(
        WildlifeActor actor,
        string nodeId,
        out DomainFailure failure);
    bool TryRemoveNode(
        WildlifeActor actor,
        string nodeId,
        out AnatomyNodeHealthState removedNode,
        out DomainFailure failure);
    bool TryInstallPart(
        WildlifeActor actor,
        string nodeId,
        string partInstanceId,
        SurgicalPartKind partKind,
        float efficiency,
        out DomainFailure failure);
    bool TryAddNodeBurden(
        WildlifeActor actor,
        string nodeId,
        float rejection,
        float mutation,
        float infection,
        out DomainFailure failure);
    bool TryReduceNodeBurden(
        WildlifeActor actor,
        string nodeId,
        float rejection,
        float mutation,
        float infection,
        out DomainFailure failure);
    IReadOnlyList<WildlifeAnatomyState> Capture();
}
