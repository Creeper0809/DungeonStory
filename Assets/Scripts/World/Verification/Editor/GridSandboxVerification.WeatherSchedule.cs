using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureWeatherSchedule(VisualElement root)
        {
            // Keep the camera viewport identical during LateUpdate geometry and screenshot rendering.
            var sceneTarget = new RenderTexture(2560, 1440, 24); sceneTarget.Create();
            var priorTarget = host.WorldCamera.targetTexture;
            host.WorldCamera.targetTexture = sceneTarget;
            try
            {
            WeatherPatternContractTests.Verify();
            ResidentScheduleContractTests.Verify();
            var original = GridWorldPersistence.Capture(host.World);
            Assert.That(original.weather, Is.Not.Null, "Demo new game must compile its weather SO.");
            string person = host.World.Residents.EnrolledResidents[0];
            void Click(VisualElement control)
            {
                Assert.That(control, Is.Not.Null);
                using var submit = NavigationSubmitEvent.GetPooled(); submit.target = control; control.SendEvent(submit);
            }
            Click(root.Q<Button>("work-board-open"));
            for (int i = 0; i < 12; i++) yield return null;
            Click(root.Q<Button>("work-mode-schedule"));
            for (int i = 0; i < 12; i++) yield return null;
            root.Q<DropdownField>("work-schedule-slot").index = (int)ResidentScheduleSlot.Sleep;
            Click(root.Q("work-row-" + person).Q<Button>("work-hour-21"));
            Assert.That(host.World.Residents.ScheduleAt(person, 21), Is.EqualTo(ResidentScheduleSlot.Sleep));
            root.Q<DropdownField>("work-schedule-slot").index = (int)ResidentScheduleSlot.Leisure;
            root.Q<DropdownField>("work-schedule-start").index = 18;
            root.Q<DropdownField>("work-schedule-hours").index = 2;
            Click(root.Q<Button>("work-select-all")); Click(root.Q<Button>("work-apply"));
            foreach (string id in host.World.Residents.EnrolledResidents)
                for (int h = 18; h <= 20; h++) Assert.That(host.World.Residents.ScheduleAt(id, h), Is.EqualTo(ResidentScheduleSlot.Leisure));
            for (int i = 0; i < 12; i++) yield return null;
            var row = root.Q("work-row-" + person);
            Assert.That(row.Q("work-hour-23").worldBound.xMax, Is.LessThanOrEqualTo(root.worldBound.xMax));
            Assert.That(row.Q("work-hour-0").resolvedStyle.backgroundColor,
                Is.Not.EqualTo(row.Q("work-hour-8").resolvedStyle.backgroundColor), "Sleep and work must have distinct actual colors.");
            Assert.That(row.Q("work-hour-6").resolvedStyle.backgroundColor,
                Is.Not.EqualTo(row.Q("work-hour-8").resolvedStyle.backgroundColor), "Leisure must have its own color.");
            SaveDemoGame("resident-schedule.png");
            Click(root.Q<Button>("work-mode-priority"));
            for (int i = 0; i < 8; i++) yield return null;
            Assert.That(root.Q("work-row-" + person).Q<Button>("work-hour-0"), Is.Null);
            Click(root.Q<Button>("work-board-close"));
            var edited = GridWorldPersistence.Capture(host.World);
            foreach (var stage in new[] { ("rain", 100.0, WeatherKind.Rain), ("snow", 21100.0, WeatherKind.Snow) })
            {
                var data = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(edited));
                data.calendar.elapsedSeconds = stage.Item2;
                data.weather = SavedWeatherProfile.Capture(new WeatherDefinition(73, 1440, 1440, 1440, 1, 1, 1, 1));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, host.World, out var next, out var failure), Is.True, failure);
                host.ReplaceWorld(next, host.Coordinates); host.SetSimulationSpeed(0);
                for (int i = 0; i < 15; i++) yield return null;
                Assert.That(next.Weather.Kind, Is.EqualTo(stage.Item3));
                Assert.That(host.EnvironmentInputs.OutdoorLight, Is.LessThan(next.Calendar.OutdoorLight));
                Assert.That(next.Residents.ScheduleAt(person, 21), Is.EqualTo(ResidentScheduleSlot.Sleep));
                Assert.That(root.Q<Label>("calendar-weather").text, Does.Contain(stage.Item3 == WeatherKind.Snow ? "눈" : "비"));
                var rain = host.GetComponent<Presentation.GridView>().GetComponentsInChildren<MeshFilter>()
                    .Single(f => f.name == "Rain and snow");
                var mesh = rain.sharedMesh;
                Assert.That(rain.GetComponent<MeshRenderer>().enabled, Is.True);
                int drawn = mesh.GetSubMesh(0).vertexCount;
                Assert.That(drawn, Is.GreaterThan(0).And.LessThanOrEqualTo(1088 * 4));
                var points = mesh.vertices;
                var shapes = new System.Collections.Generic.List<Vector3>(); mesh.GetUVs(0, shapes);
                int particle = shapes.FindIndex(s => s.z != 1);
                var toCell = host.Coordinates.CellToWorld.inverse * rain.transform.localToWorldMatrix;
                for (int i = 0; i < drawn; i++)
                {
                    int q = i / 4 * 4;
                    var center = (points[q]+points[q+1]+points[q+2]+points[q+3])*.25f;
                    var p = toCell.MultiplyPoint3x4(Vector3.Lerp(center, points[i], .99f));
                    int column = Mathf.FloorToInt(p.x);
                    foreach (var edge in next.Grid.SolidBoundaries())
                        if (edge.X == column && edge.Axis == BoundaryAxis.Horizontal)
                            Assert.That(p.y, Is.GreaterThanOrEqualTo(edge.Y), "Precipitation must remain above actual roofs.");
                }
                var paused = points[particle];
                for (int i = 0; i < 5; i++) yield return null;
                Assert.That(mesh.vertices[particle], Is.EqualTo(paused), "Paused weather animation must stay still.");
                host.SetSimulationSpeed(1);
                double start = Time.unscaledTimeAsDouble;
                while (Time.unscaledTimeAsDouble - start < .2) yield return null;
                host.SetSimulationSpeed(0);
                Assert.That(mesh.vertices[particle], Is.Not.EqualTo(paused), "Precipitation must actually animate.");
                for (int i = 0; i < 3; i++) yield return null;
                SaveDemoGame(stage.Item1 + ".png");
            }
            var current = GridWorldPersistence.Capture(host.World);
            var beforeWeather = host.World.Weather;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(current)), host.World,
                out var loaded, out var error), Is.True, error);
            Assert.That(loaded.Weather.Kind, Is.EqualTo(beforeWeather.Kind));
            Assert.That(loaded.Weather.Intensity, Is.EqualTo(beforeWeather.Intensity));
            var invalid = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(current));
            invalid.weather.cycleMinutes = 0;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalid, host.World, out _, out _), Is.False);
            invalid = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(current)); invalid.calendar.enabled = false;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalid, host.World, out _, out _), Is.False);
            var pattern = new WeatherPattern(current.weather.Restore());
            for (int i = 0; i < 1000; i++) _ = pattern.Read(i, -5);
            long control = GC.GetAllocatedBytesForCurrentThread(); var probe = new byte[4096];
            long measuredProbe = GC.GetAllocatedBytesForCurrentThread() - control; GC.KeepAlive(probe);
            int collections = GC.CollectionCount(0); long heap = GC.GetTotalMemory(false);
            long allocated = GC.GetAllocatedBytesForCurrentThread(), begin = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int i = 0; i < 100000; i++) _ = pattern.Read(i, -5);
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - begin) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            File.WriteAllText(EvidencePath("weather-schedule.txt"),
                "PASS weather deterministic rain/snow/clear, profile+seed JSON restore, invalid weather/calendar rejection.\n" +
                "PASS 24-hour schedule, cross-midnight edits, per-person independence, SO, malformed save rejection, actual bed use and urgent meal priority.\n" +
                "PASS actual Demo UI single-hour/bulk editing, mode switch, restored settings, rain/snow mesh and outdoor-only vertices, pause/resume.\n" +
                $"Editor weather-only diagnostic: 100000 samples {ms:F3} ms. Allocation: {(measuredProbe >= 4096 ? bytes + " B" : "unsupported (4096 B control=" + measuredProbe + ")")}; gen0 collections={GC.CollectionCount(0)-collections}; heap delta={GC.GetTotalMemory(false)-heap} B. Collection duration unsupported. QHD Release Player frame timings not measured.\n");
            }
            finally
            {
                host.WorldCamera.targetTexture = priorTarget;
                sceneTarget.Release(); UnityEngine.Object.DestroyImmediate(sceneTarget);
            }
        }
    }
}
