using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class HexCampaignTests
    {
        public const string Scout = "육각 원정대", Fort = "fort:east-watch";
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        public static GridWorld NewGame(int seed)
        {
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset"));
            GridWorld world;
            try
            {
                // These existing travel fixtures issue their own missions, independently of campaign scheduling.
                using var settings=new SerializedObject(catalog);
                settings.FindProperty("campaignScenario").objectReferenceValue=null;
                settings.ApplyModifiedPropertiesWithoutUndo();
                world=catalog.CreateNewGame(12,9,new CellData(TerrainKind.Ground,CellArea.Interior),seed:seed);
            }
            finally { Object.DestroyImmediate(catalog); }
            Assert.That(world.Campaign.Region, Is.Not.Null);
            Assert.That(world.Construction.Workforce.TryAdd(Scout, new CellCoord(2, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(Scout), Is.True);
            return world;
        }
        public static void Verify()
        {
            var ground = new HexTerrain("ground", "Ground", 1, 1, true, 0x336633);
            var mixed = HexWorld.Generate(new HexWorldDefinition(5,2,1,"ground",new[] { ground },new[] {
                new HexSiteRule("goal","Capital",1,2,true), new HexSiteRule("outpost","Remote neutral site",4,5,false,false) }), 77);
            Assert.That(mixed.TryGetSite("outpost", out var far), Is.True);
            Assert.That(mixed.Home.DistanceTo(far.Cell), Is.InRange(4,5));
            Assert.That(HexWorld.Restore(mixed.Capture()).TryGetSite("outpost", out _), Is.True);

            foreach (int seed in new[] { 111, 222, 333 })
            {
                var world = NewGame(seed);
                var original = world.Campaign.Region;
                Assert.That(original.TryGetSite(original.Sites.Single(site => site.IsPrimary).Id, out var capital), Is.True);
                Assert.That(original.Home.DistanceTo(capital.Cell), Is.InRange(4, 6));
                var saved = ResidentNeedTests.Save(world);
                var differentStart = NewGame(seed + 1);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, differentStart, out var restored, out var error), Is.True, error);
                Assert.That(restored.Campaign.Region.Seed, Is.EqualTo(seed));
                Assert.That(restored.Campaign.Region.Cells.Select(c => (c.Cell, c.Terrain.Id)),
                    Is.EqualTo(original.Cells.Select(c => (c.Cell, c.Terrain.Id))));
                Assert.That(restored.Campaign.Region.Sites.Select(c => (c.Id, c.Cell)),
                    Is.EqualTo(original.Sites.Select(c => (c.Id, c.Cell))));
            }
            var travel = NewGame(111);
            Assert.That(travel.Campaign.TryDepart(Fort, new[] { Scout }, ExpeditionMode.Direct, out var reason), Is.True, reason);
            var first = travel.Campaign.TravelCell;
            Assert.That(travel.Campaign.TravelPath.Count, Is.GreaterThan(1));
            travel.Tick(.35, Air);
            Assert.That(travel.Campaign.TravelCell, Is.EqualTo(first));
            Assert.That(travel.Campaign.TravelFraction, Is.GreaterThan(0));
            travel = Reload(travel);
            Assert.That(travel.Campaign.TravelCell, Is.EqualTo(first));
            Assert.That(travel.Campaign.TravelFraction, Is.Zero, "Resume from the saved logical cell, without persisting interpolation or path buffers.");
            Assert.That(travel.Campaign.TryWithdraw(out reason), Is.True, reason);
            travel = Reload(travel);
            Until(travel, () => travel.Campaign.Phase == ExpeditionPhase.Home);
            Assert.That(travel.Campaign.CanDepart(Scout), Is.True);
            Assert.That(travel.Campaign.TryDepart(Fort, new[] { Scout }, ExpeditionMode.Direct, out reason), Is.True, reason);
            Until(travel, () => travel.Campaign.TravelCell != first);
            Assert.That(first.DistanceTo(travel.Campaign.TravelCell), Is.EqualTo(1));
            travel = Reload(travel);
            Until(travel, () => travel.Campaign.Phase == ExpeditionPhase.Siege);
            Assert.That(travel.Campaign.BattlefieldGrid, Is.Not.Null);
            Assert.That(travel.Campaign.TryWithdraw(out reason), Is.True, reason);
            travel.Tick(.2, Air);
            travel = Reload(travel);
            Until(travel, () => travel.Campaign.Phase == ExpeditionPhase.Home);
            var history = travel.Residents.GetRecentActivity(Scout).Where(e => e.KindId == "journal:expedition").ToArray();
            Assert.That(history.Where(e => e.Description.Contains("출발")).Sum(e => e.Count), Is.EqualTo(2));
            Assert.That(history.Where(e => e.Description.Contains("귀환")).Sum(e => e.Count), Is.EqualTo(2));
        }
        public static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var restored, out var error), Is.True, error);
            return restored;
        }
        private static void Until(GridWorld world, Func<bool> ready)
        {
            for (int i = 0; i < 2400 && !ready(); i++) world.Tick(.1, Air);
            Assert.That(ready(), Is.True, world.Campaign.Phase + " remaining " + world.Campaign.TravelRemaining);
        }
    }
}
