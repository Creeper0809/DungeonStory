using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Liquids;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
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
        private static IEnumerator CaptureStairClearance()
        {
            var results = RunContractFixture(typeof(DungeonStory.Tests.WorldContracts.NavigationRoutesTests)).ToArray();
            File.WriteAllLines(EvidencePath("headroom-contracts.txt"), results);
            Assert.That(results.All(r => r.StartsWith("PASS ", StringComparison.Ordinal)), Is.True, string.Join("\n", results));
            const int width = 16, height = 14;
            const string actor = "계단 운반 주민";
            var cells = new CellData[width * height];
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                cells[y * width + x] = new CellData(TerrainKind.Ground, y < 3 ? CellArea.Blocked : CellArea.Interior, isNaturalTerrain: y < 3);
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var world = catalog.CreateNewGame(width, height, new CellData(TerrainKind.Ground, CellArea.Interior),
                builderProfiles: Array.Empty<BuilderProfileSO>(), seed: 61429, initialCells: cells,
                naturalEnvironment: new NaturalEnvironmentSetup(new LiquidDefinition("water"), Array.Empty<LiquidCellVolume>(), Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
            var floors = new System.Collections.Generic.List<BoundaryEdit>();
            for (int x = 0; x < width; x++) foreach (int y in new[] { 3, 6, 9 })
                floors.Add(new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            for (int x = 1; x <= 3; x++) floors.Add(new BoundaryEdit(new BoundaryCoord(x, 4, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            Assert.That(world.TryChangeBoundaries(floors, out _, out var gridFailure), Is.True, gridFailure.ToString());
            Assert.That(world.TryAddTraversalLink(new TraversalLink("stairs-proof", new CellCoord(8, 3), new CellCoord(8, 6), TraversalKind.Stairs, 450), out gridFailure), Is.True);
            Assert.That(world.Navigation.CanOccupy(new CellCoord(2, 3), new TraversalPolicy()), Is.False, "Low corridor cannot fit an adult");
            Assert.That(world.Construction.Workforce.TryAdd(actor, new CellCoord(5, 6), 12, bodyPlanId: "body:human",
                origin: new CharacterOriginProfile(42, Array.Empty<InitialProficiency>(), actor, "beastfolk")), Is.True);
            Assert.That(world.Residents.TryEnroll(actor), Is.True);
            Assert.That(world.TryGrantStartingEquipmentForSetup(actor, new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt" }), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("stairs-storage", "demo-start-storage", new CellCoord(2, 6), 0, out var reason), Is.True, reason);
            var pileCell = new CellCoord(11, 3);
            Assert.That(world.Construction.Ground.TryDrop(pileCell, "wood", 6), Is.True);
            var save = GridWorldPersistence.Capture(world);
            save.calendar.elapsedSeconds = 100;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out world, out reason), Is.True, reason);
            Assert.That(world.Navigation.IsStairOpening(new BoundaryCoord(8, 6, BoundaryAxis.Horizontal)), Is.True, "Opening rebuilt from saved stairs");
            host.SetSimulationSpeed(0); host.ReplaceWorld(world, host.Coordinates);
            Assert.That(world.CharacterOrderCommands.TryIssue(actor, new OrderTarget("ground", WorkforceSimulation.GroundPileKey(pileCell, "wood")), out reason), Is.True, reason);
            var camera = host.WorldCamera;
            var previous = camera.targetTexture; var oldPosition = camera.transform.position; float oldSize = camera.orthographicSize;
            const int w = 960, h = 640;
            var target = new RenderTexture(w, h, 24); target.Create();
            var pixels = new Texture2D(w, h, TextureFormat.RGBA32, false);
            string folder = EvidencePath("stairs-frames"); Directory.CreateDirectory(folder);
            byte[] bitmap = new byte[54 + w * h * 4];
            using (var bw = new BinaryWriter(new MemoryStream(bitmap)))
            {
                bw.Write((ushort)0x4d42); bw.Write(bitmap.Length); bw.Write(0); bw.Write(54); bw.Write(40);
                bw.Write(w); bw.Write(h); bw.Write((ushort)1); bw.Write((ushort)32); bw.Write(0); bw.Write(w * h * 4); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
            }
            using var trace = new StreamWriter(EvidencePath("stairs.tsv"));
            trace.WriteLine("frame\trealtime\tgame\ty\tnextY\tfraction\tbag");
            bool down = false, upLoaded = false, delivered = false;
            try
            {
                camera.targetTexture = target; camera.orthographicSize = 4.5f;
                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(7.5f, 5.6f, -10));
                for (int i = 0; i < 15; i++) yield return null;
                host.SetSimulationSpeed(1);
                double start = Time.realtimeSinceStartupAsDouble;
                for (int frame = 0; frame < 1000 && !delivered; frame++)
                {
                    while (Time.realtimeSinceStartupAsDouble < start + frame / 20d) yield return null;
                    Assert.That(world.Construction.Workforce.TryReadWorker(actor, out var worker), Is.True);
                    bool descending = worker.NextCell.HasValue && worker.NextCell.Value.Y < worker.Cell.Y;
                    bool ascending = worker.NextCell.HasValue && worker.NextCell.Value.Y > worker.Cell.Y && worker.Bag.Count("wood") > 0;
                    down |= descending; upLoaded |= ascending;
                    camera.Render(); var active = RenderTexture.active; RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, w, h), 0, 0, false); RenderTexture.active = active;
                    var raw = pixels.GetRawTextureData<byte>();
                    for (int i = 0; i < w * h; i++) { int s = i * 4, d = 54 + s; bitmap[d] = raw[s + 2]; bitmap[d + 1] = raw[s + 1]; bitmap[d + 2] = raw[s]; bitmap[d + 3] = 255; }
                    File.WriteAllBytes(Path.Combine(folder, frame.ToString("D4") + ".bmp"), bitmap);
                    if ((descending || ascending) && worker.TravelFraction > .4f && worker.TravelFraction < .6f)
                        File.WriteAllBytes(EvidencePath(ascending ? "stairs-up-loaded.png" : "stairs-down.png"), pixels.EncodeToPNG());
                    trace.WriteLine(FormattableString.Invariant($"{frame}\t{Time.realtimeSinceStartupAsDouble-start:R}\t{world.Facilities.SimulatedSeconds:R}\t{worker.Cell.Y}\t{worker.NextCell?.Y}\t{worker.TravelFraction:R}\t{worker.Bag.Count("wood")}"));
                    world.Facilities.TryGetSnapshot("stairs-storage", out var storage);
                    delivered = storage.Inventory.Count("wood") == 6 && worker.Bag.Count("wood") == 0;
                    yield return null;
                }
                host.SetSimulationSpeed(0);
                Assert.That(down && upLoaded && delivered, Is.True, $"down={down} loadedUp={upLoaded} delivered={delivered}");
                File.WriteAllText(EvidencePath("stairs.txt"), "PASS headroom contracts, saved stairs aperture rebuilt, actual 1x worker descended, collected 6 wood, ascended loaded and deposited all 6. 20fps scheduled actual-camera BMP frames; no position injection.\n");
            }
            finally { host.SetSimulationSpeed(0); camera.targetTexture = previous; camera.transform.position = oldPosition; camera.orthographicSize = oldSize; UnityEngine.Object.Destroy(target); UnityEngine.Object.Destroy(pixels); }
        }
    }
}
