#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;
using VContainer;
using VContainer.Internal;
using VContainer.Unity;

internal static class InputOwnerQueryCostVerifier
{
    internal static bool IsFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_INPUT_OWNER_QA") == "1";
    internal static readonly string[] MarkerNames = { "Audit.InputOwner.WildlifeTick", "Audit.InputOwner.EquipmentTick", "Audit.InputOwner.DefenseTick",
        "Audit.InputOwner.Source", "Audit.InputOwner.Projection", "Audit.InputOwner.Claims", "Audit.InputOwner.Profiles",
        "Audit.InputOwner.MassRevision", "Audit.InputOwner.EquipmentMaximum", "Audit.InputOwner.EmptyPublish", "Audit.InputOwner.LegacyId", "Audit.InputOwner.TypedId",
        "Audit.InputOwner.SurgicalTick", "Audit.InputOwner.LegacyFuel", "Audit.InputOwner.Fuel" };
    private static Action[] operations;
    private static int calls;
    private static long consumed;
    private static IFacilityBufferDestinationClaimAuthorityQuery claims;
    private static IFacilityBufferMassCapacityAuthorityQuery profiles;
    private static IReadOnlyList<WildlifeCareInputOwnerDescriptor> descriptors;
    private static string before;
    private static long emptyClaimRevisionDelta, emptyProfileRevisionDelta;

