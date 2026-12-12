using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        // Uses the generated Demo and its ordinary mining orders; no terrain/worker teleport.
        private static IEnumerator CaptureNaturalWater()
        {
            var world = host.World;
            Assert.That(world.Liquids, Is.Not.Null);
            var lake = new List<CellCoord>();
            for (int y = 0; y < world.Grid.Height; y++)
            for (int x = 0; x < world.Grid.Width; x++)
            {
                var c = new CellCoord(x, y);
                if (world.Liquids.UnitsAt(c) > 0 && world.Grid.TryGetCell(c, out var cell) && cell.IsNaturalCavity) lake.Add(c);
            }
            Assert.That(lake.Count, Is.GreaterThan(0));
            int left = lake.Min(c => c.X), right = lake.Max(c => c.X), bottom = lake.Min(c => c.Y);
            // Approach the opposite bank from the spring so we do not mine its source floor.
            int bank = right + 1;
            var breach = new CellCoord(bank, bottom);
            var reverse = new List<CellCoord>();
            var step = breach;
            while (world.Grid.TryGetCell(step, out var cell) && cell.Area == CellArea.Blocked)
            {
                reverse.Add(step);
                step = new CellCoord(step.X + 1, step.Y + 1);
            }
            Assert.That(world.Grid.Contains(step), Is.True, "A natural diagonal approach must remain on the map.");
            reverse.Reverse();
            var dig = new List<CellCoord>();
            foreach (var c in reverse)
            {
                var head = new CellCoord(c.X, c.Y + 1);
                if (world.Construction.Ground.TryReadNode(head, out _) && !dig.Contains(head)) dig.Add(head);
                if (!dig.Contains(c)) dig.Add(c);
            }
            Assert.That(dig.Count, Is.GreaterThan(0));
            var camera = host.WorldCamera;
            var previous = camera.targetTexture;
            RenderTexture target = null;
            Texture2D pixels = null;
            var frames = new List<byte[]>();
            var stamps = new List<double>();
            var trace = new List<string>();
            double deadline = Time.realtimeSinceStartupAsDouble + 150;
            void Check(string phase)
            {
                UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
                if (Time.realtimeSinceStartupAsDouble > deadline)
                    throw new TimeoutException("Natural water " + phase + ": " + string.Join(";", host.World.Construction.Workforce.WorkerSnapshots.Select(w => $"{w.Id}:{w.Stage}:{w.Cell}")));
            }
            void Focus(float x, float y, float size)
            {
                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x, y, -10));
                camera.orthographicSize = size;
            }
            void Snapshot(string name)
            {
                var old = camera.targetTexture; camera.targetTexture = uiTarget;
                try { SaveDemoGame("water-" + name + ".png"); }
                finally { camera.targetTexture = old; }
                File.WriteAllText(EvidencePath("water-" + name + "-world.json"), JsonUtility.ToJson(GridWorldPersistence.Capture(host.World), true));
            }
            bool OutsideLakeWet() => host.World.Liquids.UnitsAt(new CellCoord(bank, bottom + 1)) > 0 || host.World.Liquids.UnitsAt(breach) > 0;
            void Order(CellCoord c)
            {
                Assert.That(host.World.Construction.Ground.TryReadNode(c, out var n), Is.True, "Mining node " + c);
                Assert.That(host.World.Construction.Ground.TryOrderHarvest(c, n.Units), Is.True, "Mining designation " + c);
            }
            try
            {
                // Filming includes a long excavation approach. Provide real, finite supplies
                // through normal storage/hauling instead of suppressing needs or changing rates.
                var supply = world.Facilities.Snapshots.Single(f => f.Id == "demo-supplies");
                Assert.That(world.Facilities.TryPlaceForSetup("water-film-provisions", "demo-start-storage",
                    new CellCoord(supply.Cell.X + 1, supply.Cell.Y), 0, out var provisionFailure), Is.True, provisionFailure);
                Assert.That(world.Facilities.TryDepositItem("water-film-provisions", "drinking-water", 96), Is.True);
                Assert.That(world.Facilities.TryDepositItem("water-film-provisions", "ration-plate", 32), Is.True);
                camera.targetTexture = uiTarget;
                Focus(world.Grid.Width * .5f, world.Grid.Height * .5f, world.Grid.Width * 9f / 32f + 1);
                for (int i = 0; i < 8; i++) { Check("overview"); yield return null; }
                Snapshot("generated-map");
                // The normal floor command provides a dry crossing over the two-cell spring basin.
                foreach (var spring in world.NaturalResourceSites.Where(s => s.EmitsLiquid))
                    Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(spring.Cell.X, spring.Cell.Y + 1, BoundaryAxis.Horizontal),
                        new CellBoundary(BoundaryKind.Floor)) }, out _, out var bridgeFailure), Is.True, bridgeFailure.ToString());
                File.WriteAllText(EvidencePath("water-designations.txt"), string.Join("\n", dig));
                Focus(right, bottom + 3, 6);
                Snapshot("sealed-lake");
                // Open all approach cells except the lake's immediate side wall.
                var approach = dig.Where(c => c.X > bank).ToArray();
                foreach (var c in approach) Order(c);
                host.SetSimulationSpeed(4);
                double progressUntil = Time.realtimeSinceStartupAsDouble + 32;
                int remaining = approach.Length;
                while (remaining != 0)
                {
                    Check("approach");
                    int nowRemaining = approach.Count(c => host.World.Construction.Ground.TryReadNode(c, out _));
                    if (nowRemaining < remaining) progressUntil = Time.realtimeSinceStartupAsDouble + 32;
                    remaining = nowRemaining;
                    if (Time.realtimeSinceStartupAsDouble > progressUntil) throw new TimeoutException("Mining approach has no progress: " + remaining);
                    yield return null;
                }
                host.SetSimulationSpeed(0);
                Snapshot("before-breach");
                foreach (var c in dig.Where(c => c.X == bank)) Order(c);
                target = new RenderTexture(640, 360, 24) { filterMode = FilterMode.Point }; target.Create();
                pixels = new Texture2D(640, 360, TextureFormat.RGB24, false);
                camera.targetTexture = target;
                host.SetSimulationSpeed(1);
                double next = Time.realtimeSinceStartupAsDouble, floodedAt = -1;
                while (floodedAt < 0 || Time.realtimeSinceStartupAsDouble - floodedAt < 10)
                {
                    Check("breach/flow");
                    while (Time.realtimeSinceStartupAsDouble < next) { Check("film"); yield return null; }
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (floodedAt < 0 && OutsideLakeWet()) floodedAt = now;
                    if (floodedAt < 0 && frames.Count >= 100) { frames.RemoveAt(0); stamps.RemoveAt(0); trace.RemoveAt(0); }
                    camera.Render();
                    var active = RenderTexture.active; RenderTexture.active = target;
                    try { pixels.ReadPixels(new Rect(0, 0, 640, 360), 0, 0, false); }
                    finally { RenderTexture.active = active; }
                    frames.Add(pixels.GetRawTextureData<byte>().ToArray()); stamps.Add(now);
                    trace.Add(now.ToString("R", CultureInfo.InvariantCulture) + "\t" + host.World.Liquids.TotalUnits + "\t" + host.World.Liquids.UnitsAt(breach) + "\t" +
                        string.Join(";", host.World.Construction.Workforce.WorkerSnapshots.Select(w => $"{w.Id}:{w.Stage}:{w.Cell}:next={w.NextCell}:bag={w.Bag.CountedTotal}")));
                    next = now + .04;
                    yield return null;
                }
                host.SetSimulationSpeed(0);
                Assert.That(OutsideLakeWet(), Is.True, "Water must leave the initial lake through mined cells.");
                Snapshot("flooding");
                long total = host.World.Liquids.TotalUnits;
                var saved = GridWorldPersistence.Capture(host.World);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, host.World, out var restored, out var failure), Is.True, failure);
                Assert.That(restored.Liquids.TotalUnits, Is.EqualTo(total));
                Assert.That(restored.NaturalResourceSites.Count, Is.EqualTo(host.World.NaturalResourceSites.Count));
                host.ReplaceWorld(restored, host.Coordinates);
                for (int i = 0; i < 8; i++) { Check("restore"); yield return null; }
                Snapshot("restored");
                File.WriteAllText(EvidencePath("water-play.txt"), $"PASS actual generated Demo; ordinary resident mining {dig.Count} designated cells; water escaped finite lake; total {total} units retained after world restore; sites {restored.NaturalResourceSites.Count}.\nControlled inputs: 96 water + 32 meals in an additional ordinary storage, normal floor command over spring, camera framing, 4x approach then 1x recording. Original schedule, needs, body, work, reservations and flow remain enabled.\n");
            }
            finally
            {
                Snapshot("stopped");
                host.SetSimulationSpeed(0); camera.targetTexture = previous;
                string folder = EvidencePath("water-frames"); Directory.CreateDirectory(folder);
                if (pixels != null)
                    for (int i = 0; i < frames.Count; i++)
                    { pixels.LoadRawTextureData(frames[i]); File.WriteAllBytes(Path.Combine(folder, i.ToString("D3") + ".png"), pixels.EncodeToPNG()); }
                File.WriteAllLines(Path.Combine(folder, "timestamps.txt"), stamps.Select(t => t.ToString("R", CultureInfo.InvariantCulture)));
                File.WriteAllLines(EvidencePath("water-trace.tsv"), new[] { "seconds\ttotal\tbreach\tworkers" }.Concat(trace));
                if (pixels != null) UnityEngine.Object.DestroyImmediate(pixels);
                if (target != null) { target.Release(); UnityEngine.Object.DestroyImmediate(target); }
            }
        }
    }
}
