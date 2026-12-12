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

namespace DungeonStory.Tests.WorldContracts
{
    public static class CharacterPerformanceTests
    {
        private const string Worker = "formula-worker";
        private const string Build = "proficiency:construction-engineering", Field = "proficiency:fieldwork";
        private const string BuildSpeed = "performance:work:construct:speed", BuildRisk = "performance:work:construct:accident";
        private const string Operate = "performance:work:operate:speed";
        private const double Tolerance = 1e-8;

        public static void Verify()
        {
            EveryOriginalFormulaIsQueryableForAnApprentice();
            InjuryAndPracticeAffectSpeedRiskAndQualityAcrossReload();
            WalkingUsesCurrentPracticeAfterCompletingAJob();
            ExperiencedCarrierKeepsItsLargerOreReservationThroughReload();
        }

        [Test]
        public static void EveryOriginalFormulaIsQueryableForAnApprentice()
        {
            var world = Start();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            const string source = "Assets/Resources/SO/V27/CharacterPerformance/Formulas";
            foreach (string guid in AssetDatabase.FindAssets("t:CharacterPerformanceFormulaDefinitionSO", new[] { source }))
            {
                var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(AssetDatabase.GUIDToAssetPath(guid));
                using var row = new SerializedObject(asset);
                string id = row.FindProperty("formulaId").stringValue;
                Assert.That(ids.Add(id), Is.True, id);
                string primary = ExampleContext(row.FindProperty("primaryProficiencyId").stringValue);
                string secondary = ExampleContext(row.FindProperty("secondaryProficiencyId").stringValue);
                if (primary == null && secondary == null)
                {
                    AssertValue(world, id, 1);
                    continue;
                }
                Assert.That(world.TryReadPerformance(Worker, id, out _), Is.False, id);
                Assert.That(world.TryReadPerformance(Worker, id, primary, secondary, out double value), Is.True, id);
                Assert.That(value, Is.EqualTo(1).Within(Tolerance), id);
            }
            Assert.That(ids.Count, Is.EqualTo(107));
            Assert.That(world.TryReadPerformance("missing-actor", BuildSpeed, out _), Is.False);
            Assert.That(world.TryReadPerformance(Worker, "performance:missing", out _), Is.False);
            Assert.That(world.TryReadPerformance(Worker, Operate, Build, null, out _), Is.False);
            Assert.That(world.TryReadPerformance(Worker, Operate, "proficiency:missing", Field, out _), Is.False);
        }

        internal static double SavedExperience(GridWorld world, string actor, string skill)
        {
            var row = GridWorldPersistence.CaptureForSceneReload(world).actorPractice.SingleOrDefault(p => p.actorId == actor);
            return row == null ? 0 : row.proficiencies.SingleOrDefault(p => p.id == skill).experience;
        }

        [Test]
        public static void InjuryAndPracticeAffectSpeedRiskAndQualityAcrossReload()
        {
            var scene = Start();
            // A v29 save carries experience on each worker, before practice moved to the actor.
            var saved = GridWorldPersistence.CaptureForSceneReload(scene);
            saved.version = 29;
            saved.actorPractice = null;
            saved.construction.workers[0].proficiencies = new[] {
                new SavedWorkProficiency { id = Build, experience = 400 },
                new SavedWorkProficiency { id = Field, experience = 100 }
            };
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, scene, out var world, out string error), Is.True, error);
            const double speed = (.8 * 1.05 + .2 * .95) / .85;
            const double risk = (.8 * 1 + .2 * 1.10) / 1.25;
            const double quality = (.8 * 58 + .2 * 40) / 25;
            AssertValue(world, BuildSpeed, speed);
            AssertValue(world, BuildRisk, risk);
            AssertValue(world, "performance:work:construct:quality", quality);
            Assert.That(world.TryReadPerformance(Worker, Operate, Field, Build, out double selected), Is.True);
            Assert.That(selected, Is.EqualTo((.8 * .95 + .2 * 1.05) / .85).Within(Tolerance));

