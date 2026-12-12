using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using UnityEngine;
using Unity.Profiling;
using VContainer.Unity;

public sealed class CharacterConsumablesInputOwnerProjection
{
    internal CharacterConsumablesInputOwnerProjection(
        IReadOnlyList<FacilityBufferDestinationClaim> claims,
        IReadOnlyList<FacilityBufferCapacityProfile> profiles)
    {
        Claims = claims ?? throw new ArgumentNullException(nameof(claims));
        Profiles = profiles ?? throw new ArgumentNullException(nameof(profiles));
    }

    public IReadOnlyList<FacilityBufferDestinationClaim> Claims { get; }
    public IReadOnlyList<FacilityBufferCapacityProfile> Profiles { get; }
}

public static class CharacterConsumablesInputOwnerAuthority
{
    public const string OwnerDomain =
        CharacterConsumablesInputDestinationIdentity.OwnerDomain;
    public const long CapacitySchemaRevision = 1L;
    public const string CapabilityRemovedReleaseReasonCode =
        CharacterConsumablesInputDestinationIdentity
            .CapabilityRemovedReleaseReasonCode;
    public const string FacilityLostReleaseReasonCode =
        CharacterConsumablesInputDestinationIdentity
            .FacilityLostReleaseReasonCode;
    public static string BuildOwnerOperationId(
        CharacterConsumablesInputOwnerDescriptor descriptor)
    {
        if (descriptor == null)
            throw new ArgumentNullException(nameof(descriptor));
        return descriptor.OwnerOperationId;
    }

    public static CharacterConsumablesInputOwnerProjection BuildProjection(
        IEnumerable<CharacterConsumablesInputOwnerDescriptor> source,
        IPhysicalItemMassQuery massQuery)
    {
        if (massQuery == null)
            throw new ArgumentNullException(nameof(massQuery));
        return BuildOrderedProjection(OrderDescriptors(source), massQuery);
    }

