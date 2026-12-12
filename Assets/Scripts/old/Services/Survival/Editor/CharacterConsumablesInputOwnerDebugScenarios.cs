using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Foundation;
using UnityEditor;
using UnityEngine;

public static class CharacterConsumablesInputOwnerDebugScenarios
{
    private const string MealItemId = "food:qa-meal";
    private const string RecreationalItemId = "drink:qa-recreation";
    private const string FacilityId = "building:qa:consumables";

    [MenuItem("Tools/Dungeon Story/QA/Character Consumables Input Owner")]
    public static void RunFromMenu()
    {
        RunAll();
        Debug.Log("CHARACTER_CONSUMABLES_INPUT_OWNER_PASS");
    }

    public static void RunAll()
    {
        VerifyCanonicalExactPositiveGramProjection();
        VerifyFailedCarriedReleaseRetainsPairedAuthority();
        VerifyCapabilityRemovalReleasesBeforePairedRevoke();
        VerifyCurrentFormatRestoreReplacementIsDeterministic();
        VerifyUnchangedOwnersAndLiveMetadataChanges();
        VerifyInvalidProjectionRetainsOwners();
        VerifyDescriptorSourceReadsCurrentInputs();
        VerifyTypedPhysicalConsumePathRemainsAuthoritative();
    }

