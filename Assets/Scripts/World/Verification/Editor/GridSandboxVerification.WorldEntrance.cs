using System;
using System.Collections;
using System.IO;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureWorldEntrance()
        {
            DungeonStory.Tests.WorldContracts.WorldEntranceContractTests.Verify();
            string output = EvidencePath("world-entrance"); Directory.CreateDirectory(output);
            using var result = new StreamWriter(Path.Combine(output, "results.txt")) { AutoFlush = true };
            result.WriteLine("PASS six public entrance contracts. Unity Play, real domain commands and renderer, controlled flat terrain; 0.05 game seconds/frame, 20 fps. Not a performance benchmark.");
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var camera = host.WorldCamera;
            var previous = camera.targetTexture;
            var target = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            Assert.That(target.Create(), Is.True);
            var pixels = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            var request = new RenderPipeline.StandardRequest { destination = target };
            var ambient = new EnvironmentStepInputs(20, 70);
            try
            {
                foreach (string scene in new[] { "customer-left", "customer-right", "invader-left", "invader-right" })
                {
                    const int width = 24, height = 8, floor = 2;
                    bool customer = scene.StartsWith("customer"), left = scene.EndsWith("left");
                    var cells = new CellData[width * height];
                    for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                        cells[y * width + x] = new CellData(TerrainKind.Ground, y < floor ? CellArea.Blocked : CellArea.Exterior, isNaturalTerrain: y < floor);
                    var world = catalog.CreateWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Exterior),
                        null, Array.Empty<BuilderProfileSO>(), cells,
                        naturalEnvironment: new NaturalEnvironmentSetup(new LiquidDefinition("water", 100, 20, .1),
                            Array.Empty<LiquidCellVolume>(), Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
                    if (customer)
                    {
                        Assert.That(world.Facilities.TryPlaceForSetup("진열대", "shop-shelf", new CellCoord(12, floor), 0, out var why), Is.True, why);
                        Assert.That(world.Facilities.TryDepositItem("진열대", "drinking-water", 8), Is.True);
                    }
                    host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
                    camera.targetTexture = target; camera.rect = new Rect(0, 0, 1, 1); camera.aspect = 1280f / 720;
                    camera.orthographicSize = 4;
                    camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(left ? 4 * camera.aspect : width - 4 * camera.aspect, 3, -10));
                    for (int warm = 0; warm < 8; warm++) yield return null;
                    // An interior hint must not be used as a spawn cell.
                    var hint = new CellCoord(left ? 4 : width - 5, floor);
                    if (customer) Assert.That(world.Shops.TryAdmit(hint, 100, 1), Is.True);
                    else Assert.That(world.Defense.TryEnter("invader:brute", hint, new CellCoord(left ? width - 2 : 1, floor)), Is.True);
                    float initial = customer ? world.Shops.Customers[0].Cell.X + world.Shops.Customers[0].ArrivalOffsetX : world.Defense.ReadInvader(0).X;
                    Assert.That(left ? initial < 0 : initial >= width, Is.True, "Must begin outside the logical map.");
                    string folder = Path.Combine(output, scene); Directory.CreateDirectory(folder);
                    using var trace = new StreamWriter(Path.Combine(folder, "positions.tsv")) { AutoFlush = true };
                    trace.WriteLine("frame\tgameSeconds\tx\ty\tidentity");
                    string identity = customer ? world.Shops.Customers[0].CharacterId : world.Defense.ReadInvader(0).CharacterId;
                    Assert.That(world.TryGrantStartingEquipmentForSetup(identity, new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt" }), Is.True);
                    float last = initial;
                    for (int frame = 0; frame < 140; frame++)
                    {
                        if (frame == 5)
                        {
                            var saved = GridWorldPersistence.CaptureForSceneReload(world);
                            string json = JsonUtility.ToJson(saved);
                            var roundtrip = JsonUtility.FromJson<GridWorldSaveData>(json);
                            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(roundtrip, world, out var restored, out var error), Is.True, error);
                            world = restored; host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
                            float resumed = customer ? world.Shops.Customers[0].Cell.X + world.Shops.Customers[0].ArrivalOffsetX : world.Defense.ReadInvader(0).X;
                            Assert.That(resumed, Is.EqualTo(last).Within(.0001), "Arrival must resume without teleporting.");
                            Assert.That(customer ? world.Shops.TotalAdmitted : world.Defense.Entered, Is.EqualTo(1));
                        }
                        world.Tick(.05, ambient);
                        float x, y; string id;
                        if (customer)
                        {
                            Assert.That(world.Shops.Customers.Count, Is.EqualTo(1));
                            var c = world.Shops.Customers[0];
                            x = c.Cell.X + c.ArrivalOffsetX + (c.NextCell.X - c.Cell.X) * c.TravelFraction; y = c.Cell.Y; id = c.CharacterId;
                        }
                        else
                        {
                            Assert.That(world.Defense.ActiveCount, Is.EqualTo(1));
                            var c = world.Defense.ReadInvader(0); x = c.X; y = c.Y; id = c.CharacterId;
                            Assert.That(c.FacingX, Is.EqualTo(left ? 1 : -1), "Face the direction of the approach and route.");
                        }
                        Assert.That(id, Is.EqualTo(identity));
                        Assert.That(Math.Abs(x - last), Is.LessThan(.5f), "No one-cell spawn/arrival jump.");
                        last = x;
                        trace.WriteLine($"{frame}\t{(frame + 1) * .05:R}\t{x:R}\t{y:R}\t{id}");
                        yield return null;
                        RenderPipeline.SubmitRenderRequest(camera, request);
                        var active = RenderTexture.active;
                        try { RenderTexture.active = target; pixels.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0, false); File.WriteAllBytes(Path.Combine(folder, $"{frame:D4}.png"), pixels.EncodeToPNG()); }
                        finally { RenderTexture.active = active; }
                    }
                    Assert.That(left ? last > 1 : last < width - 2, Is.True, "Must walk into the map after arrival.");
                    result.WriteLine($"PASS {scene}: initialX={initial:R}, finalX={last:R}, same identity after JSON restore; no duplicate admission or >0.5 cell displacement per 0.05 s.");
                    if (scene == "invader-right")
                    {
                        // This contract checks a local scheduled wave, independent of world-map travel time.
                        world = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset")
                            .CreateWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Exterior),
                                null, Array.Empty<BuilderProfileSO>(), cells);
                        Assert.That(world.Facilities.TryPlaceForSetup("습격 목표", "dungeon-core", new CellCoord(12, floor), 0, out var why), Is.True, why);
                        Assert.That(world.Defense.TryScheduleRaid("core-siege", "습격 목표", "invader:brute", hint, 2, .3, out why), Is.True, why);
                        world.Tick(world.WorkStepDurationSeconds, ambient);
                        Assert.That(world.Defense.ActiveCount, Is.EqualTo(1));
                        var closed = new[] {
                            new BoundaryEdit(new BoundaryCoord(width, floor, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)),
                            new BoundaryEdit(new BoundaryCoord(width, floor + 1, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)) };
                        Assert.That(world.TryChangeBoundaries(closed, out _, out var failure), Is.True, failure.ToString());
                        for (int tick = 0; tick < 12; tick++) world.Tick(.05, ambient);
                        Assert.That(world.Defense.TryReadRaid(out var pending), Is.True);
                        Assert.That(pending.Remaining, Is.EqualTo(1), "A blocked gate must preserve the waiting member.");
                        var saved = GridWorldPersistence.CaptureForSceneReload(world);
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out why), Is.True, why);
                        world = restored;
                        Assert.That(world.Defense.ActiveCount, Is.EqualTo(1));
                        Assert.That(world.TryChangeBoundaries(new[] {
                            new BoundaryEdit(closed[0].Edge, new CellBoundary(BoundaryKind.Open)),
                            new BoundaryEdit(closed[1].Edge, new CellBoundary(BoundaryKind.Open)) }, out _, out failure), Is.True, failure.ToString());
                        for (int tick = 0; tick < 12; tick++) world.Tick(.05, ambient);
                        Assert.That(world.Defense.TryReadRaid(out pending), Is.True);
                        Assert.That(pending.Remaining, Is.Zero);
                        Assert.That(world.Defense.ActiveCount, Is.EqualTo(2));
                        Assert.That(world.Defense.Entered, Is.EqualTo(2), "Exactly two planned members, including the restored arrival.");
                        result.WriteLine("PASS scheduled raid: blocked fixed gate retains pending count, restore retains active arrival, reopen admits remaining member exactly once.");
                    }
                }
            }
            finally { camera.targetTexture = previous; target.Release(); UnityEngine.Object.DestroyImmediate(target); UnityEngine.Object.DestroyImmediate(pixels); }
        }
    }
}
