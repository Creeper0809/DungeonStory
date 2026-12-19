using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Environment;
using DungeonStory.World.Exploration;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        // Opt-in extension of the existing DemoCatalog surface-lighting fixture and
        // HDR-to-SDR camera capture; no content authoring or unrelated fixtures.
        private static IEnumerator CaptureShadowReadability(GridWorld world, Camera camera, Texture2D pixels,
            Action<string> capture, string outdoorActor, string secondActor)
        {
            using var report = new StreamWriter(EvidencePath("shadow-readability.txt")) { AutoFlush = true };
            Assert.That(world.Construction.Ground.TryAddNode(new CellCoord(5, 9), "wood", 3), Is.True,
                "Reuse the registered Demo tree artwork, not a substitute caster.");
            Assert.That(world.Facilities.TryPlaceForSetup("shadow-proof-torch", "cave-torch", new CellCoord(12, 9), 0, out var reason), Is.True, reason);
            host.SetSimulationSpeed(0);
            host.SetEnvironmentInputs(new EnvironmentStepInputs(20, 0));
            var baseline = GridWorldPersistence.CaptureForSceneReload(world);
            foreach (int hour in new[] { 2, 8, 10, 12, 16 })
            {
                baseline.calendar.elapsedSeconds = ((hour - baseline.calendar.startHour + 24) % 24) * baseline.calendar.secondsPerDay / 24;
                baseline.weather = SavedWeatherProfile.Capture(new WeatherDefinition(73, 1440, 1440, 1440, 1, 0, 1, 1));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(baseline, world, out var next, out reason), Is.True, reason);
                world = next; host.ReplaceWorld(world, host.Coordinates);
                camera.orthographicSize = 3.6f;
                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(5, 10.35f, -10));
                host.SetSimulationSpeed(1);
                double until = Time.realtimeSinceStartupAsDouble + .8;
                while (Time.realtimeSinceStartupAsDouble < until) yield return null;
                host.SetSimulationSpeed(0);
                for (int frame = 0; frame < 3; frame++) yield return null;
                string stage = "outdoor-" + hour;
                capture(EvidencePath("shadow-" + stage + ".png"));
                if (hour == 2 || hour == 10 || hour == 16)
                    VerifyProjection(stage, "Character", "Natural resource");
                var direction = Shader.GetGlobalVector("_DungeonSkyDirection");
                if (hour == 8) Assert.That(direction.x, Is.GreaterThan(0));
                if (hour == 12) Assert.That(Math.Abs(direction.x), Is.LessThan(.03));
                if (hour == 16) Assert.That(direction.x, Is.LessThan(0));
                report.WriteLine($"OUTDOOR hour={hour}; direction={direction}; tree=(5,9); residents=(3,9)/(7,9); roof/table included; inspect silhouette, contact and projected shadow contrast in PNG.");
            }

            var night = GridWorldPersistence.CaptureForSceneReload(world);
            night.calendar.elapsedSeconds = ((23 - night.calendar.startHour + 24) % 24) * night.calendar.secondsPerDay / 24;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(night, world, out var indoors, out reason), Is.True, reason);
            world = indoors; host.ReplaceWorld(world, host.Coordinates);
            Assert.That(world.CharacterOrderCommands.TryIssue(outdoorActor, new OrderTarget("tactics", "11:9", "move"), out reason), Is.True, reason);
            Assert.That(world.CharacterOrderCommands.TryIssue(secondActor, new OrderTarget("tactics", "13:9", "move"), out reason), Is.True, reason);
            host.SetSimulationSpeed(1);
            double deadline = Time.realtimeSinceStartupAsDouble + 45;
            while (!At(outdoorActor, 11) || !At(secondActor, 13))
            { Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline), "The actual residents must enter the torch-lit room."); yield return null; }
            camera.orthographicSize = 4;
            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(13, 9.8f, -10));
            double settle = Time.realtimeSinceStartupAsDouble + 1;
            while (Time.realtimeSinceStartupAsDouble < settle) yield return null;
            host.SetSimulationSpeed(0);
            for (int frame = 0; frame < 3; frame++) yield return null;
            Assert.That(world.Facilities.TryGetSnapshot("shadow-proof-torch", out var torch) && torch.Operational, Is.True);
            Assert.That(world.Environment.Query.TryGetValue("light", new CellCoord(13, 9), out var lit), Is.True);
            Assert.That(lit, Is.GreaterThan(0));
            capture(EvidencePath("shadow-indoor-torch-on.png"));
            VerifyProjection("indoor-torch-on", "Character", "Furniture");
            Assert.That(world.TryRemove("shadow-proof-torch", out _, out var failure), Is.True, failure.ToString());
            host.SetSimulationSpeed(1);
            settle = Time.realtimeSinceStartupAsDouble + 1;
            while (Time.realtimeSinceStartupAsDouble < settle) yield return null;
            host.SetSimulationSpeed(0);
            for (int frame = 0; frame < 3; frame++) yield return null;
            world.CaptureCheckpoint(false); // Publish the real changed lighting/knowledge before reading it.
            int remembered = 0, unknown = 0;
            for (int y = 0; y < world.Grid.Height; y++) for (int x = 0; x < world.Grid.Width; x++)
            { var state = world.Exploration.Read(new CellCoord(x, y)); if (state == CellKnowledge.Remembered) remembered++; else if (state == CellKnowledge.Unknown) unknown++; }
            Assert.That(remembered, Is.GreaterThan(0)); Assert.That(unknown, Is.GreaterThan(0));
            Assert.That(world.Environment.Query.TryGetValue("light", new CellCoord(13, 9), out var unlit), Is.True);
            Assert.That(unlit, Is.LessThan(lit));
            capture(EvidencePath("shadow-indoor-torch-off-memory.png"));
            VerifyExplorationGpuMask();
            report.WriteLine($"INDOOR torch=(12,9), actors=(11,9)/(13,9), table=(14,9); source distances 1..3 cells; light={lit:R}->{unlit:R}; remembered={remembered}; unknown={unknown}.");
            report.WriteLine("PASS capture path, actual torch light, solar directions and exploration mask contract. New shadow shape/opacity/readability requires PNG review; no pixel appearance or performance PASS is claimed.");

            // Same camera, time, pose and exposure. Only the projected silhouette is omitted.
            // Compare the floor band in the rendered image, excluding the HUD and actor portraits.
            void VerifyProjection(string stage, params string[] groups)
            {
                var normal = pixels.GetPixels32();
                var renderers = host.GetComponentsInChildren<MeshRenderer>();
                foreach (string group in groups)
                {
                    var selected = renderers.Where(r => r.enabled && !r.forceRenderingOff &&
                        r.name == group + " projected silhouettes").ToArray();
                    Assert.That(selected.Length, Is.Positive, group + " projection absent in " + stage);
                    try
                    {
                        foreach (var r in selected) r.forceRenderingOff = true;
                        capture(EvidencePath("shadow-" + stage + "-without-" + group.Replace(' ', '-') + ".png"));
                    }
                    finally { foreach (var r in selected) r.forceRenderingOff = false; }
                    var comparison = pixels.GetPixels32();
                    int darker = 0, brighter = 0;
                    long totalX = 0;
                    for (int i = pixels.width * pixels.height / 4; i < pixels.width * pixels.height / 2; i++)
                    {
                        var a = normal[i]; var b = comparison[i];
                        int delta = b.r + b.g + b.b - a.r - a.g - a.b;
                        if (delta > 3) { darker++; totalX += i % pixels.width; }
                        if (delta < -3) brighter++;
                    }
                    report.WriteLine($"PROJECTION {stage} {group} darker={darker} brighter={brighter} meanX={totalX / (double)Math.Max(1, darker):F1}");
                    Assert.That(darker, Is.Positive, group + " casts no visible shadow in " + stage);
                    Assert.That(brighter, Is.Zero, group + " brightened the ground in " + stage);
                }
            }

            bool At(string id, int x) => world.Construction.Workforce.TryReadWorker(id, out var worker) && worker.Cell == new CellCoord(x, 9);
        }
    }
}
