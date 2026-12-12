using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Persistence;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureFireItemWork(Action<string> capture, string report)
        {
            var original = host.World;
            var mapping = host.Coordinates;
            var camera = host.WorldCamera;
            var position = camera.transform.position;
            float size = camera.orthographicSize;
            try
            {
                var world = FireWorldTests.Create();
                host.ReplaceWorld(world, mapping);
                host.SetSimulationSpeed(0);
                camera.orthographicSize = 4.4f;
                camera.transform.position = mapping.CellToWorld.MultiplyPoint3x4(new Vector3(9, 1, -10));
                FireWorldTests.Ignite(world);
                for (int i = 0; i < 12; i++) yield return null;
                capture("fire-item-start");
                string directory = EvidencePath("fire-item-frames");
                Directory.CreateDirectory(directory);
                using var times = new StreamWriter(Path.Combine(directory, "frames.tsv"));
                times.WriteLine("frame\trealtime\tinputGameSeconds");
                double next = Time.realtimeSinceStartupAsDouble, first = 0, last = 0;
                bool reloaded = false, finished = false;
                int tail = 0, frames = 0;
                for (int frame = 0; frame < 600; frame++)
                {
                    while (Time.realtimeSinceStartupAsDouble < next) yield return null;
                    next += .05;
                    world.Tick(.05, FireWorldTests.Ambient);
                    if (!reloaded && FireWorldTests.CarriedWater(world) > 0)
                    {
                        Assert.That(FireWorldTests.PhysicalWater(world), Is.EqualTo(12));
                        var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                        File.WriteAllText(EvidencePath("fire-item-loaded.json"), JsonUtility.ToJson(saved));
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
                        world = restored; host.ReplaceWorld(world, mapping);
                        Assert.That(FireWorldTests.PhysicalWater(world), Is.EqualTo(12));
                        reloaded = true;
                    }
                    yield return null;
                    capture("fire-item-frames/frame-" + frame.ToString("D3"));
                    last = Time.realtimeSinceStartupAsDouble;
                    if (frame == 0) first = last;
                    times.WriteLine(frame + "\t" + last.ToString("F6", CultureInfo.InvariantCulture) + "\t" +
                        ((frame + 1) * .05).ToString("F6", CultureInfo.InvariantCulture));
                    next = Math.Max(next, last); frames++;
                    finished = world.Fire.TryRead(FireWorldTests.Kitchen, out var fire) && !fire.Burning;
                    if (finished && ++tail >= 40) break;
                }
                Assert.That(reloaded, Is.True, "The filmed duty must collect actual stock and reload while carrying it.");
                Assert.That(finished, Is.True, "The filmed residents must finish the suppression.");
                Assert.That(FireWorldTests.PhysicalWater(world), Is.EqualTo(8));
                int records = world.Construction.Workforce.WorkerSnapshots.Sum(worker => world.Residents.GetRecentActivity(worker.Id)
                    .Where(entry => entry.Description.Contains("진화 · " + FireWorldTests.Kitchen)).Sum(entry => entry.Count));
                Assert.That(records, Is.EqualTo(1));
                capture("fire-item-complete");
                File.AppendAllText(EvidencePath(report), "PASS actual renderer, resident pickup/walk/suppression and loaded-cargo JSON restore: water12 -> 8, completion record1. Controlled fire fixture, 1x game input; target20fps/measured " +
                    ((frames - 1) / (last - first)).ToString("F2", CultureInfo.InvariantCulture) + "fps, " + frames + " captures.\n");
            }
            finally
            {
                host.ReplaceWorld(original, mapping);
                camera.transform.position = position; camera.orthographicSize = size;
            }
        }
    }
}