    internal static CharacterConsumablesInputOwnerDescriptor[] OrderDescriptors(
        IEnumerable<CharacterConsumablesInputOwnerDescriptor> source)
    {
        CharacterConsumablesInputOwnerDescriptor[] descriptors =
            OrderByDestination(source);
        for (int index = 0; index < descriptors.Length; index++)
        {
            if (descriptors[index] == null
                || index > 0 && string.Equals(
                    descriptors[index - 1].DestinationId,
                    descriptors[index].DestinationId,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Character-consumables input descriptors must be non-null and unique.");
            }
        }
        return descriptors;
    }

    private static CharacterConsumablesInputOwnerDescriptor[] OrderByDestination(
        IEnumerable<CharacterConsumablesInputOwnerDescriptor> source)
    {
        // Materialize a snapshot before inspecting caller-owned input. The live source
        // normally emits ordinal destinations; avoid sorting shared-prefix IDs twice.
        CharacterConsumablesInputOwnerDescriptor[] snapshot = (source
                ?? Array.Empty<CharacterConsumablesInputOwnerDescriptor>()).ToArray();
        for (int index = 1; index < snapshot.Length; index++)
        {
            if (string.CompareOrdinal(snapshot[index - 1]?.DestinationId,
                    snapshot[index]?.DestinationId) > 0)
            {
                return snapshot.OrderBy(value => value?.DestinationId,
                    StringComparer.Ordinal).ToArray();
            }
        }
        return snapshot;
    }

    internal static CharacterConsumablesInputOwnerProjection BuildOrderedProjection(
        CharacterConsumablesInputOwnerDescriptor[] descriptors,
        IPhysicalItemMassQuery massQuery)
    {
        List<FacilityBufferDestinationClaim> claims = new(descriptors.Length);
        List<FacilityBufferCapacityProfile> profiles = new(descriptors.Length);
        foreach (CharacterConsumablesInputOwnerDescriptor descriptor in descriptors)
        {
            long exactUnitGrams = massQuery.GetDefinitionUnitMass(
                (ItemDefinitionId)descriptor.ItemDefinitionId).Value;
            if (exactUnitGrams <= 0L)
            {
                throw new InvalidOperationException(
                    "Character-consumables input item mass must be positive: "
                    + descriptor.ItemDefinitionId);
            }
            string operationId = BuildOwnerOperationId(descriptor);
            claims.Add(new FacilityBufferDestinationClaim(
                descriptor.DestinationId,
                descriptor.Position,
                OwnerDomain,
                operationId,
                descriptor.FacilityPersistentId,
                FacilityBufferDestinationAnchorKind.LiveFacility,
                FacilityBufferDestinationAdmissionPolicy.ExactGramRequired));
            profiles.Add(new FacilityBufferCapacityProfile(
                descriptor.DestinationId,
                descriptor.Position,
                OwnerDomain,
                operationId,
                descriptor.FacilityPersistentId,
                new PhysicalMassGrams(exactUnitGrams),
                CapacitySchemaRevision));
        }
        return new CharacterConsumablesInputOwnerProjection(claims, profiles);
    }

    internal static bool ProjectionMatches(
        CharacterConsumablesInputOwnerDescriptor[] descriptors,
        IPhysicalItemMassQuery massQuery,
        IReadOnlyList<FacilityBufferDestinationClaim> claims,
        IReadOnlyList<FacilityBufferCapacityProfile> profiles)
    {
        if (descriptors.Length != claims.Count)
            return false;
        for (int index = 0; index < descriptors.Length; index++)
        {
            CharacterConsumablesInputOwnerDescriptor descriptor = descriptors[index];
            FacilityBufferDestinationClaim claim = claims[index];
            FacilityBufferCapacityProfile profile = profiles[index];
            long exactUnitGrams = massQuery.GetDefinitionUnitMass(
                (ItemDefinitionId)descriptor.ItemDefinitionId).Value;
            if (exactUnitGrams <= 0L)
                return false; // BuildOrderedProjection reports the original failure.
            string operationId = BuildOwnerOperationId(descriptor);
            if (claim.DropPosition != descriptor.Position
                || profile.DropPosition != descriptor.Position
                || claim.AnchorKind != FacilityBufferDestinationAnchorKind.LiveFacility
                || claim.AdmissionPolicy != FacilityBufferDestinationAdmissionPolicy.ExactGramRequired
                || profile.MaxMassGrams != exactUnitGrams
                || profile.CapacityRevision != CapacitySchemaRevision
                || !string.Equals(claim.DestinationId, descriptor.DestinationId, StringComparison.Ordinal)
                || !string.Equals(claim.OwnerOperationId, operationId, StringComparison.Ordinal)
                || !string.Equals(profile.OwnerOperationId, operationId, StringComparison.Ordinal)
                || !string.Equals(claim.OwnerFacilityId, descriptor.FacilityPersistentId, StringComparison.Ordinal)
                || !string.Equals(profile.OwnerFacilityId, descriptor.FacilityPersistentId, StringComparison.Ordinal))
            {
                return false;
            }
        }
        return true;
    }

    public static bool ClaimsMatch(
        FacilityBufferDestinationClaim left,
        FacilityBufferDestinationClaim right) =>
        left != null
        && right != null
        && left.DropPosition == right.DropPosition
        && left.AnchorKind == right.AnchorKind
        && left.AdmissionPolicy == right.AdmissionPolicy
        && string.Equals(left.DestinationId, right.DestinationId,
            StringComparison.Ordinal)
        && string.Equals(left.OwnerDomain, right.OwnerDomain,
            StringComparison.Ordinal)
        && string.Equals(left.OwnerOperationId, right.OwnerOperationId,
            StringComparison.Ordinal)
        && string.Equals(left.OwnerFacilityId, right.OwnerFacilityId,
            StringComparison.Ordinal);

    public static bool ProfilesMatch(
        FacilityBufferCapacityProfile left,
        FacilityBufferCapacityProfile right) =>
        left != null
        && right != null
        && left.DropPosition == right.DropPosition
        && left.MaxMassGrams == right.MaxMassGrams
        && left.CapacityRevision == right.CapacityRevision
        && string.Equals(left.DestinationId, right.DestinationId,
            StringComparison.Ordinal)
        && string.Equals(left.OwnerDomain, right.OwnerDomain,
            StringComparison.Ordinal)
        && string.Equals(left.OwnerOperationId, right.OwnerOperationId,
            StringComparison.Ordinal)
        && string.Equals(left.OwnerFacilityId, right.OwnerFacilityId,
            StringComparison.Ordinal);

}

public sealed class CharacterConsumablesInputOwnerDescriptorSource :
    ICharacterConsumablesInputOwnerDescriptorSource
{
    private readonly IItemDefinitionCatalog catalog;
    private readonly ICharacterAiWorldRegistry world;
    private readonly IRestoreWorldCandidateQuery restoreWorldCandidates;
    private IReadOnlyList<CharacterConsumablesInputOwnerDescriptor> previousDescriptors =
        Array.Empty<CharacterConsumablesInputOwnerDescriptor>();

    public CharacterConsumablesInputOwnerDescriptorSource(
        IItemDefinitionCatalog catalog,
        ICharacterAiWorldRegistry world,
        IRestoreWorldCandidateQuery restoreWorldCandidates)
    {
        this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        this.world = world ?? throw new ArgumentNullException(nameof(world));
        this.restoreWorldCandidates = restoreWorldCandidates
            ?? throw new ArgumentNullException(nameof(restoreWorldCandidates));
    }

    public IReadOnlyList<CharacterConsumablesInputOwnerDescriptor>
        BuildLiveInputOwnerDescriptors() => BuildForBuildings(world.Buildings);

    public IReadOnlyList<CharacterConsumablesInputOwnerDescriptor>
        BuildRestoreInputOwnerDescriptors()
    {
        if (!restoreWorldCandidates.TryGetBuildings(
                out IReadOnlyList<BuildableObject> buildings)
            || buildings == null)
        {
            throw new InvalidOperationException(
                "Character-consumables input owner restore requires the detached facility world.");
        }
        return BuildForBuildings(buildings);
    }

    internal IReadOnlyList<CharacterConsumablesInputOwnerDescriptor>
        BuildForBuildings(IEnumerable<BuildableObject> buildings)
    {
        ItemDefinitionSO[] mealItems = catalog.All
            .Where(value => value != null
                && value.TryGetFeature(out FoodItemFeature _))
            .OrderBy(value => value.ItemId, StringComparer.Ordinal)
            .ToArray();
        ItemDefinitionSO[] recreationalItems = catalog.All
            .Where(value => value != null
                && value.TryGetFeature(out SubstanceItemFeature feature)
                && feature.useClass == SubstanceUseClass.Recreational)
            .OrderBy(value => value.ItemId, StringComparer.Ordinal)
            .ToArray();
        ItemDefinitionSO[] medicalItems = catalog.All
            .Where(value => value != null
                && (value.StockCategory is StockCategory.Medicine
                    or StockCategory.Biological
                    || value.TryGetFeature(out MedicineItemFeature medicine)
                    && medicine.detoxReduction > 0f
                    && !float.IsNaN(medicine.detoxReduction)
                    && !float.IsInfinity(medicine.detoxReduction)))
            .GroupBy(value => value.ItemId, StringComparer.Ordinal)
            .Select(group => group.First())
            .OrderBy(value => value.ItemId, StringComparer.Ordinal)
            .ToArray();
        List<CharacterConsumablesInputOwnerDescriptor> result = new();
        foreach (BuildableObject facility in (buildings
                     ?? Array.Empty<BuildableObject>())
                 .Where(value => value != null && !value.isDestroy)
                 .OrderBy(
                     value => value.RequirePersistentInstanceId().Value,
                     StringComparer.Ordinal))
        {
            BuildingInstanceId facilityId =
                facility.RequirePersistentInstanceId();
            if (facility.SupportsFacilityRole(FacilityRole.Meal))
            {
                AddDescriptors(
                    result,
                    CharacterConsumablesInputKind.Meal,
                    facilityId,
                    facility.centerPos,
                    mealItems);
            }
            if (facility.BuildingData?
                    .GetAbility<BuildingRecreationalSubstanceServiceAbility>()?
                    .IsValid == true)
            {
                AddDescriptors(
                    result,
                    CharacterConsumablesInputKind.RecreationalSubstance,
                    facilityId,
                    facility.centerPos,
                    recreationalItems);
            }
            if (facility.BuildingData?
                    .GetAbility<BuildingMedicalAbility>() != null)
            {
                AddDescriptors(
                    result,
                    CharacterConsumablesInputKind.MedicalTreatment,
                    facilityId,
                    facility.centerPos,
                    medicalItems);
            }
        }
        previousDescriptors = result;
        return result
            .OrderBy(value => value.DestinationId, StringComparer.Ordinal)
            .ToArray();
    }

    private void AddDescriptors(
        ICollection<CharacterConsumablesInputOwnerDescriptor> destination,
        CharacterConsumablesInputKind kind,
        BuildingInstanceId facilityId,
        Vector2Int position,
        IEnumerable<ItemDefinitionSO> items)
    {
        foreach (ItemDefinitionSO item in items)
        {
            int index = destination.Count;
            CharacterConsumablesInputOwnerDescriptor previous =
                index < previousDescriptors.Count ? previousDescriptors[index] : null;
            if (previous != null && previous.Kind == kind && previous.Position == position
                && string.Equals(previous.FacilityPersistentId, facilityId.Value, StringComparison.Ordinal)
                && string.Equals(previous.ItemDefinitionId, item.ItemId, StringComparison.Ordinal))
            {
                destination.Add(previous);
            }
            else
            {
                destination.Add(new CharacterConsumablesInputOwnerDescriptor(
                    kind, facilityId.Value, position, item.ItemId));
            }
        }
    }
}

public sealed class CharacterConsumablesInputOwnerRuntime :
    ICharacterConsumablesInputOwnerRuntime
{
    private static readonly ProfilerMarker OrderMarker = new("Consumables.InputOwners.OrderDescriptors");
    private static readonly ProfilerMarker CaptureMarker = new("Consumables.InputOwners.CaptureCurrent");
    private static readonly ProfilerMarker MatchMarker = new("Consumables.InputOwners.MatchProjection");
    private readonly IPhysicalItemMassQuery massQuery;
    private readonly IFacilityBufferDestinationClaimAuthorityQuery claims;
    private readonly IFacilityBufferMassCapacityAuthorityQuery capacities;
    private readonly IFacilityBufferDestinationLifecycleCommand lifecycle;
    private readonly IFacilityBufferDestinationReleaseService releases;

    public CharacterConsumablesInputOwnerRuntime(
        IPhysicalItemMassQuery massQuery,
        IFacilityBufferDestinationClaimAuthorityQuery claims,
        IFacilityBufferMassCapacityAuthorityQuery capacities,
        IFacilityBufferDestinationLifecycleCommand lifecycle,
        IFacilityBufferDestinationReleaseService releases)
    {
        this.massQuery = massQuery
            ?? throw new ArgumentNullException(nameof(massQuery));
        this.claims = claims ?? throw new ArgumentNullException(nameof(claims));
        this.capacities = capacities
            ?? throw new ArgumentNullException(nameof(capacities));
        this.lifecycle = lifecycle
            ?? throw new ArgumentNullException(nameof(lifecycle));
        this.releases = releases
            ?? throw new ArgumentNullException(nameof(releases));
    }

    public bool TryReconcileLive(
        IReadOnlyList<CharacterConsumablesInputOwnerDescriptor> descriptors,
        string reasonCode,
        out string failureReason)
    {
        failureReason = string.Empty;
        if (string.IsNullOrWhiteSpace(reasonCode)
            || !string.Equals(
                reasonCode,
                reasonCode.Trim(),
                StringComparison.Ordinal))
        {
            failureReason =
                "character-consumables-input-owner-release-reason-invalid";
            return false;
        }

        CharacterConsumablesInputOwnerDescriptor[] ordered;
        try
        {
            using var sample = OrderMarker.Auto();
            ordered = CharacterConsumablesInputOwnerAuthority.OrderDescriptors(descriptors);
        }
        catch (Exception exception) when (IsProjectionException(exception))
        {
            failureReason =
                "character-consumables-input-owner-projection-failed:"
                + exception.GetType().Name + ":" + exception.Message;
            return false;
        }

        IReadOnlyList<FacilityBufferDestinationClaim> currentClaims;
        IReadOnlyList<FacilityBufferCapacityProfile> currentProfiles;
        using (CaptureMarker.Auto())
        {
            if (!TryCaptureOwnedPairs(out currentClaims, out currentProfiles,
                    out failureReason))
            {
                return false;
            }
        }
        CharacterConsumablesInputOwnerProjection desired;
        try
        {
            using (MatchMarker.Auto())
            {
                if (CharacterConsumablesInputOwnerAuthority.ProjectionMatches(
                        ordered, massQuery, currentClaims, currentProfiles))
                {
                    return true;
                }
            }
            desired = CharacterConsumablesInputOwnerAuthority.BuildOrderedProjection(
                ordered, massQuery);
        }
        catch (Exception exception) when (IsProjectionException(exception))
        {
            failureReason =
                "character-consumables-input-owner-projection-failed:"
                + exception.GetType().Name + ":" + exception.Message;
            return false;
        }

        List<FacilityBufferDestinationClaim> retired = new();
        int desiredIndex = 0;
        for (int index = 0; index < currentClaims.Count; index++)
        {
            FacilityBufferDestinationClaim currentClaim = currentClaims[index];
            while (desiredIndex < desired.Claims.Count
                && string.CompareOrdinal(desired.Claims[desiredIndex].DestinationId,
                    currentClaim.DestinationId) < 0)
                desiredIndex++;
            if (desiredIndex >= desired.Claims.Count
                || !CharacterConsumablesInputOwnerAuthority.ClaimsMatch(
                    currentClaim,
                    desired.Claims[desiredIndex])
                || !CharacterConsumablesInputOwnerAuthority.ProfilesMatch(
                    currentProfiles[index],
                    desired.Profiles[desiredIndex]))
            {
                retired.Add(currentClaim);
            }
        }
        foreach (FacilityBufferDestinationClaim claim in retired)
        {
            if (!releases.TryReleaseAtOwnerPosition(
                    claim.DestinationId,
                    claim.DropPosition,
                    reasonCode,
                    out _,
                    out string releaseFailure))
            {
                failureReason =
                    "character-consumables-input-owner-terminal-release-failed:"
                    + claim.DestinationId + ":" + releaseFailure;
                return false;
            }
        }

        return TryPublish(desired, out failureReason);
    }

    public bool TryReplaceForRestore(
        IReadOnlyList<CharacterConsumablesInputOwnerDescriptor> descriptors,
        out string failureReason)
    {
        try
        {
            return TryPublish(
                CharacterConsumablesInputOwnerAuthority.BuildProjection(
                    descriptors,
                    massQuery),
                out failureReason);
        }
        catch (Exception exception) when (IsProjectionException(exception))
        {
            failureReason =
                "character-consumables-input-owner-restore-projection-failed:"
                + exception.GetType().Name + ":" + exception.Message;
            return false;
        }
    }

    private bool TryCaptureOwnedPairs(
        out IReadOnlyList<FacilityBufferDestinationClaim> ownedClaims,
        out IReadOnlyList<FacilityBufferCapacityProfile> ownedProfiles,
        out string failureReason)
    {
        ownedClaims = claims.CaptureAuthorityClaims(
            CharacterConsumablesInputOwnerAuthority.OwnerDomain);
        ownedProfiles = capacities.CaptureAuthorityProfiles(
            CharacterConsumablesInputOwnerAuthority.OwnerDomain);
        if (ownedClaims.Count != ownedProfiles.Count)
        {
            failureReason =
                "character-consumables-input-owner-pair-set-torn";
            return false;
        }
        for (int index = 0; index < ownedClaims.Count; index++)
        {
            if (!string.Equals(ownedClaims[index].DestinationId,
                    ownedProfiles[index].DestinationId, StringComparison.Ordinal))
            {
                failureReason = "character-consumables-input-owner-pair-set-torn";
                return false;
            }
        }
        failureReason = string.Empty;
        return true;
    }

    private bool TryPublish(
        CharacterConsumablesInputOwnerProjection projection,
        out string failureReason)
    {
        bool published = lifecycle.TryReplaceOwnedAuthorities(
            CharacterConsumablesInputOwnerAuthority.OwnerDomain,
            projection.Claims,
            projection.Profiles,
            out failureReason);
        if (!published)
        {
            failureReason =
                "character-consumables-input-owner-publish-failed:"
                + failureReason;
        }
        return published;
    }

    private static bool IsProjectionException(Exception exception) =>
        exception is ArgumentException
            or InvalidOperationException
            or OverflowException;
}

public sealed class CharacterConsumablesInputOwnerLifecycleRuntime :
    IStartable,
    ITickable
{
    private const float ReconcileIntervalSeconds = 1f;
    private static readonly ProfilerMarker ReconcileMarker = new("Consumables.InputOwners.Reconcile");
    private static readonly ProfilerMarker TreatmentMarker = new("Consumables.InputOwners.TreatmentMaintenance");
    private static readonly ProfilerMarker DescriptorMarker = new("Consumables.InputOwners.BuildDescriptors");
    private static readonly ProfilerMarker OwnerMarker = new("Consumables.InputOwners.ReconcileOwners");
    private readonly ICharacterConsumablesInputOwnerDescriptorSource source;
    private readonly ICharacterConsumablesInputOwnerRuntime owners;
    private readonly IGameClock clock;
    private readonly ISurvivalTreatmentTerminalMaintenance
        treatmentMaintenance;
    private float nextReconcileAt;

    public CharacterConsumablesInputOwnerLifecycleRuntime(
        ICharacterConsumablesInputOwnerDescriptorSource source,
        ICharacterConsumablesInputOwnerRuntime owners,
        IGameClock clock,
        ISurvivalTreatmentTerminalMaintenance treatmentMaintenance = null)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.owners = owners ?? throw new ArgumentNullException(nameof(owners));
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        this.treatmentMaintenance = treatmentMaintenance;
    }

