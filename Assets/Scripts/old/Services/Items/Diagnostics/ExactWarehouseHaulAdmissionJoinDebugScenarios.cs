#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;

public static class ExactWarehouseHaulAdmissionJoinDebugScenarios
{
    public static void RunAdmissionServiceForBatch()
    {
        Require(Application.isBatchMode, "Warehouse admission validation requires isolated batch execution.");
        IDungeonItemCatalogProvider catalog = EditorItemCatalogFactory.Create();
        IPhysicalItemMassQuery mass = new PhysicalItemMassQuery(catalog);
        long exactMass = mass.GetQuantityMass((ItemDefinitionId)ItemId,
            PhysicalItemMassSubject.ForDefinition((ItemDefinitionId)ItemId), 2).Value;
        Fixture fixture = CreateFixture("service", 2, exactMass);
        CharacterCarriedItemSaveData carried = fixture.Carried[0];
        WorldItemRepository repository = new(new GuidPersistentIdGenerator(),
            new DungeonRuntimeAggregateRootStore());
        WorldItemStackRecord physical = new()
        {
            stackId = carried.carriedStackId, itemId = ItemId, quantity = 2,
            state = WorldItemStackState.Carried, destinationId = Owner,
            components = carried.components.Select(value => value.Clone()).ToList()
        };
        repository.Add(physical);
        PhysicalStockQuery stock = new(repository, catalog, mass);
        WarehouseInventory inventory = new(exactMass * 2L,
            StockCategory.General, restrictCategory: false);
        var authored = new AuthoredGameplayCatalog(new ResourceGameContentCatalog(new UnityGameContentRootLoader()));
        inventory.BindPhysicalStock(stock, (BuildingInstanceId)WarehouseId, authored);
        Warehouse warehouse = new(inventory);
        WarehouseWorld world = new(warehouse);
        WarehouseMassAdmissionService firstLedger = new(
            catalog, mass, stock, world, new UnityGameClock(), repository);
        WarehouseHaulAdmissionSaveData projection = fixture.Intent.warehouseAdmissions[0];
        WarehouseMassAdmissionRequest request = new((BuildingInstanceId)WarehouseId,
            projection.ownerAdmissionOperationId, (ItemDefinitionId)ItemId, "",
            projection.lotFingerprint, 2,
            firstLedger.GetWarehouseCapacityRevision((BuildingInstanceId)WarehouseId),
            firstLedger.CatalogRevision, repository.ItemStackVersion,
            firstLedger.PrepareMassSubject((ItemDefinitionId)ItemId, "", physical.components));
        Require(firstLedger.TryReserve(request, out var token, out _),
            "Warehouse lifecycle fixture could not reserve exact real grams.");
        projection.tokenId = token.TokenId;
        projection.reservedMassGrams = token.ReservedMassGrams;
        projection.catalogRevision = token.CatalogRevision;
        projection.sourceRevision = token.SourceRevision;
        WorldItemDestinationAdmissionService service = new(
            catalog, repository, world, null, firstLedger, null);
        string before = JsonConvert.SerializeObject(physical);
        WarehouseMassAdmissionRequest concurrent = new((BuildingInstanceId)WarehouseId,
            projection.ownerAdmissionOperationId + ":concurrent", (ItemDefinitionId)ItemId, "",
            projection.lotFingerprint, 2,
            firstLedger.GetWarehouseCapacityRevision((BuildingInstanceId)WarehouseId),
            firstLedger.CatalogRevision, repository.ItemStackVersion, request.MassSubject);
        Require(firstLedger.TryReserve(concurrent, out var otherToken, out _)
            && !firstLedger.TryRenew(token.TokenId, token.WarehouseCapacityRevision, out _, out var staleFailure)
            && staleFailure.Code == FailureCode.WarehouseMassAdmissionRevisionMismatch
            && service.TryRenewHaulAdmissions(fixture.Intent, out _)
            && firstLedger.GetReservedInboundMassGrams((BuildingInstanceId)WarehouseId) == exactMass * 2L,
            "A concurrent valid reservation prevented renewal or lost reserved mass.");
        Require(firstLedger.TryRelease(otherToken.TokenId,
                WarehouseMassAdmissionReleaseReason.CancelledBeforePickup, out _)
            && service.TryRenewHaulAdmissions(fixture.Intent, out _)
            && firstLedger.GetReservedInboundMassGrams((BuildingInstanceId)WarehouseId) == exactMass,
            "Releasing another inbound reservation prevented renewal or released this cargo.");
        WorldItemStackRecord otherStock = new()
        {
            stackId = "warehouse-admission:other-stored-stock", itemId = ItemId, quantity = 1,
            state = WorldItemStackState.Stored, destinationId = Destination,
            components = carried.components.Select(value => value.Clone()).ToList()
        };
        repository.Add(otherStock);
        Require(service.TryRenewHaulAdmissions(fixture.Intent, out _)
            && firstLedger.GetReservedInboundMassGrams((BuildingInstanceId)WarehouseId) == exactMass
            && inventory.StoredMassGrams == exactMass / 2L,
            "Another fitting stored lot invalidated a still-owned inbound reservation.");
        otherStock.state = WorldItemStackState.Loose;
        otherStock.destinationId = string.Empty;
        repository.MarkChanged();
        Require(service.TryRenewHaulAdmissions(fixture.Intent, out _)
            && firstLedger.GetReservedInboundMassGrams((BuildingInstanceId)WarehouseId) == exactMass
            && inventory.StoredMassGrams == 0L,
            "Outbound stock invalidated an inbound reservation despite freeing capacity.");
        Require(service.TryRenewHaulAdmissions(fixture.Intent, out _)
            && service.TryValidateHaulAdmission(fixture.Intent, carried, warehouse, out _, out _),
            "Real haul admission did not renew and validate its exact carried lot.");
        service.ReleaseHaulAdmissions(fixture.Intent,
            WarehouseMassAdmissionReleaseReason.CancelledBeforePickup);
        Require(!service.TryRenewHaulAdmissions(fixture.Intent, out _)
            && !service.TryValidateHaulAdmission(fixture.Intent, carried, warehouse, out _, out _)
            && firstLedger.GetReservedInboundMassGrams((BuildingInstanceId)WarehouseId) == 0L
            && JsonConvert.SerializeObject(physical) == before,
            "Cancelled admission remained usable or changed physical cargo.");

        HaulDeliveryIntentSaveData restored = JsonUtility.FromJson<HaulDeliveryIntentSaveData>(
            JsonUtility.ToJson(fixture.Intent));
        // Official aggregate restore replaces transient token state inside the
        // existing authority; its inventory must keep the same ledger binding.
        WarehouseMassAdmissionService restoredLedger = firstLedger;
        service = new WorldItemDestinationAdmissionService(
            catalog, repository, world, null, restoredLedger, null);
        Require(!service.TryRebuildRestoredHaulAdmissions(restored, out _)
            && restoredLedger.GetReservedInboundMassGrams((BuildingInstanceId)WarehouseId) == 0L
            && JsonConvert.SerializeObject(physical) == before,
            "Saved token was rebuilt outside the aggregate restore transaction.");
        otherStock.state = WorldItemStackState.Stored;
        otherStock.destinationId = Destination;
        repository.MarkChanged();
        restoredLedger.BeginRestoreCandidate();
        restoredLedger.PublishRestoreCandidate();
        HaulDeliveryIntentSaveData malformed = JsonUtility.FromJson<HaulDeliveryIntentSaveData>(
            JsonUtility.ToJson(restored));
        malformed.warehouseAdmissions[0].reservedMassGrams--;
        Require(!service.TryRebuildRestoredHaulAdmissions(malformed, out _)
            && restoredLedger.GetReservedInboundMassGrams((BuildingInstanceId)WarehouseId) == 0L
            && JsonConvert.SerializeObject(physical) == before,
            "Malformed restored admission reserved grams or changed cargo.");
        Require(service.TryRebuildRestoredHaulAdmissions(restored, out string rebuildFailure)
            && service.TryRenewHaulAdmissions(restored, out _)
            && service.TryValidateHaulAdmission(restored, carried, warehouse,
                out projection, out _)
            && restoredLedger.GetReservedInboundMassGrams((BuildingInstanceId)WarehouseId) == exactMass,
            "Saved admission did not rebuild/renew/validate after rejection: " + rebuildFailure);
        restoredLedger.CompleteRestoreCandidate();
        otherStock.state = WorldItemStackState.Loose;
        otherStock.destinationId = string.Empty;
        repository.MarkChanged();
        Require(service.TryRenewHaulAdmissions(restored, out _),
            "Restored admission did not survive another outbound stock movement.");
        // The haul owner deposits the already committed carried lot before admission commit.
        physical.state = WorldItemStackState.Stored;
        physical.destinationId = Destination;
        repository.MarkChanged();
        Require(service.TryCommitHaulAdmission(projection, restored.operationId, out _)
            && service.TryCommitHaulAdmission(projection, restored.operationId, out _)
            && inventory.StoredMassGrams == exactMass
            && restoredLedger.GetReservedInboundMassGrams((BuildingInstanceId)WarehouseId) == 0L
            && physical.quantity == 2 && repository.RecordsById.Count == 2,
            "Restored warehouse admission failed exact deposit or duplicated its commit.");
        WarehouseMassAdmissionRequest capacityRequest = new((BuildingInstanceId)WarehouseId,
            projection.ownerAdmissionOperationId + ":capacity-breach", (ItemDefinitionId)ItemId, "",
            projection.lotFingerprint, 2,
            firstLedger.GetWarehouseCapacityRevision((BuildingInstanceId)WarehouseId),
            firstLedger.CatalogRevision, repository.ItemStackVersion, request.MassSubject);
        Require(firstLedger.TryReserve(capacityRequest, out var capacityToken, out _),
            "Capacity-breach fixture could not reserve the remaining space.");
        otherStock.state = WorldItemStackState.Stored;
        otherStock.destinationId = Destination;
        repository.MarkChanged();
        Require(firstLedger.TryGetWarehouseCapacityRevision((BuildingInstanceId)WarehouseId, out long currentRevision, out _)
            && !firstLedger.TryRenew(capacityToken.TokenId, currentRevision, out _, out _)
            && firstLedger.TryGetStatus(capacityToken.TokenId, out var invalidated)
            && invalidated.Status == WarehouseMassAdmissionTokenStatus.Invalidated
            && firstLedger.GetReservedInboundMassGrams((BuildingInstanceId)WarehouseId) == 0L,
            "Physical stock exceeding stored-plus-reserved capacity retained its admission.");
        VerifyExpiryHistoryAndRollback(catalog, mass, authored);
        Debug.Log("ARCHITECTURE_WAREHOUSE_HAUL_ADMISSION=PASS; real renewal/validation/release; JSON saved intent; malformed restore unchanged; rebuild retry; real stored mass and idempotent commit");
    }

