using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Persistence;
using DungeonStory.World.Research;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class CoreResearchProgressionContractTests
    {
        private static ResearchDefinition Project(string id, string[] before = null, string[] facilities = null, string tag = "core") =>
            new(id, id, 2, before ?? Array.Empty<string>(), facilities ?? Array.Empty<string>(), Array.Empty<ResearchRecipeTarget>(),
                Array.Empty<ResearchMaterialRequirement>(), new[] { tag });
        [Test]
        public static void StageEntryRequiresRealCompletionAndSharedUnlocksUseEitherPath()
        {
            var definitions = new[] { Project("basic", facilities: new[] { "bed" }), Project("upgrade", new[] { "basic" }), Project("medicine", facilities: new[] { "bed", "lab" }, tag: "lab") };
            var stages = new ResearchProgressionDefinition("primitive", new[] {
                new ResearchStageDefinition("primitive", "원시", null, null, new[] { "basic", "upgrade" }),
                new ResearchStageDefinition("iron", "철기", "primitive", "upgrade", new[] { "medicine" }) });
            int records = 0;
            ResearchSimulation Create() { var simulation = new ResearchSimulation(() => true, () => 2,
                i => new ResearchBench(i == 0 ? "core" : "lab", 1, new[] { i == 0 ? "core" : "lab" }), (_, _) => 1, (_, _, _) => { }, (_, _) => records++);
                simulation.Configure(definitions, "speed", stages); return simulation; }
            var game = Create(); var work = (IResidentStationWork)game;
            Assert.That(game.Research.TryGrantUnlock("reward", "upgrade", out _), Is.True);
            Assert.That(game.Research.TryGrantUnlock("reward2", "medicine", out _), Is.True);
            Assert.That(game.Research.CurrentStage.Id, Is.EqualTo("primitive"));
            Assert.That(game.Research.HasKnowledge("medicine"), Is.False);
            Assert.That(game.IsFacilityUnlocked("lab"), Is.False);
            Assert.That(game.Research.TryQueueAt("medicine", "lab", out _), Is.False);
            Assert.That(game.Research.TryQueueAt("basic", "lab", out _), Is.False);
            Assert.That(game.Research.TryQueueAt("basic", "core", out _), Is.True);
            Finish();
            Assert.That(game.IsFacilityUnlocked("bed"), Is.True, "The basic path opens a target also offered by later medicine.");
            Assert.That(game.Research.TryQueueAt("upgrade", "core", out _), Is.True); Finish();
            Assert.That(game.Research.CurrentStage.Id, Is.EqualTo("iron"));
            Assert.That(game.Research.HasKnowledge("medicine"), Is.True);
            Assert.That(game.IsFacilityUnlocked("lab"), Is.True);
            var saved = game.Capture(); var restored = Create(); restored.Restore(saved, Array.Empty<SavedResident>(), _ => false);
            Assert.That(restored.Research.CurrentStage.Id, Is.EqualTo("iron"));
            Assert.That(records, Is.EqualTo(2), "Restoring completed research does not replay activity records.");
            void Finish()
            {
                Assert.That(work.TryClaimStation("person", ResidentWorkKinds.Research, _ => true), Is.True);
                work.ReportPresence("person", "core", new CellCoord(0, 0)); game.Advance(2);
            }
        }
        [Test]
        public static void StageAuthoringRejectsSelfGatingAndDisconnectedStages()
        {
            var a = new ResearchStageDefinition("a", "A", null, null, new[] { "basic" });
            var b = new ResearchStageDefinition("b", "B", "a", "upgrade", new[] { "upgrade" });
            Assert.Throws<ArgumentException>(() => new ResearchProgressionDefinition("a", new[] { a, b }).Bind(new[] { Project("basic"), Project("upgrade") }));
            Assert.Throws<ArgumentException>(() => new ResearchProgressionDefinition("a", new[] { a, new ResearchStageDefinition("b", "B", "missing", "upgrade", Array.Empty<string>()) }));
        }
        [Test]
        public static void RepeatedRoleQueriesAndResearchTicksAllocateNothingAfterWarmup()
        {
            var tags = Array.AsReadOnly(new[] { "core" });
            var game = new ResearchSimulation(() => true, () => 1, _ => new ResearchBench("core", 1, tags),
                (_, _) => 1, (_, _, _) => { }, (_, _) => { });
            game.Configure(new[] { new ResearchDefinition("long", "Long research", 1000000, Array.Empty<string>(), Array.Empty<string>(),
                Array.Empty<ResearchRecipeTarget>(), Array.Empty<ResearchMaterialRequirement>(), new[] { "core" }) }, "speed");
            Assert.That(game.Research.TryQueueAt("long", "core", out _), Is.True);
            var work = (IResidentStationWork)game;
            for (int i = 0; i < 100; i++) _ = work.HasStationWork;
            long before = GC.GetAllocatedBytesForCurrentThread();
            int ready = 0;
            for (int i = 0; i < 10000; i++) if (work.HasStationWork) ready++;
            long queries = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(ready, Is.EqualTo(10000)); Assert.That(queries, Is.Zero);
            Assert.That(work.TryClaimStation("worker", ResidentWorkKinds.Research, _ => true), Is.True);
            work.ReportPresence("worker", "core", new CellCoord(0, 0));
            for (int i = 0; i < 100; i++) game.Advance(.01);
            before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++) game.Advance(.01);
            long ticks = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(ticks, Is.Zero);
            TestContext.Progress.WriteLine("CORE_RESEARCH allocation after warmup: 10000 ready queries=" + queries + "B; 10000 active ticks=" + ticks + "B. Domain-only Editor diagnostic, not Player frame timing.");
        }
        [Test]
        public static void UnavailableMaterialStationReleasesOnlyItsRequestAndLeavesRestorableUnpaidProgress()
        {
            var delivery = new DeliveryProbe();
            var simulation = new ResearchSimulation(() => true, () => 1, _ => new ResearchBench("station", 1),
                (_, _) => 1, (_, _, _) => { }, (_, _) => { }, delivery: delivery);
            var project = new ResearchDefinition("material", "Material research", 10, Array.Empty<string>(), Array.Empty<string>(),
                Array.Empty<ResearchRecipeTarget>(), new[] { new ResearchMaterialRequirement("wood", "Wood", 2) }, submission: ResearchMaterialSubmission.AtStation);
            simulation.Configure(new[] { project }, "speed");
            Assert.That(simulation.Research.TryQueueAt("material", "station", out _), Is.True);
            Assert.That(delivery.Requests, Is.EqualTo(1));
            simulation.StationUnavailable("other"); Assert.That(delivery.Releases, Is.Zero);
            simulation.StationUnavailable("station");
            Assert.That(delivery.Releases, Is.EqualTo(1)); Assert.That(simulation.Research.Queue, Is.Empty);
            Assert.That(simulation.Research.TryRead("material", out var view) && !view.MaterialSubmitted && view.Work == 0, Is.True);
            var saved = simulation.Capture();
            var restored = new ResearchSimulation(() => true, () => 0, _ => default, (_, _) => 1, (_, _, _) => { }, (_, _) => { }, delivery: delivery);
            restored.Configure(new[] { project }, "speed");
            Assert.DoesNotThrow(() => restored.Restore(saved, Array.Empty<SavedResident>(), _ => false));
            Assert.That(restored.Research.Queue, Is.Empty); Assert.That(delivery.Releases, Is.EqualTo(1));
        }
        private sealed class DeliveryProbe : IResearchMaterialDelivery
        {
            internal int Requests, Releases;
            public bool CanPrepare(string owner, string station, System.Collections.Generic.IReadOnlyList<ResearchMaterialRequirement> rows, out string reason) { reason = null; return true; }
            public void Require(string owner, string station, System.Collections.Generic.IReadOnlyList<ResearchMaterialRequirement> rows) => Requests++;
            public void Release(string owner, string station) => Releases++;
            public bool CanSubmit(string station, System.Collections.Generic.IReadOnlyList<ResearchMaterialRequirement> rows, out ResearchMaterialRequirement missing) { missing = rows[0]; return false; }
            public bool TrySubmit(string owner, string station, System.Collections.Generic.IReadOnlyList<ResearchMaterialRequirement> rows, out ResearchMaterialRequirement missing) { missing = rows[0]; return false; }
        }
        [Test]
        public static void CancellationDuringCarryingRestoresAndReturnsAllUnpaidMaterials()
        {
            using var fixture = new PhysicalFixture(); var world = fixture.Create();
            Assert.That(world.Facilities.TryPlaceForSetup("core", "dungeon-stone", new CellCoord(3, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryAddSupply("supply", new CellCoord(14, 0), 16, out reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("supply", "wood", 3), Is.True);
            Assert.That(world.Construction.TryDepositSupply("supply", "stone", 2), Is.True);
            Assert.That(world.Research.TryQueueAt("physical", "core", out reason), Is.True, reason);
            Assert.That(world.Construction.Workforce.TryAdd("hauler", new CellCoord(13, 0), 2), Is.True);
            Until(() => world.Construction.Workforce.WorkerSnapshots.Any(w => w.Bag.CountedTotal > 0));
            Assert.That(world.Research.TryRemove("physical"), Is.True);
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out reason), Is.True, reason); world = restored;
            Until(() => world.Construction.Workforce.WorkerSnapshots.All(w => w.Bag.CountedTotal == 0));
            Assert.That(world.Facilities.TryGetSnapshot("core", out var core), Is.True);
            var stock = world.Construction.SupplySnapshots.Single(s => s.Id == "supply").Inventory;
            Assert.That(stock.Count("wood") + core.Inventory.Count("wood"), Is.EqualTo(3));
            Assert.That(stock.Count("stone") + core.Inventory.Count("stone"), Is.EqualTo(2));
            Assert.That(world.Research.Queue, Is.Empty); Assert.That(world.Research.CompletionLog, Is.Empty);
            Assert.That(world.Research.TryRead("physical", out var state) && !state.MaterialSubmitted, Is.True);
            Assert.That(world.Research.TryQueueAt("physical", "core", out reason), Is.True, reason);
            void Until(Func<bool> ready)
            { for (int i = 0; i < 1200 && !ready(); i++) world.Tick(.1, new DungeonStory.World.Environment.EnvironmentStepInputs(20, 70)); Assert.That(ready(), Is.True); }
        }
        [Test]
        public static void RealHaulingRestoresPendingDestinationAndSubmissionSurvivesCancellation()
        {
            using var fixture = new PhysicalFixture(); var world = fixture.Create();
            Assert.That(world.Facilities.TryPlaceForSetup("core", "dungeon-stone", new CellCoord(3, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryRequestStock("core", "wood", 1), Is.True);
            Assert.That(world.Construction.TryAddSupply("supply", new CellCoord(14, 0), 16, out reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("supply", "wood", 3), Is.True);
            Assert.That(world.Construction.TryDepositSupply("supply", "stone", 2), Is.True);
            Assert.That(world.Research.TryQueueAt("physical", "core", out reason), Is.True, reason);
            Assert.That(world.Construction.SupplySnapshots.Single(s => s.Id == "supply").Inventory.CountedTotal, Is.EqualTo(5), "Queueing must not consume remote inventory.");
            Assert.That(world.Facilities.RequestedStock("core", "wood"), Is.EqualTo(3));
            Assert.That(world.Construction.Workforce.TryAdd("hauler", new CellCoord(13, 0), 2), Is.True);
            Until(() => world.Construction.Workforce.WorkerSnapshots.Any(w => w.Bag.CountedTotal > 0));
            RoundTrip();
            Assert.That(world.Research.TryRead("physical", out var pending) && pending.MaterialStationId == "core" && !pending.MaterialSubmitted, Is.True);
            Until(() => world.Facilities.TryGetSnapshot("core", out var stock) && stock.Inventory.Count("wood") == 3 && stock.Inventory.Count("stone") == 2);
            Assert.That(world.Research.TryRemove("physical"), Is.True);
            Assert.That(world.Facilities.RequestedStock("core", "wood"), Is.EqualTo(1), "Cancel only the feature request; preserve user policy.");
            Assert.That(world.Facilities.RequestedStock("core", "stone"), Is.Zero);
            Assert.That(world.Research.TryQueueAt("physical", "core", out reason), Is.True, reason);
            Assert.That(world.Residents.TryEnroll("hauler"), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority("hauler", ResidentWorkKinds.Research, 1), Is.True);
            Until(() => world.Research.TryRead("physical", out var state) && state.MaterialSubmitted);
            Assert.That(world.Facilities.TryGetSnapshot("core", out var used) && used.Inventory.CountedTotal == 0, Is.True);
            Assert.That(world.Research.TryRemove("physical"), Is.True);
            for (int i = 0; i < 10; i++) Tick();
            RoundTrip();
            Assert.That(world.Research.TryQueueAt("physical", "core", out reason), Is.True, reason);
            Until(() => world.Research.TryRead("physical", out var state) && state.IsCompleted);
            RoundTrip();
            Assert.That(world.Research.CompletionLog.Count, Is.EqualTo(1));
            Assert.That(world.Facilities.TryGetSnapshot("core", out var final) && final.Inventory.CountedTotal == 0, Is.True);
            void Tick() => world.Tick(.1, new DungeonStory.World.Environment.EnvironmentStepInputs(20, 70));
            void Until(Func<bool> ready) { for (int i = 0; i < 1800 && !ready(); i++) Tick(); Assert.That(ready(), Is.True); }
            void RoundTrip()
            { var save = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world))); Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out reason), Is.True, reason); world = restored; }
        }
        private sealed class PhysicalFixture : IDisposable
        {
            private readonly WorldContentCatalogSO catalog;
            private readonly ResearchCatalogSO research;
            private readonly ResearchProjectSO project;
            internal PhysicalFixture()
            {
                catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset"));
                using var content = new SerializedObject(catalog);
                var facilities = content.FindProperty("facilities");
                facilities.GetArrayElementAtIndex(facilities.arraySize++).objectReferenceValue = AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>("Assets/Settings/World/Demo/DemoDungeonStone.asset");
                research = Object.Instantiate((ResearchCatalogSO)content.FindProperty("research").objectReferenceValue);
                project = ScriptableObject.CreateInstance<ResearchProjectSO>();
                using (var data = new SerializedObject(project))
                {
                    data.FindProperty("id").stringValue = "physical"; data.FindProperty("label").stringValue = "현장 연구"; data.FindProperty("requiredWork").doubleValue = 30;
                    data.FindProperty("materialSubmission").enumValueIndex = (int)ResearchMaterialSubmission.AtStation;
                    var samples = data.FindProperty("samples"); samples.arraySize = 2;
                    for (int i = 0; i < 2; i++)
                    {
                        var row = samples.GetArrayElementAtIndex(i);
                        row.FindPropertyRelative("item").objectReferenceValue = AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/" + (i == 0 ? "Wood" : "Stone") + ".asset");
                        row.FindPropertyRelative("units").intValue = i == 0 ? 3 : 2;
                    }
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(research))
                { data.FindProperty("projects").arraySize = 1; data.FindProperty("projects").GetArrayElementAtIndex(0).objectReferenceValue = project; data.FindProperty("progression").objectReferenceValue = null; data.ApplyModifiedPropertiesWithoutUndo(); }
                content.FindProperty("research").objectReferenceValue = research; content.FindProperty("cultivation").objectReferenceValue = null; content.FindProperty("quests").objectReferenceValue = null; content.FindProperty("diningCulture").objectReferenceValue = null;
                content.ApplyModifiedPropertiesWithoutUndo();
            }
            internal GridWorld Create() => catalog.CreateWorld(20, 5, new CellData(TerrainKind.Ground, CellArea.Interior));
            public void Dispose() { Object.DestroyImmediate(project); Object.DestroyImmediate(research); Object.DestroyImmediate(catalog); }
        }
    }
}