    public void Start()
    {
        ReconcileOrThrow();
        nextReconcileAt = clock.Time + ReconcileIntervalSeconds;
    }

    public void Tick()
    {
        if (clock.Time < nextReconcileAt
            && nextReconcileAt - clock.Time <= ReconcileIntervalSeconds * 2f)
        {
            return;
        }
        ReconcileOrThrow();
        nextReconcileAt = clock.Time + ReconcileIntervalSeconds;
    }

    public void ReconcileOrThrow()
    {
        // Terminal acknowledgement is retried on this existing bounded cadence.
        // A transient failure retains the plan/receipt and must not turn into an
        // exception every frame or block the input owner's physical release.
        using var sample = ReconcileMarker.Auto();
        using (TreatmentMarker.Auto())
            treatmentMaintenance?.TryReconcileLostTreatmentOwners(out _);
        IReadOnlyList<CharacterConsumablesInputOwnerDescriptor> descriptors;
        using (DescriptorMarker.Auto())
            descriptors = source.BuildLiveInputOwnerDescriptors();
        using (OwnerMarker.Auto())
        {
            if (!owners.TryReconcileLive(
                    descriptors,
                    CharacterConsumablesInputOwnerAuthority
                        .CapabilityRemovedReleaseReasonCode,
                    out string failureReason))
            {
                throw new InvalidOperationException(
                    "Character-consumables input owner reconcile failed: "
                    + failureReason);
            }
        }
    }
}
