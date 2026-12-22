using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class PersonalBedsideContractTests
    {
        private const string A = "bedside-a", B = "bedside-b", Bed = "shared-bed", OtherBed = "single-bed";
        private const string First = "keepsake-1", Second = "keepsake-2", Item = "item:bedside-keepsake";
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        private static readonly List<UnityEngine.Object> temporaryContent = new();

        [TearDown]
        public static void CleanupContent()
        {
            foreach (var content in temporaryContent) UnityEngine.Object.DestroyImmediate(content);
            temporaryContent.Clear();
        }

        [Test]
        public static void Verify()
        {
            PendingRequestsRespectResidentsAndCancelWithoutCreatingStock();
            InstalledItemsReservePhysicalStockAndRestoreWithoutRepeatingRecords();
            ChangingBedsMovesTheOriginalItem();
            DecorationUsesOnlyAvailableStock();
            PersonalityChangesTheChoice();
            InvalidSavedRequesterIsRejectedWithoutChangingTheLiveWorld();
            OwnershipWorksWithDifferentTagsAndSlotIds();
        }

        private static T Copy<T>(T source) where T : UnityEngine.Object
        {
            var copy = UnityEngine.Object.Instantiate(source);
            temporaryContent.Add(copy);
            return copy;
        }

        private static WorldContentCatalogSO PersonalContent(bool differentSlots)
        {
            var source = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(
                "Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            Assert.That(source, Is.Not.Null);
            var catalog = Copy(source);
            var serializedCatalog = new SerializedObject(catalog);
            WorldTagSO customTag = null;
            if (differentSlots)
            {
                customTag = ScriptableObject.CreateInstance<WorldTagSO>();
                temporaryContent.Add(customTag);
                var serializedTag = new SerializedObject(customTag);
                serializedTag.FindProperty("id").stringValue = "#personal-contract-decoration";
                serializedTag.ApplyModifiedPropertiesWithoutUndo();
                var tags = serializedCatalog.FindProperty("tags");
                tags.InsertArrayElementAtIndex(tags.arraySize);
                tags.GetArrayElementAtIndex(tags.arraySize - 1).objectReferenceValue = customTag;
            }
            var facilities = serializedCatalog.FindProperty("facilities");
            for (int i = 0; i < facilities.arraySize; i++)
            {
                var element = facilities.GetArrayElementAtIndex(i);
                var original = (FacilityBlueprintSO)element.objectReferenceValue;
                if (original.Id != "bed" && original.Id != "double-bed") continue;
                var blueprint = Copy(original);
                element.objectReferenceValue = blueprint;
                var serializedBlueprint = new SerializedObject(blueprint);
                var features = serializedBlueprint.FindProperty("features");
                for (int j = 0; j < features.arraySize; j++)
                {
                    var feature = features.GetArrayElementAtIndex(j);
                    if (feature.objectReferenceValue is not FacilityFurnishingSO originalFurnishing) continue;
                    var furnishing = Copy(originalFurnishing);
                    feature.objectReferenceValue = furnishing;
                    var serializedFurnishing = new SerializedObject(furnishing);
                    var slots = serializedFurnishing.FindProperty("attachmentSlots");
                    for (int k = 0; k < slots.arraySize; k++)
                    {
                        var slot = slots.GetArrayElementAtIndex(k);
                        string id = slot.FindPropertyRelative("id").stringValue;
                        if (id != First && id != Second) continue;
                        slot.FindPropertyRelative("ownership").intValue = (int)AttachmentOwnershipScope.AssignedResident;
                        if (!differentSlots) continue;
                        slot.FindPropertyRelative("id").stringValue = id == First ? "decoration-left" : "decoration-right";
                        slot.FindPropertyRelative("displayOffset").vector2Value = new Vector2(.25f, -.08f);
                        slot.FindPropertyRelative("displayDepth").floatValue = .113f;
                        slot.FindPropertyRelative("alignment").intValue = (int)AttachmentAlignment.Center;
                        var tags = slot.FindPropertyRelative("tags");
                        tags.arraySize = 1;
                        tags.GetArrayElementAtIndex(0).objectReferenceValue = customTag;
                    }
                    serializedFurnishing.ApplyModifiedPropertiesWithoutUndo();
                }
                serializedBlueprint.ApplyModifiedPropertiesWithoutUndo();
            }
            serializedCatalog.ApplyModifiedPropertiesWithoutUndo();
            return catalog;
        }

        private static GridWorld Create(bool differentSlots = false)
        {
            var catalog = PersonalContent(differentSlots);
            var world = catalog.CreateWorld(24, 2, new CellData(TerrainKind.Ground, CellArea.Interior));
            Assert.That(world.Construction.Workforce.TryAdd(A, new CellCoord(1, 0), 8), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd(B, new CellCoord(2, 0), 8), Is.True);
            Assert.That(world.Residents.TryEnroll(A), Is.True);
            Assert.That(world.Residents.TryEnroll(B), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup(Bed, "double-bed", new CellCoord(5, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryPlaceForSetup(OtherBed, "bed", new CellCoord(14, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Residents.TryAssignSleepingPlace(A, Bed, out reason), Is.True, reason);
            Assert.That(world.Residents.TryAssignSleepingPlace(B, Bed, out reason), Is.True, reason);
            Assert.That(world.Facilities.ReadAttachments(Bed).Select(row => row.SlotId), Does.Contain(differentSlots ? "decoration-left" : First));
            Assert.That(world.Facilities.ReadAttachments(Bed).Select(row => row.SlotId), Does.Contain(differentSlots ? "decoration-right" : Second));
            Assert.That(world.Facilities.ReadAttachments(OtherBed).Select(row => row.SlotId), Does.Contain(differentSlots ? "decoration-left" : First));
            return world;
        }

        private static void OwnershipWorksWithDifferentTagsAndSlotIds()
        {
            const string slot = "decoration-left";
            var world = Create(true);
            var definition = world.Facilities.Definitions.Single(row => row.Id == "double-bed").Furnishing.Slots.Single(row => row.Id == slot);
            Assert.That(definition.Ownership, Is.EqualTo(AttachmentOwnershipScope.AssignedResident));
            Assert.That(definition.Tags, Is.EqualTo(new[] { "#personal-contract-decoration" }));
            Assert.That(definition.OffsetX, Is.EqualTo(.25f));
            Assert.That(definition.OffsetY, Is.EqualTo(-.08f));
            Assert.That(definition.DisplayDepth, Is.EqualTo(.113f));
            Assert.That(definition.Alignment, Is.EqualTo(AttachmentAlignment.Center));
            Assert.That(world.Facilities.TryRequestAttachment(Bed, slot, Item, out _), Is.False);
            Request(world, A, slot);
            Assert.That(world.TryRequestPersonalBedsideItem(B, slot, Item, out _), Is.False);
            Assert.That(world.Facilities.TryDepositItem(Bed, Item, 1), Is.True);
            Settle(world);
            CheckItem(world, Bed, slot, A, true);
            Assert.That(world.Facilities.TryRemoveAttachment(Bed, slot), Is.False);
            world = Reload(world);
            CheckItem(world, Bed, slot, A, true);
            Assert.That(world.Residents.TryAssignSleepingPlace(A, OtherBed, out var reason), Is.True, reason);
            CheckItem(world, Bed, slot, null, false);
            Assert.That(world.Facilities.TryWithdrawItem(Bed, Item, 1), Is.True);
        }

        [Test]
        public static void AttachmentDefinitionRejectsInvalidDisplayAndOwnership()
        {
            var defaults = new FacilityAttachmentSlotDefinition("display", new[] { Item }, Array.Empty<string>());
            Assert.That(defaults.Ownership, Is.EqualTo(AttachmentOwnershipScope.Facility));
            Assert.That(defaults.Alignment, Is.EqualTo(AttachmentAlignment.BottomCenter));
            Assert.That(defaults.DisplayDepth, Is.EqualTo(.119f));
            Assert.Throws<ArgumentException>(() => new FacilityAttachmentSlotDefinition("display", new[] { Item }, null, offsetX: float.NaN));
            Assert.Throws<ArgumentException>(() => new FacilityAttachmentSlotDefinition("display", new[] { Item }, null, offsetY: float.PositiveInfinity));
            Assert.Throws<ArgumentException>(() => new FacilityAttachmentSlotDefinition("display", new[] { Item }, null, displayDepth: float.NegativeInfinity));
            Assert.Throws<ArgumentException>(() => new FacilityAttachmentSlotDefinition("display", new[] { Item }, null, ownership: (AttachmentOwnershipScope)2));
            Assert.Throws<ArgumentException>(() => new FacilityAttachmentSlotDefinition("display", new[] { Item }, null, alignment: (AttachmentAlignment)2));
        }

        private static void Request(GridWorld world, string actor, string slot)
        {
            Assert.That(world.TryRequestPersonalBedsideItem(actor, slot, Item, out var reason), Is.True, reason);
        }

        private static FacilityAttachmentView Read(GridWorld world, string bed, string slot) =>
            world.Facilities.ReadAttachments(bed).Single(row => row.SlotId == slot);

        private static void CheckItem(GridWorld world, string bed, string slot, string requester, bool applied)
        {
            var row = Read(world, bed, slot);
            Assert.That(row.Requester, Is.EqualTo(requester));
            Assert.That(row.DesiredItem, Is.EqualTo(requester == null ? null : Item));
            Assert.That(row.AppliedItem, Is.EqualTo(applied ? Item : null));
            Assert.That(row.Pending, Is.EqualTo(requester != null && !applied));
        }

        private static int Stock(GridWorld world, string bed)
        {
            Assert.That(world.Facilities.TryGetSnapshot(bed, out var row), Is.True);
            return row.Inventory.Count(Item);
        }

        private static int Records(GridWorld world, string actor) => world.Residents.GetRecentActivity(actor)
            .Where(row => row.Description.Contains("개인 소품 설치" )).Sum(row => row.Count);

        private static GridWorldSaveData Save(GridWorld world) => JsonUtility.FromJson<GridWorldSaveData>(
            JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));

        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(Save(world), world, out var restored, out var reason), Is.True, reason);
            return restored;
        }

        private static void Settle(GridWorld world)
        {
            // Stock arrival schedules the existing furnishing owner; no resident fixture state is rewritten.
            for (int i = 0; i < 10; i++) world.Tick(.1, Air);
        }

        private static void PendingRequestsRespectResidentsAndCancelWithoutCreatingStock()
        {
            var world = Create();
            Assert.That(world.TryRequestPersonalBedsideItem("unregistered", First, Item, out var reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Request(world, A, First);
            Request(world, B, Second);
            Assert.That(world.TryRequestPersonalBedsideItem(B, First, Item, out reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(world.TryClearPersonalBedsideItem(B, First, true, out reason), Is.False);
            Assert.That(world.Facilities.TryRequestAttachment(Bed, First, Item, out reason), Is.False);
            Assert.That(world.Facilities.TryCancelAttachment(Bed, First), Is.False);
            Assert.That(world.Facilities.TryRemoveAttachment(Bed, First), Is.False);
            CheckItem(world, Bed, First, A, false);
            CheckItem(world, Bed, Second, B, false);
            Assert.That(Stock(world, Bed), Is.Zero);
            world = Reload(world);
            CheckItem(world, Bed, First, A, false);
            Assert.That(Records(world, A), Is.Zero);
            Assert.That(world.TryClearPersonalBedsideItem(A, First, true, out reason), Is.True, reason);
            CheckItem(world, Bed, First, null, false);
            CheckItem(world, Bed, Second, B, false);
            Assert.That(Stock(world, Bed), Is.Zero);
            Assert.That(world.TryClearPersonalBedsideItem(A, First, true, out _), Is.False);
        }

        private static void InstalledItemsReservePhysicalStockAndRestoreWithoutRepeatingRecords()
        {
            var world = Create(); Request(world, A, First); Request(world, B, Second);
            Assert.That(world.Facilities.TryDepositItem(Bed, Item, 2), Is.True);
            Settle(world);
            CheckItem(world, Bed, First, A, true); CheckItem(world, Bed, Second, B, true);
            Assert.That(Stock(world, Bed), Is.EqualTo(2));
            Assert.That(world.Facilities.TryWithdrawItem(Bed, Item, 1), Is.False, "Installed items remain physically reserved.");
            Assert.That(Records(world, A), Is.EqualTo(1)); Assert.That(Records(world, B), Is.EqualTo(1));
            world = Reload(world); Settle(world);
            CheckItem(world, Bed, First, A, true); CheckItem(world, Bed, Second, B, true);
            Assert.That(Stock(world, Bed), Is.EqualTo(2));
            Assert.That(Records(world, A), Is.EqualTo(1)); Assert.That(Records(world, B), Is.EqualTo(1));
            Assert.That(world.TryClearPersonalBedsideItem(A, First, true, out _), Is.False);
            Assert.That(world.TryClearPersonalBedsideItem(A, First, false, out var reason), Is.True, reason);
            CheckItem(world, Bed, First, null, false); CheckItem(world, Bed, Second, B, true);
            Assert.That(Stock(world, Bed), Is.EqualTo(2), "Removal releases the reservation and keeps the physical item.");
            Assert.That(world.Facilities.TryWithdrawItem(Bed, Item, 2), Is.False);
            Assert.That(world.Facilities.TryWithdrawItem(Bed, Item, 1), Is.True);
            Assert.That(Stock(world, Bed), Is.EqualTo(1));
            Assert.That(world.TryClearPersonalBedsideItem(B, Second, false, out reason), Is.True, reason);
            Assert.That(Stock(world, Bed), Is.EqualTo(1));
            Assert.That(world.Facilities.TryWithdrawItem(Bed, Item, 1), Is.True);
            Assert.That(Stock(world, Bed), Is.Zero);
        }

        private static void EnableHauling(GridWorld world)
        {
            foreach (string work in ResidentWorkKinds.Supported)
                Assert.That(world.Residents.TrySetWorkPriority(A, work, work == ResidentWorkKinds.Hauling ? 1 : 0), Is.True);
        }

        private static void PersonalityChangesTheChoice()
        {
            var world = Create();
            const string warmth = "trait:modular:warm", vase = "quest:table-vase";
            var residents = world.Residents;
            if (residents.GetTraits(B).Any(row => row.Id == warmth))
                Assert.That(residents.TryLoseTrait(B, warmth), Is.True);
            double dollScore = residents.BedsideInterest(B, Item, null);
            double vaseScore = residents.BedsideInterest(B, vase, null);
            Assert.That(residents.TryGainTrait(B, warmth), Is.True);
            Assert.That(residents.BedsideInterest(B, Item, null), Is.GreaterThan(dollScore));
            Assert.That(residents.BedsideInterest(B, vase, null), Is.EqualTo(vaseScore));
            Assert.That(residents.BedsideInterest(B, Item, null), Is.Not.EqualTo(residents.BedsideInterest(A, Item, null)));
        }

        private static void DecorationUsesOnlyAvailableStock()
        {
            var world = Create();
            const string vase = "quest:table-vase";
            Assert.That(world.Residents.BedsideInterest("unregistered", Item, null), Is.Zero);
            double interest = world.Residents.BedsideInterest(B, Item, null);
            Assert.That(interest, Is.GreaterThan(0));
            Assert.That(world.Residents.BedsideInterest(B, vase, vase), Is.GreaterThan(world.Residents.BedsideInterest(B, vase, null)));
            Assert.That(world.Residents.TryAssignSleepingPlace(A, null, out var reason), Is.True, reason);
            Settle(world);
            Assert.That(world.Facilities.ReadAttachments(Bed).All(row => row.DesiredItem == null), Is.True);
            Assert.That(world.Construction.TryAddSupply("decor-stock", new CellCoord(19, 0), 8, out reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("decor-stock", Item, 1), Is.True);
            Assert.That(world.Construction.UncommittedStock(Item), Is.EqualTo(1));
            EnableHauling(world);
            for (int tick = 0; tick < 900 && !world.Facilities.ReadAttachments(Bed).Any(row => row.AppliedItem == Item); tick++)
                world.Tick(.1, Air);
            Assert.That(world.Facilities.ReadAttachments(Bed).Count(row => row.AppliedItem == Item && row.Requester == B), Is.EqualTo(1));
            Assert.That(world.Construction.UncommittedStock(Item), Is.Zero);
            Assert.That(Records(world, B), Is.EqualTo(1));
            world = Reload(world);
            Assert.That(world.Residents.BedsideInterest(B, Item, null), Is.EqualTo(interest));
            Assert.That(world.Residents.TryAssignSleepingPlace(A, Bed, out reason), Is.True, reason);
            Settle(world);
            Assert.That(world.Facilities.ReadAttachments(Bed).Count(row => row.DesiredItem != null), Is.EqualTo(1));
            Assert.That(Records(world, B), Is.EqualTo(1));
        }

        private static void ChangingBedsMovesTheOriginalItem()
        {
            var world = Create(); Request(world, A, First); Request(world, B, Second);
            Assert.That(world.Facilities.TryDepositItem(Bed, Item, 2), Is.True); Settle(world);
            Assert.That(world.Residents.TryAssignSleepingPlace(A, OtherBed, out var reason), Is.True, reason);
            CheckItem(world, Bed, First, null, false); CheckItem(world, Bed, Second, B, true);
            CheckItem(world, OtherBed, First, A, false);
            Assert.That(Stock(world, Bed), Is.EqualTo(2));
            Assert.That(Stock(world, OtherBed), Is.Zero);
            Assert.That(world.Residents.TryAssignSleepingPlace(B, OtherBed, out reason), Is.False);
            CheckItem(world, Bed, Second, B, true);
            Assert.That(world.Construction.UncommittedStock(Item), Is.Zero, "One held item, one requested move.");
            world = Reload(world);
            CheckItem(world, OtherBed, First, A, false);
            EnableHauling(world);
            for (int tick = 0; tick < 900 && Read(world, OtherBed, First).Pending; tick++)
                world.Tick(.1, Air);
            Assert.That(Stock(world, Bed), Is.EqualTo(1));
            Assert.That(Records(world, A), Is.EqualTo(2));
            Assert.That(Records(world, B), Is.EqualTo(1));
            CheckItem(world, OtherBed, First, A, true);
            Assert.That(Stock(world, Bed) + Stock(world, OtherBed), Is.EqualTo(2));
            world = Reload(world);
            Assert.That(world.Residents.ReadAssignedSleepingPlace(A), Is.EqualTo(OtherBed));
            CheckItem(world, Bed, Second, B, true); CheckItem(world, OtherBed, First, A, true);
            Assert.That(Stock(world, Bed) + Stock(world, OtherBed), Is.EqualTo(2));
        }

        private static void InvalidSavedRequesterIsRejectedWithoutChangingTheLiveWorld()
        {
            var world = Create(); Request(world, A, First);
            Assert.That(world.Facilities.TryDepositItem(Bed, Item, 1), Is.True); Settle(world);
            foreach (var invalid in new[] { "not-enrolled", "", null })
            {
                var save = Save(world);
                save.industry.facilities.Single(row => row.id == Bed).attachments.Single(row => row.slot == First).requester = invalid;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out _, out var reason), Is.False);
                Assert.That(reason, Is.Not.Empty);
                CheckItem(world, Bed, First, A, true);
                Assert.That(Stock(world, Bed), Is.EqualTo(1)); Assert.That(Records(world, A), Is.EqualTo(1));
            }
        }
    }
}
