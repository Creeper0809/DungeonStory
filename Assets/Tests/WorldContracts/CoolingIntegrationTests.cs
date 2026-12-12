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
    public sealed class CoolingIntegrationTests
    {
        private readonly List<Object> copies = new();
        private const string Food = "thermal:food";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);
        private T Make<T>(string label, Action<SerializedObject> configure) where T : ScriptableObject
        {
            var asset = ScriptableObject.CreateInstance<T>(); asset.name = label; copies.Add(asset);
            using var values = new SerializedObject(asset); configure(values); values.ApplyModifiedPropertiesWithoutUndo(); return asset;
        }
        private static void References(SerializedProperty rows, params Object[] objects)
        { rows.arraySize = objects.Length; for (int i = 0; i < objects.Length; i++) rows.GetArrayElementAtIndex(i).objectReferenceValue = objects[i]; }
        private FacilityPowerSO Power(int generation, int demand) => Make<FacilityPowerSO>("power", values =>
        { values.FindProperty("generation").intValue = generation; values.FindProperty("demand").intValue = demand; });
        private FacilityBlueprintSO Blueprint(string id, params FacilityFeatureSO[] features) => Make<FacilityBlueprintSO>(id, values =>
        {
            values.FindProperty("id").stringValue = id;
            var materials = values.FindProperty("materials"); materials.arraySize = 1;
            materials.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Wood.asset");
            materials.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
            References(values.FindProperty("features"), features);
        });
        private GridWorld World(int rotation, bool includeDisposal = false)
        {
            var profile = Make<PerishabilityProfileSO>("cold food", values =>
            { values.FindProperty("id").stringValue = "thermal:profile"; values.FindProperty("lifetimeSeconds").doubleValue = 300; });
            var food = Make<WorldItemSO>("food", values =>
            { values.FindProperty("id").stringValue = Food; values.FindProperty("preservation").objectReferenceValue = profile; });
            var cooling = Make<ThermalControlSO>("cooling", values =>
            {
                values.FindProperty("intake").vector2IntValue = Vector2Int.zero;
                values.FindProperty("exhaust").vector2IntValue = Vector2Int.right;
                values.FindProperty("coolingPerSecond").doubleValue = 6;
                values.FindProperty("operatingHeatPerSecond").doubleValue = 1.5;
                values.FindProperty("powerDemand").intValue = 40;
            });
            var storage = Make<FacilityInventorySO>("stock", values => values.FindProperty("capacity").intValue = 8);
            var cooler = Blueprint("thermal:cooler", cooling, Power(0, 0));
            var generator = Blueprint("thermal:generator", Power(40, 0));
            var consumer = Blueprint("thermal:consumer", Power(0, 40), storage);
            var store = Blueprint("thermal:store", storage);
            FacilityBlueprintSO pit = null;
            if (includeDisposal)
            {
                var disposal = Make<FacilityDisposalSO>("disposal", values =>
                {
                    var accepted = values.FindProperty("accepted"); accepted.arraySize = 1;
                    accepted.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = food;
                    accepted.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 8;
                });
                pit = Blueprint("thermal:pit", storage, disposal);
            }
            var template = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var catalog = Object.Instantiate(template); copies.Add(catalog);
            using (var values = new SerializedObject(catalog))
            {
                var items = values.FindProperty("items"); int index = items.arraySize++; items.GetArrayElementAtIndex(index).objectReferenceValue = food;
                var facilities = values.FindProperty("facilities");
                foreach (var definition in new[] { cooler, generator, consumer, store })
                { index = facilities.arraySize++; facilities.GetArrayElementAtIndex(index).objectReferenceValue = definition; }
                if (pit != null) { index = facilities.arraySize++; facilities.GetArrayElementAtIndex(index).objectReferenceValue = pit; }
                values.ApplyModifiedPropertiesWithoutUndo();
            }
            var world = catalog.CreateWorld(8, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
            var boundaries = new List<BoundaryEdit>();
            foreach (int x in new[] { 0, 3, 8 }) boundaries.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            for (int x = 0; x < 8; x++)
            {
                boundaries.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                boundaries.Add(new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            }
            Assert.That(world.TryChangeBoundaries(boundaries, out _, out _), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("cooler", cooler.Id, new CellCoord(rotation == 0 ? 2 : 3, 0), rotation, out string reason), Is.True, reason);
            PlaceGenerator(world, rotation);
            Assert.That(world.Facilities.TryPlaceForSetup("consumer", consumer.Id, new CellCoord(rotation == 0 ? 0 : 5, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Facilities.TryPlaceForSetup("warm-store", store.Id, new CellCoord(rotation == 0 ? 4 : 1, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem("consumer", Food, 1), Is.True);
            Assert.That(world.Facilities.TryDepositItem("warm-store", Food, 1), Is.True);
            return world;
        }
        private static void PlaceGenerator(GridWorld world, int rotation) => Assert.That(
            world.Facilities.TryPlaceForSetup("generator", "thermal:generator", new CellCoord(rotation == 0 ? 1 : 4, 0), 0, out string reason), Is.True, reason);
        private static FacilitySnapshot Read(GridWorld world, string id)
        { Assert.That(world.Facilities.TryGetSnapshot(id, out var value), Is.True); return value; }
        private static CoolingControlView Cooler(GridWorld world) => Read(world, "cooler").Cooling.Value;
        private static void UntilCold(GridWorld world)
        {
            for (int i = 0; i < 400; i++)
            {
                world.Tick(.25, Ambient);
                var c = Cooler(world);
                if (c.IntakeTemperature <= c.Target && !c.RequestsPower) return;
            }
            Assert.Fail("The actual powered cooler must reach its configured room target.");
        }
        private static GridWorldSaveData Save(GridWorld world) => JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(Save(world), world, out var loaded, out string reason), Is.True, reason);
            return loaded;
        }

        [Test]
        public void PreservationIssues_PowerOutageAndRecovery_KeepStableReadonlyHistoricalSnapshots()
        {
            try
            {
                var world = World(0);
                Assert.That(world.Facilities.TryPlaceForSetup("backup", "thermal:generator", new CellCoord(3, 0), 0, out var reason), Is.True, reason);
                world.Tick(.25, Ambient);
                Assert.That(Cooler(world).PowerFraction, Is.EqualTo(1));
                var powered = world.Facilities.PreservationIssues;
                Assert.That(powered.Any(i => i.FacilityId == "cooler" && i.Kind == FacilityPreservationIssueKind.CoolingPower), Is.False);
                Assert.That(world.Facilities.PreservationIssues, Is.SameAs(powered));
                Assert.That(world.TryRemove("backup", out _, out _), Is.True);
                Assert.That(world.TryRemove("generator", out _, out _), Is.True);
                world.Tick(.25, Ambient);
                var outage = world.Facilities.PreservationIssues;
                Assert.That(outage.Count(i => i.FacilityId == "cooler" && i.Kind == FacilityPreservationIssueKind.CoolingPower), Is.EqualTo(1));
                Assert.That(world.Facilities.PreservationIssues, Is.SameAs(outage));
                if (outage is IList<FacilityPreservationIssue> mutable) Assert.That(mutable.IsReadOnly, Is.True);
                Assert.That(powered.Any(i => i.Kind == FacilityPreservationIssueKind.CoolingPower), Is.False);
                PlaceGenerator(world, 0);
                Assert.That(world.Facilities.TryPlaceForSetup("backup", "thermal:generator", new CellCoord(3, 0), 0, out reason), Is.True, reason);
                world.Tick(.25, Ambient);
                Assert.That(Cooler(world).PowerFraction, Is.EqualTo(1));
                Assert.That(world.Facilities.PreservationIssues.Any(i => i.Kind == FacilityPreservationIssueKind.CoolingPower), Is.False);
                Assert.That(outage.Count(i => i.Kind == FacilityPreservationIssueKind.CoolingPower), Is.EqualTo(1));
            }
            finally { foreach (var copy in copies) Object.DestroyImmediate(copy); copies.Clear(); }
        }

        [Test]
        public void PreservationIssues_MergedContactAndJsonRestore_ReportOnePathIssue_AndSplitClearsIt()
        {
            try
            {
                var world = World(0); world.Tick(.25, Ambient);
                var divider = new BoundaryCoord(3, 0, BoundaryAxis.Vertical);
                Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(divider, new CellBoundary(BoundaryKind.Open)) }, out _, out _), Is.True);
                world.Tick(.25, Ambient);
                var merged = world.Facilities.PreservationIssues;
                var issue = merged.Single(i => i.FacilityId == "cooler" && i.Kind == FacilityPreservationIssueKind.CoolingPath);
                Assert.That(issue.ThermalStatus, Is.EqualTo(ThermalTransferStatus.SameRoom));
                world = Reload(world); world.Tick(.25, Ambient);
                Assert.That(world.Facilities.PreservationIssues.Count(i => i.FacilityId == "cooler" && i.Kind == FacilityPreservationIssueKind.CoolingPath), Is.EqualTo(1));
                Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(divider, new CellBoundary(BoundaryKind.Wall)) }, out _, out _), Is.True);
                world.Tick(.25, Ambient);
                Assert.That(world.Facilities.PreservationIssues.Any(i => i.FacilityId == "cooler" && i.Kind == FacilityPreservationIssueKind.CoolingPath), Is.False);
                Assert.That(merged.Single(i => i.Kind == FacilityPreservationIssueKind.CoolingPath).ThermalStatus, Is.EqualTo(ThermalTransferStatus.SameRoom));
            }
            finally { foreach (var copy in copies) Object.DestroyImmediate(copy); copies.Clear(); }
        }

        [Test]
        public void PreservationIssues_TwoSpoiledLotsAggregateOnce_AndActualWasteDisposalClearsTheFacilityIssue()
        {
            try
            {
                var world = World(0, includeDisposal: true);
                world.Tick(1, Ambient);
                Assert.That(world.Facilities.TryDepositItem("warm-store", Food, 2), Is.True);
                Assert.That(Read(world, "warm-store").FoodLotCount, Is.EqualTo(2));
                world.Tick(301, Ambient);
                Assert.That(Read(world, "warm-store").Inventory.SpoiledCount(Food), Is.EqualTo(3));
                var spoiled = world.Facilities.PreservationIssues;
                Assert.That(spoiled.Single(i => i.FacilityId == "warm-store" && i.Kind == FacilityPreservationIssueKind.SpoiledFood).Units, Is.EqualTo(3));
                world = Reload(world);
                Assert.That(world.Facilities.PreservationIssues.Count(i => i.FacilityId == "warm-store" && i.Kind == FacilityPreservationIssueKind.SpoiledFood), Is.EqualTo(1));
                Assert.That(world.Facilities.TryPlaceForSetup("pit", "thermal:pit", new CellCoord(6, 0), 0, out var reason), Is.True, reason);
                Assert.That(world.Construction.Workforce.TryAdd("cleaner", new CellCoord(4, 0), 8), Is.True);
                for (int i = 0; i < 600 && Read(world, "pit").DisposedUnits < 3; i++) world.Tick(.1, Ambient);
                Assert.That(Read(world, "pit").DisposedUnits, Is.EqualTo(3));
                Assert.That(Read(world, "warm-store").Inventory.Count(Food), Is.Zero);
                Assert.That(world.Facilities.PreservationIssues.Any(i => i.FacilityId == "warm-store" && i.Kind == FacilityPreservationIssueKind.SpoiledFood), Is.False);
                Assert.That(spoiled.Single(i => i.FacilityId == "warm-store" && i.Kind == FacilityPreservationIssueKind.SpoiledFood).Units, Is.EqualTo(3));
            }
            finally { foreach (var copy in copies) Object.DestroyImmediate(copy); copies.Clear(); }
        }

        [TestCase(0)]
        [TestCase(2)]
        public void PoweredRotatedCooler_CoolsActualFoodRoom_ReleasesPower_AndSurvivesOutageReload(int rotation)
        {
            try
            {
                var world = World(rotation);
                world.Tick(.25, Ambient);
                var initial = Cooler(world);
                Assert.That(initial.PowerFraction, Is.EqualTo(.5));
                Assert.That(initial.RemovedPerSecond, Is.EqualTo(3).Within(1e-6));
                Assert.That(initial.ExhaustedPerSecond, Is.EqualTo(3.75).Within(1e-6));
                Assert.That(initial.ExhaustTemperature, Is.GreaterThan(20));
                Assert.That(world.Facilities.TrySetThermalTarget("cooler", -20), Is.False);
                Assert.That(Cooler(world).Target, Is.EqualTo(4));
                Assert.That(world.Facilities.TrySetThermalTarget("cooler", 5), Is.True);
                world = Reload(world); Assert.That(Cooler(world).Target, Is.EqualTo(5));
                UntilCold(world);
                Assert.That(Read(world, "consumer").PowerFraction, Is.EqualTo(1), "An idle cooler must release its share of the same circuit.");
                var coldSave = Save(world);
                var coldLot = coldSave.industry.facilities.Single(n => n.id == "consumer").food.Single();
                var warmLot = coldSave.industry.facilities.Single(n => n.id == "warm-store").food.Single();
                Assert.That(coldLot.remaining, Is.GreaterThan(warmLot.remaining), "Food must use actual room temperature, not a refrigerator flag.");
                long id = coldLot.id; int remaining = coldLot.remaining;
                double before = Cooler(world).IntakeTemperature;
                Assert.That(world.TryRemove("generator", out _, out _), Is.True);
                world.Tick(12, Ambient);
                Assert.That(Cooler(world).PowerFraction, Is.Zero);
                Assert.That(Cooler(world).RemovedPerSecond, Is.Zero);
                Assert.That(Cooler(world).IntakeTemperature, Is.GreaterThan(before));
                world = Reload(world);
                Assert.That(Save(world).industry.facilities.Single(n => n.id == "consumer").food.Single().id, Is.EqualTo(id));
                PlaceGenerator(world, rotation); UntilCold(world);
                var resumed = Save(world).industry.facilities.Single(n => n.id == "consumer").food.Single();
                Assert.That(resumed.id, Is.EqualTo(id)); Assert.That(resumed.remaining, Is.LessThan(remaining));
            }
            finally { foreach (var copy in copies) Object.DestroyImmediate(copy); copies.Clear(); }
        }

        [Test]
        public void MergedContactsStopCooling_AndInvalidSavedTargetIsRejected()
        {
            try
            {
                var world = World(0); world.Tick(1, Ambient);
                var invalid = Save(world);
                invalid.industry.facilities.Single(f => f.id == "cooler").thermalTarget = double.NaN;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalid, world, out _, out _), Is.False);
                Assert.That(Cooler(world).Target, Is.EqualTo(4));
                Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(3, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Open)) }, out _, out _), Is.True);
                world.Tick(.25, Ambient);
                var stopped = Cooler(world);
                Assert.That(stopped.Status, Is.EqualTo(ThermalTransferStatus.SameRoom));
                Assert.That(stopped.RequestedPower, Is.Zero); Assert.That(stopped.RemovedPerSecond, Is.Zero); Assert.That(stopped.ExhaustedPerSecond, Is.Zero);
                world = Reload(world); world.Tick(.25, Ambient);
                Assert.That(Cooler(world).Status, Is.EqualTo(ThermalTransferStatus.SameRoom));
                Assert.That(Read(world, "consumer").PowerFraction, Is.EqualTo(1));
            }
            finally { foreach (var copy in copies) Object.DestroyImmediate(copy); copies.Clear(); }
        }
    }
}
