using System;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Liquids;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Residents;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private const string CookingPending = "DungeonStory.CookingFacilitiesPending";
        private static void RequestCookingFacilities()
        {
            CookingFacilityAuthoring.Apply();
            SessionState.SetBool(CookingPending, true);
            EditorApplication.isPlaying = true;
        }
        [InitializeOnLoadMethod]
        private static void ObserveCookingFacilities()
        {
            EditorApplication.update -= TickCookingFacilities;
            EditorApplication.update += TickCookingFacilities;
        }
        private static void TickCookingFacilities()
        {
            if (!Application.isPlaying || !SessionState.GetBool(CookingPending, false)) return;
            SessionState.SetBool(CookingPending, false);
            try { VerifyCookingFacilities(); EditorApplication.Exit(0); }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }
        private static void VerifyCookingFacilities()
        {
            var contracts = new DungeonStory.Tests.WorldContracts.CookingFacilityContentTests();
            contracts.ConstructionMenuHidesRetiredStoveButKeepsItsLabel();
            contracts.KitchenPublishesBoilingAndFurnacesKeepDistinctStaffing();
            contracts.MenuReservationYieldsBetweenProcessingBatches();
            DungeonStory.Tests.WorldContracts.FacilityCompositionTests.ShelfAndDiningSeatsKeepOneSeatOwnerAcrossReload();
            const string kitchen = "review-kitchen", actor = "review-cook", key = "boil-drinking-water";
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            Assert.That(catalog.TryReadConstructionLabel("water-boiling-stove", out _, out _), Is.False);
            Assert.That(catalog.TryReadFacilityLabel("water-boiling-stove", out _, out _), Is.True, "Old saves still resolve the retired stove.");
            Assert.That(catalog.TryReadConstructionLabel("restaurant-kitchen", out var label, out _), Is.True);
            Assert.That(label, Is.EqualTo("조리대"));
            var world = catalog.CreateWorld(36, 10, new CellData(TerrainKind.Ground, CellArea.Interior),
                naturalEnvironment: new NaturalEnvironmentSetup(new LiquidDefinition("water", 100, 20, .1),
                    Array.Empty<LiquidCellVolume>(), Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
            var air = new EnvironmentStepInputs(20, 70);
            for (int x = 0; x < 36; x++)
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal),
                    new CellBoundary(BoundaryKind.Floor), out _, out _), Is.True);
            Place(kitchen, "restaurant-kitchen", 4);
            Place("review-automatic", "smelting-kiln", 11);
            Place("review-manual", "staffed-smelting-kiln", 19);
            Place("review-legacy", "water-boiling-stove", 28);
            Assert.That(world.Facilities.TryDepositItem("review-legacy", "raw-water", 1), Is.True);
            foreach (var recipe in world.Facilities.Definitions.Single(d => d.Id == "restaurant-kitchen").ProductionOptions)
                if (world.Facilities.TryReadProductionPlan(kitchen, recipe.Key, out _))
                    Assert.That(world.Facilities.TryPauseProductionPlan(kitchen, recipe.Key), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd(actor, new CellCoord(2, 1), 12), Is.True);
            Assert.That(world.Residents.TryEnroll(actor), Is.True);
            Assert.That(world.Residents.TrySetSchedule(actor, 0, 24, ResidentScheduleSlot.Work), Is.True);
            foreach (string kind in ResidentWorkKinds.Supported)
                Assert.That(world.Residents.TrySetWorkPriority(actor, kind, kind == ResidentWorkKinds.Production ? 1 : 0), Is.True);
            Assert.That(world.Facilities.TryDepositItem(kitchen, "raw-water", 8), Is.True);
            Assert.That(world.Facilities.TryDepositItem(kitchen, "wood", 2), Is.True);
            Assert.That(world.Facilities.TryQueueProduction(kitchen, key, 4), Is.True);
            Until(() => Read(kitchen).Progress > 0, "The actual resident did not start boiling at the kitchen.");
            Restore();
            Assert.That(world.Facilities.TryCancelProduction(kitchen), Is.True);
            Counts(8, 2, 0);
            Assert.That(world.Facilities.TryQueueProduction(kitchen, key, 4), Is.True);
            Until(() => Read(kitchen).Progress > 0, "The cancelled batch did not restart.");
            Restore();
            Until(() => Read(kitchen).Inventory.Count("drinking-water") == 4, "The restored kitchen did not finish water.");
            Counts(4, 1, 4);
            Assert.That(world.Facilities.ReadProductionQueue(kitchen), Is.Empty);
            for (int i = 0; i < 20; i++) world.Tick(.1, air);
            Counts(4, 1, 4);
            Assert.That(world.Facilities.Definitions.Single(d => d.Id == "smelting-kiln").RequiresProductionResident, Is.False);
            Assert.That(world.Facilities.Definitions.Single(d => d.Id == "staffed-smelting-kiln").RequiresProductionResident, Is.True);
            Assert.That(world.Residents.GetRecentActivity(actor).Count(e => e.Description.Contains(kitchen + " / drinking-water")), Is.EqualTo(1));

            Assert.That(world.Facilities.TryQueueProduction(kitchen, key, 4), Is.True);
            Until(() => Read(kitchen).Inventory.Count("drinking-water") == 8, "The next water order did not finish.");
            Counts(0, 0, 8);
            Restore();
            Assert.That(Read("review-legacy").Inventory.Count("raw-water"), Is.EqualTo(1));
            CaptureCookingFacilityArtwork(world);
            File.WriteAllText(EvidencePath("cooking-facilities.txt"),
                "PASS current source/catalog; kitchen resident boiling, cancel, mid-batch restore and exact input/output preservation; menu/processing turn handoff; original legacy placed stove restore; hidden new construction; manual/automatic staffing; existing production activity record once.\n");

            void Place(string id, string definition, int x) => Assert.That(world.Facilities.TryPlaceForSetup(id, definition,
                new CellCoord(x, 1), 0, out var reason), Is.True, reason);
            FacilitySnapshot Read(string id) { Assert.That(world.Facilities.TryGetSnapshot(id, out var value), Is.True, id); return value; }
            void Counts(int raw, int wood, int clean)
            {
                var inventory = Read(kitchen).Inventory;
                Assert.That(inventory.Count("raw-water"), Is.EqualTo(raw));
                Assert.That(inventory.Count("wood"), Is.EqualTo(wood));
                Assert.That(inventory.Count("drinking-water"), Is.EqualTo(clean));
            }
            void Restore()
            {
                var checkpoint = GridWorldPersistence.CaptureForSceneReload(world);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint, world, out var loaded, out var failure), Is.True, failure);
                world = loaded;
            }
            void Until(Func<bool> done, string message)
            {
                for (int i = 0; i < 1600 && !done(); i++) world.Tick(.1, air);
                Assert.That(done(), Is.True, message + " " + Read(kitchen).Progress);
            }
        }

        private static void CaptureCookingFacilityArtwork(GridWorld world)
        {
            var root = new GameObject("Cooking facilities artwork");
            var cameraObject = new GameObject("Cooking facilities camera");
            var target = new RenderTexture(1280, 480, 24); target.Create();
            var pixels = new Texture2D(1280, 480, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;
            using var view = new FacilitySpriteView(root.transform);
            try
            {
                var camera = cameraObject.AddComponent<Camera>();
                camera.orthographic = true; camera.orthographicSize = 2.8f; camera.aspect = 1280f / 480;
                camera.backgroundColor = new Color32(42, 46, 49, 255); camera.clearFlags = CameraClearFlags.SolidColor;
                camera.transform.position = new Vector3(15, 2.7f, -10); camera.targetTexture = target;
                view.Refresh(world.Facilities, Matrix4x4.Scale(new Vector3(1, 1, -1)));
                foreach (var item in new[] { ("review-kitchen", "kitchen-unity.png"), ("review-automatic", "automatic-furnace-unity.png"), ("review-manual", "manual-furnace-unity.png") })
                {
                    Assert.That(world.Facilities.TryGetSnapshot(item.Item1, out var facility), Is.True);
                    camera.transform.position = new Vector3(facility.Cell.X + 1.5f, 2.7f, -10);
                    camera.Render(); RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, 1280, 480), 0, 0); pixels.Apply();
                    File.WriteAllBytes(EvidencePath(item.Item2), pixels.EncodeToPNG());
                }
            }
            finally
            {
                RenderTexture.active = previous; cameraObject.GetComponent<Camera>().targetTexture = null; target.Release();
                Object.DestroyImmediate(target); Object.DestroyImmediate(pixels); Object.DestroyImmediate(cameraObject); Object.DestroyImmediate(root);
            }
        }
    }
}
