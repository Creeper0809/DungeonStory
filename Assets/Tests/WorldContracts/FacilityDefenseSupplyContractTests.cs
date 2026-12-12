using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Hauling;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using Grid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class FacilityDefenseSupplyContractTests
    {
        [Test]
        public void MixedActivationPreservesOtherPickupAndTransfersRecoverableStockWithoutCopying()
        {
            using var f = new Fixture();
            f.Deposit("stone", 6); f.Deposit("wood", 2);
            Assert.That(f.Simulation.Facilities.TryFillFluid("trap", "water", 4), Is.True);
            Assert.That(f.Pickup.TryReserve("resident", "stone", 2, out var resident), Is.True);
            var loadout = f.Select(("a", "consume", 2), ("b", "recover", 1), ("c", "reuse-wood", 2), ("d", "fluid", 2));
            Assert.That(f.Supply.TryRequestLoadout(loadout, out var reason), Is.True, reason);
            Assert.That(f.Supply.TryReadReady(loadout, out reason), Is.True, reason);
            Assert.That(f.Supply.TryPrepare(loadout, "trap", out var release, out reason), Is.True, reason);
            Assert.That(f.Simulation.Facilities.TryWithdrawItem("trap", "stone", 2), Is.False);
            Assert.That(f.Simulation.Facilities.TryDrainFluid("trap", "water", 3), Is.False);
            release.Release();
            Assert.That(f.Count("stone"), Is.EqualTo(6)); Assert.That(f.Snapshot.FluidUnits, Is.EqualTo(4));
            f.Ground.Allowed = false;
            Assert.That(f.Supply.TryPrepare(loadout, "trap", out _, out _), Is.False);
            Assert.That(f.Count("stone"), Is.EqualTo(6)); Assert.That(f.Snapshot.FluidUnits, Is.EqualTo(4));
            Assert.That(f.Simulation.Facilities.TryDrainFluid("trap", "water", 4), Is.True);
            Assert.That(f.Simulation.Facilities.TryFillFluid("trap", "water", 4), Is.True);
            f.Ground.Allowed = true;
            Assert.That(f.Supply.TryPrepare(loadout, "trap", out var fire, out reason), Is.True, reason);
            Assert.That(fire.Commit(out reason), Is.True, reason);
            Assert.That(f.Count("stone"), Is.EqualTo(3)); Assert.That(f.Ground.Stock.Count("stone"), Is.EqualTo(1));
            Assert.That(f.Count("wood"), Is.EqualTo(2)); Assert.That(f.Snapshot.FluidUnits, Is.EqualTo(2));
            Assert.That(resident.IsUsable, Is.True);
            var bag = new StockInventory(8); Assert.That(resident.Collect(bag), Is.True);
            Assert.That(bag.Count("stone"), Is.EqualTo(2)); Assert.That(f.Count("stone"), Is.EqualTo(1));
            Assert.That(f.Simulation.Facilities.TryWithdrawItem("trap", "wood", 1), Is.False);
            f.Supply.RestoreProtection(loadout, false);
            Assert.That(f.Simulation.Facilities.TryWithdrawItem("trap", "wood", 1), Is.True);
        }

        [Test]
        public void DistinctRecoverableItemsShareOneActivationWithoutSharingReservationOwners()
        {
            using var f = new Fixture(); f.Deposit("stone", 2); f.Deposit("wood", 2);
            var loadout = f.Select(("a", "recover", 1), ("b", "recover-wood", 1));
            Assert.That(f.Supply.TryRequestLoadout(loadout, out var reason), Is.True, reason);
            Assert.That(f.Supply.TryPrepare(loadout, "same-activation", out var claim, out reason), Is.True, reason);
            Assert.That(claim.Commit(out reason), Is.True, reason);
            Assert.That(f.Count("stone"), Is.EqualTo(1)); Assert.That(f.Count("wood"), Is.EqualTo(1));
            Assert.That(f.Ground.Stock.Count("stone"), Is.EqualTo(1)); Assert.That(f.Ground.Stock.Count("wood"), Is.EqualTo(1));
            Assert.That(f.Supply.TryPrepare(loadout, "same-activation", out claim, out reason), Is.True, reason);
            claim.Release();
            Assert.That(f.Pickup.Available("stone"), Is.EqualTo(1)); Assert.That(f.Pickup.Available("wood"), Is.EqualTo(1));
        }

        [Test]
        public void UnreadyMixedLoadoutDoesNotLeavePartialReusableReservations()
        {
            using var f = new Fixture(); f.Deposit("wood", 1); f.Deposit("stone", 1);
            var loadout = f.Select(("a", "reuse-wood", 1), ("b", "reuse-stone", 1), ("c", "consume", 2));
            Assert.That(f.Supply.TryRequestLoadout(loadout, out _), Is.True);
            Assert.That(f.Supply.TryReadReady(loadout, out _), Is.False);
            Assert.That(f.Simulation.Facilities.TryWithdrawItem("trap", "wood", 1), Is.True);
            Assert.That(f.Simulation.Facilities.TryWithdrawItem("trap", "stone", 1), Is.True);
            f.Deposit("wood", 1); f.Deposit("stone", 3);
            Assert.That(f.Supply.TryReadReady(loadout, out var reason), Is.True, reason);
            Assert.That(f.Pickup.Available("wood"), Is.Zero); Assert.That(f.Pickup.Available("stone"), Is.EqualTo(2));
        }

        [Test]
        public void RejectedIdentityAndTankCapacityRequestsRetainInstalledProtection()
        {
            using var f = new Fixture(); f.Deposit("wood", 2);
            var original = f.Select(("a", "reuse-wood", 2));
            Assert.That(f.Supply.TryRequestLoadout(original, out _), Is.True);
            Assert.That(f.Supply.TryReadReady(original, out _), Is.True);
            Assert.That(f.Supply.TryRequestLoadout(f.Select(("a", "individual", 1)), out var reason), Is.False);
            Assert.That(reason, Does.Contain("수량형"));
            Assert.That(f.Supply.TryRequestLoadout(f.Select(("a", "fluid", 9)), out _), Is.False);
            Assert.That(f.Supply.TryReadReady(original, out _), Is.True);
            Assert.That(f.Count("wood"), Is.EqualTo(2)); Assert.That(f.Pickup.Available("wood"), Is.Zero);
        }

        [Test]
        public void RestoredProtectionPrecedesWorkerClaimsEvenWhenConsumedInputsAreEmpty()
        {
            using var original = new Fixture(); original.Deposit("stone", 1); original.Deposit("wood", 2);
            Assert.That(original.Simulation.Facilities.TryFillFluid("trap", "water", 1), Is.True);
            var loadout = original.Select(("a", "consume", 1), ("b", "reuse-wood", 2), ("c", "fluid", 1));
            Assert.That(original.Supply.TryRequestLoadout(loadout, out _), Is.True);
            Assert.That(original.Supply.TryPrepare(loadout, "trap", out var fire, out _), Is.True);
            Assert.That(fire.Commit(out _), Is.True);
            var checkpoint = JsonUtility.FromJson<FacilityCheckpoint>(JsonUtility.ToJson(original.Simulation.Capture()));
            using var restored = new Fixture(place: false);
            Assert.That(restored.Space.TryPlaceFootprint(new PlacementRequest("trap", new CellCoord(2, 0), restored.Definition.ShapeAt(0)), out _, out _), Is.True);
            restored.Simulation.Restore(checkpoint, restored.Space.Grid, WorldCheckpoint.CurrentVersion);
            var selected = restored.Select(("a", "consume", 1), ("b", "reuse-wood", 2), ("c", "fluid", 1));
            restored.Supply.RestoreProtection(selected, true);
            Assert.That(restored.Count("stone"), Is.Zero); Assert.That(restored.Snapshot.FluidUnits, Is.Zero);
            Assert.That(restored.Count("wood"), Is.EqualTo(2));
            Assert.That(restored.Pickup.TryReserve("restored-worker", "wood", 1, out _), Is.False);
            Assert.That(restored.Supply.TryReadReady(selected, out _), Is.False);
            Assert.That(restored.Pickup.Available("wood"), Is.Zero);
            restored.Supply.RestoreProtection(selected, false);
            Assert.That(restored.Pickup.TryReserve("restored-worker", "wood", 2, out var worker), Is.True);
            worker.Release(); Assert.That(worker.IsUsable, Is.False);
        }

        [Test]
        public void DefaultTrapLoadoutMustFitItsActualFacilityStorage()
        {
            using var f = new Fixture(register: false);
            f.EditInventoryCapacity(0);
            Assert.Throws<ArgumentException>(() => f.Register());
            Assert.That(f.Simulation.Facilities.Definitions.Any(value => value.Id == "contract:trap"), Is.False);
        }

        private sealed class Fixture : IDisposable
        {
            internal readonly Space Space = new();
            internal readonly Ground Ground = new();
            internal readonly FacilitySimulation Simulation;
            internal IDefenseSupply Supply;
            internal SupplyPickupAccess Pickup;
            internal TrapFrameDefinition Frame;
            internal FacilityDefinition Definition => Simulation.Facilities.Definitions.Single(value => value.Id == "contract:trap");
            internal FacilitySnapshot Snapshot { get { Assert.That(Simulation.Facilities.TryGetSnapshot("trap", out var value), Is.True); return value; } }
            private readonly List<Object> assets = new();
            private readonly HashSet<WorldItemSO> items = new();
            private readonly WorldTagSO tag;
            private readonly FacilityInventorySO inventory;
            private readonly FacilityBlueprintSO blueprint;
            internal Fixture(bool place = true, bool register = true)
            {
                Simulation = new FacilitySimulation(Space, _ => false, (_, _, _) => false);
                Simulation.BindDefenseGround(Ground);
                Simulation.BindWarehouses((_, _, access, _) => Pickup = access, _ => { });
                Simulation.BindDefense(node => { var tuning = (ITunableDefenseEmplacement)node; Supply = tuning.Supply; Frame = tuning.Frame; }, _ => { });
                tag = Create<WorldTagSO>(data => data.FindProperty("id").stringValue = "#contract-trap");
                WorldItemSO Item(string id, bool individual = false)
                {
                    var item = Create<WorldItemSO>(data => { data.FindProperty("id").stringValue = id; data.FindProperty("handling").enumValueIndex = individual ? 1 : 0; });
                    items.Add(item); return item;
                }
                var stone = Item("stone"); var wood = Item("wood"); var water = Item("water"); var individual = Item("contract:individual", true);
                var effect = Create<TrapHeatEffectSO>(_ => { });
                TrapPayloadSO Payload(string id, WorldItemSO item, TrapPayloadDisposition disposition, bool fluid = false) => Create<TrapPayloadSO>(data =>
                {
                    data.FindProperty("id").stringValue = id; data.FindProperty("item").objectReferenceValue = item;
                    data.FindProperty("disposition").enumValueIndex = (int)disposition; data.FindProperty("fluid").boolValue = fluid;
                    Refs(data.FindProperty("compatibleFeatures"), tag); Refs(data.FindProperty("effects"), effect);
                });
                var consume = Payload("consume", stone, TrapPayloadDisposition.Consume);
                var recover = Payload("recover", stone, TrapPayloadDisposition.Recover);
                var recoverWood = Payload("recover-wood", wood, TrapPayloadDisposition.Recover);
                var reusable = Payload("reuse-wood", wood, TrapPayloadDisposition.Reusable);
                var reusableStone = Payload("reuse-stone", stone, TrapPayloadDisposition.Reusable);
                var liquid = Payload("fluid", water, TrapPayloadDisposition.Consume, true);
                var identity = Payload("individual", individual, TrapPayloadDisposition.Reusable);
                var area = Create<DefenseSensorSO>(_ => { }); var trigger = Create<DefensePresenceSO>(_ => { });
                var target = Create<DefenseNearestTargetSO>(_ => { }); var eligibility = Create<DefenseEligibilitySO>(_ => { });
                var frame = Create<TrapFrameSO>(data =>
                {
                    data.FindProperty("id").stringValue = "contract:frame"; data.FindProperty("maximumMassGrams").intValue = 100000;
                    data.FindProperty("area").objectReferenceValue = area; data.FindProperty("trigger").objectReferenceValue = trigger;
                    data.FindProperty("target").objectReferenceValue = target; data.FindProperty("eligibility").objectReferenceValue = eligibility;
                    Refs(data.FindProperty("allowedPayloads"), consume, recover, recoverWood, reusable, reusableStone, liquid, identity);
                    var slots = data.FindProperty("slots"); slots.arraySize = 4;
                    for (int i = 0; i < 4; i++)
                    {
                        var row = slots.GetArrayElementAtIndex(i); row.FindPropertyRelative("id").stringValue = ((char)('a' + i)).ToString();
                        Refs(row.FindPropertyRelative("compatibleFeatures"), tag); row.FindPropertyRelative("maximumUnits").intValue = 16;
                        row.FindPropertyRelative("required").boolValue = false; row.FindPropertyRelative("defaultPayload").objectReferenceValue = i == 0 ? consume : null;
                        row.FindPropertyRelative("defaultUnits").intValue = 1;
                    }
                });
                inventory = Create<FacilityInventorySO>(data =>
                { data.FindProperty("capacity").intValue = 32; data.FindProperty("fluidCapacity").intValue = 8; data.FindProperty("offersHauling").boolValue = true; Refs(data.FindProperty("allowedItems"), stone, wood); });
                var feature = Create<FacilityTrapSO>(data => data.FindProperty("frame").objectReferenceValue = frame);
                blueprint = Create<FacilityBlueprintSO>(data =>
                {
                    data.FindProperty("id").stringValue = "contract:trap"; Refs(data.FindProperty("features"), inventory, feature);
                    var materials = data.FindProperty("materials"); materials.arraySize = 1;
                    materials.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = stone;
                    materials.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
                });
                foreach (var item in items)
                {
                    var value = item.Compile(_ => false);
                    Assert.That(Simulation.TryRegisterItem(item.Id, value.tags, value.unitMassGrams, value.requiresIdentity), Is.True, item.Id);
                }
                if (register) Register();
                if (register && place) Assert.That(Simulation.Facilities.TryPlaceForSetup("trap", "contract:trap", new CellCoord(2, 0), 0, out var reason), Is.True, reason);
            }
            internal void Register() => blueprint.Register(Simulation, new ContentRelations(Simulation.Facilities.AcceptsCountedItem, (_, _, _) => { }, items,
                new(), new(), new(), new() { tag }, new(), new(), new(), null));
            internal void EditInventoryCapacity(int value) { using var edit = new SerializedObject(inventory); edit.FindProperty("capacity").intValue = value; edit.ApplyModifiedPropertiesWithoutUndo(); }
            internal int Count(string item) => Snapshot.Inventory.Count(item);
            internal void Deposit(string item, int units) => Assert.That(Simulation.Facilities.TryDepositItem("trap", item, units), Is.True);
            internal TrapLoadoutDefinition Select(params (string slot, string payload, int units)[] rows) => new(
                rows.Select(row => new TrapLoadoutSelection(row.slot, Frame.AllowedPayloads.Single(payload => payload.Id == row.payload), row.units)).ToArray(),
                Frame.DefaultLoadout.Area, Frame.DefaultLoadout.Trigger, Frame.DefaultLoadout.Target, Frame.DefaultLoadout.Eligibility);
            private T Create<T>(Action<SerializedObject> configure) where T : ScriptableObject
            { var value = ScriptableObject.CreateInstance<T>(); assets.Add(value); using var edit = new SerializedObject(value); configure(edit); edit.ApplyModifiedPropertiesWithoutUndo(); return value; }
            private static void Refs(SerializedProperty rows, params Object[] values)
            { rows.arraySize = values.Length; for (int i = 0; i < values.Length; i++) rows.GetArrayElementAtIndex(i).objectReferenceValue = values[i]; }
            public void Dispose() { foreach (var asset in assets) Object.DestroyImmediate(asset); }
        }
        private sealed class Ground : IRaidLootGround
        {
            internal readonly StockInventory Stock = new(128);
            internal bool Allowed = true;
            public long Revision => Stock.Revision;
            public bool CanDrop(CellCoord cell, string item, int units) => Allowed && Stock.CanAdd(item, units);
            public bool TryDrop(CellCoord cell, string item, int units, StockReservation goods) => goods.Holds(item, units) && goods.Collect(Stock);
        }
        private sealed class Space : IFacilityWorld
        {
            private readonly WorldGridSimulation space = new(6, 1, new CellData(TerrainKind.Ground, CellArea.Interior), ContractFacilityContent.CompileGases());
            internal Grid Grid => space.Grid;
            public double WorkStepRemainder => 0;
            public double SimulatedWorkSeconds => 0;
            public bool CanIntroduceItem(string item, bool individual) => true;
            public bool HasEnvironmentChannel(string channel) => space.Environment.TryGetChannel(channel, out _);
            public bool RemoveRegisteredPlacement(string id, out GridChange change, out GridFailure failure) => space.TryRemove(id, out change, out failure);
            public bool CanPlace(PlacementRequest request, out GridFailure failure, bool allowResourceClearance = false) => space.Grid.CanPlace(request, out failure);
            public bool TryPlaceFootprint(PlacementRequest request, out GridChange change, out GridFailure failure, bool allowResourceClearance = false) => space.TryPlace(request, out change, out failure);
            public void Publish(GridChange change) { }
        }
    }
}
