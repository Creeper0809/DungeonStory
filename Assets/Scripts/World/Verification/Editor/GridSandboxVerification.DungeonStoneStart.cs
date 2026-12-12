using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureDungeonStoneStart()
        {
            const string core = "demo-dungeon-stone";
            var world = host.World;
            using var report = new StreamWriter(EvidencePath("stone-start.txt")) { AutoFlush = true };
            void CheckStart(DungeonStory.World.Runtime.GridWorld candidate)
            {
                Assert.That(candidate.Facilities.Snapshots.Count, Is.EqualTo(1));
                Assert.That(candidate.Facilities.TryGetSnapshot(core, out var stone), Is.True);
                Assert.That(stone.Inventory.Count("ration-plate"), Is.EqualTo(54));
                Assert.That(stone.Inventory.Count("drinking-water"), Is.EqualTo(36));
                Assert.That(stone.Inventory.CountedTotal, Is.EqualTo(90));
                Assert.That(candidate.Construction.Workforce.WorkerSnapshots.Count, Is.EqualTo(3));
                foreach (var person in candidate.Construction.Workforce.WorkerSnapshots)
                {
                    Assert.That(person.Bag.CountedTotal, Is.Zero);
                    Assert.That(candidate.Grid.TryGetCell(person.Cell, out var cell), Is.True);
                    Assert.That(cell.Area, Is.EqualTo(CellArea.Exterior));
                    Assert.That(candidate.Grid.GetBoundary(new BoundaryCoord(person.Cell.X, person.Cell.Y + 3, BoundaryAxis.Horizontal)).Kind, Is.Not.EqualTo(BoundaryKind.Roof));
                }
            }
            CheckStart(world);
            CheckStart(GenerationSelectionVerification.Create(73911));
            report.WriteLine("PASS actual new-game and second seed: three residents, one stone, outdoor, 54 food+36 water, empty bags; no prebuilt rooms/beds/table/tools/materials.");
            world.Facilities.TryGetSnapshot(core, out var initial);
            int y = initial.Cell.Y;
            var people = world.Construction.Workforce.WorkerSnapshots.Select(w => w.Id).ToArray();
            var camera = host.WorldCamera;
            Assert.That(camera.orthographicSize, Is.LessThanOrEqualTo(6), "Fresh game must focus on the starting party.");
            for (int i = 0; i < 10; i++) yield return null;
            SaveDemoGame("stone-start.png");
            File.WriteAllText(EvidencePath("start.json"), JsonUtility.ToJson(GridWorldPersistence.Capture(world), true));
            int meals = 0; bool carried = false, delivered = false;
            void Meal(string actor, string item, int units)
            { if (Array.IndexOf(people, actor) >= 0 && item == "ration-plate") { meals += units; report.WriteLine($"MEAL {actor} {units} at {world.Facilities.SimulatedSeconds:F2}"); } }
            world.Residents.MealConsumed += Meal;
            var ground = world.Construction.Ground;
            var nodes = new[] { "wood", "stone" }.Select(item => ground.NodeSnapshots
                .Where(n => n.Item == item && !n.ExcavatesTerrain)
                .OrderBy(n => Math.Abs(n.Cell.X - initial.Cell.X)).First()).ToArray();
            foreach (var node in nodes)
            {
                Assert.That(ground.TryOrderHarvest(node.Cell, node.Units), Is.True);
                Assert.That(world.Facilities.TryRequestStock(core, node.Item, node.Units), Is.True);
                report.WriteLine($"DESIGNATE {node.Item} {node.Cell} {node.Units}; player-equivalent order, real starting resources.");
            }
            foreach (string id in people)
            {
                Assert.That(world.Residents.TrySetWorkPriority(id, ResidentWorkKinds.Harvesting, 1), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(id, ResidentWorkKinds.Hauling, 1), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(id, ResidentWorkKinds.Construction, 1), Is.True);
            }
            var target = new RenderTexture(1280, 720, 24); target.Create();
            var pixels = new Texture2D(1280, 720, TextureFormat.RGBA32, false);
            var previous = camera.targetTexture;
            string frames = EvidencePath("settling-frames"); Directory.CreateDirectory(frames);
            using var trace = new StreamWriter(EvidencePath("settling-frames.tsv")) { AutoFlush = true };
            trace.WriteLine("frame\treal\tgame\twood\tstone\tfood\twater\tbag");
            byte[] bitmap = new byte[54 + 1280 * 720 * 4];
            using (var writer = new BinaryWriter(new MemoryStream(bitmap)))
            {
                writer.Write((ushort)0x4d42); writer.Write(bitmap.Length); writer.Write(0); writer.Write(54);
                writer.Write(40); writer.Write(1280); writer.Write(720); writer.Write((ushort)1); writer.Write((ushort)32);
                writer.Write(0); writer.Write(1280 * 720 * 4); writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(0);
            }
            int frame = 0; double clipStart = -1, next = 0, start = Time.realtimeSinceStartupAsDouble;
            bool built = false, started = false;
            camera.targetTexture = target;
            host.SetSimulationSpeed(4);
            try
            {
                while (Time.realtimeSinceStartupAsDouble - start < 125)
                {
                    yield return null;
                    world.Facilities.TryGetSnapshot(core, out var stone);
                    int bag = world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count("wood") + w.Bag.Count("stone"));
                    carried |= bag > 0;
                    delivered |= stone.Inventory.Count("wood") > 0 && stone.Inventory.Count("stone") > 0;
                    if (bag > 0 && clipStart < 0)
                    {
                        clipStart = Time.realtimeSinceStartupAsDouble; next = clipStart; host.SetSimulationSpeed(1);
                        float left = Math.Min(initial.Cell.X, nodes[0].Cell.X) - 4, right = Math.Max(initial.Cell.X, nodes[0].Cell.X) + 4;
                        camera.orthographicSize = Mathf.Max(5, (right - left) * .5f / camera.aspect);
                        camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3((left + right) * .5f, y + 2, -10));
                    }
                    if (clipStart >= 0 && Time.realtimeSinceStartupAsDouble - clipStart < 15 && Time.realtimeSinceStartupAsDouble >= next)
                    {
                        next += .05;
                        camera.Render();
                        var active = RenderTexture.active; RenderTexture.active = target;
                        pixels.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0, false); RenderTexture.active = active;
                        var data = pixels.GetRawTextureData<byte>();
                        for (int p = 0; p < data.Length; p += 4)
                        { bitmap[p + 54] = data[p + 2]; bitmap[p + 55] = data[p + 1]; bitmap[p + 56] = data[p]; bitmap[p + 57] = 255; }
                        File.WriteAllBytes(Path.Combine(frames, frame.ToString("D4") + ".bmp"), bitmap);
                        trace.WriteLine($"{frame++}\t{Time.realtimeSinceStartupAsDouble:R}\t{world.Facilities.SimulatedSeconds:R}\t{stone.Inventory.Count("wood")}\t{stone.Inventory.Count("stone")}\t{stone.Inventory.Count("ration-plate")}\t{stone.Inventory.Count("drinking-water")}\t{bag}");
                    }
                    else if (clipStart >= 0 && Time.realtimeSinceStartupAsDouble - clipStart >= 15) host.SetSimulationSpeed(4);
                    if (delivered && !started)
                    {
                        Assert.That(world.Construction.TryStart("first-bed", "bed", new CellCoord(initial.Cell.X - 5, y), 0, out var reason), Is.True, reason);
                        started = true; report.WriteLine("BUILD first bed from harvested wood stored in the dungeon stone.");
                        var checkpoint = GridWorldPersistence.Capture(world);
                        File.WriteAllText(EvidencePath("building.json"), JsonUtility.ToJson(checkpoint, true));
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint, world, out var restored, out var failure), Is.True, failure);
                        Assert.That(restored.Facilities.TryGetSnapshot(core, out var copy), Is.True);
                        Assert.That(copy.Inventory.CountedTotal, Is.EqualTo(stone.Inventory.CountedTotal));
                        Assert.That(restored.Facilities.RequestedStock(core, "wood"), Is.EqualTo(world.Facilities.RequestedStock(core, "wood")));
                        report.WriteLine("PASS pending construction checkpoint restore: core stock and replenishment targets retained; no starting grant replay.");
                        world.Residents.MealConsumed -= Meal;
                        world = restored; host.ReplaceWorld(restored, host.Coordinates);
                        world.Residents.MealConsumed += Meal;
                    }
                    built |= world.Facilities.Contains("first-bed");
                    if (built && meals > 0 && stone.Inventory.Count("drinking-water") < 36 && frame >= 200) break;
                }
                host.SetSimulationSpeed(0);
                Assert.That(carried && delivered && built, Is.True, $"actual harvest/carry/deposit/build: {carried}/{delivered}/{built}");
                Assert.That(meals, Is.GreaterThan(0), "Residents must consume starting rations without a dining facility.");
                world.Facilities.TryGetSnapshot(core, out var end);
                Assert.That(end.Inventory.Count("drinking-water"), Is.LessThan(36), "Drink safe stock without a tap.");
                Assert.That(end.Inventory.Count("ration-plate"), Is.EqualTo(54 - meals));
                foreach (string id in people)
                    foreach (var entry in world.Residents.GetRecentActivity(id)) report.WriteLine($"JOURNAL {id} {entry.KindId}: {entry.Description} count={entry.Count}");
                var save = GridWorldPersistence.Capture(world);
                File.WriteAllText(EvidencePath("end.json"), JsonUtility.ToJson(save, true));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var resumed, out var error), Is.True, error);
                Assert.That(resumed.Facilities.TryGetSnapshot(core, out var copyEnd), Is.True);
                Assert.That(copyEnd.Inventory.CountedTotal, Is.EqualTo(end.Inventory.CountedTotal));
                Assert.That(resumed.Facilities.Contains("first-bed"), Is.True);
                report.WriteLine($"PASS carried={carried} delivered={delivered} built={built} meals={meals} safeWaterUsed={36-end.Inventory.Count("drinking-water")} frames={frame}; final save restored.");
                camera.orthographicSize = 5;
                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(initial.Cell.X, y + 2, -10));
                SaveDemoGame("settled.png");
            }
            finally
            {
                host.SetSimulationSpeed(0); world.Residents.MealConsumed -= Meal;
                camera.targetTexture = previous; target.Release(); UnityEngine.Object.DestroyImmediate(target); UnityEngine.Object.DestroyImmediate(pixels);
            }
        }
    }
}
