using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.Tests.ResourceSitesContracts;
using DungeonStory.World.Content;
using DungeonStory.World.Persistence;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static void VerifyWaterCycleContracts()
        {
            WaterCycleAuthoring.EnsureAssets();
            Assert.That(EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"), Is.True);
            var types = new[] { typeof(SurfacePrecipitationContractTests), typeof(IngestionHealthTests),
                typeof(StaffedWaterIntakeTests), typeof(NaturalIntakeSourceTests), typeof(NaturalIntakeResidentTests) };
            var results = new List<string>();
            var errors = new List<Exception>();
            try
            {
                foreach (var type in types)
                    foreach (var method in type.GetMethods().Where(m => m.GetCustomAttribute<TestAttribute>() != null))
                    {
                        object fixture = method.IsStatic ? null : Activator.CreateInstance(type);
                        string name = type.Name + "." + method.Name;
                        try
                        {
                            foreach (var setup in type.GetMethods().Where(m => m.GetCustomAttribute<SetUpAttribute>() != null)) setup.Invoke(fixture, null);
                            method.Invoke(fixture, null); results.Add("PASS " + name);
                        }
                        catch (TargetInvocationException e)
                        { results.Add("FAIL " + name + "\n" + e.InnerException); errors.Add(e.InnerException ?? e); }
                        finally
                        { foreach (var teardown in type.GetMethods().Where(m => m.GetCustomAttribute<TearDownAttribute>() != null)) teardown.Invoke(fixture, null); }
                    }
                foreach (var scope in new[] { DungeonStory.World.Production.ProductionStockScope.Facility, DungeonStory.World.Production.ProductionStockScope.Settlement })
                    Check(() => new StaffedWaterIntakeTests().ManualAndAutomaticPreparationCountOnePromiseAcrossCancellationAndRestore(scope),
                        "Staffed intake coverage, automatic/manual cancellation and restore: " + scope);
                Check(VerifyWaterCycleWorldRestore, "Demo catalog and full-world natural intake/precipitation restore; unknown intake item rejected");
                Check(VerifyAuthoredWaterTreatment, "actual resident research, purifier construction, boiling/purification cancellation and in-progress world restore");
                if (errors.Count != 0) throw new AggregateException("Water cycle contracts failed.", errors);
                void Check(Action verify, string title)
                {
                    try { verify(); results.Add("PASS " + title); }
                    catch (Exception error) { results.Add("FAIL " + title + "\n" + error); errors.Add(error); }
                }
            }
            finally { File.WriteAllLines(EvidencePath("water-cycle-contracts.txt"), results); }
        }

        private static void VerifyWaterCycleWorldRestore()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(WaterCycleAuthoring.CatalogPath);
            var setup = new NaturalEnvironmentSetup(new LiquidDefinition("water", 100, 20, .1),
                new[] { new LiquidCellVolume(new CellCoord(1, 0), "water", 20) }, Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>());
            var world = catalog.CreateNewGame(12, 8, new CellData(TerrainKind.Ground, CellArea.Exterior), seed: 61429, naturalEnvironment: setup);
            Assert.That(world.SurfacePrecipitation, Is.Not.Null);
            var saved = GridWorldPersistence.Capture(world);
            Assert.That(saved.naturalEnvironment.naturalDrinkingWater, Is.EqualTo("raw-water"));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var failure), Is.True, failure);
            Assert.That(restored.Liquids.TotalUnits, Is.EqualTo(world.Liquids.TotalUnits));
            Assert.That(restored.SurfacePrecipitation, Is.Not.Null);
            Assert.That(GridWorldPersistence.Capture(restored).naturalEnvironment.naturalDrinkingWater, Is.EqualTo("raw-water"));
            saved.naturalEnvironment.naturalDrinkingWater = "missing-item";
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out _, out _), Is.False);
        }
    }
}
