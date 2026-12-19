using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class FieldHaulDivisionTests
    {
        private const string Miner = "division-miner", Hauler = "division-hauler", Store = "division-store", Ore = "ore";
        private static readonly CellCoord First = new(6, 0), Second = new(7, 0);
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        [Test]
        public static void MinerDropsOreAndAnotherResidentStoresItAcrossJsonRestore()
        {
            var world = CreateWorld();
            var yielded = new HashSet<CellCoord>();
            Assert.That(TotalOre(world), Is.Zero);
            Until(() => Worker(world, Miner).Stage == ConstructionWorkerStage.Harvesting, "miner starts its assigned field work");
            for (int i = 0; i < 5; i++) Tick();
            var partial = GridWorldPersistence.CaptureForSceneReload(world).construction.harvestNodes
                .Single(n => n.cell.Coordinate == First).partialYield;
            Assert.That(partial, Is.GreaterThan(0).And.LessThan(2), "Restore an actually started cycle before it yields any ore.");
            world = Reload(world);
            Assert.That(TotalOre(world), Is.Zero);
            Assert.That(world.Residents.WorkPriority(Miner, ResidentWorkKinds.Harvesting), Is.EqualTo(1));
            Assert.That(world.Residents.WorkPriority(Miner, ResidentWorkKinds.Hauling), Is.Zero);
            Assert.That(world.Residents.WorkPriority(Hauler, ResidentWorkKinds.Harvesting), Is.Zero);
            Assert.That(world.Residents.WorkPriority(Hauler, ResidentWorkKinds.Hauling), Is.EqualTo(1));

            Until(() => yielded.Contains(First) && Worker(world, Hauler).Bag.Count(Ore) > 0 &&
                Worker(world, Miner).Stage == ConstructionWorkerStage.Harvesting && Worker(world, Miner).GroundPickupCell == Second,
                "another resident carries the first yield while the miner works the next block");
            int carried = Worker(world, Hauler).Bag.Count(Ore);
            Assert.That(carried, Is.GreaterThan(0));
            Assert.That(StoredOre(world), Is.Zero, "The loaded handoff must be observed before arrival at storage.");
            int beforeReload = TotalOre(world);
            world = Reload(world);
            Assert.That(Worker(world, Hauler).Bag.Count(Ore), Is.EqualTo(carried), "Restore the real loaded cargo.");
            Assert.That(TotalOre(world), Is.EqualTo(beforeReload));
            Until(() => StoredOre(world) == 4 && Worker(world, Hauler).Bag.Count(Ore) == 0 &&
                !world.Construction.Ground.TryReadNode(First, out _) && !world.Construction.Ground.TryReadNode(Second, out _),
                "the dedicated hauler stores both finite yields");
            Assert.That(yielded.Count, Is.EqualTo(2), "Each actual block transition is observed once across restoration.");
            Assert.That(world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(Ore)), Is.Zero);
            Assert.That(Worker(world, Miner).Bag.Count(Ore), Is.Zero);
            world = Reload(world);
            Assert.That(StoredOre(world), Is.EqualTo(4));
            for (int i = 0; i < 20; i++) Tick();
            Assert.That(StoredOre(world), Is.EqualTo(4), "Completed cycles must not reissue their yield after another restore.");

            void Tick()
            {
                bool firstPresent = world.Construction.Ground.TryReadNode(First, out _);
                bool secondPresent = world.Construction.Ground.TryReadNode(Second, out _);
                var minerBefore = Worker(world, Miner);
                world.Tick(.1, Ambient);
                ObserveDrop(First, firstPresent);
                ObserveDrop(Second, secondPresent);
                Assert.That(Worker(world, Miner).Bag.Count(Ore), Is.Zero, "The harvesting-only resident must leave ore for the hauler.");
                Assert.That(Worker(world, Miner).Stage, Is.Not.EqualTo(ConstructionWorkerStage.Returning), "An empty-handed miner has no cargo to return.");
                Assert.That(Worker(world, Hauler).Stage, Is.Not.EqualTo(ConstructionWorkerStage.Harvesting));
                int remaining = (world.Construction.Ground.TryReadNode(First, out var first) ? first.Units : 0) +
                    (world.Construction.Ground.TryReadNode(Second, out var second) ? second.Units : 0);
                Assert.That(TotalOre(world), Is.EqualTo(4 - remaining), "Physical ore is conserved across ground, cargo and storage.");

                void ObserveDrop(CellCoord target, bool wasPresent)
                {
                    if (!wasPresent || world.Construction.Ground.TryReadNode(target, out _)) return;
                    Assert.That(minerBefore.Stage, Is.EqualTo(ConstructionWorkerStage.Harvesting));
                    Assert.That(minerBefore.GroundPickupCell, Is.EqualTo(target));
                    Assert.That(yielded.Add(target), Is.True, "A completed block cannot produce twice.");
                    Assert.That(world.Construction.Ground.PileSnapshots.Single(p => p.Cell == target).Inventory.Count(Ore), Is.EqualTo(2),
                        "A completed block first hands its full yield to the public ground inventory.");
                }
            }

            void Until(Func<bool> done, string phase)
            {
                for (int i = 0; i < 600 && !done(); i++) Tick();
                Assert.That(done(), Is.True, phase + "; " + string.Join("; ", world.Construction.Workforce.WorkerSnapshots
                    .Select(w => $"{w.Id} {w.Cell} {w.Stage} bag={w.Bag.Count(Ore)} target={w.GroundPickupCell}")));
            }
        }

        private static GridWorld CreateWorld()
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset"));
            var routine = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(folder + "Daily resident routine.asset"));
            try
            {
                using (var settings = new SerializedObject(routine))
                {
                    ResidentNeedTests.HoldNeedsAtFraction(settings);
                    settings.FindProperty("workSeconds").floatValue = 120;
                    settings.FindProperty("freeSeconds").floatValue = 0;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var content = new SerializedObject(catalog))
                {
                    content.FindProperty("residentRoutine").objectReferenceValue = routine;
                    content.ApplyModifiedPropertiesWithoutUndo();
                }
                var air = new CellData(TerrainKind.Ground, CellArea.Exterior);
                var cells = Enumerable.Repeat(air, 20 * 3).ToArray();
                cells[First.X] = cells[Second.X] = new CellData(TerrainKind.Ground, CellArea.Blocked, isNaturalTerrain: true);
                var world = catalog.CreateWorld(20, 3, air, null, Array.Empty<BuilderProfileSO>(), initialCells: cells);
                Assert.That(world.Construction.TryAddSupply(Store, new CellCoord(0, 0), 32, out var reason), Is.True, reason);
                Assert.That(world.Construction.Ground.TryDefineHarvest("division:rock", Ore, 2, 8, excavatesTerrain: true), Is.True);
                Assert.That(world.Construction.Ground.TryDefineHarvest("division:slow-rock", Ore, 2, 24, excavatesTerrain: true), Is.True);
                foreach (var target in new[] { First, Second })
                {
                    Assert.That(world.Construction.Ground.TryAddNode(target, target == First ? "division:rock" : "division:slow-rock", 2), Is.True);
                    Assert.That(world.Construction.Ground.TryOrderHarvest(target, 2), Is.True);
                }
                foreach (string id in new[] { Miner, Hauler })
                {
                    Assert.That(world.Construction.Workforce.TryAdd(id, new CellCoord(id == Miner ? 5 : 0, 0), 4), Is.True);
                    Assert.That(world.Residents.TryEnroll(id), Is.True);
                    Assert.That(world.Residents.TrySetSchedule(id, 0, 24, ResidentScheduleSlot.Work), Is.True);
                    foreach (var work in world.Residents.WorkDefinitions)
                        Assert.That(world.Residents.TrySetWorkPriority(id, work.Id,
                            work.Id == (id == Miner ? ResidentWorkKinds.Harvesting : ResidentWorkKinds.Hauling) ? 1 : 0), Is.True);
                }
                return world;
            }
            finally { Object.DestroyImmediate(routine); Object.DestroyImmediate(catalog); }
        }

        private static ConstructionWorkerSnapshot Worker(GridWorld world, string id) =>
            world.Construction.Workforce.WorkerSnapshots.Single(w => w.Id == id);
        private static int StoredOre(GridWorld world) => world.Construction.SupplySnapshots.Single(s => s.Id == Store).Inventory.Count(Ore);
        private static int TotalOre(GridWorld world) => world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(Ore)) +
            world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(Ore)) +
            world.Construction.SupplySnapshots.Where(s => s.IsStockpile).Sum(s => s.Inventory.Count(Ore)) +
            world.Facilities.Snapshots.Sum(f => f.Inventory.Count(Ore));
        private static GridWorld Reload(GridWorld world)
        {
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var failure), Is.True, failure);
            return restored;
        }
    }
}