    private static void VerifyExpiryHistoryAndRollback(IDungeonItemCatalogProvider catalog, IPhysicalItemMassQuery mass, AuthoredGameplayCatalog authored)
    {
        var repository = new WorldItemRepository(new GuidPersistentIdGenerator(), new DungeonRuntimeAggregateRootStore());
        var stock = new PhysicalStockQuery(repository, catalog, mass);
        long unit = mass.GetDefinitionUnitMass((ItemDefinitionId)ItemId).Value;
        var inventory = new WarehouseInventory(unit * 2, StockCategory.General, restrictCategory: false);
        inventory.BindPhysicalStock(stock, (BuildingInstanceId)WarehouseId, authored);
        var clock = new AdmissionClock();
        var ledger = new WarehouseMassAdmissionService(catalog, mass, stock,
            new WarehouseWorld(new Warehouse(inventory)), clock, repository);
        WarehouseMassAdmissionToken Reserve(string operation)
        {
            var request = new WarehouseMassAdmissionRequest((BuildingInstanceId)WarehouseId,
                operation, (ItemDefinitionId)ItemId, "", "generic:material:lumber", 1,
                ledger.GetWarehouseCapacityRevision((BuildingInstanceId)WarehouseId), mass.AuthorityRevision);
            Require(ledger.TryReserve(request, out var token, out var failure), "Expiry fixture reserve failed: " + failure);
            return token;
        }
        string retained = null;
        for (int i = 0; i < 16; i++)
        {
            var old = Reserve("qa:expiry:history:" + i);
            retained ??= old.TokenId;
            Require(ledger.TryRelease(old.TokenId, WarehouseMassAdmissionReleaseReason.CancelledBeforePickup, out _),
                "Expiry fixture could not release historical admission.");
        }
        var first = Reserve("qa:expiry:first");
        var second = Reserve("qa:expiry:second");
        Require(ledger.GetReservedInboundMassGrams((BuildingInstanceId)WarehouseId) == unit * 2,
            "Concurrent admission did not reserve both exact masses.");
        ledger.BeginRestoreCandidate();
        ledger.PublishRestoreCandidate();
        Require(ledger.GetReservedInboundMassGrams((BuildingInstanceId)WarehouseId) == 0,
            "Published restore retained the previous live admission set.");
        ledger.RollbackPublishedRestoreCandidate();
        Require(ledger.GetReservedInboundMassGrams((BuildingInstanceId)WarehouseId) == unit * 2,
            "Restore rollback lost a live admission.");
        clock.CurrentTime = 10;
        Require(ledger.TryRenew(first.TokenId, ledger.GetWarehouseCapacityRevision((BuildingInstanceId)WarehouseId), out _, out _),
            "Renewal after rollback lost the live token.");
        clock.CurrentTime = 16;
        Require(ledger.GetReservedInboundMassGrams((BuildingInstanceId)WarehouseId) == unit
            && ledger.TryGetStatus(second.TokenId, out var expired) && expired.Status == WarehouseMassAdmissionTokenStatus.Expired,
            "Expiry removed the renewed token or retained the due token.");
        clock.CurrentTime = 26;
        Require(ledger.GetReservedInboundMassGrams((BuildingInstanceId)WarehouseId) == 0
            && ledger.TryGetStatus(first.TokenId, out expired) && expired.Status == WarehouseMassAdmissionTokenStatus.Expired
            && ledger.TryGetStatus(retained, out var history) && history.Status == WarehouseMassAdmissionTokenStatus.Released,
            "Renewed expiry lost its release or erased terminal history.");
        Debug.Log("WAREHOUSE_EXPIRY_INDEX=PASS; terminal history retained; concurrent expiry/renewal; restore clear/rollback");
    }

