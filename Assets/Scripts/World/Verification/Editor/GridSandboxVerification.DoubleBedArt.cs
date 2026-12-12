using System;
using System.IO;
using DungeonStory.World.Content;
using DungeonStory.World.Liquids;
using DungeonStory.World.Presentation;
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
        private const string DoubleBedRenderPending = "DungeonStory.DoubleBedRenderPending";
        [InitializeOnLoadMethod]
        private static void InstallDoubleBedRender()
        {
            EditorApplication.update -= ObserveDoubleBedRender;
            EditorApplication.update += ObserveDoubleBedRender;
        }
        private static void ObserveDoubleBedRender()
        {
            if (!SessionState.GetBool(DoubleBedRenderPending, false) || !Application.isPlaying) return;
            SessionState.SetBool(DoubleBedRenderPending, false);
            try { VerifyDoubleBedArtwork(); }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }
        public static void VerifyDoubleBedArtwork()
        {
            Assert.That(Application.isBatchMode, Is.True);
            if (!Application.isPlaying)
            {
                SessionState.SetBool(DoubleBedRenderPending, true);
                EditorApplication.isPlaying = true;
                return;
            }
            var catalog = Resources.Load<FacilityArtCatalogSO>("FacilityArtCatalog");
            var entry = catalog.Compile()["double-bed"];
            Assert.That(entry.PixelsPerCell, Is.EqualTo(64));
            foreach (var sprite in new[] { entry.Body, entry.Foreground, entry.OccupiedForeground })
            {
                Assert.That(sprite.rect.size, Is.EqualTo(new Vector2(192, 128)));
                Assert.That(sprite.texture.filterMode, Is.EqualTo(FilterMode.Point));
            }
            var content = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var cells = new CellData[16 * 8];
            for (int y = 0; y < 8; y++) for (int x = 0; x < 16; x++)
                cells[y * 16 + x] = new CellData(TerrainKind.Ground,
                    y == 0 ? CellArea.Blocked : CellArea.Interior, isNaturalTerrain: y == 0);
            var world = content.CreateWorld(16, 8, new CellData(TerrainKind.Ground, CellArea.Interior),
                null, Array.Empty<BuilderProfileSO>(), cells,
                new NaturalEnvironmentSetup(new LiquidDefinition("water", 100, 20, .1),
                    Array.Empty<LiquidCellVolume>(), Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
            Assert.That(world.Facilities.TryPlaceForSetup("review-bed", "double-bed", new CellCoord(4, 1), 0, out var reason), Is.True, reason);
            var root = new GameObject("Bed artwork verification");
            var cameraObject = new GameObject("Bed camera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.orthographic = true; camera.orthographicSize = 1.5f;
            camera.aspect = 4f / 3; camera.backgroundColor = new Color32(45, 49, 53, 255);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.transform.position = new Vector3(5.5f, 2.2f, -10);
            var target = new RenderTexture(768, 576, 24); target.Create();
            var pixels = new Texture2D(768, 576, TextureFormat.RGBA32, false);
            var previous = RenderTexture.active;
            using var view = new FacilitySpriteView(root.transform);
            try
            {
                camera.targetTexture = target;
                foreach (bool occupied in new[] { false, true })
                {
                    view.BeginOccupants();
                    if (occupied) view.AddOccupant("review-bed");
                    // Match GridFacilityView's depth axis: positive local depth faces the camera.
                    view.EndOccupants(); view.Refresh(world.Facilities, Matrix4x4.Scale(new Vector3(1, 1, -1)));
                    camera.Render(); RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, 768, 576), 0, 0); pixels.Apply();
                    File.WriteAllBytes(EvidencePath(occupied ? "occupied-cover-unity.png" : "empty-bed-unity.png"), pixels.EncodeToPNG());
                }
                File.WriteAllText(EvidencePath("double-bed-art.txt"),
                    "PASS current source/catalog compilation; actual FacilitySpriteView empty/occupied cover switch, 64px per cell, Point sampling and existing 192x128 grid slices. Controlled render; no live sleeping residents exercised.\n");
            }
            finally
            {
                RenderTexture.active = previous; camera.targetTexture = null;
                target.Release(); UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(pixels); UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(root);
            }
            EditorApplication.Exit(0);
        }
    }
}
