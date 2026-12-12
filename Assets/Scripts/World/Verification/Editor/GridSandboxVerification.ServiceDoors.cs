using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static void VerifyServiceDoorContracts(string path)
        {
            var changed = Legacy.LegacyServiceDoorAuthoring.Apply();
            Assert.That(Legacy.LegacyServiceDoorAuthoring.Apply(), Is.Empty);
            if (changed.Length > 0)
                Assert.That(EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"), Is.True);
            VerifyOverfittingContracts(path, new[]
            {
                typeof(ServiceRoomConnectionContractTests), typeof(ServiceDoorWorldContractTests),
                typeof(BoundaryConstructionTests), typeof(RestaurantContractTests)
            });
            File.AppendAllText(path, "PASS authored service door definitions and original stage/material references, repeated apply unchanged; changed assets=" + changed.Length + ".\n");
            File.WriteAllLines(Path.Combine(Path.GetDirectoryName(path), "service-door-authored-assets.txt"), changed);
        }

        private static IEnumerator CaptureServiceDoorDining(Action<string> capture, string report)
        {
            var original = host.World; var mapping = host.Coordinates; var camera = host.WorldCamera;
            var position = camera.transform.position; float size = camera.orthographicSize;
            var controls = host.GetComponent<UIDocument>().rootVisualElement;
            try
            {
                SelectTool("map-tools-toggle", false);
                for (int i = 0; i < 5; i++) yield return null;
                var doorChoice = controls.Q<DropdownField>("door-blueprint");
                Assert.That(doorChoice, Is.Not.Null);
                Assert.That(doorChoice.choices, Does.Contain("중문"));
                doorChoice.index = doorChoice.choices.IndexOf("중문");
                RenderOffscreenPanels(); yield return null;
                SaveDemoGame("service-door-build-menu.png");
                SelectTool("map-tools-toggle", false);
                for (int i = 0; i < 3; i++) yield return null;
                string directory = EvidencePath("service-door-dining-frames"); Directory.CreateDirectory(directory);
                using var times = new StreamWriter(Path.Combine(directory, "frames.tsv"));
                times.WriteLine("frame\trealtime\tmoment\trevenue\tsales\tphase");
                double next = Time.realtimeSinceStartupAsDouble, first = 0, last = 0;
                int frame = 0;
                foreach (var scene in ServiceDoorWorldContractTests.Frames())
                {
                    while (Time.realtimeSinceStartupAsDouble < next) yield return null;
                    next += .05;
                    if (!ReferenceEquals(host.World, scene.world))
                    {
                        host.ReplaceWorld(scene.world, mapping); host.SetSimulationSpeed(0);
                        camera.orthographicSize = 5;
                        camera.transform.position = mapping.CellToWorld.MultiplyPoint3x4(new Vector3(10, 1.6f, -10));
                        for (int i = 0; i < 3; i++) yield return null;
                    }
                    yield return null;
                    capture("service-door-dining-frames/frame-" + frame.ToString("D4"));
                    last = Time.realtimeSinceStartupAsDouble; if (frame == 0) first = last;
                    times.WriteLine(string.Join("\t", frame, last.ToString("F6", CultureInfo.InvariantCulture), scene.moment,
                        scene.world.Shops.Revenue, scene.world.Shops.CompletedSales,
                        scene.world.Shops.Customers.Count > 0 ? scene.world.Shops.Customers[0].Phase.ToString() : "-"));
                    if (scene.moment == "carried-dish-before-json" || scene.moment == "carried-dish-restored")
                        File.Copy(Path.Combine(directory, "frame-" + frame.ToString("D4") + ".png"), EvidencePath(scene.moment + ".png"), true);
                    next = Math.Max(next, last); frame++;
                }
                Assert.That(frame, Is.GreaterThan(20));
                SaveDemoGame("service-door-meal-paid.png");
                File.AppendAllText(EvidencePath(report), "PASS controlled real kitchen/resident/customer serves a separate hall, carries food through a resident-only service door, JSON during delivery and single sale7. Needs held and two explicit indoor light inputs. Target20fps/measured " +
                    ((frame - 1) / (last - first)).ToString("F2", CultureInfo.InvariantCulture) + "fps; " + frame + " continuous captures, 2x tick input.\n");
            }
            finally
            {
                host.ReplaceWorld(original, mapping); camera.transform.position = position; camera.orthographicSize = size;
            }
        }
    }
}
