using System.Collections;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureBackdropCoverage()
        {
            string folder = EvidencePath("backdrop-coverage"); Directory.CreateDirectory(folder);
            var camera = host.WorldCamera;
            var oldPosition = camera.transform.position; float oldSize = camera.orthographicSize;
            var oldTarget = camera.targetTexture; var oldRect = camera.rect; float oldAspect = camera.aspect;
            const int width = 1920, height = 1080;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            Assert.That(target.Create(), Is.True);
            var pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
            var request = new RenderPipeline.StandardRequest { destination = target };
            var report = new StringBuilder($"Actual Demo, new-game UI seed {host.World.Campaign.Region.Seed}; simulation paused for comparable views.\n");
            bool caverns = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CAVERNS") == "1";
            string contractFailure = null;
            Vector3 cavePosition = oldPosition, lakePosition = oldPosition, overviewPosition = oldPosition;
            if (caverns)
            {
                foreach (string check in RunContractFixture(typeof(DungeonStory.World.Contracts.Tests.TerrainGenerationContractTests)))
                {
                    report.AppendLine(check);
                    File.WriteAllText(Path.Combine(folder, "contracts.txt"), report.ToString());
                    if (!check.StartsWith("PASS ")) contractFailure = check;
                }
                var grid = host.World.Grid;
                int dryCaves = 0, surfaceWater = 0, undergroundWater = 0;
                var caveCell = new DungeonStory.World.Spatial.CellCoord(0, 0);
                var lakeCell = caveCell;
                for (int y = 0; y < grid.Height; y++)
                    for (int x = 0; x < grid.Width; x++)
                    {
                        var coordinate = new DungeonStory.World.Spatial.CellCoord(x, y);
                        grid.TryGetCell(coordinate, out var cell);
                        bool wet = host.World.Liquids.UnitsAt(coordinate) > 0;
                        if (wet && cell.Area == DungeonStory.World.Spatial.CellArea.Exterior) { surfaceWater++; lakeCell = coordinate; }
                        if (wet && cell.IsNaturalCavity) undergroundWater++;
                        if (cell.IsNaturalCavity && !wet) { dryCaves++; if (x > 40 && x < 80) caveCell = coordinate; }
                    }
                Assert.Greater(dryCaves, 200); Assert.Greater(surfaceWater, 10); Assert.Greater(undergroundWater, 20);
                report.AppendLine($"Actual generated grid={grid.Width}x{grid.Height} dryCaveCells={dryCaves} surfaceWaterCells={surfaceWater} undergroundWaterCells={undergroundWater}");
                cavePosition = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(caveCell.X, caveCell.Y-2, -10));
                lakePosition = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(lakeCell.X-3, lakeCell.Y+2, -10));
                overviewPosition = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(grid.Width*.5f, grid.Height*.5f, -10));
            }
            var positions = new[] { oldPosition, oldPosition, oldPosition,
                oldPosition + camera.transform.right * 160, oldPosition - camera.transform.right * 160,
                oldPosition - camera.transform.up * 160, oldPosition, overviewPosition, cavePosition, lakePosition };
            var sizes = new[] { 6f, 24f, 100f, 100f, 100f, 100f, 100f, 40f, 12f, 9f };
            var names = new[] { "normal", "wide", "maximum", "right-edge", "left-edge", "underground", "maximum-return", "terrain-overview", "caverns", "surface-lakes" };
            Vector3 nativeScale = Vector3.zero; float nativePixelSize = 0;
            string[] initialTrees = null;
            try
            {
                camera.targetTexture = target; camera.rect = new Rect(0, 0, 1, 1); camera.aspect = width / (float)height;
                for (int i = 0; i < sizes.Length; i++)
                {
                    camera.transform.position = positions[i]; camera.orthographicSize = sizes[i];
                    for (int frame = 0; frame < 8; frame++) yield return null;
                    Assert.That(camera.orthographicSize, Is.EqualTo(sizes[i]));
                    var views = UnityEngine.Object.FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None);
                    int active = 0;
                    foreach (var view in views)
                    {
                        if (!view.name.StartsWith("Native backdrop ") && !view.name.StartsWith("Seeded backdrop tree ")) continue;
                        if (nativeScale == Vector3.zero) nativeScale = view.transform.localScale;
                        if (!view.sprite) continue;
                        float pixelSize = view.transform.localScale.x / view.sprite.pixelsPerUnit;
                        if (nativePixelSize == 0) nativePixelSize = pixelSize;
                        Assert.That(pixelSize, Is.EqualTo(nativePixelSize).Within(.000001f), "Native pixel density must not change with zoom or variant.");
                        if (view.enabled) active++;
                    }
                    var clear = camera.backgroundColor;
                    camera.backgroundColor = Color.magenta; // A visible clear-color pixel proves a coverage hole.
                    try
                    {
                        RenderPipeline.SubmitRenderRequest(camera, request);
                        var previous = RenderTexture.active;
                        try { RenderTexture.active = target; pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0, false); }
                        finally { RenderTexture.active = previous; }
                    }
                    finally { camera.backgroundColor = clear; }
                    var data = pixels.GetRawTextureData<byte>(); int uncovered = 0;
                    for (int p = 0; p < data.Length; p += 3)
                        if (data[p] > 240 && data[p + 1] < 15 && data[p + 2] > 240) uncovered++;
                    File.WriteAllBytes(Path.Combine(folder, names[i] + ".png"), pixels.EncodeToPNG());
                    Assert.That(uncovered, Is.Zero, names[i] + " exposed camera clear color");
                    report.AppendLine($"{names[i]} ortho={sizes[i]} clearPixels={uncovered} activeNativeCards={active} nativeScale={nativeScale}");
                    if (i == 1 && System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CANOPY_EDGE") == "1")
                        foreach (var view in views)
                            if (view.enabled && view.sprite && view.name == "Native backdrop near-forest")
                            {
                                report.AppendLine($"canopy vertices={view.sprite.vertices.Length} packed={view.sprite.packed} texture={view.sprite.texture.width}x{view.sprite.texture.height} uv={string.Join(",",view.sprite.uv)} relief={view.sharedMaterial.GetVector("_Canopy")}");
                                break;
                            }
                    if (i == 2 || i == 6)
                    {
                        var treePositions = new System.Collections.Generic.List<string>();
                        foreach (var view in views)
                            if (view.enabled && view.sprite && (view.name == "Seeded backdrop tree trunk" || view.name == "Native backdrop grove"))
                                treePositions.Add(view.sprite.name + "@" + view.transform.localPosition.ToString("F5") + "/flip=" + view.flipX);
                        treePositions.Sort(System.StringComparer.Ordinal);
                        if (i == 2) initialTrees = treePositions.ToArray();
                        else { CollectionAssert.AreEqual(initialTrees, treePositions); report.AppendLine("PASS same tree artwork/positions after camera leave and return"); }
                    }
                    if (i == 2 && System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SEEDED_BACKDROP") == "1")
                    {
                        var heights = new System.Collections.Generic.HashSet<int>();
                        foreach (var view in views)
                            if (view.enabled && view.name == "Seeded backdrop tree trunk") heights.Add(Mathf.RoundToInt(view.sprite.rect.height));
                        Assert.That(heights.Count, Is.GreaterThan(2), "Use several native tree heights, not scaled copies.");
                        report.AppendLine("visible tree artwork heights=" + string.Join(",", heights));
                    }
                    if (i == 2 && System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_GROVE_VARIATION") == "1")
                    {
                        var heights = new System.Collections.Generic.HashSet<int>();
                        var positionsX = new System.Collections.Generic.List<float>();
                        float topMin = float.MaxValue, topMax = float.MinValue;
                        foreach (var view in views)
                            if (view.enabled && view.sprite && view.name == "Native backdrop grove")
                            {
                                heights.Add((int)view.sprite.rect.height); positionsX.Add(view.transform.localPosition.x);
                                float top = view.transform.localPosition.y + view.sprite.bounds.max.y * view.transform.localScale.y;
                                topMin = Mathf.Min(topMin, top); topMax = Mathf.Max(topMax, top);
                            }
                        positionsX.Sort(); float smallest = float.MaxValue, largest = 0;
                        for (int j = 1; j < positionsX.Count; j++)
                        { float gap = positionsX[j]-positionsX[j-1]; smallest = Mathf.Min(smallest,gap); largest = Mathf.Max(largest,gap); }
                        Assert.Greater(heights.Count, 2); Assert.Greater(topMax-topMin, 2);
                        Assert.Greater(largest, smallest*2);
                        report.AppendLine($"PASS grove variants={heights.Count} canopyTopRange={topMax-topMin:F3} spacing={smallest:F3}..{largest:F3}; no sprite rescaling");
                    }
                }
                Assert.That(contractFailure, Is.Null, contractFailure);
                report.AppendLine("PASS coverage + unchanged native scale. Current-source Play; no Release/GC benchmark.");
                File.WriteAllText(Path.Combine(folder, "results.txt"), report.ToString());
            }
            finally
            {
                camera.targetTexture = oldTarget; camera.rect = oldRect; camera.aspect = oldAspect;
                camera.transform.position = oldPosition; camera.orthographicSize = oldSize;
                target.Release(); UnityEngine.Object.DestroyImmediate(target); UnityEngine.Object.DestroyImmediate(pixels);
            }
        }
    }
}
