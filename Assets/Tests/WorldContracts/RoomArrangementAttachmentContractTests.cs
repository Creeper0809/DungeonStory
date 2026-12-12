using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
namespace DungeonStory.Tests.WorldContracts
{
    public sealed class RoomArrangementAttachmentContractTests
    {
        private readonly List<Object> assets = new();
        private const string Folder = "Assets/Settings/World/SandboxContent/";
        private T Make<T>(Action<SerializedObject> configure) where T : ScriptableObject
        {
            var value = ScriptableObject.CreateInstance<T>(); assets.Add(value);
            using var serialized = new SerializedObject(value); configure(serialized); serialized.ApplyModifiedPropertiesWithoutUndo(); return value;
        }
        private static void Refs(SerializedProperty list, params Object[] values)
        { list.arraySize = values.Length; for (int i = 0; i < values.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = values[i]; }
        private GridWorld World(int width = 6, bool split = true)
        {
            var wood = AssetDatabase.LoadAssetAtPath<WorldItemSO>(Folder + "Wood.asset");
            var sharedTag = Make<WorldTagSO>(data => data.FindProperty("id").stringValue = "#arrangement-shared");
            var stock = Make<FacilityInventorySO>(data => data.FindProperty("capacity").intValue = 4);
            var seats = Make<FacilitySeatsSO>(data => data.FindProperty("count").intValue = 2);
            var furnishing = Make<FacilityFurnishingSO>(data =>
            {
                Refs(data.FindProperty("tags"), sharedTag);
                var slots = data.FindProperty("attachmentSlots"); slots.arraySize = 2;
                for (int i = 0; i < 2; i++)
                {
                    var slot = slots.GetArrayElementAtIndex(i); slot.FindPropertyRelative("id").stringValue = "top" + i;
                    Refs(slot.FindPropertyRelative("tags"), sharedTag);
                    Refs(slot.FindPropertyRelative("allowedItems"), wood, AssetDatabase.LoadAssetAtPath<WorldItemSO>(Folder + "Stone.asset"));
                }
            });
            var blueprint = Make<FacilityBlueprintSO>(data =>
            {
                data.FindProperty("id").stringValue = "arrangement:table";
                Refs(data.FindProperty("features"), stock, seats, furnishing);
                var material = data.FindProperty("materials"); material.arraySize = 1;
                material.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = wood;
                material.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
            });
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(Folder + "WorldCatalog.asset")); assets.Add(catalog);
            using (var data = new SerializedObject(catalog))
            {
                var tags = data.FindProperty("tags"); int tagIndex = tags.arraySize++; tags.GetArrayElementAtIndex(tagIndex).objectReferenceValue = sharedTag;
                var definitions = data.FindProperty("facilities"); int index = definitions.arraySize++;
                definitions.GetArrayElementAtIndex(index).objectReferenceValue = blueprint; data.ApplyModifiedPropertiesWithoutUndo();
            }
            var world = catalog.CreateWorld(width, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
            var boundaries = new List<BoundaryEdit>();
            foreach (int x in split ? new[] { 0, 3, width } : new[] { 0, width }) boundaries.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            for (int x = 0; x < width; x++)
            {
                boundaries.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                boundaries.Add(new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            }
            Assert.That(world.TryChangeBoundaries(boundaries, out _, out _), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("table", blueprint.Id, new CellCoord(1, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryPlaceForSetup("other", blueprint.Id, new CellCoord(4, 0), 0, out reason), Is.True, reason);
            return world;
        }
        [TearDown] public void Cleanup() { foreach (var asset in assets) Object.DestroyImmediate(asset); assets.Clear(); }
        [Test] public void PendingDelivery_ReservesOneActualUnitPerSlot_AndDetachReturnsTheSameStock()
        {
            var world = World();
            Assert.That(world.Facilities.TryRequestAttachment("table", "top0", "wood"), Is.True);
            Assert.That(world.Facilities.ReadAttachments("table")[0].Pending, Is.True);
            Assert.That(world.Facilities.TryDepositItem("table", "wood", 1), Is.True);
            world.Tick(.2, new EnvironmentStepInputs(20, 70));
            Assert.That(world.Facilities.ReadAttachments("table")[0].AppliedItem, Is.EqualTo("wood"));
            Assert.That(world.Facilities.TryWithdrawItem("table", "wood", 1), Is.False);
            Assert.That(world.Facilities.TryRequestAttachment("table", "top1", "wood"), Is.True);
            Assert.That(world.Facilities.RequestedStock("table", "wood"), Is.EqualTo(2));
            Assert.That(world.Facilities.TryDepositItem("table", "wood", 1), Is.True);
            world.Tick(.2, new EnvironmentStepInputs(20, 70));
            Assert.That(world.Facilities.ReadAttachments("table").Count(value => value.AppliedItem == "wood"), Is.EqualTo(2));
            Assert.That(world.Facilities.TryRemoveAttachment("table", "top0"), Is.True);
            Assert.That(world.Facilities.TryWithdrawItem("table", "wood", 1), Is.True);
            Assert.That(world.Facilities.TryWithdrawItem("table", "wood", 1), Is.False);
        }
        [Test] public void SaveRestore_RebuildsAttachmentCustody_AndCancellationRestoresUserStockTarget()
        {
            var world = World();
            Assert.That(world.Facilities.TryRequestStock("table", "wood", 3), Is.True);
            Assert.That(world.Facilities.TryDepositItem("table", "wood", 1), Is.True);
            Assert.That(world.Facilities.TryRequestAttachment("table", "top0", "wood"), Is.True);
            var save = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out var reason), Is.True, reason);
            Assert.That(loaded.Facilities.ReadAttachments("table")[0].AppliedItem, Is.EqualTo("wood"));
            Assert.That(loaded.Facilities.TryWithdrawItem("table", "wood", 1), Is.False);
            Assert.That(loaded.Facilities.TryRequestAttachment("table", "top1", "wood"), Is.True);
            Assert.That(loaded.Facilities.TryCancelAttachment("table", "top1"), Is.True);
            Assert.That(loaded.Facilities.RequestedStock("table", "wood"), Is.EqualTo(3));
            Assert.That(loaded.Facilities.TryRemoveAttachment("table", "top0"), Is.True);
            Assert.That(loaded.Facilities.TryWithdrawItem("table", "wood", 1), Is.True);
        }
        [Test] public void ReplacementAndCancel_ReturnOldGoodsWithoutInstallingUndeliveredGoods()
        {
            var world = World();
            Assert.That(world.Facilities.TryDepositItem("table", "wood", 4), Is.True);
            Assert.That(world.Facilities.TryRequestAttachment("table", "top0", "wood"), Is.True);
            Assert.That(world.Facilities.TryRequestAttachment("table", "top0", "stone"), Is.True);
            Assert.That(world.Facilities.ReadAttachments("table")[0].AppliedItem, Is.Null);
            Assert.That(world.Facilities.ReadAttachments("table")[0].Pending, Is.True);
            Assert.That(world.Facilities.TryDepositItem("table", "stone", 1), Is.False);
            Assert.That(world.Facilities.TryCancelAttachment("table", "top0"), Is.True);
            Assert.That(world.Facilities.TryWithdrawItem("table", "wood", 4), Is.True);
            Assert.That(world.Facilities.ReadAttachments("table")[0].DesiredItem, Is.Null);
        }
        [Test] public void Query_ThirtyTablesWithFifteenMissingDecorations_ReturnsThenAcceptsActualInstalledGoods()
        {
            var world = World(32, false);
            for (int x = 2; x <= 30; x++)
                if (x != 4) Assert.That(world.Facilities.TryPlaceForSetup("table-" + x, "arrangement:table", new CellCoord(x, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.Snapshots.Count, Is.EqualTo(30));
            var requirements = new RoomArrangementRequirements(new[] {
                new RoomArrangementRequirement("tables", 15, definitionId: "arrangement:table", requiredKind: RoomArrangementObjectKind.Facility,
                    related: new[] { new RoomArrangementRequirement("flowers", 1, definitionId: "wood", relation: RoomArrangementRelation.On, requiredKind: RoomArrangementObjectKind.Attachment) }) });
            var missing = world.RoomArrangements.Evaluate("table", requirements);
            Assert.That(missing.Satisfied, Is.False); Assert.That(missing.MissingRequirementKeys, Does.Contain("flowers"));
            foreach (var table in world.Facilities.Snapshots.Take(15))
            {
                Assert.That(world.Facilities.TryDepositItem(table.Id, "wood", 1), Is.True);
                Assert.That(world.Facilities.TryRequestAttachment(table.Id, "top0", "wood"), Is.True);
            }
            var complete = world.RoomArrangements.Evaluate("table", requirements);
            Assert.That(complete.Satisfied, Is.True); Assert.That(complete.MatchedPhysicalIds.Count, Is.EqualTo(30));
            Assert.That(complete.MatchedPhysicalIds.Distinct().Count(), Is.EqualTo(30));
        }
        [Test] public void Query_OverlappingTagsAndDefinitions_NeverAllocateOnePhysicalObjectTwice()
        {
            var world = World();
            var roots = new RoomArrangementRequirements(new[] {
                new RoomArrangementRequirement("tagged", 1, tags: new[] { "#arrangement-shared" }, requiredKind: RoomArrangementObjectKind.Facility),
                new RoomArrangementRequirement("specific", 1, definitionId: "arrangement:table", requiredKind: RoomArrangementObjectKind.Facility) });
            Assert.That(world.RoomArrangements.Evaluate("table", roots).Satisfied, Is.False);
            var wall = new BoundaryCoord(3, 0, BoundaryAxis.Vertical);
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(wall, new CellBoundary(BoundaryKind.Open)) }, out _, out _), Is.True);
            Assert.That(world.RoomArrangements.Evaluate("table", roots).Satisfied, Is.True);
            var related = new RoomArrangementRequirements(new[] {
                new RoomArrangementRequirement("table", 1, definitionId: "arrangement:table", requiredKind: RoomArrangementObjectKind.Facility, related: new[] {
                    new RoomArrangementRequirement("tagged-goods", 1, tags: new[] { "#arrangement-shared" }, relation: RoomArrangementRelation.On, requiredKind: RoomArrangementObjectKind.Attachment),
                    new RoomArrangementRequirement("specific-goods", 1, definitionId: "wood", relation: RoomArrangementRelation.On, requiredKind: RoomArrangementObjectKind.Attachment) }) });
            Assert.That(world.Facilities.TryDepositItem("table", "wood", 1), Is.True);
            Assert.That(world.Facilities.TryRequestAttachment("table", "top0", "wood"), Is.True);
            var missing = world.RoomArrangements.Evaluate("table", related);
            Assert.That(missing.Satisfied, Is.False); Assert.That(missing.MatchedPhysicalIds.Distinct().Count(), Is.EqualTo(missing.MatchedPhysicalIds.Count));
            Assert.That(world.Facilities.TryDepositItem("table", "wood", 1), Is.True);
            Assert.That(world.Facilities.TryRequestAttachment("table", "top1", "wood"), Is.True);
            var complete = world.RoomArrangements.Evaluate("table", related);
            Assert.That(complete.Satisfied, Is.True); Assert.That(complete.MatchedPhysicalIds.Count, Is.EqualTo(3));
            Assert.That(complete.MatchedPhysicalIds.Distinct().Count(), Is.EqualTo(3));
        }
        private static RoomArrangementRequirements DecoratedTable() => new(new[] {
            new RoomArrangementRequirement("table", 1, definitionId: "arrangement:table", minimumUsableSeats: 2,
                related: new[] { new RoomArrangementRequirement("vase", 1, definitionId: "wood", relation: RoomArrangementRelation.On,
                    requiredKind: RoomArrangementObjectKind.Attachment) }, requiredKind: RoomArrangementObjectKind.Facility) });
        [Test] public void Query_RequiresActualAttachmentInSelectedRoom_AndPreservesStructuralSeatsDuringUse()
        {
            var world = World(); var requirements = DecoratedTable();
            Assert.That(world.Facilities.TryDepositItem("other", "wood", 1), Is.True);
            Assert.That(world.Facilities.TryRequestAttachment("other", "top0", "wood"), Is.True);
            Assert.That(world.RoomArrangements.Evaluate("table", requirements).Satisfied, Is.False);
            Assert.That(world.Facilities.TryDepositItem("table", "wood", 1), Is.True);
            Assert.That(world.RoomArrangements.Evaluate("table", requirements).Satisfied, Is.False);
            var historical = world.Facilities.ReadAttachments("table");
            Assert.That(world.Facilities.TryRequestAttachment("table", "top0", "wood"), Is.True);
            Assert.That(historical[0].AppliedItem, Is.Null);
            Assert.That(world.RoomArrangements.Evaluate("table", requirements).Satisfied, Is.True);
            var twoAttachments = new RoomArrangementRequirements(new[] {
                new RoomArrangementRequirement("table", 1, definitionId: "arrangement:table", related: new[] {
                    new RoomArrangementRequirement("wood", 2, definitionId: "wood", relation: RoomArrangementRelation.On,
                        requiredKind: RoomArrangementObjectKind.Attachment) }) });
            Assert.That(world.RoomArrangements.Evaluate("table", twoAttachments).Satisfied, Is.False);
            Assert.That(world.Facilities.TryReserveSeat("table", "arrangement:guest", out _), Is.True);
            Assert.That(world.RoomArrangements.Evaluate("table", requirements).Satisfied, Is.True);
            // Release the synthetic seat before capture: persistence normally restores real resident/visitor ownership.
            Assert.That(world.Facilities.TryReleaseSeat("table", "arrangement:guest"), Is.True);
            var save = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out var reason), Is.True, reason);
            Assert.That(loaded.RoomArrangements.Evaluate("table", requirements).Satisfied, Is.True);
            Assert.That(loaded.Facilities.TryRemoveAttachment("table", "top0"), Is.True);
            Assert.That(loaded.RoomArrangements.Evaluate("table", requirements).Satisfied, Is.False);
        }
        [Test] public void Query_RecomputesAnchoredRoomAfterWallMergeAndSplit_WithoutSavingRoomIdentity()
        {
            var world = World();
            var requirements = new RoomArrangementRequirements(new[] {
                new RoomArrangementRequirement("tables", 2, definitionId: "arrangement:table", requiredKind: RoomArrangementObjectKind.Facility) });
            Assert.That(world.RoomArrangements.Evaluate("table", requirements).Satisfied, Is.False);
            var edge = new BoundaryCoord(3, 0, BoundaryAxis.Vertical);
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(edge, new CellBoundary(BoundaryKind.Open)) }, out _, out _), Is.True);
            Assert.That(world.RoomArrangements.Evaluate("table", requirements).Satisfied, Is.True);
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(edge, new CellBoundary(BoundaryKind.Wall)) }, out _, out _), Is.True);
            Assert.That(world.RoomArrangements.Evaluate("table", requirements).Satisfied, Is.False);
            Assert.That(world.RoomArrangements.Evaluate("missing", requirements).AnchorAvailable, Is.False);
        }
    }
}