    private sealed class AdmissionClock : IGameClock
    {
        internal float CurrentTime;
        public float DeltaTime => 0f;
        public float Time => CurrentTime;
        public int FrameCount => 0;
        public bool IsPaused => false;
    }

    private const string Owner = "character:qa:warehouse-admission";
    private const string Destination = "warehouse:building:qa:warehouse-admission";
    private const string WarehouseId = "building:qa:warehouse-admission";
    private const string ItemId = "material:lumber";

    [MenuItem("DungeonStory/Debug/Items/Run Exact Warehouse Admission Restore Join")]
    public static void RunAll()
    {
        Fixture valid = CreateFixture("one", 2, 2_000L);
        RequireValid(valid, "valid exact admission join was rejected");

        Fixture wrongMass = CreateFixture("mass", 2, 2_000L);
        wrongMass.Intent.warehouseAdmissions[0].reservedMassGrams = 1_999L;
        RequireInvalid(wrongMass, "custody gram tamper was accepted");

        Fixture wrongDestination = CreateFixture("destination", 2, 2_000L);
        wrongDestination.Intent.destinationId = "warehouse:building:qa:other";
        RequireInvalid(wrongDestination, "warehouse destination tamper was accepted");

        Fixture wrongSignature = CreateFixture("signature", 2, 2_000L);
        wrongSignature.Intent.warehouseAdmissions[0].lotFingerprint = Sha('9');
        RequireInvalid(wrongSignature, "physical lot fingerprint tamper was accepted");

        Fixture missing = CreateFixture("missing", 2, 2_000L);
        missing.Intent.warehouseAdmissions.Clear();
        RequireInvalid(missing, "exact custody without an admission was accepted");

        Fixture stale = CreateFixture("stale", 2, 2_000L);
        Require(!ExactWarehouseHaulAdmissionJoin
                .TryValidateCurrentAuthorityProvenance(
                    stale.Intent.warehouseAdmissions[0],
                    currentCatalogRevision: 8L,
                    out _),
            "stale catalog authority revision was accepted");
        stale.Intent.warehouseAdmissions[0].sourceRevision = 0L;
        RequireInvalid(stale, "missing source provenance revision was accepted");

        Fixture first = CreateFixture("duplicate-a", 2, 2_000L);
        Fixture second = CreateFixture("duplicate-b", 3, 3_000L);

        Fixture partialPickup = CreateFixture("partial-picked", 2, 2_000L);
        partialPickup.Intent.warehouseAdmissions.Add(
            second.Intent.warehouseAdmissions[0]);
        ExactWarehouseHaulAdmissionJoin.RetainCommittedAdmissions(
            partialPickup.Intent);
        Require(partialPickup.Intent.warehouseAdmissions.Count == 1,
            "unpicked admission leaked into the durable committed projection");
        RequireValid(partialPickup,
            "partial-pickup committed projection was not restorable");

        second.Intent.warehouseAdmissions[0].ownerAdmissionOperationId =
            first.Intent.operationId + ":warehouse-admission:01";
        first.Intent.commitments.Add(second.Intent.commitments[0]);
        first.Intent.warehouseAdmissions.Add(second.Intent.warehouseAdmissions[0]);
        first.Carried.Add(second.Carried[0]);
        first.Intent.warehouseAdmissions[1].tokenId =
            first.Intent.warehouseAdmissions[0].tokenId;
        RequireInvalid(first, "duplicate ephemeral token id was accepted");

        Debug.Log("Exact warehouse admission restore join PASS.");
    }