    internal static JObject Verify(IObjectResolver container)
    {
        container.Resolve<IGameSpeedController>().SetPaused(true);
        var ticks = container.Resolve<ContainerLocal<IReadOnlyList<ITickable>>>().Value;
        var wildlife = ticks.OfType<WildlifeCareInputOwnerLifecycleRuntime>().Single();
        var equipment = ticks.OfType<EquipmentModuleInputOwnerLifecycleRuntime>().Single();
        var defense = ticks.OfType<DefenseFacilityInputOwnerLifecycleRuntime>().Single();
        var surgical = ticks.OfType<SurgicalPartRuntime>().Single();
        var itemCatalog = container.Resolve<IItemDefinitionCatalog>();
        var source = container.Resolve<IWildlifeCareInputOwnerSource>();
        var mass = container.Resolve<IPhysicalItemMassQuery>();
        var catalog = container.Resolve<ICombatEquipmentCatalog>();
        claims = container.Resolve<IFacilityBufferDestinationClaimAuthorityQuery>();
        profiles = container.Resolve<IFacilityBufferMassCapacityAuthorityQuery>();
        var lifecycle = container.Resolve<IFacilityBufferDestinationLifecycleCommand>();
        const string emptyDomain = "qa.optimization-empty-owner";
        Check(!claims.CaptureAuthorityClaims().Any(value => value.OwnerDomain == emptyDomain)
            && !profiles.CaptureAuthorityProfiles().Any(value => value.OwnerDomain == emptyDomain), "QA empty owner already has data.");
        var buildings = container.Resolve<IBuildingWorldQuery>().Buildings;
        descriptors = source.Capture();
        operations = new Action[] {
            wildlife.Tick, equipment.Tick, defense.Tick,
            () => { descriptors = source.Capture(); consumed ^= descriptors.Count; },
            () => { var projection = WildlifeCareInputOwnerAuthority.BuildProjection(descriptors); consumed ^= projection.Claims.Count + projection.Profiles.Count; },
            () => consumed ^= claims.CaptureAuthorityClaims().Count,
            () => consumed ^= profiles.CaptureAuthorityProfiles().Count,
            () => consumed ^= mass.AuthorityRevision,
            () => consumed ^= catalog.All.Where(value => value != null && value.Weight > 0f)
                .Select(value => PhysicalMassGrams.FromCanonicalKilograms(value.Weight).Value).DefaultIfEmpty(0L).Max(),
            () => {
                long claimBefore = (claims as FacilityBufferDestinationClaimRegistry)?.Revision ?? -1;
                long profileBefore = (profiles as FacilityBufferMassAdmissionService)?.Revision ?? -1;
                Check(lifecycle.TryReplaceOwnedAuthorities(emptyDomain, Array.Empty<FacilityBufferDestinationClaim>(),
                    Array.Empty<FacilityBufferCapacityProfile>(), out string failure), failure);
                emptyClaimRevisionDelta = claimBefore < 0 ? -1 : ((FacilityBufferDestinationClaimRegistry)claims).Revision - claimBefore;
                emptyProfileRevisionDelta = profileBefore < 0 ? -1 : ((FacilityBufferMassAdmissionService)profiles).Revision - profileBefore;
            },
            () => consumed ^= CountValidBuildings(buildings, legacy: true),
            () => consumed ^= CountValidBuildings(buildings, legacy: false),
            surgical.Tick,
            () => consumed ^= SelectFuelLegacy(itemCatalog.All, mass)?.ItemId.Length ?? 0,
            () => consumed ^= SurgicalPartStorageInputOwnerAuthority.SelectFuel(itemCatalog.All, mass)?.ItemId.Length ?? 0
        };
        for (int warm = 0; warm < 3; warm++) foreach (var operation in operations) operation();
        before = Snapshot();
        foreach (var operation in operations) operation();
        Check(before == Snapshot(), "Measured owner reconciliation changed authority values.");
        Check(!lifecycle.TryReplaceOwnedAuthorities(null, Array.Empty<FacilityBufferDestinationClaim>(),
            Array.Empty<FacilityBufferCapacityProfile>(), out string invalidDomainFailure), "Invalid empty owner domain was accepted.");
        Check(before == Snapshot(), "Invalid empty owner update changed authority values.");
        int fuelComparisons = VerifyFuelSelection(itemCatalog.All, mass);
        int idComparisons = VerifyTypedIds();
        Check(CountValidBuildings(buildings, true) == CountValidBuildings(buildings, false), "Actual building validity changed.");
        return new JObject { ["status"] = "PASS_INPUT_OWNER_COST_CAPTURE", ["actualBuildings"] = container.Resolve<IBuildingWorldQuery>().Buildings.Count,
            ["fuelSelectionComparisons"] = fuelComparisons,
            ["selectedFuel"] = SurgicalPartStorageInputOwnerAuthority.SelectFuel(itemCatalog.All, mass)?.ItemId,
            ["organStorageFacilities"] = buildings.Count(value => value != null && !value.isDestroy
                && value.BuildingData?.GetAbility<BuildingOrganStorageAbility>() != null),
            ["typedIdComparisons"] = idComparisons, ["actualValidBuildings"] = CountValidBuildings(buildings, false),
            ["capturedAnimalSnapshots"] = container.Resolve<IWildlifeCaptureRuntime>().CapturedAnimals.Count, ["careDescriptors"] = descriptors.Count, ["claims"] = claims.CaptureAuthorityClaims().Count,
            ["profiles"] = profiles.CaptureAuthorityProfiles().Count,
            ["claimRevision"] = (claims as FacilityBufferDestinationClaimRegistry)?.Revision ?? -1,
            ["profileRevision"] = (profiles as FacilityBufferMassAdmissionService)?.Revision ?? -1,
            ["emptyClaimRevisionDelta"] = emptyClaimRevisionDelta, ["emptyProfileRevisionDelta"] = emptyProfileRevisionDelta,
            ["invalidDomainFailure"] = invalidDomainFailure,
            ["authorityValuesStable"] = true, ["authorityValues"] = JToken.Parse(before),
            ["scope"] = "Actual injected paused owner Ticks and public source/projection/authority/mass/catalog reads; empty QA owner replacement and invalid-domain rejection. Warm authority values must remain stable. No physical drain, native inference or whole-world save/restore claim." };
    }
    internal static Action CreateRawProbe()
    {
        calls = 0; var markers = MarkerNames.Select(name => new ProfilerMarker(name)).ToArray();
        return () => { calls++; for (int index = 0; index < operations.Length; index++) using (markers[index].Auto()) operations[index](); };
    }
    internal static JObject Counters()
    {
        Check(before == Snapshot(), "Owner authority values changed during raw capture.");
        return new JObject { ["calls"] = calls, ["callsPerMarker"] = 1, ["authorityValuesStable"] = true };
    }
    private static ItemDefinitionSO SelectFuelLegacy(IReadOnlyList<ItemDefinitionSO> definitions, IPhysicalItemMassQuery mass) =>
        definitions.Where(value => value != null && value.StockCategory == StockCategory.Fuel)
            .Select(value => new { Definition = value, Grams = mass.GetDefinitionUnitMass(value.StableId).Value })
            .Where(value => value.Grams > 0L).OrderByDescending(value => value.Grams)
            .ThenBy(value => value.Definition.ItemId, StringComparer.Ordinal).Select(value => value.Definition).FirstOrDefault();

