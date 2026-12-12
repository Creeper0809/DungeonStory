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
    internal static class NearbyHaulPriorityTests
    {
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);
        private const string Water = "drinking-water", A = "patient-a", Z = "patient-z";
        private static CellCoord At(int x) => new(x, 0);

        internal static void Verify()
        {
            SpareWaterFollowsDistanceThenTriage(-1, 1, .42, .32, Z, false);
            SpareWaterFollowsDistanceThenTriage(1, -1, .42, .32, Z, false);
            SpareWaterFollowsDistanceThenTriage(1, -1, .42, .42, A, false);
            SpareWaterFollowsDistanceThenTriage(-1, 2, .42, .32, A, false);
            SpareWaterFollowsDistanceThenTriage(-1, 1, .12, .07, A, true);
            OrdinaryHaulKeepsTheFirstEqualQuantityLine();
        }

        [TestCase(-1, 1, .42, .32, Z, false)]
        [TestCase(1, -1, .42, .32, Z, false)]
        [TestCase(1, -1, .42, .42, A, false)]
        [TestCase(-1, 2, .42, .32, A, false)]
        [TestCase(-1, 1, .12, .07, A, true)]
        public static void SpareWaterFollowsDistanceThenTriage(int offsetA, int offsetZ, double thirstA, double thirstZ, string expected,
            bool bothReachZero)
        {
            const int center = 14;
            const string first = "primary", nurse = "caregiver", store = "depot";
            var world = World();
            var patients = new[] { first, A, Z };
            Assert.That(world.Construction.TryAddSupply(store, At(2), 8, out var error), Is.True, error);
            var walking = new TraversalPolicy();
            Assert.That(world.Construction.Workforce.TryAdd(nurse, At(center), 2, walking), Is.True);
            Assert.That(world.Residents.TryEnroll(nurse), Is.True);
            foreach (string id in patients)
            {
                var cell = At(center + (id == first ? 0 : id == A ? offsetA : offsetZ));
                Assert.That(world.Facilities.TryPlaceForSetup("bed-" + id, "medical-bed", cell, 0, out error), Is.True, error);
                Assert.That(world.Construction.Workforce.TryAdd(id, cell, 2), Is.True);
                Assert.That(world.Residents.TryEnroll(id), Is.True);
                foreach (string leg in new[] { "leg:left", "leg:right" })
                {
                    Assert.That(world.Bodies.TryInjure(id, leg, 100), Is.True);
                    Assert.That(world.Bodies.TrySever(id, leg), Is.True);
                }
            }
            Until(() => patients.All(id => world.Medicine.TryReadRescue(id, out var care) &&
                care.Phase == RescuePhase.InBed && care.BedId == "bed-" + id), "Three conscious patients in the specified beds");
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            foreach (var actor in save.residents.actors)
                actor.needs.Single(n => n.id == ResidentNeedTests.Thirst).value =
                    actor.id == first ? .01 : actor.id == A ? thirstA : actor.id == Z ? thirstZ : 1;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out error), Is.True, error);
            world = restored;
            Assert.That(world.Construction.TryDepositSupply(store, Water, 2), Is.True);
            Until(() => world.Construction.SupplySnapshots.Single(s => s.Id == store).Inventory.Available(Water) == 1, "One primary serving reserved");
            Assert.That(world.Medicine.TryReadRescue(first, out var primary) && primary.RescuerId == nurse, Is.True);
            // Rescue planning precedes resident need progression in each .1 s work tick.
            // Observe the effective values the planner saw while the second glass was still on the shelf.
            double currentA = 0, currentZ = 0;
            int ticksToPickup = 0;
            while (!Collected() && ticksToPickup < 2000)
            {
                currentA = ResidentNeedTests.Read(world, A, ResidentNeedTests.Thirst);
                currentZ = ResidentNeedTests.Read(world, Z, ResidentNeedTests.Thirst);
                world.Tick(.1, Ambient);
                ticksToPickup++;
            }
            Assert.That(Collected(), Is.True, "Both glasses must leave the source on one trip.");
            var routeA = world.Navigation.FindPath(At(center), At(center + offsetA), walking);
            var routeZ = world.Navigation.FindPath(At(center), At(center + offsetZ), walking);
            string context = $"WARD_TRIAGE pickupAfterReservation={ticksToPickup * .1:F1}s A={currentA:F4}/{routeA.Cost} Z={currentZ:F4}/{routeZ.Cost} (satisfaction/path cost)";
            Assert.That(routeA.Status == PathStatus.Success && routeZ.Status == PathStatus.Success, Is.True, context);
            Assert.That(routeA.Cost.CompareTo(routeZ.Cost), Is.EqualTo(Math.Abs(offsetA).CompareTo(Math.Abs(offsetZ))), context);
            if (bothReachZero) Assert.That(currentA == 0 && currentZ == 0, Is.True, context);
            else
            {
                Assert.That(Math.Min(currentA, currentZ), Is.GreaterThan(0), context);
                Assert.That(currentA.CompareTo(currentZ), Is.EqualTo(thirstA.CompareTo(thirstZ)), context);
            }
            var stops = GridWorldPersistence.CaptureForSceneReload(world).medical.wardDeliveries.Single().stops;
            Assert.That(stops.Select(s => s.patient), Is.EqualTo(new[] { first, expected }), context);
            UnityEngine.Debug.Log(context + " extra=" + expected);
            Until(() => Drinks(first) + Drinks(expected) >= 2, "Both assigned patients physically drink");
            foreach (string id in patients) Assert.That(Drinks(id), Is.EqualTo(id == first || id == expected ? 1 : 0), id);
            Assert.That(world.Construction.SupplySnapshots.Sum(s => s.Inventory.Count(Water)) +
                world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(Water)) +
                world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(Water)), Is.Zero);

            int Drinks(string id) => world.Residents.GetRecentActivity(id).Where(e => e.KindId == "journal:drink").Sum(e => e.Count);
            bool Collected() => world.Construction.Workforce.TryReadWorker(nurse, out var helper) && helper.Bag.Count(Water) == 2;
            void Until(Func<bool> condition, string message)
            {
                for (int tick = 0; tick < 2000 && !condition(); tick++) world.Tick(.1, Ambient);
                Assert.That(condition(), Is.True, message);
            }
        }

        [Test]
        public static void OrdinaryHaulKeepsTheFirstEqualQuantityLine()
        {
            const string site = "equal-materials", store = "depot", worker = "worker";
            var world = World();
            var materials = new[] { new ConstructionMaterial(Water, 1), new ConstructionMaterial("wood", 1), new ConstructionMaterial("stone", 1) };
            Assert.That(world.Facilities.TryDefineTable(site, 1, 1, new BuildSpecification(1, materials)), Is.True);
            Assert.That(world.Construction.TryStart(site, site, At(13), 0, out var error), Is.True, error);
            Assert.That(world.Construction.TryAddSupply(store, At(2), 8, out error), Is.True, error);
            foreach (var material in materials) Assert.That(world.Construction.TryDepositSupply(store, material.item, 1), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd(worker, At(12), 2), Is.True);
            Assert.That(world.Construction.Workforce.SetExternalDispatch(worker, true), Is.True);
            Assert.That(world.Construction.Workforce.TryAssignSite(worker, site), Is.True);
            Assert.That(world.Construction.Workforce.AssignedUnits(site, Water), Is.EqualTo(1));
            Assert.That(world.Construction.Workforce.AssignedUnits(site, "wood"), Is.EqualTo(1));
            Assert.That(world.Construction.Workforce.AssignedUnits(site, "stone"), Is.Zero);
        }

        private static GridWorld World()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            return catalog.CreateWorld(24, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
        }
    }
}