    private sealed class Warehouse : IWarehouseFacility
    {
        internal Warehouse(WarehouseInventory inventory) => Inventory = inventory;
        public BuildingInstanceId PersistentInstanceId => (BuildingInstanceId)WarehouseId;
        public WarehouseInventory Inventory { get; }
        public bool HasWarehouseInventory => true;
    }

    private sealed class WarehouseWorld : IWarehouseWorldQuery
    {
        internal WarehouseWorld(IWarehouseFacility warehouse) => Warehouses = new[] { warehouse };
        public int WarehouseVersion => 1;
        public IReadOnlyList<IWarehouseFacility> Warehouses { get; }
    }

    private static Fixture CreateFixture(
        string suffix,
        int quantity,
        long massGrams)
    {
        string stackId = "item-stack:qa:warehouse-admission:" + suffix;
        ItemInstanceComponentSaveData custody =
            FacilityOutputExactRouteCustodyCodec.Create(
                new FacilityOutputExactRouteCustodyMetadata(
                    FacilityOutputExactRouteCustodyPhase.Routable,
                    "batch:qa:" + suffix,
                    Sha('1'),
                    Sha('2'),
                    "main",
                    "line-commit:qa:" + suffix,
                    0,
                    1,
                    quantity,
                    massGrams,
                    1,
                    quantity,
                    massGrams,
                    ItemId,
                    string.Empty,
                    Sha('3'),
                    "production:qa:" + suffix + ":output",
                    Destination,
                    stackId,
                    stackId,
                    Vector2Int.zero,
                    0,
                    quantity,
                    massGrams,
                    "route:qa:" + suffix,
                    Sha('4'),
                    Sha('5'),
                    1L,
                    Sha('6'),
                    "reroute:qa:" + suffix,
                    Destination,
                    5,
                    7,
                    Sha('7')));
        CharacterCarriedItemSaveData carried = new()
        {
            carriedStackId = stackId,
            sourceStackId = stackId,
            ownerOperationId = "haul:" + Owner + ":000000000001",
            itemId = ItemId,
            quantity = quantity,
            components = new List<ItemInstanceComponentSaveData> { custody }
        };
        string signature = ItemReservationSignature.Create(
            carried.itemId,
            carried.components);
        HaulDeliveryItemCommitmentSaveData commitment = new()
        {
            carriedStackId = stackId,
            sourceStackId = stackId,
            itemId = ItemId,
            expectedStackSignature = signature,
            quantity = quantity
        };
        WarehouseHaulAdmissionSaveData admission = new()
        {
            tokenId = "warehouse-mass-token:qa:" + suffix,
            ownerAdmissionOperationId = carried.ownerOperationId
                + ":warehouse-admission:00",
            warehouseId = WarehouseId,
            sourceStackId = stackId,
            itemId = ItemId,
            lotFingerprint = signature,
            quantity = quantity,
            reservedMassGrams = massGrams,
            catalogRevision = 7L,
            sourceRevision = 11L
        };
        HaulDeliveryIntentSaveData intent = new()
        {
            operationId = carried.ownerOperationId,
            ownerCharacterId = Owner,
            destinationKind = WorldItemHaulDestinationKind.Warehouse,
            destinationId = Destination,
            warehouseAdmissions = new List<WarehouseHaulAdmissionSaveData>
            {
                admission
            },
            commitments = new List<HaulDeliveryItemCommitmentSaveData>
            {
                commitment
            }
        };
        return new Fixture(intent, new List<CharacterCarriedItemSaveData>
        {
            carried
        });
    }

    private static void RequireValid(Fixture fixture, string message)
    {
        Require(ExactWarehouseHaulAdmissionJoin.TryValidateSavedIntent(
                fixture.Intent,
                fixture.Carried,
                out string failure),
            message + ":" + failure);
    }

    private static void RequireInvalid(Fixture fixture, string message)
    {
        Require(!ExactWarehouseHaulAdmissionJoin.TryValidateSavedIntent(
                fixture.Intent,
                fixture.Carried,
                out _),
            message);
    }

    private static string Sha(char value) => new(value, 64);

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private sealed class Fixture
    {
        internal Fixture(
            HaulDeliveryIntentSaveData intent,
            List<CharacterCarriedItemSaveData> carried)
        {
            Intent = intent;
            Carried = carried;
        }

        internal HaulDeliveryIntentSaveData Intent { get; }
        internal List<CharacterCarriedItemSaveData> Carried { get; }
    }
}
#endif
