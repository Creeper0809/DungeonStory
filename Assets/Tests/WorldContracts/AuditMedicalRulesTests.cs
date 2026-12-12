using System;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public static class AuditMedicalRulesTests
    {
        private const string Doctor = "audit-doctor", Patient = "audit-patient", Stock = "audit-stock";
        private const string Dressing = "item:wound-dressing", Procedure = "treatment:wound-dressing";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);
        private static CellCoord At(int x) => new(x, 0);

        public static void Verify()
        {
            ManualCareReservesAuthoredQuantityAcrossCancelAndReload(1);
            ManualCareReservesAuthoredQuantityAcrossCancelAndReload(2);
            FieldCareCarriesTwoDressingsAcrossReload(false);
            FieldCareCarriesTwoDressingsAcrossReload(true);
            WaypointScratchRejectsReentryAndPreservesReturnedPaths();
            NavigationRoutesTests.CheapestWaypointRespectsDirectionAndLiveEntryConditions();
        }

        [TestCase(1)]
        [TestCase(2)]
        public static void ManualCareReservesAuthoredQuantityAcrossCancelAndReload(int count)
        {
            // count=1 leaves the new authoring field untouched, as in existing content/saves.
            var world = World(count);
            // Health history belongs to enrolled character profiles.
            Assert.That(world.Residents.TryEnroll(Doctor), Is.True);
            Assert.That(world.Residents.TryEnroll(Patient), Is.True);
            Assert.That(world.Medicine.Procedures.Single(p => p.Id == Procedure).RequiredItemCount, Is.EqualTo(count));
            Assert.That(world.Bodies.TryInjure(Patient, "hand:left", 20), Is.True);
            var choices = new System.Collections.Generic.List<string>();
            Assert.That(world.Construction.TryDepositSupply(Stock, Dressing, Math.Max(1, count - 1)), Is.True);
            if (count > 1)
            {
                world.Medicine.ReadSupplyChoices(Procedure, Doctor, choices);
                Assert.That(choices, Is.Empty);
                Assert.That(world.Medicine.CanStart(Procedure, Doctor, Patient, "hand:left", Stock, out _), Is.False);
                Assert.That(world.Medicine.TryStart(Procedure, Doctor, Patient, "hand:left", Stock, out _), Is.False);
                Assert.That(world.Construction.TryDepositSupply(Stock, Dressing, 1), Is.True);
            }
            world.Medicine.ReadSupplyChoices(Procedure, Doctor, choices);
            Assert.That(choices, Is.EqualTo(new[] { Stock }));
            Assert.That(world.Medicine.TryStart(Procedure, Doctor, Patient, "hand:left", Stock, out var error), Is.True, error);
            Assert.That(world.Construction.TryWithdrawSupply(Stock, Dressing, 1), Is.False);
            world = Reload(world);
            Assert.That(world.Construction.TryWithdrawSupply(Stock, Dressing, 1), Is.False);
            Assert.That(world.Medicine.TryCancel(Patient), Is.True);
            Assert.That(world.Medicine.TryCancel(Patient), Is.False);
            Assert.That(PhysicalUnits(world), Is.EqualTo(count));
            Assert.That(world.Construction.SupplySnapshots.Single(s => s.Id == Stock).Inventory.Available(Dressing), Is.EqualTo(count));
            Assert.That(Completed(world, Patient), Is.Zero);
            Assert.That(world.Medicine.TryStart(Procedure, Doctor, Patient, "hand:left", Stock, out error), Is.True, error);
            world.Tick(.1, Ambient);
            world = Reload(world);
            for (int i = 0; i < 100 && world.Medicine.TryRead(Patient, out _); i++) world.Tick(.1, Ambient);
            Assert.That(world.Medicine.TryRead(Patient, out _), Is.False);
            Assert.That(PhysicalUnits(world), Is.Zero);
            Assert.That(Completed(world, Patient), Is.EqualTo(1));
            Assert.That(Completed(world, Doctor), Is.EqualTo(1));
            world = Reload(world);
            world.Tick(1, Ambient);
            Assert.That(Completed(world, Patient), Is.EqualTo(1));
            Assert.That(PhysicalUnits(world), Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void FieldCareCarriesTwoDressingsAcrossReload(bool interrupt)
        {
            const string remote = "audit-remote";
            var world = World(2);
            Assert.That(world.Facilities.TryPlaceForSetup(remote, "warehouse", At(11), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryDepositItem(remote, Dressing, 1), Is.True);
            Assert.That(world.Residents.TryEnroll(Doctor), Is.True);
            Assert.That(world.Residents.TryEnroll(Patient), Is.True);
            Collapse(Patient);
            world.Tick(.1, Ambient);
            Assert.That(world.Medicine.TryReadRescue(Patient, out var rescue), Is.True);
            Assert.That(rescue.RescuerId, Is.Null, "One dressing cannot reserve a two-unit procedure.");
            Assert.That(world.Facilities.TryDepositItem(remote, Dressing, 1), Is.True);
            Until(() => world.Medicine.TryReadRescue(Patient, out rescue) && rescue.RescuerId == Doctor,
                "Field aid should reserve both dressings.");
            Assert.That(Worker().Bag.Count(Dressing), Is.Zero);
            Assert.That(world.Construction.TryWithdrawSupply(remote, Dressing, 1), Is.False);
            world = Reload(world);
            Assert.That(world.Construction.TryWithdrawSupply(remote, Dressing, 1), Is.False);
            Until(() => Worker().Bag.Count(Dressing) == 2, "The responder should collect both units together.");
            Assert.That(PhysicalUnits(world), Is.EqualTo(2));
            world = Reload(world);
            Assert.That(Worker().Bag.Count(Dressing), Is.EqualTo(2));
            if (interrupt)
            {
                Collapse(Doctor);
                world.Tick(.1, Ambient);
                world = Reload(world);
                world.Tick(1, Ambient);
                Assert.That(PhysicalUnits(world), Is.EqualTo(2));
                Assert.That(Completed(world, Patient), Is.Zero);
                Assert.That(Completed(world, Doctor), Is.Zero);
                return;
            }
            Until(() => world.Medicine.TryRead(Patient, out var order) && order.ClinicianId == Doctor,
                "The responder should reserve the two carried units for treatment.");
            world = Reload(world);
            Assert.That(world.Medicine.TryRead(Patient, out _), Is.True);
            Until(() => Completed(world, Patient) == 1, "Field care should finish once.");
            Assert.That(PhysicalUnits(world), Is.Zero);
            Assert.That(Completed(world, Doctor), Is.EqualTo(1));
            world = Reload(world);
            world.Tick(1, Ambient);
            Assert.That(PhysicalUnits(world), Is.Zero);
            Assert.That(Completed(world, Patient), Is.EqualTo(1));

            ConstructionWorkerSnapshot Worker()
            {
                Assert.That(world.Construction.Workforce.TryReadWorker(Doctor, out var worker), Is.True);
                return worker;
            }
            void Collapse(string id)
            {
                Assert.That(world.Bodies.TryInjure(id, "leg:left", 100), Is.True);
                Assert.That(world.Bodies.TryInjure(id, "leg:right", 100), Is.True);
            }
            void Until(Func<bool> condition, string message)
            {
                for (int i = 0; i < 400 && !condition(); i++) world.Tick(.1, Ambient);
                Assert.That(condition(), Is.True, message);
            }
        }

        [Test]
        public static void WaypointScratchRejectsReentryAndPreservesReturnedPaths()
        {
            var world = new WorldGridSimulation(7, 1, new CellData(TerrainKind.Ground, CellArea.Interior),
                new[] { new GasDefinition(EnvironmentChannels.Smoke, .1f, 1) });
            var nav = world.Navigation;
            var policy = new TraversalPolicy();
            var stops = new[] { At(4), At(2), At(1), At(2) };
            var path = nav.FindPath(At(0), At(6), policy);
            var original = path.Steps.ToArray();
            Assert.Throws<InvalidOperationException>(() => nav.FindNearest(At(0), policy, cell =>
            {
                nav.CheapestWaypoint(At(0), At(6), policy, stops);
                return false;
            }, out _));
            for (int i = 0; i < 8; i++)
            {
                Assert.That(nav.CheapestWaypoint(At(0), At(6), policy, stops), Is.Zero, "The earliest tied candidate wins.");
                Assert.That(nav.CheapestWaypoint(At(0), At(6), policy, new[] { At(-1), At(8), At(-2) }), Is.EqualTo(-1));
                Assert.That(path.Cost, Is.EqualTo(600));
                Assert.That(path.Steps, Is.EqualTo(original), "Later scratch searches must preserve returned paths.");
            }
        }

        private static GridWorld World(int count)
        {
            var catalog = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(
                "Assets/Settings/World/SandboxContent/WorldCatalog.asset"));
            UnityEngine.Object operation = null;
            try
            {
                using var data = new SerializedObject(catalog);
                var procedures = data.FindProperty("surgeries");
                for (int i = 0; i < procedures.arraySize; i++)
                {
                    var entry = procedures.GetArrayElementAtIndex(i);
                    using var authored = new SerializedObject(entry.objectReferenceValue);
                    if (authored.FindProperty("id").stringValue != Procedure) continue;
                    operation = UnityEngine.Object.Instantiate(entry.objectReferenceValue);
                    using var changed = new SerializedObject(operation);
                    if (count != 1) changed.FindProperty("requiredItemCount").intValue = count;
                    changed.FindProperty("baseSuccess").doubleValue = 1;
                    changed.ApplyModifiedPropertiesWithoutUndo();
                    entry.objectReferenceValue = operation;
                    break;
                }
                Assert.That(operation, Is.Not.Null);
                data.ApplyModifiedPropertiesWithoutUndo();
                var world = catalog.CreateWorld(14, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
                Assert.That(world.Construction.Workforce.TryAdd(Doctor, At(4), 4), Is.True);
                Assert.That(world.Construction.Workforce.TryAdd(Patient, At(5), 4), Is.True);
                Assert.That(world.Construction.TryAddSupply(Stock, At(3), 8, out var error), Is.True, error);
                return world;
            }
            finally
            {
                if (operation) UnityEngine.Object.DestroyImmediate(operation);
                UnityEngine.Object.DestroyImmediate(catalog);
            }
        }

        private static int PhysicalUnits(GridWorld world) => world.Construction.SupplySnapshots.Sum(s => s.Inventory.Count(Dressing)) +
            world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(Dressing)) +
            world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(Dressing));
        private static int Completed(GridWorld world, string id) => world.Residents.GetRecentActivity(id)
            .Where(e => e.Description.Contains(world.Medicine.Procedures.Single(p => p.Id == Procedure).Label + " 완료")).Sum(e => e.Count);
        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(GridWorldPersistence.CaptureForSceneReload(world),
                world, out var restored, out var error), Is.True, error);
            return restored;
        }
    }
}
