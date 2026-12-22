using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class IndividualProductionContractTests
    {
        private const string Machine = "contract-maker", Raw = "contract-raw", Product = "contract-product";

        public static void Verify()
        {
            foreach (bool individual in new[] { false, true })
            {
                AuthoredOutputResumesAndCancelsWithoutDuplicatingStock(individual);
                OutputAndStorageFilterAcceptEitherRegistrationOrder(individual);
            }
            foreach (string relation in new[] { "input", "fluid", "construction", "fuel" })
                IndividualItemsRemainInvalidCountedInputs(relation);
            UnregisteredOutputAndStorageFilterAreRejected();
            StaffedRecipeCreditsOnlyAcceptedWork();
            UnstaffedAndUnlinkedRecipesKeepTheirRate();
        }

        private static CharacterPerformanceSO WorkSpeed => AssetDatabase.LoadAssetAtPath<CharacterPerformanceSO>(
            "Assets/Settings/World/SandboxContent/Performance/performance_work_gather_speed.asset");

        [Test]
        public static void StaffedRecipeCreditsOnlyAcceptedWork()
        {
            using var content = new Content(false);
            var speed = WorkSpeed;
            Assert.That(speed, Is.Not.Null);
            Edit(content.Blueprint, data => data.FindProperty("productionStaffing").enumValueIndex = 1);
            Edit(content.Recipe, data =>
            {
                data.FindProperty("seconds").floatValue = 4;
                data.FindProperty("workSpeed").objectReferenceValue = speed;
            });
            var space = new Space();
            var simulation = Create(space, out var items, staffed: true);
            content.RegisterItems(simulation);
            Assert.That(() => content.Blueprint.Register(simulation, content.Relations(simulation)), Throws.ArgumentException);
            content.Blueprint.Register(simulation, content.Relations(simulation, speed: speed));
            Assert.That(simulation.Facilities.TryPlaceForSetup(Machine, content.Blueprint.Id, default, 0, out var reason), Is.True, reason);
            Assert.That(simulation.Facilities.TryDepositItem(Machine, Raw, 4), Is.True);
            Assert.That(simulation.Facilities.TryQueueProduction(Machine, 1), Is.True);

            var credits = new Dictionary<string, double> { ["first"] = 0, ["second"] = 0 };
            double Rate(string actor, string formula)
            {
                Assert.That(formula, Is.EqualTo(speed.Id));
                return actor == "first" ? 2 : .5;
            }
            void Credit(string actor, string formula, double units)
            {
                Assert.That(formula, Is.EqualTo(speed.Id));
                credits[actor] += units;
            }
            simulation.BindProductionPerformance(Rate, Credit);
            IResidentStationWork work = simulation.ProductionStations;
            Assert.That(work.TryClaimStation("first", ResidentWorkKinds.Production, _ => true), Is.True);
            simulation.Step(1);
            Assert.That(Snapshot(simulation).Progress, Is.Zero);
            Assert.That(credits["first"], Is.Zero);
            work.ReportPresence("first", Machine, default(CellCoord));
            simulation.Step(1);
            Assert.That(Snapshot(simulation).Progress, Is.EqualTo(.5));
            Assert.That(Snapshot(simulation).OperatingFraction, Is.EqualTo(1));
            Assert.That(credits["first"], Is.EqualTo(2));
            work.ReleaseStationClaim("first");
            simulation.Step(2);
            Assert.That(Snapshot(simulation).Inventory.Available(Raw), Is.EqualTo(2));
            Reload(ref simulation, ref items, space, staffed: true);
            simulation.BindProductionPerformance(Rate, Credit);
            work = simulation.ProductionStations;
            Assert.That(work.TryClaimStation("second", ResidentWorkKinds.Production, _ => true), Is.True);
            work.ReportPresence("second", Machine, default(CellCoord));
            simulation.Step(2);
            Assert.That(Snapshot(simulation).Progress, Is.EqualTo(.75));
            Assert.That(credits["second"], Is.EqualTo(1));
            simulation.Step(8);
            Assert.That(Snapshot(simulation).OperatingFraction, Is.EqualTo(.25));
            Assert.That(credits["first"], Is.EqualTo(2));
            Assert.That(credits["second"], Is.EqualTo(2));
            Assert.That(Snapshot(simulation).Inventory.Count(Raw), Is.EqualTo(2));
            AssertOutput(simulation, items, false, 1);
        }

        [Test]
        public static void UnstaffedAndUnlinkedRecipesKeepTheirRate()
        {
            foreach (bool staffed in new[] { false, true })
            {
                using var content = new Content(false);
                var speed = staffed ? null : WorkSpeed;
                Edit(content.Blueprint, data => data.FindProperty("productionStaffing").enumValueIndex = staffed ? 1 : 2);
                Edit(content.Recipe, data => data.FindProperty("workSpeed").objectReferenceValue = speed);
                var simulation = Create(new Space(), out var items, staffed);
                simulation.BindProductionPerformance((_, _) => throw new InvalidOperationException("Unexpected production rate."),
                    (_, _, _) => Assert.Fail("Unexpected production credit."));
                content.RegisterItems(simulation);
                content.Blueprint.Register(simulation, content.Relations(simulation, speed: speed));
                Assert.That(simulation.Facilities.TryPlaceForSetup(Machine, content.Blueprint.Id, default, 0, out var reason), Is.True, reason);
                Assert.That(simulation.Facilities.TryDepositItem(Machine, Raw, 2), Is.True);
                Assert.That(simulation.Facilities.TryQueueProduction(Machine, 1), Is.True);
                if (staffed)
                {
                    IResidentStationWork work = simulation.ProductionStations;
                    Assert.That(work.TryClaimStation("worker", ResidentWorkKinds.Production, _ => true), Is.True);
                    work.ReportPresence("worker", Machine, default(CellCoord));
                }
                simulation.Step(.5);
                Assert.That(Snapshot(simulation).Progress, Is.EqualTo(.5));
                simulation.Step(.5);
                AssertOutput(simulation, items, false, 1);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void AuthoredOutputResumesAndCancelsWithoutDuplicatingStock(bool individual)
        {
            using var content = new Content(individual);
            var space = new Space();
            var simulation = Create(space, out var items);
            content.RegisterItems(simulation);
            content.Blueprint.Register(simulation, content.Relations(simulation));
            Assert.That(simulation.Facilities.TryPlaceForSetup(Machine, content.Blueprint.Id, default, 0, out var reason), Is.True, reason);
            Assert.That(simulation.Facilities.TryDepositItem(Machine, Raw, 4), Is.True);
            Assert.That(simulation.Facilities.TryQueueProduction(Machine, 1), Is.True);
            simulation.Step(.25);
            Assert.That(Snapshot(simulation).Progress, Is.GreaterThan(0));
            Assert.That(Snapshot(simulation).Inventory.Available(Raw), Is.EqualTo(2));
            Reload(ref simulation, ref items, space);
            Assert.That(simulation.Facilities.TryCancelProduction(Machine), Is.True);
            Assert.That(Snapshot(simulation).Inventory.Available(Raw), Is.EqualTo(4));
            AssertOutput(simulation, items, individual, 0);
            Assert.That(simulation.Facilities.TryQueueProduction(Machine, 1), Is.True);
            simulation.Step(.25);
            Reload(ref simulation, ref items, space);
            simulation.Step(2);
            Assert.That(Snapshot(simulation).Inventory.Count(Raw), Is.EqualTo(2));
            AssertOutput(simulation, items, individual, 1);
            var identities = Physical(items).Select(row => row.Id).ToArray();
            Reload(ref simulation, ref items, space);
            simulation.Step(2);
            AssertOutput(simulation, items, individual, 1);
            Assert.That(Physical(items).Select(row => row.Id), Is.EqualTo(identities));
            Assert.That(Snapshot(simulation).Inventory.Count(Raw), Is.EqualTo(2));
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void OutputAndStorageFilterAcceptEitherRegistrationOrder(bool itemFirst)
        {
            using var content = new Content(true);
            var simulation = Create(new Space(), out var items);
            if (itemFirst) content.RegisterItems(simulation);
            content.Blueprint.Register(simulation, content.Relations(simulation));
            if (!itemFirst) content.RegisterItems(simulation);
            Assert.That(simulation.Facilities.RequiresIdentity(Product), Is.True);
            var copy = Create(new Space(), out _);
            Assert.DoesNotThrow(() => simulation.CopyDefinitionsTo(copy));
            Assert.That(copy.Facilities.RequiresIdentity(Product), Is.True);
            Assert.That(simulation.TryRegisterItem("contract-excluded", Array.Empty<string>(), 1000, true), Is.True);
            Assert.That(simulation.Facilities.TryPlaceForSetup(Machine, content.Blueprint.Id, default, 0, out var reason), Is.True, reason);
            string container = IndividualContainerKey.Facility(Machine);
            Assert.That(items.TryCreate(container, Product, out var id), Is.True);
            Assert.That(items.TryRead(id, out var instance) && instance.Item == Product, Is.True);
            Assert.That(items.TryCreate(container, "contract-excluded", out _), Is.False);
        }

        [TestCase("input")]
        [TestCase("fluid")]
        [TestCase("construction")]
        [TestCase("fuel")]
        public static void IndividualItemsRemainInvalidCountedInputs(string relation)
        {
            using var content = new Content(true);
            var simulation = Create(new Space(), out _);
            content.RegisterItems(simulation);
            if (relation == "input") Edit(content.Recipe, data => SetAmount(data.FindProperty("inputs"), content.Output, 2));
            else if (relation == "fluid") Edit(content.Recipe, data =>
            {
                data.FindProperty("fluid").objectReferenceValue = content.Output;
                data.FindProperty("fluidUnits").intValue = 1;
            });
            else if (relation == "construction") Edit(content.Blueprint, data => SetAmount(data.FindProperty("materials"), content.Output, 1));
            else
            {
                var power = content.New<FacilityPowerSO>();
                Edit(power, data =>
                {
                    data.FindProperty("generation").intValue = 1;
                    data.FindProperty("fuel").objectReferenceValue = content.Output;
                    data.FindProperty("secondsPerFuel").floatValue = 2;
                });
                Edit(content.Blueprint, data =>
                {
                    var features = data.FindProperty("features");
                    int index = features.arraySize++;
                    features.GetArrayElementAtIndex(index).objectReferenceValue = power;
                });
            }
            Assert.That(() => content.Blueprint.Register(simulation, content.Relations(simulation)),
                Throws.ArgumentException.With.Message.Contains(Product));
            Assert.That(simulation.Facilities.Definitions.Any(row => row.Id == content.Blueprint.Id), Is.False);
        }

        [Test]
        public static void UnregisteredOutputAndStorageFilterAreRejected()
        {
            using var content = new Content(true);
            var simulation = Create(new Space(), out _);
            content.RegisterItems(simulation);
            Assert.That(() => content.Blueprint.Register(simulation, content.Relations(simulation, false)), Throws.ArgumentException);
            // Removing the filter still exercises the output reference's independent registration check.
            Edit(content.Inventory, data => data.FindProperty("allowedItems").arraySize = 0);
            Assert.That(() => content.Blueprint.Register(simulation, content.Relations(simulation, false)), Throws.ArgumentException);
        }

        private static FacilitySimulation Create(Space space, out ItemInstances items, bool staffed = false)
        {
            var simulation = new FacilitySimulation(space, _ => false, (_, _, _) => staffed);
            items = new ItemInstances(simulation.Facilities.RequiresIdentity);
            simulation.BindIndividualItems(items);
            return simulation;
        }
        private static void Reload(ref FacilitySimulation simulation, ref ItemInstances items, Space space, bool staffed = false)
        {
            var saved = JsonUtility.FromJson<FacilityCheckpoint>(JsonUtility.ToJson(simulation.Capture()));
            var savedItems = items.Capture();
            var restored = Create(space, out var restoredItems, staffed);
            simulation.CopyDefinitionsTo(restored);
            restored.Restore(saved, space.Grid, WorldCheckpoint.CurrentVersion);
            restoredItems.Restore(savedItems);
            simulation = restored;
            items = restoredItems;
        }
        private static FacilitySnapshot Snapshot(FacilitySimulation simulation)
        {
            Assert.That(simulation.Facilities.TryGetSnapshot(Machine, out var snapshot), Is.True);
            return snapshot;
        }
        private static List<ItemInstanceView> Physical(ItemInstances items)
        {
            var rows = new List<ItemInstanceView>();
            items.Collect(IndividualContainerKey.Facility(Machine), rows);
            return rows;
        }
        private static void AssertOutput(FacilitySimulation simulation, ItemInstances items, bool individual, int units)
        {
            Assert.That(Snapshot(simulation).Inventory.Count(Product), Is.EqualTo(individual ? 0 : units));
            Assert.That(Physical(items).Count, Is.EqualTo(individual ? units : 0));
            Assert.That(Physical(items).All(row => row.Item == Product && row.Condition == 1 && !row.Reserved), Is.True);
        }
        private static void Edit(Object target, Action<SerializedObject> change)
        {
            using var data = new SerializedObject(target);
            change(data);
            data.ApplyModifiedPropertiesWithoutUndo();
        }
        private static void SetAmount(SerializedProperty list, WorldItemSO item, int units)
        {
            list.arraySize = 1;
            list.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = item;
            list.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = units;
        }
        private sealed class Content : IDisposable
        {
            private readonly List<Object> objects = new();
            internal readonly WorldItemSO Input, Output;
            internal readonly FacilityRecipeSO Recipe;
            internal readonly FacilityInventorySO Inventory;
            internal readonly FacilityBlueprintSO Blueprint;
            internal Content(bool individual)
            {
                Input = New<WorldItemSO>(); Output = New<WorldItemSO>();
                Edit(Input, data => data.FindProperty("id").stringValue = Raw);
                Edit(Output, data =>
                {
                    data.FindProperty("id").stringValue = Product;
                    data.FindProperty("handling").enumValueIndex = individual ? 1 : 0;
                });
                Recipe = New<FacilityRecipeSO>();
                Edit(Recipe, data =>
                {
                    data.FindProperty("seconds").floatValue = 1;
                    SetAmount(data.FindProperty("inputs"), Input, 2);
                    SetAmount(data.FindProperty("outputs"), Output, 1);
                });
                Inventory = New<FacilityInventorySO>();
                Edit(Inventory, data =>
                {
                    data.FindProperty("transport").enumValueIndex = 0;
                    data.FindProperty("capacity").intValue = 8;
                    var allowed = data.FindProperty("allowedItems"); allowed.arraySize = 2;
                    allowed.GetArrayElementAtIndex(0).objectReferenceValue = Input;
                    allowed.GetArrayElementAtIndex(1).objectReferenceValue = Output;
                });
                Blueprint = New<FacilityBlueprintSO>();
                Edit(Blueprint, data =>
                {
                    data.FindProperty("id").stringValue = "contract-individual-maker";
                    data.FindProperty("buildSeconds").floatValue = 1;
                    SetAmount(data.FindProperty("materials"), Input, 1);
                    data.FindProperty("productionStaffing").enumValueIndex = 2;
                    var features = data.FindProperty("features"); features.arraySize = 2;
                    features.GetArrayElementAtIndex(0).objectReferenceValue = Inventory;
                    features.GetArrayElementAtIndex(1).objectReferenceValue = Recipe;
                });
            }
            internal T New<T>() where T : ScriptableObject { var value = ScriptableObject.CreateInstance<T>(); objects.Add(value); return value; }
            internal void RegisterItems(FacilitySimulation simulation)
            {
                foreach (var item in new[] { Input, Output })
                {
                    var compiled = item.Compile(_ => false);
                    Assert.That(simulation.TryRegisterItem(item.Id, compiled.tags, compiled.unitMassGrams, compiled.requiresIdentity), Is.True);
                }
            }
            internal ContentRelations Relations(FacilitySimulation simulation, bool includeOutput = true, CharacterPerformanceSO speed = null) => new(
                simulation.Facilities.AcceptsCountedItem, (_, _, _) => { }, includeOutput ? new() { Input, Output } : new() { Input },
                new(), new(), new(), new(), new(), new(), speed == null ? new() : new() { speed }, null);
            public void Dispose() { foreach (var value in objects) Object.DestroyImmediate(value); }
        }
        private sealed class Space : IFacilityWorld
        {
            private readonly WorldGridSimulation world = new(4, 1, new CellData(TerrainKind.Ground, CellArea.Interior), ContractFacilityContent.CompileGases());
            internal DungeonStory.World.Spatial.Grid Grid => world.Grid;
            public double WorkStepRemainder => 0;
            public double SimulatedWorkSeconds => 0;
            public bool CanIntroduceItem(string item, bool individual) => true;
            public bool HasEnvironmentChannel(string channel) => world.Environment.TryGetChannel(channel, out _);
            public bool RemoveRegisteredPlacement(string id, out GridChange change, out GridFailure failure) => world.TryRemove(id, out change, out failure);
            public bool CanPlace(PlacementRequest request, out GridFailure failure, bool allowResourceClearance = false) => world.Grid.CanPlace(request, out failure);
            public bool TryPlaceFootprint(PlacementRequest request, out GridChange change, out GridFailure failure, bool allowResourceClearance = false) => world.TryPlace(request, out change, out failure);
            public void Publish(GridChange change) { }
        }
    }
}
