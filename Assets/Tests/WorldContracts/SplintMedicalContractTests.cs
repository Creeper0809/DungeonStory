using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class SplintMedicalContractTests
    {
        private const string Doctor = "splint-doctor", Patient = "splint-care-patient", Hand = "hand:left", Store = "splint-stock";
        private const string Fit = "treatment:fit-splint", Remove = "treatment:remove-splint", Item = "item:splint";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        public static void Verify()
        {
            CancelledFittingReleasesTheRealComponentWithoutApplyingASplint();
            FittingResumesFromSavedWorkConsumesOneComponentAndRecordsOneCompletion();
        }

        private static GridWorld World()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var world = catalog.CreateWorld(12, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
            Assert.That(world.Construction.Workforce.TryAdd(Doctor, new CellCoord(4, 0), 4), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd(Patient, new CellCoord(5, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(Patient), Is.True);
            Assert.That(world.Bodies.TryInjure(Patient, Hand, 10), Is.True);
            Assert.That(world.Construction.TryAddSupply(Store, new CellCoord(3, 0), 2, out var reason), Is.True, reason);
            return world;
        }

        private static int Stock(GridWorld world) => world.Construction.SupplySnapshots.Single(s => s.Id == Store).Inventory.Count(Item);
        private static int Available(GridWorld world) => world.Construction.SupplySnapshots.Single(s => s.Id == Store).Inventory.Available(Item);
        private static int Completions(GridWorld world, string label) => world.Residents.GetRecentActivity(Patient).Count(e => e.Description.Contains(label + " 완료"));

        private static double Health(GridWorld world, bool splinted)
        {
            Assert.That(world.Bodies.TryReadPart(Patient, Hand, out var part), Is.True);
            Assert.That(part.Splinted, Is.EqualTo(splinted));
            return part.Health;
        }

        private static void Start(GridWorld world, string procedure, string supply)
        {
            Assert.That(world.Medicine.TryStart(procedure, Doctor, Patient, Hand, supply, out var reason), Is.True, reason);
        }

        private static double BeginWork(GridWorld world)
        {
            world.Tick(.1, Air);
            Assert.That(world.Medicine.TryRead(Patient, out var treatment), Is.True);
            Assert.That(treatment.Progress, Is.GreaterThan(0).And.LessThan(1));
            return treatment.Progress;
        }

        private static void Finish(GridWorld world)
        {
            for (int i = 0; i < 80 && world.Medicine.TryRead(Patient, out _); i++) world.Tick(.1, Air);
            Assert.That(world.Medicine.TryRead(Patient, out _), Is.False);
        }

        private static GridWorld Reload(GridWorld world)
        {
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
            return restored;
        }

        [Test]
        public static void CancelledFittingReleasesTheRealComponentWithoutApplyingASplint()
        {
            var world = World();
            double health = Health(world, false);
            Assert.That(world.Medicine.TryStart(Fit, Doctor, Patient, Hand, Store, out _), Is.False);
            Assert.That(world.Construction.TryDepositSupply(Store, Item, 1), Is.True);
            Start(world, Fit, Store);
            BeginWork(world);
            Assert.That(Stock(world), Is.EqualTo(1));
            Assert.That(Available(world), Is.Zero);
            Assert.That(world.Construction.TryWithdrawSupply(Store, Item, 1), Is.False);
            Assert.That(world.Medicine.TryCancel(Patient), Is.True);
            Assert.That(world.Medicine.TryCancel(Patient), Is.False);
            Assert.That(world.Medicine.TryRead(Patient, out _), Is.False);
            Assert.That(Stock(world), Is.EqualTo(1));
            Assert.That(Available(world), Is.EqualTo(1));
            Assert.That(Health(world, false), Is.EqualTo(health));
            Assert.That(Completions(world, "부목 고정"), Is.Zero);
            // The released component and both participants can be used by a new real treatment.
            Start(world, Fit, Store);
            Finish(world);
            Assert.That(Health(world, true), Is.EqualTo(health));
            Assert.That(Stock(world), Is.Zero);
            Assert.That(Completions(world, "부목 고정"), Is.EqualTo(1));
        }

        [Test]
        public static void FittingResumesFromSavedWorkConsumesOneComponentAndRecordsOneCompletion()
        {
            var world = World();
            double health = Health(world, false);
            Assert.That(world.Construction.TryDepositSupply(Store, Item, 1), Is.True);
            Start(world, Fit, Store);
            Assert.That(world.Medicine.TryStart(Fit, Doctor, Patient, Hand, Store, out _), Is.False);
            double progress = BeginWork(world);
            Assert.That(Health(world, false), Is.EqualTo(health));
            world = Reload(world);
            Assert.That(world.Medicine.TryRead(Patient, out var resumed), Is.True);
            Assert.That(resumed.Progress, Is.EqualTo(progress).Within(1e-9));
            Assert.That(Stock(world), Is.EqualTo(1));
            Assert.That(Available(world), Is.Zero);
            Assert.That(Completions(world, "부목 고정"), Is.Zero);
            Finish(world);
            Assert.That(Stock(world), Is.Zero);
            Assert.That(Health(world, true), Is.EqualTo(health));
            Assert.That(Completions(world, "부목 고정"), Is.EqualTo(1));
            world = Reload(world);
            Assert.That(Health(world, true), Is.EqualTo(health));
            Assert.That(Stock(world), Is.Zero);
            Assert.That(Completions(world, "부목 고정"), Is.EqualTo(1));
            Assert.That(world.Construction.TryDepositSupply(Store, Item, 1), Is.True);
            Assert.That(world.Medicine.TryStart(Fit, Doctor, Patient, Hand, Store, out _), Is.False);
            Assert.That(Stock(world), Is.EqualTo(1));
            Start(world, Remove, null);
            Finish(world);
            Assert.That(Health(world, false), Is.EqualTo(health));
            Assert.That(Stock(world), Is.EqualTo(1), "Removing a splint neither consumes nor manufactures a component.");
            Assert.That(Completions(world, "부목 제거"), Is.EqualTo(1));
            Assert.That(Completions(world, "부목 고정"), Is.EqualTo(1));
            world = Reload(world);
            Assert.That(Health(world, false), Is.EqualTo(health));
            Assert.That(Completions(world, "부목 제거"), Is.EqualTo(1));
        }
    }
}
