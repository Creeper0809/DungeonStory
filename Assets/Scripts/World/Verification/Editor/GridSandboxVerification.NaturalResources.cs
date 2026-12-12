using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;
using MouseButton = UnityEngine.InputSystem.LowLevel.MouseButton;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureNaturalResources(VisualElement root)
        {
            DungeonStory.Tests.WorldContracts.WorldPublicContractTests.InitialCellLayoutOwnsInputAndSurvivesRestore();
            var ground = host.World.Construction.Ground;
            var tree = ground.NodeSnapshots.First(n => n.DefinitionId == "wood");
            var rock = ground.NodeSnapshots.First(n => n.DefinitionId == "stone");
            int count = ground.NodeSnapshots.Count;
            Assert.That(count, Is.GreaterThanOrEqualTo(2));
            Assert.That(ground.NodeSnapshots.All(n => n.OrderedUnits == 0), Is.True);
            Assert.That(host.World.Grid.TryGetCell(tree.Cell, out var terrain) && terrain.Area == CellArea.Exterior, Is.True);
            int Stock(string item) => host.World.Facilities.Snapshots.Sum(s => s.Inventory.Count(item));
            int beforeWood = Stock("wood"), beforeStone = Stock("stone");
            SaveDemoGame("resources-overview.png");
            var camera = host.WorldCamera;
            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(42, 3, -10));
            camera.orthographicSize = 12;
            var previousCameraTarget = camera.targetTexture;
            var background = InputSystem.settings.backgroundBehavior;
            var editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            camera.targetTexture = uiTarget;
            var mouse = InputSystem.AddDevice<Mouse>("NaturalResourcesQA");
            void Click(string id)
            {
                var button = root.Q<Button>(id); Assert.That(button, Is.Not.Null, id);
                using var e = NavigationSubmitEvent.GetPooled(); e.target = button; button.SendEvent(e);
            }
            IEnumerable Tap(CellCoord cell)
            {
                Vector2 screen = camera.WorldToScreenPoint(host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(cell.X+.5f,cell.Y+.5f,0)));
                InputSystem.QueueStateEvent(mouse, new MouseState { position = screen }.WithButton(MouseButton.Left));
                for (int i=0;i<6;i++) yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = screen });
                for (int i=0;i<6;i++) yield return null;
            }
            try
            {
                Click("orders-open"); Click("orders-harvest-wood");
                foreach (var step in Tap(tree.Cell)) yield return step;
                Assert.That(ground.TryReadNode(tree.Cell, out var designated) && designated.OrderedUnits == tree.Units, Is.True);
                foreach (var step in Tap(tree.Cell)) yield return step;
                Assert.That(ground.TryReadNode(tree.Cell, out designated) && designated.OrderedUnits == tree.Units, Is.True, "Duplicate designation must not add quantity.");
                foreach (var step in Tap(rock.Cell)) yield return step;
                Assert.That(ground.TryReadNode(rock.Cell, out designated) && designated.OrderedUnits == 0, Is.True);
                Click("orders-harvest-stone");
                foreach (var step in Tap(rock.Cell)) yield return step;
                Assert.That(ground.TryReadNode(rock.Cell, out designated) && designated.OrderedUnits == rock.Units, Is.True);
                SaveDemoGame("resources-designated.png"); Click("orders-close");
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_RESOURCE_CARRY") == "1")
                {
                    foreach (var step in CaptureResourceCarry(camera)) yield return step;
                    yield break;
                }
                host.SetSimulationSpeed(1);
                double start = Time.realtimeSinceStartupAsDouble;
                while (!ground.TryReadNode(tree.Cell, out var cutting) || cutting.Units == tree.Units)
                {
                    if (Time.realtimeSinceStartupAsDouble-start > 45) throw new TimeoutException("Residents did not reach and harvest the designated tree.");
                    yield return null;
                }
                host.SetSimulationSpeed(0);
                var checkpoint = GridWorldPersistence.Capture(host.World);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint, host.World, out var next, out var failure), Is.True, failure);
                host.ReplaceWorld(next, host.Coordinates);
                for (int i=0;i<10;i++) yield return null;
                Assert.That(next.Construction.Ground.NodeSnapshots.Count, Is.EqualTo(count));
                SaveDemoGame("resources-working.png");
                var scene = new RenderTexture(1280,720,24) { filterMode = FilterMode.Point }; scene.Create();
                var pixels = new Texture2D(1280,720,TextureFormat.RGB24,false);
                var frames = new byte[300][]; var stamps = new double[frames.Length];
                var previous = camera.targetTexture;
                try
                {
                    camera.targetTexture = scene; host.SetSimulationSpeed(1);
                    start = Time.realtimeSinceStartupAsDouble;
                    for (int i=0;i<frames.Length;i++)
                    {
                        while (Time.realtimeSinceStartupAsDouble < start+i/25.0) yield return null;
                        camera.Render();
                        var active = RenderTexture.active; RenderTexture.active = scene;
                        pixels.ReadPixels(new Rect(0,0,1280,720),0,0,false); RenderTexture.active = active;
                        frames[i] = pixels.GetRawTextureData<byte>().ToArray(); stamps[i] = Time.realtimeSinceStartupAsDouble;
                        yield return null;
                    }
                    host.SetSimulationSpeed(0);
                    string folder = EvidencePath("harvesting-frames"); Directory.CreateDirectory(folder);
                    for (int i=0;i<frames.Length;i++)
                    { pixels.LoadRawTextureData(frames[i]); File.WriteAllBytes(Path.Combine(folder,i.ToString("D3")+".png"),pixels.EncodeToPNG()); }
                    File.WriteAllLines(Path.Combine(folder,"timestamps.txt"), stamps.Select(s => s.ToString("R",System.Globalization.CultureInfo.InvariantCulture)));
                }
                finally { camera.targetTexture = previous; scene.Release(); UnityEngine.Object.DestroyImmediate(scene); UnityEngine.Object.DestroyImmediate(pixels); }
                host.SetSimulationSpeed(4); start = Time.realtimeSinceStartupAsDouble;
                while (Stock("wood") != beforeWood+tree.Units || Stock("stone") != beforeStone+rock.Units)
                {
                    if (Time.realtimeSinceStartupAsDouble-start > 30)
                    {
                        File.WriteAllText(EvidencePath("unfinished-world.json"), JsonUtility.ToJson(GridWorldPersistence.Capture(host.World),true));
                        throw new TimeoutException($"Harvest/haul unfinished: wood={Stock("wood")}, stone={Stock("stone")}; piles={host.World.Construction.Ground.PileSnapshots.Count}; workers="+
                            string.Join(",",host.World.Construction.Workforce.WorkerSnapshots.Select(w=>$"{w.Id}:{w.Stage}:{w.Cell}:next={w.NextCell}:wood={w.Bag.Count("wood")}:stone={w.Bag.Count("stone")}:paused={w.Paused}")));
                    }
                    yield return null;
                }
                host.SetSimulationSpeed(0);
                Assert.That(next.Construction.Ground.TryReadNode(tree.Cell,out _), Is.False);
                Assert.That(next.Construction.Ground.TryReadNode(rock.Cell,out _), Is.False);
                Assert.That(next.Construction.Ground.NodeSnapshots.Count, Is.EqualTo(count-2), "Unordered resources remain.");
                string[] HarvestLog()
                    => host.World.Residents.EnrolledResidents.SelectMany(id => host.World.Residents.GetRecentActivity(id))
                        .Where(e => e.KindId == "journal:harvest-completed")
                        .Select(e => $"{e.EventId}:{e.Count}:{e.Description}").OrderBy(e => e).ToArray();
                var harvestLog = HarvestLog();
                Assert.That(harvestLog.Length, Is.GreaterThan(0), "Successful harvests must reach the existing character journal.");
                var completed = GridWorldPersistence.Capture(next);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(completed,next,out var loaded,out failure), Is.True,failure);
                host.ReplaceWorld(loaded,host.Coordinates);
                Assert.That(Stock("wood"), Is.EqualTo(beforeWood+tree.Units));
                Assert.That(Stock("stone"), Is.EqualTo(beforeStone+rock.Units));
                CollectionAssert.AreEqual(harvestLog, HarvestLog(), "Restore must not duplicate harvest journal entries.");
                for (int i=0;i<10;i++) yield return null;
                SaveDemoGame("resources-delivered.png");
                File.WriteAllText(EvidencePath("natural-resources.txt"),
                    $"PASS real Demo initial SO nodes={count}; actual command UI wood={tree.Units}, stone={rock.Units}; duplicate/wrong-kind designation; autonomous harvesting and common ground hauling; mid-harvest and completed checkpoints preserve quantity; unmarked nodes remain.\nWood {beforeWood}->{Stock("wood")}; stone {beforeStone}->{Stock("stone")}.\n1x camera frames: {frames.Length}, actual FPS={(frames.Length-1)/(stamps[^1]-stamps[0]):F2}.\n");
            }
            finally
            {
                host.SetSimulationSpeed(0); camera.targetTexture = previousCameraTarget;
                InputSystem.RemoveDevice(mouse);
                InputSystem.settings.backgroundBehavior = background;
                InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
            }
        }

        private static IEnumerable CaptureResourceCarry(Camera camera)
        {
            host.SetSimulationSpeed(0);
            string workerId = null;
            string item = "wood";
            int Stored() => host.World.Facilities.Snapshots.Sum(s => s.Inventory.Count(item));
            int before = Stored();
            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(32.5f, 1.6f, -10));
            camera.orthographicSize = 3.95f;
            const int maxFrames = 1125;
            var target = new RenderTexture(960,360,24) { filterMode = FilterMode.Point }; target.Create();
            var pixels = new Texture2D(960,360,TextureFormat.RGB24,false);
            var frames = new Queue<byte[]>();
            var stamps = new Queue<double>();
            var trace = new Queue<string>();
            var previous = camera.targetTexture;
            int peak = 0, carriedFrames = 0, arrivalFrame = -1, afterPickup = 0;
            try
            {
                camera.targetTexture = target;
                yield return null;
                host.SetSimulationSpeed(1);
                double started = Time.realtimeSinceStartupAsDouble;
                for (int i = 0; afterPickup < maxFrames; i++)
                {
                    while (Time.realtimeSinceStartupAsDouble < started+i/25.0) yield return null;
                    var workers = host.World.Construction.Workforce.WorkerSnapshots;
                    if (workerId == null)
                    {
                        foreach (var candidate in workers)
                            if (candidate.Cell.X >= 35 && candidate.Bag.Count(item) > 0)
                            { workerId = candidate.Id; before = Stored(); break; }
                        if (workerId == null && Time.realtimeSinceStartupAsDouble-started > 180)
                            throw new TimeoutException("No resident picked up harvested wood: "+string.Join(",",workers.Select(w=>$"{w.Id}:{w.Stage}:{w.Cell}:wood={w.Bag.Count(item)}")));
                    }
                    if (workerId != null)
                    {
                        var worker = workers.First(w => w.Id == workerId);
                        int carried = worker.Bag.Count(item);
                        peak = Math.Max(peak, carried);
                        if (carried > 0) carriedFrames++;
                        if (peak > 0 && carried == 0 && arrivalFrame < 0)
                        {
                            Assert.That(Stored(), Is.GreaterThanOrEqualTo(before+peak), "The carried cargo must actually reach storage.");
                            arrivalFrame = afterPickup;
                        }
                        afterPickup++;
                    }
                    // The pickup can finish within one tick. Retain the previous second instead of
                    // requiring an intermediate GroundPickup state to remain visible between frames.
                    if (workerId == null && frames.Count >= 25)
                    { frames.Dequeue(); stamps.Dequeue(); trace.Dequeue(); }
                    camera.Render();
                    var active = RenderTexture.active; RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0,0,960,360),0,0,false); RenderTexture.active = active;
                    double stamp = Time.realtimeSinceStartupAsDouble;
                    frames.Enqueue(pixels.GetRawTextureData<byte>().ToArray()); stamps.Enqueue(stamp);
                    trace.Enqueue(string.Join("\n",workers.Select(w => $"{stamp:R}\t{w.Id}\t{w.Stage}\t{w.Cell.X}\t{w.Cell.Y}\t{w.Bag.Count(item)}\t{Stored()}")));
                    if (arrivalFrame >= 0 && afterPickup-arrivalFrame >= 25) break;
                    yield return null;
                }
                host.SetSimulationSpeed(0);
                string folder = EvidencePath("carry-frames"); Directory.CreateDirectory(folder);
                int frameCount = frames.Count, index = 0;
                foreach (var frame in frames)
                { pixels.LoadRawTextureData(frame); File.WriteAllBytes(Path.Combine(folder,(index++).ToString("D4")+".png"),pixels.EncodeToPNG()); }
                File.WriteAllLines(Path.Combine(folder,"timestamps.txt"), stamps.Select(s => s.ToString("R",System.Globalization.CultureInfo.InvariantCulture)));
                File.WriteAllText(EvidencePath("carry-trace.tsv"), "seconds\tresident\tstage\tx\ty\tbag\tstock\n"+string.Join("\n",trace));
                Assert.That(arrivalFrame, Is.GreaterThan(0), "The film must include actual unloading.");
                Assert.That(carriedFrames, Is.GreaterThan(25), "The film must include visible loaded travel.");
                File.WriteAllText(EvidencePath("natural-resources.txt"), $"PASS actual Demo ground pickup to storage: {workerId}, {item}, peak bag={peak}, stock {before}->{Stored()}, loaded frames={carriedFrames}, arrival={arrivalFrame}, frames={frameCount}, actual FPS={(frameCount-1)/(stamps.Last()-stamps.First()):F2}.\n");
            }
            finally { host.SetSimulationSpeed(0); camera.targetTexture = previous; target.Release(); UnityEngine.Object.DestroyImmediate(target); UnityEngine.Object.DestroyImmediate(pixels); }
        }
    }
}
