using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureCenteredLandscape()
        {
            using var report = new StreamWriter(EvidencePath("landscape.txt")) { AutoFlush = true };
            var world = host.World;
            void CheckCenter(DungeonStory.World.Runtime.GridWorld candidate)
            {
                var people = candidate.Construction.Workforce.WorkerSnapshots;
                Assert.That(people.Count, Is.EqualTo(3));
                Assert.That(candidate.Facilities.TryGetSnapshot("demo-dungeon-stone", out var stone), Is.True);
                int left = Math.Min(people.Min(w => w.Cell.X), stone.Cell.X);
                int right = Math.Max(people.Max(w => w.Cell.X), stone.Cell.X);
                Assert.That((left + right + 1) * .5f, Is.EqualTo(candidate.Grid.Width * .5f).Within(.5f));
                Assert.That(stone.Inventory.Count("ration-plate"), Is.EqualTo(54));
                Assert.That(stone.Inventory.Count("drinking-water"), Is.EqualTo(36));
                for (int x = left - 18; x <= right + 18; x++)
                {
                    Assert.That(candidate.Grid.TryGetCell(new CellCoord(x, stone.Cell.Y - 1), out var ground), Is.True);
                    Assert.That(ground.Area, Is.EqualTo(CellArea.Blocked), "Continuous starting ground at " + x);
                    for (int y = stone.Cell.Y; y < stone.Cell.Y + 3; y++)
                    {
                        Assert.That(candidate.Grid.TryGetCell(new CellCoord(x, y), out var air), Is.True);
                        Assert.That(air.Area, Is.Not.EqualTo(CellArea.Blocked), "Flat building clearance at " + x);
                    }
                }
                report.WriteLine($"PASS grid {candidate.Grid.Width}x{candidate.Grid.Height}, residents x={string.Join(",",people.Select(w=>w.Cell.X))}, stone={stone.Cell}, flat supported land x={left-18}..{right+18}, rations 54/36.");
            }
            CheckCenter(world);
            CheckCenter(GenerationSelectionVerification.Create(73911));
            var save = GridWorldPersistence.Capture(world);
            File.WriteAllText(EvidencePath("centered-start.json"), JsonUtility.ToJson(save, true));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out var failure), Is.True, failure);
            CheckCenter(restored);
            SaveDemoGame("center-start-hud.png");
            var camera = host.WorldCamera;
            var oldPosition = camera.transform.position; float oldSize = camera.orthographicSize;
            var oldTarget = camera.targetTexture; var oldClear = camera.backgroundColor;
            var target = new RenderTexture(1280, 720, 24); target.Create();
            var pixels = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            int Surface(int x)
            {
                for (int y = world.Grid.Height - 1; y >= 0; y--)
                    if (world.Grid.TryGetCell(new CellCoord(x, y), out var cell) && cell.IsNaturalTerrain && cell.Area == CellArea.Blocked) return y + 1;
                throw new InvalidOperationException("No surface at " + x);
            }
            void Pose(float x, float y, float size)
            {
                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x, y, -10));
                camera.orthographicSize = size;
            }
            void Render(string file)
            {
                camera.backgroundColor = Color.magenta;
                RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = target });
                var previous = RenderTexture.active; RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0,0,1280,720),0,0,false); RenderTexture.active=previous;
                var bytes = pixels.GetRawTextureData<byte>();
                int clear = 0;
                for (int i = 0; i < bytes.Length; i += 3)
                    if (bytes[i] > 245 && bytes[i+1] < 10 && bytes[i+2] > 245) clear++;
                Assert.That(clear, Is.Zero, "Camera clear color leaked through scenery at " + file);
                File.WriteAllBytes(EvidencePath(file), pixels.EncodeToPNG());
            }
            string[] Layout() => UnityEngine.Object.FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None)
                .Where(v => v.enabled && v.name.StartsWith("Native backdrop ", StringComparison.Ordinal))
                .Select(v => v.name + ":" + v.transform.localPosition.ToString("F5"))
                .OrderBy(v => v, StringComparer.Ordinal).ToArray();
            try
            {
                camera.targetTexture = target;
                float middle = world.Grid.Width * .5f, surface = Surface((int)middle);
                Pose(middle, surface + 3, 16);
                Render("starter-land.png");
                var poses = new[] {
                    new Vector3(middle,surface+2,6), new Vector3(0,Surface(0)+2,8),
                    new Vector3(world.Grid.Width,Surface(world.Grid.Width-1)+2,8),
                    new Vector3(middle,world.Grid.Height*.5f,40),
                    new Vector3(middle,surface,100), new Vector3(-24,Surface(0)+2,18),
                    new Vector3(world.Grid.Width+24,Surface(world.Grid.Width-1)+2,18) };
                var names = new[] { "center", "left-edge", "right-edge", "whole-map", "maximum-zoom", "outside-left", "outside-right" };
                for (int i=0;i<poses.Length;i++)
                {
                    Pose(poses[i].x,poses[i].y,poses[i].z);
                    // No Update/yield between the move and render: reproduce the reported first-frame seam.
                    Render(names[i]+"-instant.png");
                    var instant = Layout(); Assert.That(instant.Length, Is.GreaterThan(0));
                    for (int wait=0;wait<5;wait++) yield return null;
                    Render(names[i]+".png");
                    CollectionAssert.AreEqual(instant,Layout(),"Backdrop cannot lag the camera: "+names[i]);
                    report.WriteLine("PASS instant and settled camera coverage/layout: "+names[i]);
                }
                var renderers = UnityEngine.Object.FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None);
                foreach (var view in renderers)
                    if (view.enabled && view.sprite && view.name.StartsWith("Native backdrop ",StringComparison.Ordinal))
                        Assert.That(view.transform.localScale.x / view.sprite.pixelsPerUnit,
                            Is.EqualTo(1f/64).Within(.00001f), "Preserve existing native pixel density.");
                string folder=EvidencePath("pan-frames"); Directory.CreateDirectory(folder);
                for (int frame=0;frame<100;frame++)
                {
                    float t=frame/99f;
                    Pose(Mathf.Lerp(-10,world.Grid.Width+10,t),surface+3,14);
                    Render("pan-frames/"+frame.ToString("D4")+".png");
                    yield return null;
                }
                report.WriteLine("PASS 100 consecutive camera-move renders, no clear-color holes; native sprite pixel scale retained. Pan playback 20fps (camera sweep, simulation paused).");
            }
            finally
            {
                camera.targetTexture=oldTarget; camera.backgroundColor=oldClear;
                camera.transform.position=oldPosition; camera.orthographicSize=oldSize;
                target.Release(); UnityEngine.Object.DestroyImmediate(target); UnityEngine.Object.DestroyImmediate(pixels);
            }
        }
    }
}
