using System;
using System.Collections;
using System.IO;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Calendar;
using DungeonStory.World.Persistence;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static void VerifyCalendarCost()
        {
            var state = GridWorldPersistence.Capture(WorldCalendarContractTests.At(0)).calendar;
            var clock = new WorldCalendar(-50, 80); clock.Restore(state);
            long controlStart = GC.GetAllocatedBytesForCurrentThread();
            var allocationProbe = new byte[4096];
            long controlBytes = GC.GetAllocatedBytesForCurrentThread() - controlStart;
            GC.KeepAlive(allocationProbe);
            var report = new System.Text.StringBuilder("Editor calendar-only diagnostic. QHD Player frame cost is not measured here.\n");
            foreach (int speed in new[] { 3, 4 })
            {
                for (int i = 0; i < 1000; i++) { clock.Advance(speed / 144.0); _ = clock.Read(); }
                int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                long heap = GC.GetTotalMemory(false), bytes = GC.GetAllocatedBytesForCurrentThread();
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                for (int i = 0; i < 100000; i++) { clock.Advance(speed / 144.0); _ = clock.Read(); }
                long duration = System.Diagnostics.Stopwatch.GetTimestamp() - start;
                long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
                string allocation = controlBytes >= 4096 ? allocated + " B" : "unsupported/unreliable (4096 B control reported " + controlBytes + " B)";
                report.AppendLine($"{speed}x, 100000 calls: {duration * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F3} ms total; allocation {allocation}; collections {GC.CollectionCount(0)-g0}/{GC.CollectionCount(1)-g1}/{GC.CollectionCount(2)-g2}; heap delta {GC.GetTotalMemory(false)-heap} B; collection duration unsupported.");
            }
            File.WriteAllText(EvidencePath("calendar-cost.txt"), report.ToString());
        }
        private static void CheckCalendarHeader(VisualElement root)
        {
            var reading = host.World.Calendar;
            var date = root.Q<Label>("calendar-date");
            var clock = root.Q<Label>("calendar-clock");
            Assert.That(date.text, Is.EqualTo($"{reading.Year}년 {reading.SeasonName} {reading.Day}일"));
            Assert.That(clock.text, Is.EqualTo($"{reading.Hour:00}:{reading.MinuteOfHour:00}"));
            float GlyphWidth(Label label) => label.MeasureTextSize(label.text, 0, VisualElement.MeasureMode.Undefined,
                0, VisualElement.MeasureMode.Undefined).x;
            var dateWidth = GlyphWidth(date);
            var timeWidth = GlyphWidth(clock);
            Assert.That(dateWidth, Is.Positive);
            Assert.That(timeWidth, Is.Positive);
            Assert.That(dateWidth + timeWidth, Is.GreaterThan(60), "Calendar glyphs must actually render.");
            Assert.That(root.Q("calendar-clock-row").worldBound.height, Is.GreaterThanOrEqualTo(42));
        }

        private static IEnumerator CaptureCalendar(VisualElement root)
        {
            WorldCalendarContractTests.Verify();
            WorldPublicContractTests.UnrepresentableEnvironmentStepRejectsBeforeAnyModuleRuns(double.Epsilon, 1);
            WorldPublicContractTests.UnrepresentableEnvironmentStepRejectsBeforeAnyModuleRuns(1, double.MaxValue);
            var original = GridWorldPersistence.Capture(host.World);
            Assert.That(original.calendar.enabled, Is.True, "Actual Demo catalog must enable the calendar.");
            Assert.That(original.calendar.secondsPerDay, Is.EqualTo(600));
            foreach (var season in original.calendar.seasons) Assert.That(season.days, Is.EqualTo(10));
            foreach (var stage in new[] { ("spring-day", 100.0), ("spring-night", 400.0),
                ("summer-day", 9100.0), ("autumn-day", 15100.0), ("winter-day", 21100.0) })
            {
                var data = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(original));
                data.calendar.elapsedSeconds = stage.Item2;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, host.World, out var next, out var failure), Is.True, failure);
                host.ReplaceWorld(next, host.Coordinates);
                host.SetSimulationSpeed(0);
                for (int i = 0; i < 15; i++) yield return null;
                CheckCalendarHeader(root);
                var background = host.GetComponent<Presentation.GridView>().transform.Find("Home Dungeon/Dungeon Terrain/Background");
                Assert.That(background, Is.Not.Null);
                var renderer = background.GetComponentInChildren<SpriteRenderer>();
                Assert.That(renderer, Is.Not.Null);
                if (stage.Item1.Contains("night"))
                {
                    Assert.That(renderer.color.r, Is.LessThan(.3));
                    Assert.That(host.WorldCamera.backgroundColor.b, Is.LessThan(.3), "Uncovered sky must follow the same night.");
                }
                else Assert.That(renderer.color.r, Is.GreaterThan(.95));
                SaveDemoGame("calendar-" + stage.Item1 + ".png");
            }
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(original, host.World, out var restored, out var error), Is.True, error);
            host.ReplaceWorld(restored, host.Coordinates);
            double paused = GridWorldPersistence.Capture(restored).calendar.elapsedSeconds;
            for (int i = 0; i < 15; i++) yield return null;
            Assert.That(GridWorldPersistence.Capture(restored).calendar.elapsedSeconds, Is.EqualTo(paused));
            var report = new System.Text.StringBuilder("PASS calendar boundaries, alternate season count/duration, daylight/temperature environment, input preservation, pause, standalone JSON save, invalid data/climate rejection, legacy fixed environment.\n");
            foreach (float speed in new[] { 3f, 4f })
            {
                double before = GridWorldPersistence.Capture(restored).calendar.elapsedSeconds;
                double start = Time.unscaledTimeAsDouble;
                host.SetSimulationSpeed(speed);
                while (Time.unscaledTimeAsDouble - start < .75) yield return null;
                host.SetSimulationSpeed(0);
                double real = Time.unscaledTimeAsDouble - start;
                double advanced = GridWorldPersistence.Capture(restored).calendar.elapsedSeconds - before;
                Assert.That(advanced, Is.EqualTo(real * speed).Within(.15 * speed));
                report.AppendLine($"Demo speed {speed}: {real:F4}s frame time -> {advanced:F4}s calendar (expected {real * speed:F4}).");
            }
            VerifyCalendarCost();
            File.WriteAllText(EvidencePath("calendar.txt"), report.ToString());
        }
    }
}
