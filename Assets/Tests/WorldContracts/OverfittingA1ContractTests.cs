using System;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class OverfittingA1ContractTests
    {
        [Test]
        public static void JsonRoundTripKeepsFacilityAndBoundaryProjectsDistinct()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            Assert.That(catalog, Is.Not.Null);
            var world = catalog.CreateWorld(20, 4, new CellData(TerrainKind.Ground, CellArea.Interior));
            Assert.That(world.Facilities.TryDefineTable("json:table", 1, 4,
                new BuildSpecification(2, new[] { new ConstructionMaterial("stone", 1) })), Is.True);
            var edge = new BoundaryCoord(8, 0, BoundaryAxis.Vertical);
            Assert.That(world.Construction.TryPlanBoundaries(new[] { new BoundaryEdit(edge, new CellBoundary(BoundaryKind.Wall)) }, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryStart("json:facility", "json:table", new CellCoord(4, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Construction.TryAddSupply("json:stock", new CellCoord(1, 0), 32, out reason), Is.True, reason);
            foreach (string item in world.Facilities.ItemIds)
            {
                int needed = world.Construction.SiteSnapshots.Sum(site => site.RemainingNeed(item));
                if (needed > 0) Assert.That(world.Construction.TryDepositSupply("json:stock", item, needed), Is.True, item);
            }
            Assert.That(world.Construction.Workforce.TryAdd("json:builder", new CellCoord(1, 0), 4), Is.True);
            string json = JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world));
            var saved = JsonUtility.FromJson<GridWorldSaveData>(json);
            Assert.That(saved.construction.sites.Count(site => site.isBoundary), Is.EqualTo(1));
            Assert.That(saved.construction.sites.Single(site => site.id == "json:facility").isBoundary, Is.False);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out reason), Is.True, reason);
            Assert.That(restored.Construction.SiteSnapshots.Count, Is.EqualTo(2));
            for (int i = 0; i < 2400 && restored.Construction.SiteSnapshots.Count > 0; i++)
                restored.Tick(.1, new EnvironmentStepInputs(20, 70));
            Assert.That(restored.Construction.SiteSnapshots, Is.Empty);
            Assert.That(restored.Grid.GetBoundary(edge).Kind, Is.EqualTo(BoundaryKind.Wall));
            Assert.That(restored.Facilities.TryGetSnapshot("json:facility", out _), Is.True);
            Assert.That(restored.Construction.SupplySnapshots.Single().Inventory.Total, Is.Zero);
            Assert.That(restored.Construction.Workforce.WorkerSnapshots.Single().Bag.Total, Is.Zero);
            Assert.That(world.Construction.SiteSnapshots.Count, Is.EqualTo(2), "Restoring and advancing a candidate must not alter its definition source.");
            saved = JsonUtility.FromJson<GridWorldSaveData>(json);
            saved.construction.sites.Single(site => site.id == "json:facility").isBoundary = true;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var rejected, out reason), Is.False);
            Assert.That(rejected, Is.Null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void ArmedCatalogRejectsMissingCombatFormulasBeforePublishing(bool allMissing)
        {
            var source = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            Assert.That(source, Is.Not.Null);
            var candidate = UnityEngine.Object.Instantiate(source);
            try
            {
                using var edit = new SerializedObject(candidate);
                foreach (string field in new[] { "combatMovement", "combatMeleePower", "combatMeleeHit", "combatRangedHit", "combatArcanePower" })
                {
                    edit.FindProperty(field).objectReferenceValue = null;
                    if (!allMissing) break;
                }
                edit.ApplyModifiedPropertiesWithoutUndo();
                Assert.Throws<ArgumentException>(() => candidate.CreateWorld(16, 4, new CellData(TerrainKind.Ground, CellArea.Interior)));
                Assert.DoesNotThrow(() => source.CreateWorld(16, 4, new CellData(TerrainKind.Ground, CellArea.Interior)),
                    "Rejecting an invalid candidate must not change the authored catalog.");
            }
            finally { UnityEngine.Object.DestroyImmediate(candidate); }
        }

        [Test]
        public static void SurfaceArtAllowsUnusedSiegeFeaturesAndRejectsMissingRequestedFeature()
        {
            var source = AssetDatabase.LoadAssetAtPath<WorldSiteArtSO>("Assets/Settings/World/Demo/DemoSiteArt.asset");
            Assert.That(source, Is.Not.Null);
            var candidate = UnityEngine.Object.Instantiate(source);
            try
            {
                using var edit = new SerializedObject(candidate);
                foreach (string field in new[] { "gate", "openGate", "winch", "commandChair", "barricade" })
                    edit.FindProperty(field).objectReferenceValue = null;
                edit.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(WorldSiteArtSO.Resolve(candidate), Is.SameAs(candidate));
                Assert.Throws<InvalidOperationException>(() => { _ = candidate.Gate; });
                Assert.Throws<InvalidOperationException>(() => { _ = candidate.Winch; });
                Assert.Throws<InvalidOperationException>(() => WorldSiteArtSO.Resolve(null));
                Assert.That(source.Gate, Is.Not.Null, "Editing a candidate must not mutate the source palette.");
            }
            finally { UnityEngine.Object.DestroyImmediate(candidate); }
        }
    }
}