            Assert.That(world.Bodies.TryInjure(Worker, "eye:left", 6), Is.True);
            AssertValue(world, BuildSpeed, .95 * speed);
            AssertValue(world, BuildRisk, risk / .95);
            Assert.That(world.Bodies.TryInjure(Worker, "hand:left", 12), Is.True);
            AssertValue(world, BuildSpeed, .625 * speed);
            AssertValue(world, BuildRisk, risk / .625);
            Assert.That(world.Bodies.TryInjure(Worker, "hand:right", 12), Is.True);
            Assert.That(world.TryReadPerformance(Worker, BuildRisk, out _), Is.False);
            var wounded = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(wounded.actorPractice, Has.Length.EqualTo(1));
            Assert.That(wounded.actorPractice[0].actorId, Is.EqualTo(Worker));
            Assert.That(wounded.actorPractice[0].proficiencies, Has.Length.EqualTo(2));
            Assert.That(wounded.construction.workers[0].proficiencies, Is.Null.Or.Empty);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(wounded, scene, out var restored, out error), Is.True, error);
            Assert.That(restored.TryReadPerformance(Worker, BuildSpeed, out _), Is.False);
            Assert.That(restored.Bodies.TryTreat(Worker, "hand:right", 12), Is.True);
            AssertValue(restored, BuildSpeed, .625 * speed);
            AssertValue(restored, BuildRisk, risk / .625);
        }

        [Test]
        public static void WalkingUsesCurrentPracticeAfterCompletingAJob()
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var catalog = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset"));
            try
            {
                using var settings = new SerializedObject(catalog);
                settings.FindProperty("movementSpeed").objectReferenceValue =
                    AssetDatabase.LoadAssetAtPath<CharacterPerformanceSO>(folder + "Construction speed.asset");
                settings.ApplyModifiedPropertiesWithoutUndo();
                var world = catalog.CreateWorld(24, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
                var air = new EnvironmentStepInputs(20, 70);
                var workforce = world.Construction.Workforce;
                Assert.That(workforce.TryAdd(Worker, new CellCoord(0, 0), 4), Is.True);
                Assert.That(workforce.SetExternalDispatch(Worker, true), Is.True);
                var build = new BuildSpecification(new[] { new ConstructionStage("assembly", 8, Array.Empty<ConstructionMaterial>()) });
                Assert.That(world.Facilities.TryDefineTable("training-table", 1, 1, build), Is.True);
                void StartJob(string site, int cell)
                {
                    Assert.That(world.Construction.TryStart(site, "training-table", new CellCoord(cell, 0), 0, out var reason), Is.True, reason);
                    Assert.That(workforce.TryAssignSite(Worker, site), Is.True);
                }
                double Position()
                {
                    Assert.That(workforce.TryReadWorker(Worker, out var worker), Is.True);
                    return worker.Cell.X + ((worker.NextCell?.X ?? worker.Cell.X) - worker.Cell.X) * worker.TravelFraction;
                }
                void WalkAt(double speed)
                {
                    double before = Position();
                    world.Tick(.1, air);
                    Assert.That(Position() - before, Is.EqualTo(.1 * speed).Within(1e-6));
                }
                StartJob("practice-site", 5);
                WalkAt(1);
                for (int i = 0; i < 180 && !world.Facilities.TryGetSnapshot("practice-site", out _); i++)
                    world.Tick(.1, air);
                Assert.That(world.Facilities.TryGetSnapshot("practice-site", out _), Is.True);
                StartJob("next-site", 18);
                Assert.That(world.TryReadPerformance(Worker, BuildSpeed, out var trained), Is.True);
                Assert.That(trained, Is.GreaterThan(1));
                WalkAt(trained);
                Assert.That(world.Bodies.TryInjure(Worker, "hand:left", 12), Is.True);
                WalkAt(.625 * trained);
                settings.FindProperty("movementSpeed").objectReferenceValue =
                    AssetDatabase.LoadAssetAtPath<CharacterPerformanceSO>(folder + "Performance/performance_work_operate_speed.asset");
                settings.ApplyModifiedPropertiesWithoutUndo();
                Assert.Throws<ArgumentException>(() => catalog.CreateWorld(2, 1, new CellData(TerrainKind.Ground, CellArea.Interior)));
            }
            finally { UnityEngine.Object.DestroyImmediate(catalog); }
        }

        [Test]
        public static void ExperiencedCarrierKeepsItsLargerOreReservationThroughReload()
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var catalog = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset"));
            try
            {
                using var settings = new SerializedObject(catalog);
                settings.FindProperty("carryingLimit").objectReferenceValue =
                    AssetDatabase.LoadAssetAtPath<CharacterPerformanceSO>(folder + "Construction speed.asset");
                settings.ApplyModifiedPropertiesWithoutUndo();
                var scene = catalog.CreateWorld(20, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
                Assert.That(scene.Construction.Workforce.TryAdd(Worker, new CellCoord(1, 0), 12), Is.True);
                Assert.That(scene.Bodies.TryInjure(Worker, "hand:left", 12), Is.True);
                AssertValue(scene, BuildSpeed, .625); // An apprentice fits three 2 kg ore units.
                var trained = GridWorldPersistence.CaptureForSceneReload(scene);
                trained.actorPractice = new[] { new SavedActorPractice { actorId = Worker,
                    proficiencies = new[] { new SavedWorkProficiency { id = Build, experience = 400 } } } };
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(trained, scene, out var world, out var error), Is.True, error);
                Assert.That(world.Construction.TryAddSupply("ore-store", new CellCoord(15, 0), 8, out error), Is.True, error);
                Assert.That(world.Construction.Ground.TryDrop(new CellCoord(7, 0), "ore", 4), Is.True);
                var air = new EnvironmentStepInputs(20, 70);
                world.Tick(.1, air);
                var inFlight = GridWorldPersistence.CaptureForSceneReload(world);
                Assert.That(inFlight.construction.workers[0].units, Is.EqualTo(4));
                Assert.That(inFlight.construction.workers[0].stage, Is.EqualTo((int)ConstructionWorkerStage.GroundPickup));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(inFlight, scene, out var restored, out error), Is.True, error);
                var resumed = GridWorldPersistence.CaptureForSceneReload(restored).construction.workers[0];
                Assert.That(resumed.units, Is.EqualTo(4));
                Assert.That(resumed.stage, Is.EqualTo((int)ConstructionWorkerStage.GroundPickup));
                for (int i = 0; i < 450 && restored.Construction.SupplySnapshots[0].Inventory.Count("ore") == 0; i++)
                    restored.Tick(.1, air);
                Assert.That(restored.Construction.SupplySnapshots[0].Inventory.Count("ore"), Is.EqualTo(4));
            }
            finally { UnityEngine.Object.DestroyImmediate(catalog); }
        }

        private static GridWorld Start()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            Assert.That(catalog, Is.Not.Null);
            var world = catalog.CreateWorld(8, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
            Assert.That(world.Construction.Workforce.TryAdd(Worker, new CellCoord(1, 0), 4), Is.True);
            return world;
        }

        private static string ExampleContext(string skill) => skill switch
        {
            "selector:active-combat" or "selector:higher-combat" => "proficiency:melee-combat",
            "selector:facility-primary" => Build,
            "selector:facility-secondary" => Field,
            "selector:rune-scholarship" => "proficiency:scholarship",
            _ => null
        };

        private static void AssertValue(GridWorld world, string id, double expected)
        {
            Assert.That(world.TryReadPerformance(Worker, id, out double value), Is.True, id);
            Assert.That(value, Is.EqualTo(expected).Within(Tolerance), id);
        }
    }
}