    public static object VerifyOrderingForBatch(
        ICharacterConsumablesInputOwnerDescriptorSource source)
    {
        CharacterConsumablesInputOwnerDescriptor[] live =
            source.BuildLiveInputOwnerDescriptors().ToArray();
        Require(live.Length > 0, "Input owner ordering needs actual live descriptors.");
        foreach (var input in new[] { live, live.Reverse().ToArray() })
        {
            var expected = OrderBefore(input);
            var actual = CharacterConsumablesInputOwnerAuthority.OrderDescriptors(input);
            Require(expected.SequenceEqual(actual), "Input owner order or descriptor values changed.");
            Require(!ReferenceEquals(input, actual), "Input owner ordering returned the caller's array.");
        }
        Require(CharacterConsumablesInputOwnerAuthority.OrderDescriptors(null).Length == 0,
            "Null descriptor source must remain empty.");
        foreach (var invalid in new[] { new[] { live[0], null }, new[] { live[0], live[0] } })
        {
            bool rejected = false;
            try { CharacterConsumablesInputOwnerAuthority.OrderDescriptors(invalid); }
            catch (InvalidOperationException) { rejected = true; }
            Require(rejected, "Null or duplicate descriptor input was accepted.");
        }

        VerifyCanonicalExactPositiveGramProjection();
        VerifyUnchangedOwnersAndLiveMetadataChanges();
        VerifyInvalidProjectionRetainsOwners();
        VerifyCurrentFormatRestoreReplacementIsDeterministic();
        VerifyDescriptorSourceReadsCurrentInputs();

        long consumed = 0;
        for (int warmup = 0; warmup < 4; warmup++)
        {
            Consume(OrderBefore(live));
            Consume(CharacterConsumablesInputOwnerAuthority.OrderDescriptors(live));
        }
        var pairs = new List<object>();
        for (int pair = 0; pair < 8; pair++)
        {
            double before, after;
            if ((pair & 1) == 0) { before = Measure(false); after = Measure(true); }
            else { after = Measure(true); before = Measure(false); }
            pairs.Add(new { beforeMs = before, afterMs = after });
        }
        return new { passed = true, descriptorCount = live.Length,
            orderedAndReversed = true, freshArray = true, nullAndDuplicateRejected = true,
            liveMetadataAndRestoreChecks = 5, warmupPairs = 4, pairs, consumed,
            scope = "Same live sorted descriptors; ordering and validation only. Not full reconciliation or FPS." };

        double Measure(bool optimized)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var values = optimized
                ? CharacterConsumablesInputOwnerAuthority.OrderDescriptors(live)
                : OrderBefore(live);
            watch.Stop();
            Consume(values);
            return watch.Elapsed.TotalMilliseconds;
        }
        void Consume(CharacterConsumablesInputOwnerDescriptor[] values)
        {
            foreach (var value in values) consumed += value.DestinationId.Length;
        }
    }

    private static CharacterConsumablesInputOwnerDescriptor[] OrderBefore(
        IEnumerable<CharacterConsumablesInputOwnerDescriptor> source)
    {
        var descriptors = (source ?? Array.Empty<CharacterConsumablesInputOwnerDescriptor>())
            .OrderBy(value => value?.DestinationId, StringComparer.Ordinal).ToArray();
        for (int index = 0; index < descriptors.Length; index++)
        {
            if (descriptors[index] == null || index > 0 && string.Equals(
                    descriptors[index - 1].DestinationId, descriptors[index].DestinationId,
                    StringComparison.Ordinal))
                throw new InvalidOperationException("Character-consumables input descriptors must be non-null and unique.");
        }
        return descriptors;
    }

    private static void VerifyDescriptorSourceReadsCurrentInputs()
    {
        var authored = new ResourceItemDefinitionCatalog(
            new ResourceGameContentCatalog(new UnityGameContentRootLoader()));
        var catalog = new MutableDescriptorCatalog(authored.All
            .Where(value => value != null && value.TryGetFeature(out FoodItemFeature _))
            .Take(2).ToArray());
        Require(catalog.Items.Count == 2, "Descriptor source fixture needs two authored food items.");
        GameObject[] objects = { new("Descriptor meal A"), new("Descriptor meal B") };
        BuildingSO[] definitions = new BuildingSO[2];
        try
        {
            BuildableObject[] buildings = new BuildableObject[2];
            for (int index = 0; index < buildings.Length; index++)
            {
                var building = objects[index].AddComponent<BuildableObject>();
                CharacterAiEditorTestDependencies.Inject(building);
                building.PrepareForDetachedRestore();
                var definition = UnityEngine.ScriptableObject.CreateInstance<BuildingSO>();
                definitions[index] = definition;
                definition.id = 99214 + index;
                definition.objectName = objects[index].name;
                definition.width = definition.height = 1;
                definition.category = BuildingCategory.Shop;
                definition.Facility = new FacilityData { roles = FacilityRole.Meal, capacity = 1 };
                building.Initialization(definition, new Vector2Int(index, 0));
                buildings[index] = building;
            }
            var source = new CharacterConsumablesInputOwnerDescriptorSource(catalog,
                CharacterAiEditorTestDependencies.WorldRegistry, new RestoreWorldCandidateIndex());
            var first = source.BuildForBuildings(buildings);
            var repeated = source.BuildForBuildings(buildings.Reverse());
            Require(first.Count == 4 && repeated.Count == 4
                && first.Select(value => value.DestinationId).SequenceEqual(repeated.Select(value => value.DestinationId)),
                "Repeated descriptor source changed destinations or depended on building enumeration order.");

            string movedId = buildings[0].RequirePersistentInstanceId().Value;
            Vector2Int movedPosition = new(8, 2);
            buildings[0].SetRuntimeGridPosition(movedPosition);
            var moved = source.BuildForBuildings(buildings);
            Require(moved.Where(value => value.FacilityPersistentId == movedId).All(value => value.Position == movedPosition)
                && first.Where(value => value.FacilityPersistentId == movedId).All(value => value.Position == Vector2Int.zero),
                "Descriptor reuse hid a moved facility or changed an earlier snapshot.");
            catalog.Items.RemoveAt(0);
            var fewerItems = source.BuildForBuildings(buildings);
            Require(fewerItems.Count == 2 && fewerItems.All(value => value.ItemDefinitionId == catalog.Items[0].ItemId),
                "Descriptor reuse retained a removed catalogue item.");
            buildings[1].isDestroy = true;
            var remaining = source.BuildForBuildings(buildings);
            Require(remaining.Count == 1 && remaining[0].FacilityPersistentId == movedId,
                "Descriptor reuse retained a destroyed facility.");
            definitions[0].Facility.roles = FacilityRole.None;
            Require(source.BuildForBuildings(buildings).Count == 0,
                "Descriptor reuse retained a removed meal capability.");
            definitions[0].Facility.roles = FacilityRole.Meal;
            Require(source.BuildForBuildings(buildings).Count == 1,
                "Descriptor source did not rebuild a restored capability after an empty result.");
        }
        finally
        {
            foreach (GameObject obj in objects) UnityEngine.Object.DestroyImmediate(obj);
            foreach (BuildingSO definition in definitions)
                if (definition != null) UnityEngine.Object.DestroyImmediate(definition);
        }
    }

    private sealed class MutableDescriptorCatalog : IItemDefinitionCatalog
    {
        internal MutableDescriptorCatalog(IEnumerable<ItemDefinitionSO> items) => Items = items.ToList();
        internal List<ItemDefinitionSO> Items { get; }
        public IReadOnlyList<ItemDefinitionSO> All => Items;
        public bool TryGet(ItemDefinitionId itemId, out ItemDefinitionSO definition)
        { definition = Items.SingleOrDefault(value => value.ItemId == itemId.Value); return definition != null; }
        public ItemDefinitionSO GetRequired(ItemDefinitionId itemId) => Items.Single(value => value.ItemId == itemId.Value);
        public IReadOnlyList<string> Validate() => Array.Empty<string>();
    }

    private static void VerifyUnchangedOwnersAndLiveMetadataChanges()
    {
        AuthorityStore store = new();
        RecordingRelease release = new();
        Dictionary<string, long> masses = new(StringComparer.Ordinal)
        {
            [MealItemId] = 325L,
            [RecreationalItemId] = 575L
        };
        var runtime = new CharacterConsumablesInputOwnerRuntime(
            new FixedMassQuery(masses), store, store, store, release);
        var meal = Descriptor(CharacterConsumablesInputKind.Meal, MealItemId, Vector2Int.one);
        var recreation = Descriptor(CharacterConsumablesInputKind.RecreationalSubstance,
            RecreationalItemId, Vector2Int.one);
        string reason = CharacterConsumablesInputOwnerAuthority.CapabilityRemovedReleaseReasonCode;
        Require(runtime.TryReconcileLive(new[] { recreation, meal }, reason, out string failure), failure);
        Require(runtime.TryReconcileLive(new[] { meal, recreation }, reason, out failure), failure);
        Require(store.ReplaceCalls == 1 && release.Destinations.Count == 0,
            "Unchanged owners were released or republished.");

        var movedMeal = Descriptor(CharacterConsumablesInputKind.Meal, MealItemId, new Vector2Int(9, 2));
        Require(runtime.TryReconcileLive(new[] { recreation, movedMeal }, reason, out failure), failure);
        Require(store.ReplaceCalls == 2
            && release.Destinations.SequenceEqual(new[] { meal.DestinationId })
            && store.Claims.Single(value => value.DestinationId == meal.DestinationId).DropPosition == movedMeal.Position,
            "Moved facility retained its old input position.");

        masses[MealItemId] = 450L;
        Require(runtime.TryReconcileLive(new[] { movedMeal, recreation }, reason, out failure), failure);
        Require(store.ReplaceCalls == 3 && release.Destinations.Count == 2
            && store.Profiles.Single(value => value.DestinationId == meal.DestinationId).MaxMassGrams == 450L,
            "Live item mass change was hidden by unchanged descriptors.");

        Require(runtime.TryReconcileLive(new[] { recreation }, reason, out failure), failure);
        Require(store.Claims.Count == 1 && store.Profiles.Count == 1
            && store.Claims[0].DestinationId == recreation.DestinationId
            && release.Destinations.Count == 3,
            "Removing one of multiple owners did not retain the other paired owner.");
    }

    private static void VerifyInvalidProjectionRetainsOwners()
    {
        AuthorityStore store = new();
        RecordingRelease release = new();
        Dictionary<string, long> masses = new(StringComparer.Ordinal) { [MealItemId] = 325L };
        var runtime = new CharacterConsumablesInputOwnerRuntime(
            new FixedMassQuery(masses), store, store, store, release);
        var meal = Descriptor(CharacterConsumablesInputKind.Meal, MealItemId, Vector2Int.one);
        string reason = CharacterConsumablesInputOwnerAuthority.CapabilityRemovedReleaseReasonCode;
        Require(runtime.TryReconcileLive(new[] { meal }, reason, out string failure), failure);
        Require(!runtime.TryReconcileLive(new[] { meal, meal }, reason, out failure)
            && failure.StartsWith("character-consumables-input-owner-projection-failed:", StringComparison.Ordinal),
            "Duplicate owner descriptors were accepted.");
        Require(!runtime.TryReconcileLive(new CharacterConsumablesInputOwnerDescriptor[] { null }, reason, out failure),
            "Null owner descriptor was accepted.");
        masses[MealItemId] = 0L;
        Require(!runtime.TryReconcileLive(new[] { meal }, reason, out failure)
            && failure.Contains("mass must be positive", StringComparison.Ordinal)
            && store.ReplaceCalls == 1 && release.Destinations.Count == 0
            && store.Claims.Count == 1 && store.Profiles.Count == 1,
            "Invalid projection changed existing custody or paired authority.");
    }

    private static void VerifyCanonicalExactPositiveGramProjection()
    {
        CharacterConsumablesInputOwnerDescriptor meal = Descriptor(
            CharacterConsumablesInputKind.Meal,
            MealItemId,
            new Vector2Int(4, 7));
        CharacterConsumablesInputOwnerDescriptor recreation = Descriptor(
            CharacterConsumablesInputKind.RecreationalSubstance,
            RecreationalItemId,
            new Vector2Int(4, 7));
        CharacterConsumablesInputOwnerProjection projection =
            CharacterConsumablesInputOwnerAuthority.BuildProjection(
                new[] { recreation, meal },
                MassQuery());
        FacilityBufferDestinationClaim[] claims = projection.Claims.ToArray();
        FacilityBufferCapacityProfile[] profiles = projection.Profiles.ToArray();
        Require(claims.Length == 2
            && profiles.Length == 2
            && claims.All(value => value.AnchorKind ==
                FacilityBufferDestinationAnchorKind.LiveFacility)
            && claims.All(value => value.AdmissionPolicy ==
                FacilityBufferDestinationAdmissionPolicy.ExactGramRequired)
            && claims.All(value => value.OwnerFacilityId == FacilityId)
            && profiles.Single(value => value.DestinationId == meal.DestinationId)
                .MaxMassGrams == 325L
            && profiles.Single(value => value.DestinationId == recreation.DestinationId)
                .MaxMassGrams == 575L
            && meal.DestinationId ==
                "facility-input:exact:survival.character-consumables:v1:meal:"
                + "building%3Aqa%3Aconsumables:food%3Aqa-meal"
            && meal.OwnerOperationId ==
                "character-consumables-input-owner:meal:building%3Aqa%3Aconsumables:food%3Aqa-meal"
            && claims.Single(value => value.DestinationId == meal.DestinationId).OwnerOperationId
                == meal.OwnerOperationId
            && recreation.DestinationId.Contains(
                ":recreation-substance:",
                StringComparison.Ordinal),
            "Character-consumables exact owner projection drifted.");
    }

    private static void VerifyFailedCarriedReleaseRetainsPairedAuthority()
    {
        AuthorityStore store = new();
        RecordingRelease release = new();
        CharacterConsumablesInputOwnerRuntime runtime = Runtime(store, release);
        CharacterConsumablesInputOwnerDescriptor descriptor = Descriptor(
            CharacterConsumablesInputKind.Meal,
            MealItemId,
            Vector2Int.one);
        Require(runtime.TryReconcileLive(
                new[] { descriptor },
                CharacterConsumablesInputOwnerAuthority
                    .CapabilityRemovedReleaseReasonCode,
                out string firstFailure),
            firstFailure);
        int publishes = store.ReplaceCalls;
        release.Fail = true;
        Require(!runtime.TryReconcileLive(
                Array.Empty<CharacterConsumablesInputOwnerDescriptor>(),
                CharacterConsumablesInputOwnerAuthority
                    .FacilityLostReleaseReasonCode,
                out string failureReason)
            && failureReason.StartsWith(
                "character-consumables-input-owner-terminal-release-failed:",
                StringComparison.Ordinal)
            && store.ReplaceCalls == publishes
            && store.Claims.Count == 1
            && store.Profiles.Count == 1,
            "Failed carried release retired character-consumables authority.");
    }

    private static void VerifyCapabilityRemovalReleasesBeforePairedRevoke()
    {
        AuthorityStore store = new();
        RecordingRelease release = new();
        CharacterConsumablesInputOwnerRuntime runtime = Runtime(store, release);
        CharacterConsumablesInputOwnerDescriptor descriptor = Descriptor(
            CharacterConsumablesInputKind.RecreationalSubstance,
            RecreationalItemId,
            new Vector2Int(9, 2));
        Require(runtime.TryReconcileLive(
                new[] { descriptor },
                CharacterConsumablesInputOwnerAuthority
                    .CapabilityRemovedReleaseReasonCode,
                out string firstFailure),
            firstFailure);
        Require(runtime.TryReconcileLive(
                Array.Empty<CharacterConsumablesInputOwnerDescriptor>(),
                CharacterConsumablesInputOwnerAuthority
                    .CapabilityRemovedReleaseReasonCode,
                out string secondFailure),
            secondFailure);
        Require(release.Destinations.SequenceEqual(
                new[] { descriptor.DestinationId },
                StringComparer.Ordinal)
            && store.Claims.Count == 0
            && store.Profiles.Count == 0,
            "Capability removal did not release custody before paired revoke.");
    }

    private static void VerifyCurrentFormatRestoreReplacementIsDeterministic()
    {
        AuthorityStore store = new();
        CharacterConsumablesInputOwnerRuntime runtime = Runtime(
            store,
            new RecordingRelease());
        CharacterConsumablesInputOwnerDescriptor first = Descriptor(
            CharacterConsumablesInputKind.Meal,
            MealItemId,
            new Vector2Int(1, 2));
        CharacterConsumablesInputOwnerDescriptor second = Descriptor(
            CharacterConsumablesInputKind.RecreationalSubstance,
            RecreationalItemId,
            new Vector2Int(1, 2));
        Require(runtime.TryReplaceForRestore(
                new[] { second, first },
                out string firstFailure),
            firstFailure);
        string[] ordered = store.Claims.Select(value => value.DestinationId)
            .ToArray();
        Require(runtime.TryReplaceForRestore(
                new[] { first, second },
                out string secondFailure),
            secondFailure);
        Require(ordered.SequenceEqual(
                store.Claims.Select(value => value.DestinationId),
                StringComparer.Ordinal)
            && store.Claims.Count == store.Profiles.Count
            && store.Profiles.All(value => value.MaxMassGrams > 0L),
            "Current-format owner restore depended on descriptor input order.");
    }

    private static void VerifyTypedPhysicalConsumePathRemainsAuthoritative()
    {
        string root = Directory.GetParent(Application.dataPath)?.FullName
            ?? throw new InvalidOperationException("Project root is unavailable.");
        string adapters = File.ReadAllText(Path.Combine(
            root,
            "Assets/Scripts/old/Services/Survival/CharacterConsumablesApplicationAdapters.cs"));
        string physical = File.ReadAllText(Path.Combine(
            root,
            "Assets/Scripts/old/Services/Survival/CharacterConsumablesPhysicalInventory.cs"));
        string mealRuntime = File.ReadAllText(Path.Combine(
            root,
            "Assets/Scripts/old/Models/Survival/Core/CharacterConsumablesRuntime.cs"));
        string substanceRuntime = File.ReadAllText(Path.Combine(
            root,
            "Assets/Scripts/old/Models/Survival/Core/CharacterConsumablesSubstanceRuntime.cs"));
        Require(physical.Contains(
                "TryCommitReservedSinkPending(",
                StringComparison.Ordinal)
            && physical.Contains(
                "TryCommitCarriedSinkPending(",
                StringComparison.Ordinal)
            && physical.Contains(
                "TryPublishTareAndAcknowledge(",
                StringComparison.Ordinal)
            && adapters.Contains(
                "physicalInventory.TryCommitReservedMealQuantityPending(",
                StringComparison.Ordinal)
            && adapters.Contains(
                "physicalInventory.TryCommitSubstanceConsumptionPending(",
                StringComparison.Ordinal)
            && mealRuntime.Contains(
                "TryCommitReservedMealQuantityPending(",
                StringComparison.Ordinal)
            && substanceRuntime.Contains(
                "TryCommitSubstanceConsumptionPending(",
                StringComparison.Ordinal),
            "Typed meal/substance physical Sink authority was bypassed.");
    }

    private static CharacterConsumablesInputOwnerDescriptor Descriptor(
        CharacterConsumablesInputKind kind,
        string itemId,
        Vector2Int position) => new(
        kind,
        FacilityId,
        position,
        itemId);

    private static CharacterConsumablesInputOwnerRuntime Runtime(
        AuthorityStore store,
        RecordingRelease release) => new(
        MassQuery(),
        store,
        store,
        store,
        release);

    private static FixedMassQuery MassQuery() => new(
        new Dictionary<string, long>(StringComparer.Ordinal)
        {
            [MealItemId] = 325L,
            [RecreationalItemId] = 575L
        });

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private sealed class AuthorityStore :
        IFacilityBufferDestinationClaimAuthorityQuery,
        IFacilityBufferMassCapacityAuthorityQuery,
        IFacilityBufferDestinationLifecycleCommand
    {
        internal IReadOnlyList<FacilityBufferDestinationClaim> Claims {
            get;
            private set;
        } = Array.Empty<FacilityBufferDestinationClaim>();
        internal IReadOnlyList<FacilityBufferCapacityProfile> Profiles {
            get;
            private set;
        } = Array.Empty<FacilityBufferCapacityProfile>();
        internal int ReplaceCalls { get; private set; }

        public IReadOnlyList<FacilityBufferDestinationClaim>
            CaptureAuthorityClaims() => Claims;

        public bool TryGetAuthorityClaim(
            string destinationId,
            Vector2Int dropPosition,
            out FacilityBufferDestinationClaim claim)
        {
            claim = Claims.SingleOrDefault(value =>
                value.DestinationId == destinationId
                && value.DropPosition == dropPosition);
            return claim != null;
        }

        public IReadOnlyList<FacilityBufferCapacityProfile>
            CaptureAuthorityProfiles() => Profiles;

        public bool TryReplaceOwnedAuthorities(
            string ownerDomain,
            IReadOnlyList<FacilityBufferDestinationClaim> desiredClaims,
            IReadOnlyList<FacilityBufferCapacityProfile> desiredProfiles,
            out string failureReason)
        {
            Require(ownerDomain ==
                CharacterConsumablesInputOwnerAuthority.OwnerDomain,
                "Fixture received another owner domain.");
            Claims = desiredClaims
                .OrderBy(value => value.DestinationId, StringComparer.Ordinal)
                .ToArray();
            Profiles = desiredProfiles
                .OrderBy(value => value.DestinationId, StringComparer.Ordinal)
                .ToArray();
            ReplaceCalls++;
            failureReason = string.Empty;
            return true;
        }
    }

    private sealed class RecordingRelease :
        IFacilityBufferDestinationReleaseService
    {
        internal List<string> Destinations { get; } = new();
        internal bool Fail { get; set; }

        public bool TryReleaseAtOwnerPosition(
            string destinationId,
            Vector2Int ownerPosition,
            string reasonCode,
            out int releasedQuantity,
            out string failureReason)
        {
            Destinations.Add(destinationId);
            releasedQuantity = 0;
            failureReason = Fail ? "qa-carried-release-rejected" : string.Empty;
            return !Fail;
        }
    }

    private sealed class FixedMassQuery : IPhysicalItemMassQuery
    {
        private readonly IReadOnlyDictionary<string, long> masses;

        internal FixedMassQuery(IReadOnlyDictionary<string, long> masses)
        {
            this.masses = masses;
        }

        public long AuthorityRevision => 1L;

        public PhysicalMassGrams GetDefinitionUnitMass(ItemDefinitionId itemId) =>
            new(masses[itemId.Value]);

        public PhysicalMassGrams GetPreparedStackUnitMass(
            PhysicalItemMassSubject subject) =>
            throw new NotSupportedException();

        public PhysicalMassGrams GetStackUnitMass(
            ItemDefinitionId itemId,
            PhysicalItemMassSubject subject) =>
            GetDefinitionUnitMass(itemId);

        public PhysicalMassGrams GetStackTotalMass(
            PhysicalItemLotSnapshot lot) =>
            throw new NotSupportedException();

        public PhysicalMassGrams GetQuantityMass(
            ItemDefinitionId itemId,
            PhysicalItemMassSubject subject,
            int quantity) =>
            new(checked(GetDefinitionUnitMass(itemId).Value * quantity));
    }
}
