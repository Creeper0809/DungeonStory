using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public static class BodyAgingContractTests
    {
        private const string Human = "aging-carrier";
        private const string Walking = "capacity:walking";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        public static void Verify()
        {
            CrossingAnAuthoredBirthdayChangesCapacityAndLogsOnceAcrossReload();
            LegacyAgeStartsAtThePlanDefaultAndInvalidAgeLeavesTheLiveWorldAlone();
        }

        private static GridWorld World()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(
                "Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var world = catalog.CreateWorld(12, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
            Assert.That(world.Construction.Workforce.TryAdd(Human, new CellCoord(1, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(Human), Is.True);
            return world;
        }

        private static int StageEvents(GridWorld world) =>
            world.Residents.GetRecentActivity(Human).Count(activity => activity.Description.Contains("노년"));

        [Test]
        public static void CrossingAnAuthoredBirthdayChangesCapacityAndLogsOnceAcrossReload()
        {
            var world = World();
            var checkpoint = GridWorldPersistence.CaptureForSceneReload(world);
            var body = checkpoint.construction.workers.Single(w => w.id == Human).body;
            Assert.That(body.hasAge, Is.True);
            Assert.That(body.ageYears, Is.EqualTo(18));
            body.ageYears = 55 - 1d / 21600;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint, world, out var restored, out var error), Is.True, error);
            Assert.That(restored.Bodies.TryReadAge(Human, out var age), Is.True);
            Assert.That(age.Stage, Is.EqualTo("성년"));
            Assert.That(restored.Bodies.TryReadCapacity(Human, Walking, out double walking), Is.True);
            Assert.That(walking, Is.EqualTo(1));
            restored.Tick(2, Air);
            Assert.That(restored.Bodies.TryReadAge(Human, out age), Is.True);
            Assert.That(age.Years, Is.GreaterThan(55));
            Assert.That(age.Stage, Is.EqualTo("노년"));
            Assert.That(restored.Bodies.TryReadCapacity(Human, Walking, out walking), Is.True);
            Assert.That(walking, Is.EqualTo(.95).Within(1e-8));
            Assert.That(StageEvents(restored), Is.EqualTo(1));
            Assert.That(restored.Bodies.TryInjure(Human, "leg:left", 50), Is.True);
            Assert.That(restored.Bodies.TryReadCapacity(Human, Walking, out walking), Is.True);
            Assert.That(walking, Is.EqualTo(.75 * .95).Within(1e-8));
            var older = GridWorldPersistence.CaptureForSceneReload(restored);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(older, world, out var resumed, out error), Is.True, error);
            resumed.Tick(.2, Air);
            Assert.That(StageEvents(resumed), Is.EqualTo(1));
            Assert.That(resumed.Bodies.TryReadCapacity(Human, Walking, out double after), Is.True);
            Assert.That(after, Is.EqualTo(walking).Within(1e-8));
        }

        [Test]
        public static void LegacyAgeStartsAtThePlanDefaultAndInvalidAgeLeavesTheLiveWorldAlone()
        {
            var world = World();
            var snapshot = GridWorldPersistence.CaptureForSceneReload(world);
            var body = snapshot.construction.workers.Single(w => w.id == Human).body;
            body.hasAge = false;
            body.ageYears = 0;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(snapshot, world, out var legacy, out var reason), Is.True, reason);
            Assert.That(legacy.Bodies.TryReadAge(Human, out var age), Is.True);
            Assert.That(age.Years, Is.EqualTo(18));
            body.hasAge = true;
            body.ageYears = -1;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(snapshot, world, out var invalid, out _), Is.False);
            Assert.That(invalid, Is.Null);
            Assert.That(world.Bodies.TryReadAge(Human, out age), Is.True);
            Assert.That(age.Years, Is.EqualTo(18));
            Assert.That(world.TrySpawnActor("insect", new CellCoord(3, 0), "body:insect"), Is.True);
            Assert.That(world.Bodies.TryReadAge("insect", out _), Is.False);
        }
    }
}
