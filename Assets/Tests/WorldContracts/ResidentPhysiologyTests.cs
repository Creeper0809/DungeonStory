using System;
using System.Linq;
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
    public static class ResidentPhysiologyTests
    {
        public static void Verify()
        {
            LocalHitIsStableAndOnlyChangesTheSelectedSlot();
            ConsciousnessAndMobilityRecoverAcrossDistinctThresholds();
            BloodLossRecoversAfterSaveAndMalformedStateIsRejected();
            WoundsAccumulateWithoutReapplyingLegacyDamageAtCapture();
        }

        private static GridWorld World() =>
            AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset")
                .CreateWorld(8, 1, new CellData(TerrainKind.Ground, CellArea.Interior));

        private static BodyVitals Vitals(GridWorld world, string id)
        {
            Assert.That(world.Bodies.TryReadVitals(id, out var state), Is.True, id);
            return state;
        }

        private static GridWorldSaveData Save(GridWorld world) =>
            JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));

        private static GridWorld Load(GridWorld world, GridWorldSaveData save)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out var error), Is.True, error);
            return loaded;
        }

        [Test]
        public static void LocalHitIsStableAndOnlyChangesTheSelectedSlot()
        {
            var world = World();
            Assert.That(world.TrySpawnActor("one", default), Is.True);
            Assert.That(world.TrySpawnActor("two", new CellCoord(1, 0)), Is.True);
            Assert.That(world.TryApplyCombatHitForSetup("one", 123u, .3, out var first), Is.True);
            Assert.That(world.TryApplyCombatHitForSetup("two", 123u, .3, out var second), Is.True);
            Assert.That(second.Id, Is.EqualTo(first.Id));
            Assert.That(second.Health, Is.EqualTo(first.Health).And.LessThan(first.MaxHealth));
            var one = Save(world).otherActors.Single(row => row.id == "one");
            Assert.That(one.body.parts.Single().slot, Is.EqualTo(first.Id));
            Assert.That(world.TryApplyCombatHitForSetup("one", 12u, double.NaN, out _), Is.False);
            Assert.That(world.TryApplyCombatHitForSetup("absent", 1u, 1, out _), Is.False);
        }

        [Test]
        public static void ConsciousnessAndMobilityRecoverAcrossDistinctThresholds()
        {
            var world = World();
            Assert.That(world.TrySpawnActor("walker", default), Is.True);
            Assert.That(world.Bodies.TryInjure("walker", "leg:left", 100), Is.True);
            Assert.That(world.Bodies.TryInjure("walker", "leg:right", 100), Is.True);
            Assert.That(Vitals(world, "walker").IsDowned, Is.True);
            Assert.That(Vitals(world, "walker").IsConscious, Is.True);
            Assert.That(world.Bodies.TryTreat("walker", "leg:left", 40), Is.True);
            var restored = Load(world, Save(world));
            Assert.That(Vitals(restored, "walker").IsDowned, Is.True, "20% walking remains below rise threshold");
            Assert.That(restored.Bodies.TryTreat("walker", "leg:left", 30), Is.True);
            Assert.That(Vitals(restored, "walker").IsDowned, Is.False);
            Assert.That(restored.Bodies.TryInjure("walker", "brain", 12), Is.True);
            Assert.That(Vitals(restored, "walker").IsConscious, Is.False);
            Assert.That(restored.Bodies.TryTreat("walker", "brain", 4), Is.True);
            restored = Load(restored, Save(restored));
            Assert.That(Vitals(restored, "walker").IsConscious, Is.False, "1/3 awareness is inside the hysteresis band");
            Assert.That(restored.Bodies.TryTreat("walker", "brain", 2), Is.True);
            Assert.That(Vitals(restored, "walker").IsConscious, Is.True);
            Assert.That(Vitals(restored, "walker").IsDowned, Is.True);

            Assert.That(world.TrySpawnActor("insect", new CellCoord(1, 0), "body:insect"), Is.True);
            Assert.That(world.Bodies.TrySever("insect", "leg:front:left"), Is.True);
            Assert.That(world.Bodies.TrySever("insect", "leg:front:right"), Is.True);
            Assert.That(Vitals(world, "insect").IsDowned, Is.False);
            Assert.That(world.Bodies.TryInjure("insect", "brain", 8), Is.True);
            Assert.That(Vitals(world, "insect").IsConscious, Is.False);
        }

        [Test]
        public static void BloodLossRecoversAfterSaveAndMalformedStateIsRejected()
        {
            var world = World();
            Assert.That(world.TrySpawnActor("patient", default), Is.True);
            string[] wounds = { "arm:left", "arm:right", "hand:left", "hand:right", "eye:left" };
            foreach (string slot in wounds)
            {
                Assert.That(world.Bodies.TryInjure("patient", slot, 100), Is.True);
                Assert.That(world.Bodies.TryTreat("patient", slot, 100), Is.True);
            }
            var state = Vitals(world, "patient");
            Assert.That(state.IsConscious, Is.False);
            Assert.That(state.BloodLoss, Is.EqualTo(.8).Within(1e-6));
            var save = Save(world);
            Assert.That(save.otherActors.Single().body.parts, Is.Empty);
            var restored = Load(world, save);
            restored.Tick(100, new EnvironmentStepInputs(20, 70));
            var recovered = Vitals(restored, "patient");
            Assert.That(recovered.IsConscious, Is.True);
            Assert.That(recovered.IsDowned, Is.False);
            Assert.That(recovered.BloodLoss, Is.EqualTo(.3).Within(1e-6));
            save.otherActors.Single().body.bloodLoss = 1.01;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out _, out _), Is.False);
            Assert.That(Vitals(world, "patient").IsConscious, Is.False);
        }

        [Test]
        public static void WoundsAccumulateWithoutReapplyingLegacyDamageAtCapture()
        {
            var population = new ActorPopulation();
            var plan = new BodyPlan("split", new[] { "sensor", "foot" }, new[] { "sensor", "foot" }, new[] { -1, -1 },
                new double[] { 10, 50 }, new[] { "sense", "walk" }, new double[] { 1, 1 },
                new[] { new double[] { 1, 0 }, new double[] { 0, 1 } }, physiology:
                new BodyPhysiologyRule(new[] { "sense" }, .1, .01, .25, .4, .45, .6, .1, .3));
            population.ConfigureBodies(new[] { plan }, "split", "walk");
            Assert.That(population.BeginVisit("legacy", () => default, false), Is.True);
            Assert.That(population.ApplyLegacyCombatWounds("legacy", .5), Is.True);
            Assert.That(population.Bodies.TryReadPart("legacy", "sensor", out var sensor), Is.True);
            Assert.That(sensor.Health, Is.EqualTo(5));
            Assert.That(population.TryApplyCombatHit("legacy", 10, .1, out var wound), Is.True);
            string untouched = wound.Id == "sensor" ? "foot" : "sensor";
            Assert.That(population.Bodies.TryReadPart("legacy", untouched, out var before), Is.True);
            Assert.That(population.TakeIntoCustody("legacy", () => default), Is.True);
            Assert.That(population.Bodies.TryReadPart("legacy", untouched, out var after), Is.True);
            Assert.That(after.Health, Is.EqualTo(before.Health));
            var noBodies = new ActorPopulation();
            Assert.That(noBodies.TrySpawn("visitor", default, null, out var visitor), Is.True);
            Assert.That(visitor.IsDowned, Is.False);
            Assert.That(noBodies.Bodies.TryReadVitals("visitor", out _), Is.False);
        }
    }
}
