using System;
using System.Linq;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Research;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ResearchPowerParityTests
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        public static void Verify()
        {
            PoweredBenchesPauseResumeAndRestoreWithoutStaleRates();
            ResearchOperatingTimeUsesAcceptedWorkAndPreservesPoweredClaims();
            WorkAvailabilityAndClaimsUseTheSameCurrentBenchEligibility();
        }

        [Test]
        public static void WorkAvailabilityAndClaimsUseTheSameCurrentBenchEligibility()
        {
            var benches = new[] { new ResearchBench("west", 0), new ResearchBench("east", 0) };
            var simulation = new ResearchSimulation(() => true, () => benches.Length, i => benches[i],
                (_, _) => 1, (_, _, _) => { }, (_, _) => { });
            simulation.Configure(new[] { Definition("one"), Definition("two") }, null);
            var work = (IResidentStationWork)simulation;
            Assert.That(simulation.Research.TryQueue("one", out var error), Is.True, error);
            Assert.That(simulation.Research.TryQueue("two", out error), Is.True, error);
            Assert.That(work.HasStationWork, Is.False);
            Assert.That(work.TryClaimStation("first", ResidentWorkKinds.Research, _ => true), Is.False);

            benches[1] = new ResearchBench("east", .25);
            Assert.That(work.HasStationWork, Is.True);
            Assert.That(work.TryClaimStation("first", ResidentWorkKinds.Research, _ => true), Is.True);
            Assert.That(simulation.HoldsAssignment("first", "east"), Is.True);
            Assert.That(work.HasStationWork, Is.False, "Only the already claimed bench has power.");
            benches[1] = new ResearchBench("east", 0);
            benches[0] = new ResearchBench("west", .5);
            Assert.That(work.HasStationWork, Is.True, "An outage at the occupied bench does not hide other work.");
            Assert.That(work.TryClaimStation("first", ResidentWorkKinds.Research, _ => true), Is.True);
            Assert.That(simulation.HoldsAssignment("first", "east"), Is.True, "Existing claims survive an outage.");
            Assert.That(work.TryClaimStation("second", ResidentWorkKinds.Research, _ => false), Is.False);
            Assert.That(work.HasStationWork, Is.True, "A failed route must not consume a candidate.");
            Assert.That(work.TryClaimStation("second", ResidentWorkKinds.Research, _ => true), Is.True);
            Assert.That(simulation.HoldsAssignment("second", "west"), Is.True);
            Assert.That(work.HasStationWork, Is.False);
            work.ReportPresence("first", "east", new CellCoord(0, 0));
            simulation.Advance(1);
            Assert.That(simulation.Research.TryRead("one", out var paused), Is.True);
            Assert.That(paused.Work, Is.Zero);
        }

        [Test]
        public static void PoweredBenchesPauseResumeAndRestoreWithoutStaleRates()
        {
            var catalog = UnityEngine.Object.Instantiate(Asset<WorldContentCatalogSO>("WorldCatalog"));
            var powered = UnityEngine.Object.Instantiate(Asset<FacilityBlueprintSO>("Research bench"));
            var generator = UnityEngine.Object.Instantiate(powered);
            var source = ScriptableObject.CreateInstance<FacilityPowerSO>();
            try
            {
                using (var edit = new SerializedObject(powered))
                {
                    edit.FindProperty("id").stringValue = "powered-research";
                    var features = edit.FindProperty("features");
                    int index = features.arraySize++;
                    features.GetArrayElementAtIndex(index).objectReferenceValue = Asset<FacilityPowerSO>("MachinePower");
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var edit = new SerializedObject(source))
                {
                    edit.FindProperty("generation").intValue = 1;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var edit = new SerializedObject(generator))
                {
                    edit.FindProperty("id").stringValue = "research-power-source";
                    var features = edit.FindProperty("features");
                    features.arraySize = 1;
                    features.GetArrayElementAtIndex(0).objectReferenceValue = source;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var edit = new SerializedObject(catalog))
                {
                    var facilities = edit.FindProperty("facilities");
                    int index = facilities.arraySize;
                    facilities.arraySize += 2;
                    facilities.GetArrayElementAtIndex(index).objectReferenceValue = powered;
                    facilities.GetArrayElementAtIndex(index + 1).objectReferenceValue = generator;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                // All three definitions share the authored 3x2 bench footprint.
                var world = catalog.CreateWorld(9, 3, new CellData(TerrainKind.Ground, CellArea.Interior));
                Place("powered", "powered-research", 3);
                Place("manual", "research-bench", 6);
                double credited = 0;
                var simulation = Create();
                var duties = (IResidentStationWork)simulation;
                Assert.That(simulation.Research.TryQueue("project:powered", out var queueError), Is.True, queueError);
                Assert.That(duties.TryClaimStation("worker:powered", ResidentWorkKinds.Research, id => id == "powered"), Is.False);
                Place("source", "research-power-source", 0);
                world.Tick(.1, Air);
                Assert.That(duties.TryClaimStation("worker:powered", ResidentWorkKinds.Research, id => id == "powered"), Is.True);
                duties.ReportPresence("worker:powered", "powered", new CellCoord(0, 0));
                Assert.That(world.TryRemove("source", out _, out _), Is.True);
                QueueAndClaim("project:manual", "worker:manual", "manual");
                Step();
                Assert.That(world.Facilities.TryGetSnapshot("powered", out var poweredState), Is.True);
                Assert.That(poweredState.Definition.Demand, Is.EqualTo(2));
                Assert.That(poweredState.PowerFraction, Is.Zero);
                Assert.That(Work("project:powered"), Is.Zero);
                Assert.That(Work("project:manual"), Is.GreaterThan(0));
                double manualRate = Work("project:manual");
                Assert.That(credited, Is.EqualTo(manualRate).Within(1e-8));
                Place("source", "research-power-source", 0);
                Step();
                Assert.That(world.Facilities.TryGetSnapshot("powered", out poweredState), Is.True);
                Assert.That(poweredState.PowerFraction, Is.EqualTo(.5f));
                Assert.That(Work("project:powered"), Is.EqualTo(manualRate * .5).Within(1e-8));
                double progress = Work("project:powered");
                Assert.That(world.TryRemove("source", out _, out _), Is.True);
                double beforeOutage = credited;
                Step();
                Assert.That(credited - beforeOutage, Is.EqualTo(manualRate).Within(1e-8));
                Assert.That(Work("project:powered"), Is.EqualTo(progress));

                var researchSave = simulation.Capture();
                var save = GridWorldPersistence.CaptureForSceneReload(world);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out var reason), Is.True, reason);
                world = loaded;
                simulation = Create();
                duties = simulation;
                simulation.Restore(researchSave, new[] {
                    new SavedResident { id = "worker:powered", stationWorkKind = ResidentWorkKinds.Research },
                    new SavedResident { id = "worker:manual", stationWorkKind = ResidentWorkKinds.Research }
                }, _ => false);
                duties.ReportPresence("worker:powered", "powered", new CellCoord(3, 0));
                duties.ReportPresence("worker:manual", "manual", new CellCoord(6, 0));
                Step();
                Assert.That(Work("project:powered"), Is.EqualTo(progress));
                Place("source", "research-power-source", 0);
                Step();
                Assert.That(Work("project:powered"), Is.EqualTo(progress + manualRate * .5).Within(1e-8));
                Assert.That(world.TryRemove("powered", out _, out _), Is.True);
                progress = Work("project:powered");
                Step();
                Assert.That(Work("project:powered"), Is.EqualTo(progress));
                Assert.That(simulation.HoldsAssignment("worker:powered", null), Is.False);
                Assert.That(Enumerable.Range(0, world.Facilities.ResearchStationCount).Any(i => world.Facilities.ReadResearchStation(i).Id == "powered"), Is.False);

                void Place(string id, string definition, int x) =>
                    Assert.That(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x, 0), 0, out var error), Is.True, error);
                void Step() { world.Tick(.1, Air); simulation.Advance(1); }
                double Work(string project)
                {
                    Assert.That(simulation.Research.TryRead(project, out var row), Is.True);
                    return row.Work;
                }
                void QueueAndClaim(string project, string worker, string station)
                {
                    Assert.That(simulation.Research.TryQueue(project, out var error), Is.True, error);
                    Assert.That(duties.TryClaimStation(worker, ResidentWorkKinds.Research, id => id == station), Is.True);
                    duties.ReportPresence(worker, station, new CellCoord(0, 0));
                }
                ResearchSimulation Create()
                {
                    var result = new ResearchSimulation(() => true,
                        () => world.Facilities.ResearchStationCount,
                        index => {
                            var station = world.Facilities.ReadResearchStation(index);
                            return new ResearchBench(station.Id, station.WorkRate);
                        }, (_, _) => 1, (_, _, accepted) => credited += accepted, (_, _) => { });
                    result.Configure(new[] { Definition("project:powered"), Definition("project:manual") }, null);
                    return result;
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(source);
                UnityEngine.Object.DestroyImmediate(generator);
                UnityEngine.Object.DestroyImmediate(powered);
                UnityEngine.Object.DestroyImmediate(catalog);
            }
        }

        [Test]
        public static void ResearchOperatingTimeUsesAcceptedWorkAndPreservesPoweredClaims()
        {
            double availableRate = 0, operatingSeconds = 0, credited = 0;
            var simulation = new ResearchSimulation(() => true, () => 1,
                _ => new ResearchBench("bench", availableRate), (_, _) => 2,
                (_, _, accepted) => credited += accepted, (_, _) => { },
                (station, seconds) => { Assert.That(station, Is.EqualTo("bench")); operatingSeconds += seconds; });
            simulation.Configure(new[] {
                new ResearchDefinition("project", "project", 5, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<ResearchRecipeTarget>())
            }, null);
            var duties = (IResidentStationWork)simulation;
            Assert.That(simulation.Research.TryQueue("project", out var reason), Is.True, reason);
            Assert.That(duties.TryClaimStation("worker", ResidentWorkKinds.Research, _ => true), Is.False);
            availableRate = 2;
            Assert.That(duties.TryClaimStation("worker", ResidentWorkKinds.Research, _ => true), Is.True);
            simulation.Advance(1);
            Assert.That(operatingSeconds, Is.Zero, "Travel must not emit operating outputs.");
            duties.ReportPresence("worker", "bench", new CellCoord(0, 0));
            simulation.Advance(1);
            Assert.That(credited, Is.EqualTo(4));
            Assert.That(operatingSeconds, Is.EqualTo(1));
            availableRate = 0;
            simulation.Advance(1);
            Assert.That(simulation.HoldsAssignment("worker", "bench"), Is.True);
            Assert.That(credited, Is.EqualTo(4));
            Assert.That(operatingSeconds, Is.EqualTo(1));
            availableRate = 2;
            simulation.Advance(1);
            Assert.That(credited, Is.EqualTo(5));
            Assert.That(operatingSeconds, Is.EqualTo(1.25));
            simulation.Advance(1);
            Assert.That(operatingSeconds, Is.EqualTo(1.25));
        }

        private static ResearchDefinition Definition(string id) =>
            new(id, id, 100, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<ResearchRecipeTarget>());
        private static T Asset<T>(string name) where T : ScriptableObject =>
            AssetDatabase.LoadAssetAtPath<T>(Folder + name + ".asset") ?? throw new InvalidOperationException(name);
    }
}
