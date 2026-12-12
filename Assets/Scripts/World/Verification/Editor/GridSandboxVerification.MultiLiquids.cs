using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureMultiLiquidBasin(Action<string> capture, string report)
        {
            var originalWorld = host.World;
            var originalMapping = host.Coordinates;
            var camera = host.WorldCamera;
            var originalPosition = camera.transform.position;
            float originalSize = camera.orthographicSize;
            GridDefinitionSO originalDefinition;
            using (var data = new SerializedObject(host))
                originalDefinition = (GridDefinitionSO)data.FindProperty("definition").objectReferenceValue;
            var definition = Object.Instantiate(originalDefinition);
            WorldSiteArtSO art = null;
            using var fixture = MultiLiquidWorldContractTests.CreateFixture(5, 8);
            try
            {
                using (var data = new SerializedObject(definition))
                {
                    art = Object.Instantiate((WorldSiteArtSO)data.FindProperty("appearance").objectReferenceValue);
                    data.FindProperty("appearance").objectReferenceValue = art;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(art))
                {
                    var rows = data.FindProperty("liquidSurfaces");
                    var row = rows.GetArrayElementAtIndex(rows.arraySize++);
                    row.FindPropertyRelative("fluid").objectReferenceValue = fixture.Oil;
                    row.FindPropertyRelative("shallow").colorValue = new Color32(92, 72, 45, 238);
                    row.FindPropertyRelative("deep").colorValue = new Color32(42, 34, 34, 250);
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(host))
                {
                    data.FindProperty("definition").objectReferenceValue = definition;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                host.SetSimulationSpeed(0);
                host.ReplaceWorld(fixture.World, originalMapping);
                var air = new EnvironmentStepInputs(20, 70);
                fixture.World.Tick(.1, air);
                camera.orthographicSize = 4;
                camera.transform.position = originalMapping.CellToWorld.MultiplyPoint3x4(new Vector3(7, 3.3f, -10));
                for (int i = 0; i < 16; i++) yield return null;
                capture("two-liquids-before");
                string frames = EvidencePath("liquid-layer-frames"); Directory.CreateDirectory(frames);
                using var times = new StreamWriter(Path.Combine(frames, "frames.tsv"));
                times.WriteLine("frame\trealtime\tinputGameSeconds");
                double nextCapture = Time.realtimeSinceStartupAsDouble, firstCapture = 0, lastCapture = 0;
                for (int frame = 0; frame < 80; frame++)
                {
                    while (Time.realtimeSinceStartupAsDouble < nextCapture) yield return null;
                    nextCapture += .05;
                    host.World.Tick(.25, air);
                    if (frame == 39)
                    {
                        var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(host.World)));
                        File.WriteAllText(EvidencePath("two-liquids.json"), JsonUtility.ToJson(saved));
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, host.World, out var restored, out var reason), Is.True, reason);
                        host.ReplaceWorld(restored, originalMapping);
                    }
                    yield return null;
                    capture("liquid-layer-frames/frame-" + frame.ToString("D3"));
                    lastCapture = Time.realtimeSinceStartupAsDouble;
                    if (frame == 0) firstCapture = lastCapture;
                    times.WriteLine(frame + "\t" + lastCapture.ToString("F6", System.Globalization.CultureInfo.InvariantCulture) +
                        "\t" + (.1 + (frame + 1) * .25).ToString("F6", System.Globalization.CultureInfo.InvariantCulture));
                    // File encoding belongs to the interval; do not add another full wait after it.
                    // A restore overrun starts a new deadline rather than bursting catch-up frames.
                    nextCapture = Math.Max(nextCapture, lastCapture);
                }
                long water = 0, oil = 0;
                foreach (var cell in host.World.Liquids.OccupiedCells)
                    if (host.World.Liquids.FluidAt(cell) == fixture.Water.Id) water += host.World.Liquids.UnitsAt(cell);
                    else if (host.World.Liquids.FluidAt(cell) == fixture.Oil.Id) oil += host.World.Liquids.UnitsAt(cell);
                    else Assert.Fail("Unexpected material in controlled basin.");
                Assert.That(water, Is.EqualTo(4000)); Assert.That(oil, Is.EqualTo(3000));
                capture("two-liquids-restored");
                File.AppendAllText(EvidencePath(report), "PASS controlled basin through actual game renderer: water4000/oil3000; public simulation ticks and mid-flow world JSON restore. Resident-free fixture; target20fps, measured " +
                    (79 / (lastCapture - firstCapture)).ToString("F2", System.Globalization.CultureInfo.InvariantCulture) +
                    "fps; 0.25 game seconds per frame.\n");
            }
            finally
            {
                using (var data = new SerializedObject(host))
                {
                    data.FindProperty("definition").objectReferenceValue = originalDefinition;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                host.ReplaceWorld(originalWorld, originalMapping);
                camera.transform.position = originalPosition; camera.orthographicSize = originalSize;
                if (art) Object.DestroyImmediate(art);
                Object.DestroyImmediate(definition);
            }
        }
    }
}
