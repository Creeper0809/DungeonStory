using DungeonStory.World.Authoring;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class RaidPlanContractTests
    {
        [Test]
        public static void PreparationSurvivesReloadAndKeepsCommerceOpenUntilApproach()
        {
            var world = LocalDefenseWorld();
            Assert.That(world.Facilities.TryPlaceForSetup("store", "warehouse", new CellCoord(6, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem("store", "wood", 4), Is.True);
            Assert.That(world.Defense.TryPlanRaid("warehouse-raid", "store", "invader:scout", new CellCoord(0, 0), 2, 8, 5, out reason), Is.True, reason);
            Assert.That(world.Defense.TryReadPlan(out var first), Is.True);
            Assert.That(first.PlanId, Is.GreaterThan(0));
            Assert.That(first.Approaching, Is.True);
            Assert.That(world.Defense.RaidInProgress, Is.False);
            Assert.That(world.Shops.IsEvacuating, Is.False);
            Assert.That(world.Defense.TryScheduleRaid("warehouse-raid", "store", "invader:scout", new CellCoord(0, 0), 1, 1, out _), Is.False);
            world.Tick(2, new EnvironmentStepInputs(20, 70));
            world = Reload(world);
            Assert.That(world.Defense.TryReadPlan(out var restored), Is.True);
            Assert.That(restored.PlanId, Is.EqualTo(first.PlanId));
            Assert.That(restored.PreparationRemaining, Is.EqualTo(3).Within(1e-8));
            Assert.That(restored.Planned, Is.EqualTo(2));
            Assert.That(world.Defense.Entered, Is.Zero);
            Assert.That(world.Defense.RaidInProgress, Is.False);
            Assert.That(world.Shops.IsEvacuating, Is.False);
            world.Tick(3, new EnvironmentStepInputs(20, 70));
            Assert.That(world.Defense.TryReadPlan(out var active), Is.True);
            Assert.That(active.PlanId, Is.EqualTo(first.PlanId));
            Assert.That(active.Approaching, Is.False);
            Assert.That(world.Defense.RaidInProgress, Is.True);
            Assert.That(world.Shops.IsEvacuating, Is.True);
            Assert.That(world.Defense.Entered, Is.EqualTo(1));
        }

        [TestCase(-1)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        public static void InvalidPreparationDoesNotCreateAPlan(double seconds)
        {
            var world = LocalDefenseWorld();
            Assert.That(world.Defense.TryPlanRaid("warehouse-raid", "store", "invader:scout", new CellCoord(0, 0), 2, 8, seconds, out var reason), Is.False);
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
            Assert.That(world.Defense.TryReadPlan(out _), Is.False);
            Assert.That(world.Shops.IsEvacuating, Is.False);
        }

        private static GridWorld LocalDefenseWorld() =>
            AssetDatabase.LoadAssetAtPath<DungeonStory.World.Content.WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset")
                .CreateWorld(12,9,new CellData(TerrainKind.Ground,CellArea.Interior));

        private static GridWorld Reload(GridWorld world)
        {
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            var roundTrip = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(saved));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(roundTrip, world, out var restored, out var reason), Is.True, reason);
            return restored;
        }
    }
}
