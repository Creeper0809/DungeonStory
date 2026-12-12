using System.Collections;
using System.Collections.Generic;
using System.IO;
using DungeonStory.Tests.WorldContracts;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerable CaptureTravelVisual()
        {
            host.SetSimulationSpeed(0);
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            var camera = host.WorldCamera;
            var previousCameraTarget = camera.targetTexture; camera.targetTexture = uiTarget;
            var folder = EvidencePath("field-frames"); Directory.CreateDirectory(folder);
            var records = new List<string> { "frame\tmoment\texpedition\tencounter\toperation" }; int index = 0;
            IEnumerable<(Runtime.GridWorld world, string moment, string encounter, string operation)> Sequences()
            {
                foreach (var frame in WorldTravelBattleTests.Frames(
                (world, encounter) =>
                {
                    if (host.World != world) host.ReplaceWorld(world, host.Coordinates);
                    SelectTool("encounter-choice-" + encounter + "-fight", false);
                },
                (world, encounter) =>
                {
                    if (host.World != world) host.ReplaceWorld(world, host.Coordinates);
                    SelectTool("campaign-withdraw", false);
                })) yield return frame;
                foreach (var frame in WorldTravelCaptureTests.Frames(true, (world, encounter) =>
                {
                    if (host.World != world) host.ReplaceWorld(world, host.Coordinates);
                    SelectTool("encounter-choice-" + encounter + "-fight", false);
                })) yield return frame;
                foreach (var frame in WorldTravelTradeTests.Frames((world, encounter) =>
                {
                    if (host.World != world) host.ReplaceWorld(world, host.Coordinates);
                    SelectTool("encounter-choice-" + encounter + "-trade", false);
                }, world =>
                {
                    if (host.World != world) host.ReplaceWorld(world, host.Coordinates);
                    root.Q<IntegerField>("field-trade-units").value = 2; SelectTool("field-buy-ore", false);
                }, world =>
                {
                    if (host.World != world) host.ReplaceWorld(world, host.Coordinates);
                    SelectTool("field-trade-end", false);
                })) yield return frame;
            }
            foreach (var step in Sequences())
            {
                if (host.World != step.world) host.ReplaceWorld(step.world, host.Coordinates);
                // The ordinary HUD refreshes every .15 real seconds. Let that actual path
                // observe this snapshot before photographing it in the paused Editor.
                double refresh = Time.realtimeSinceStartupAsDouble + .20;
                while (Time.realtimeSinceStartupAsDouble < refresh) yield return null;
                if (!root.Q("campaign-layer").ClassListContains("is-open"))
                { SelectTool("world-map-open", false); for (int f = 0; f < 3; f++) yield return null; }
                if (step.operation != null && step.world.Battlefields.TryRead(step.operation, out _) && !root.ClassListContains("fortress-active"))
                {
                    Assert.That(root.Q<Button>("encounter-enter-" + step.encounter), Is.Not.Null);
                    SelectTool("encounter-enter-" + step.encounter, false);
                    for (int f = 0; f < 3; f++) yield return null;
                    Assert.That(root.ClassListContains("fortress-active"), Is.True);
                }
                var previous = RenderTexture.active;
                var texture = new Texture2D(uiTarget.width, uiTarget.height, TextureFormat.RGB24, false);
                try
                {
                    RenderTexture.active = uiTarget; GL.Clear(true, true, camera.backgroundColor);
                    if (camera.enabled)
                        RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = uiTarget });
                    RenderOffscreenPanels();
                    RenderTexture.active = uiTarget; texture.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0); texture.Apply();
                    string name = (++index).ToString("D3") + "-" + step.moment;
                    File.WriteAllBytes(Path.Combine(folder, name + ".png"), texture.EncodeToPNG());
                    records.Add(string.Join("\t", name, step.moment, step.world.Campaign.Phase, step.encounter, step.operation));
                }
                finally { RenderTexture.active = previous; Object.DestroyImmediate(texture); }
            }
            File.WriteAllLines(Path.Combine(folder, "frames.tsv"), records);
            camera.targetTexture = previousCameraTarget;
        }
    }
}
