using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class RegionalWorldContractTests
    {
        [Test] public void SharedRegionalFixtureRetainsOtherRoomResistanceAcrossReload() =>
            CampaignWorldTests.FullControlCannotCaptureWhileASeparateRoomStillHasResistanceEvenAfterReload();

        [Test] public void SharedRegionalFixtureReleasesARejectedMusterReservation() =>
            CampaignWorldTests.MusterRejectsOverbookingAndReleasesWhenTravelRefuses();

        private const string Actor = "지역 원정 검사", Store = "regional-store";
        private static readonly CellData Cell = new(TerrainKind.Ground, CellArea.Interior);
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        private readonly List<UnityEngine.Object> content = new();
        private static WorldContentCatalogSO Catalog() => AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
        [TearDown] public void Cleanup() { foreach (var value in content) UnityEngine.Object.DestroyImmediate(value); content.Clear(); }
        private static void Prepare(GridWorld world)
        {
            Assert.That(world.Construction.Workforce.TryAdd(Actor, new CellCoord(2, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(Actor), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup(Store, "warehouse", new CellCoord(5, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem(Store, "wood", 2), Is.True);
        }
        private static void CheckLocalStock(GridWorld world)
        {
            Assert.That(world.Facilities.TryGetSnapshot(Store, out var store), Is.True);
            Assert.That(store.Inventory.Count("wood"), Is.EqualTo(2));
            Assert.That(store.Inventory.Available("wood"), Is.EqualTo(2));
            Assert.That(world.Residents.EnrolledResidents.Count(id => id == Actor), Is.EqualTo(1));
            Assert.That(world.TryReadActorCell(Actor, out var cell), Is.True);
            Assert.That(cell, Is.EqualTo(new CellCoord(2, 0)));
        }
        private static void NoSchedules(GridWorld world)
        {
            Assert.That(world.PatronTraffic.Enabled, Is.False);
            Assert.That(world.PatronTraffic.Routes, Is.Empty);
            Assert.That(GridWorldPersistence.CaptureForSceneReload(world).hasStrategicCampaign, Is.False);
        }
        private static GridWorldSaveData Save(GridWorld world) => JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(Save(world), world, out var restored, out var reason), Is.True, reason);
            return restored;
        }
        private static void Until(GridWorld world, Func<bool> done, string expected)
        {
            for (int i = 0; i < 2400 && !done(); i++) world.Tick(.1, Air);
            Assert.That(done(), Is.True, expected + " / " + world.Campaign.Phase);
        }

        [Test]
        public void LocalWorldRejectsExpeditionWithoutChangingRosterOrStock()
        {
            var world = Catalog().CreateWorld(12, 9, Cell); Prepare(world);
            Assert.That(world.Campaign.Region, Is.Null); Assert.That(world.Campaign.Forts, Is.Empty); NoSchedules(world);
            Assert.That(world.Campaign.TryDepart(HexCampaignTests.Fort, new[] { Actor }, ExpeditionMode.Direct, out var reason), Is.False);
            Assert.That(reason, Is.Not.Empty); Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Home));
            Assert.That(world.Campaign.Members, Is.Empty); CheckLocalStock(world);
            world = Reload(world);
            Assert.That(world.Campaign.Region, Is.Null); Assert.That(world.Campaign.Forts, Is.Empty); NoSchedules(world); CheckLocalStock(world);
        }

        [TestCase(111)]
        [TestCase(222)]
        public void RegionalWorldUsesAuthoredMapAndPreservesRealTravelAcrossJsonRestore(int seed)
        {
            var catalog = Catalog();
            using var fields = new SerializedObject(catalog);
            var map = (WorldMapGenerationSO)fields.FindProperty("worldMapGeneration").objectReferenceValue;
            var expected = catalog.CreateRegion(seed);
            var world = catalog.CreateRegionalWorld(12, 9, Cell, seed: seed); Prepare(world);
            Assert.That(world.Campaign.Region.Seed, Is.EqualTo(seed));
            Assert.That(world.Campaign.Region.Cells.Select(cell => (cell.Cell, cell.Terrain.Id)), Is.EqualTo(expected.Cells.Select(cell => (cell.Cell, cell.Terrain.Id))));
            Assert.That(world.Campaign.Forts.Select(fort => fort.Id), Is.EquivalentTo(CampaignContentCompiler.EnumerateFortSites(map).Select(fort => fort.Id)));
            NoSchedules(world);
            var destination = world.Campaign.Region.Sites.First(site => site.IsAttackTarget).Id;
            Assert.That(world.Campaign.TryDepart(destination, new[] { Actor }, ExpeditionMode.Direct, out var reason), Is.True, reason);
            Assert.That(world.TryReadActorCell(Actor, out _), Is.False);
            var party = world.Campaign.TravelPartyId; Assert.That(party, Is.Not.Null.And.Not.Empty);
            world.Tick(.2, Air); world = Reload(world);
            Assert.That(world.Campaign.TravelPartyId, Is.EqualTo(party));
            Assert.That(world.Campaign.Members.Select(member => member.Id), Is.EqualTo(new[] { Actor }));
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Siege, "실제 지역 여행 도착");
            Assert.That(world.Campaign.TryWithdraw(out reason), Is.True, reason);
            world = Reload(world);
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Home, "원래 주민의 지역 원정 귀환");
            CheckLocalStock(world); NoSchedules(world);
            Assert.That(world.Campaign.Region.Sites.Select(site => (site.Id, site.Cell, site.IsPrimary)),
                Is.EqualTo(expected.Sites.Select(site => (site.Id, site.Cell, site.IsPrimary))));
        }

        [Test]
        public void RegionalWorldWithoutInformationDefinesAnEmptyOfficeAndRevealsItsWholeMapAcrossJsonRestore()
        {
            var catalog = UnityEngine.Object.Instantiate(Catalog()); content.Add(catalog);
            using (var fields = new SerializedObject(catalog))
            {
                fields.FindProperty("information").objectReferenceValue = null;
                fields.ApplyModifiedPropertiesWithoutUndo();
            }
            var world = catalog.CreateRegionalWorld(12, 9, Cell, seed: 222);
            var cells = world.Campaign.Region.Cells.Select(cell => cell.Cell).ToArray();
            Assert.That(cells, Is.Not.Empty);
            Assert.That(world.Information.Methods, Is.Empty);
            foreach (var cell in cells) Assert.That(world.Information.Knowledge.IsKnown(cell), Is.True, cell.ToString());
            NoSchedules(world);
            world = Reload(world);
            Assert.That(world.Information.Methods, Is.Empty);
            Assert.That(world.Campaign.Region.Cells.Select(cell => cell.Cell), Is.EqualTo(cells));
            foreach (var cell in cells) Assert.That(world.Information.Knowledge.IsKnown(cell), Is.True, cell.ToString());
            NoSchedules(world);
        }

        [Test]
        public void MissingRegionalMapRejectsRegionalCreationButKeepsLocalCreationValid()
        {
            var catalog = UnityEngine.Object.Instantiate(Catalog()); content.Add(catalog);
            using var fields = new SerializedObject(catalog);
            fields.FindProperty("worldMapGeneration").objectReferenceValue = null; fields.ApplyModifiedPropertiesWithoutUndo();
            Assert.Throws<InvalidOperationException>(() => catalog.CreateRegionalWorld(12, 9, Cell, seed: 111));
            var local = catalog.CreateWorld(12, 9, Cell); Prepare(local); CheckLocalStock(local);
            Assert.That(local.Campaign.Region, Is.Null); Assert.That(local.Campaign.Forts, Is.Empty); NoSchedules(local);
        }

        [Test]
        public void RetiredFixedTimeSchemaIsRejectedWithoutChangingTheCurrentWorld()
        {
            var world = Catalog().CreateRegionalWorld(12, 9, Cell, seed: 111); Prepare(world);
            var sites = world.Campaign.Region.Sites.Select(site => (site.Id, site.Cell)).ToArray();
            var saved = Save(world); saved.version = 105;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.False);
            Assert.That(restored, Is.Null); Assert.That(reason, Does.Contain("Unsupported"));
            Assert.That(world.Campaign.Region.Sites.Select(site => (site.Id, site.Cell)), Is.EqualTo(sites));
            Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Home)); CheckLocalStock(world); NoSchedules(world);
        }
    }
}