    private static int VerifyFuelSelection(IReadOnlyList<ItemDefinitionSO> actual, IPhysicalItemMassQuery actualMass)
    {
        Check(SelectFuelLegacy(actual, actualMass) == SurgicalPartStorageInputOwnerAuthority.SelectFuel(actual, actualMass),
            "Actual catalog fuel selection changed.");
        var created = new List<ResourceItemDefinitionSO>();
        ResourceItemDefinitionSO Definition(string id, StockCategory category)
        {
            var value = ScriptableObject.CreateInstance<ResourceItemDefinitionSO>();
            created.Add(value);
            value.Configure(id, id, string.Empty, category, ResourceItemKind.Raw, ResourceIngredientTag.None, 1, 1f, 10, string.Empty);
            return value;
        }
        try
        {
            var a = Definition("qa:a", StockCategory.Fuel);
            var z = Definition("qa:z", StockCategory.Fuel);
            var light = Definition("qa:light", StockCategory.Fuel);
            var general = Definition("qa:general", StockCategory.General);
            var mass = new FuelMass();
            ItemDefinitionSO[][] cases = { Array.Empty<ItemDefinitionSO>(), new ItemDefinitionSO[] { null, general },
                new ItemDefinitionSO[] { a },
                new ItemDefinitionSO[] { z, light, a, general, null },
                new ItemDefinitionSO[] { a, z, light }, new ItemDefinitionSO[] { z, a, z } };
            foreach (var input in cases)
                Check(SelectFuelLegacy(input, mass) == SurgicalPartStorageInputOwnerAuthority.SelectFuel(input, mass),
                    "Fuel selection differs for empty, positive mass or ordinal ties.");
            Check(SurgicalPartStorageInputOwnerAuthority.SelectFuel(cases[3], mass) == a, "Fuel tie must select the ordinal first ID.");
            return cases.Length + 1;
        }
        finally { foreach (var value in created) UnityEngine.Object.DestroyImmediate(value); }
    }
    private sealed class FuelMass : IPhysicalItemMassQuery
    {
        public long AuthorityRevision => 1;
        public PhysicalMassGrams GetDefinitionUnitMass(ItemDefinitionId itemId) => new(itemId.Value switch {
            "qa:a" or "qa:z" => 100L, "qa:light" => 50L, _ => throw new InvalidOperationException("Non-fuel mass was queried.") });
        public PhysicalMassGrams GetPreparedStackUnitMass(PhysicalItemMassSubject subject) => throw new NotSupportedException();
        public PhysicalMassGrams GetStackUnitMass(ItemDefinitionId itemId, PhysicalItemMassSubject subject) => throw new NotSupportedException();
        public PhysicalMassGrams GetStackTotalMass(PhysicalItemLotSnapshot lot) => throw new NotSupportedException();
        public PhysicalMassGrams GetQuantityMass(ItemDefinitionId itemId, PhysicalItemMassSubject subject, int quantity) => throw new NotSupportedException();
    }
    private static int CountValidBuildings(IReadOnlyList<BuildableObject> buildings, bool legacy)
    {
        int valid = 0;
        for (int index = 0; index < buildings.Count; index++)
        {
            BuildableObject facility = buildings[index];
            if (facility == null || facility.isDestroy) continue;
            bool matches = legacy ? PersistentEntityId.IsKind(facility.PersistentInstanceId.Value, "building") : facility.PersistentInstanceId.IsValid;
            if (matches) valid++;
        }
        return valid;
    }
    private static int VerifyTypedIds()
    {
        var checks = new (string Kind, Func<string, bool> Validate)[] {
            ("item-instance", value => new ItemInstanceId(value).IsValid),
            ("stack", value => new ItemStackId(value).IsValid),
            ("character", value => new CharacterId(value).IsValid),
            ("building", value => new BuildingInstanceId(value).IsValid),
            ("wildlife-habitat", value => new WildlifeHabitatPatchId(value).IsValid) };
        string[] values = { null, "", " ", "owner", "item-instance:x", "stack:x", "character:x", "building:x", "wildlife-habitat:x",
            "building:", "building: ", "building::x", "Building:x", " building:x ", "character:\tx" };
        int comparisons = 0;
        foreach (var check in checks) foreach (string value in values)
        {
            string normalized = PersistentEntityId.Normalize(value);
            bool expected = check.Kind == "character" && normalized == CharacterId.Owner.Value || PersistentEntityId.IsKind(normalized, check.Kind);
            Check(check.Validate(value) == expected, "Typed ID validity differs from the existing generic contract."); comparisons++;
        }
        return comparisons;
    }
    private static string Snapshot() => new JObject { ["claims"] = JArray.FromObject(claims.CaptureAuthorityClaims()),
        ["profiles"] = JArray.FromObject(profiles.CaptureAuthorityProfiles()) }.ToString(Formatting.None);
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
#endif
