using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Environment;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool ConversationEmoteOnly =>
            System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CONVERSATION_EMOTE") == "1";
        private static IEnumerator conversationEmoteChecks;

        private static IEnumerator VerifyConversationEmote()
        {
            var world = ResidentRumorTests.CreateWitnessScene(openPassage: true);
            var air = new EnvironmentStepInputs(20, 70);
            host.SetEnvironmentInputs(air);
            host.ReplaceWorld(world, host.Coordinates);
            host.SetSimulationSpeed(0);
            var document = host.GetComponent<UIDocument>();
            var root = document.rootVisualElement;
            root.Q("toolbar").style.display = DisplayStyle.None;
            capturedPanel = document.panelSettings;
            previousUiTarget = capturedPanel.targetTexture;
            uiTarget = new RenderTexture(Screen.width, Screen.height, 24, RenderTextureFormat.ARGB32);
            Assert.That(uiTarget.Create(), Is.True);
            capturedPanel.targetTexture = uiTarget;
            yield return null;

            var layer = root.Q("conversation-bubbles");
            int VisibleBubbles() => layer.Children().Count(child => child.resolvedStyle.display != DisplayStyle.None);
            Assert.That(world.Residents.ConversationSpeakerIds, Is.Empty);
            Assert.That(VisibleBubbles(), Is.Zero, "No resident is speaking yet.");
            for (int i = 0; i < 1200 && world.Residents.ConversationSpeakerIds.Count == 0; i++) world.Tick(.1, air);
            var speaker = world.Residents.ConversationSpeakerIds.Single();
            Assert.That(world.Residents.TryGetConversation(speaker, out var listener, out _), Is.True);
            Assert.That(world.Residents.TryGetConversation(listener, out var other, out _), Is.True);
            Assert.That(other, Is.EqualTo(speaker));
            Assert.That(world.TryReadActorCell(speaker, out var cell), Is.True);
            Assert.That(world.TryReadActorCell(listener, out var listenerCell), Is.True);
            Assert.That(listenerCell, Is.EqualTo(cell));
            var fact = world.Residents.GetRumors(speaker).Single();
            Assert.That(world.Residents.GetRumors(listener), Is.Empty);

            var camera = host.WorldCamera;
            var center = host.Coordinates.GetCellCenterWorld(cell);
            camera.rect = new Rect(0, 0, 1, 1);
            camera.transform.position = center - host.Coordinates.Normal * 10;
            camera.orthographicSize = 3.5f * host.Coordinates.CellHeight;
            yield return null;

            Assert.That(VisibleBubbles(), Is.EqualTo(1), "Both participants must share a bubble.");
            var bubble = layer.Children().Single(child => child.resolvedStyle.display != DisplayStyle.None);
            Assert.That(bubble.ClassListContains("conversation-bubble"), Is.True);
            var icon = bubble.Q("conversation-emote");
            Assert.That(icon, Is.Not.Null);
            CaptureConversationEmote(bubble, icon, camera.WorldToScreenPoint(center), "conversation-emote-wide.png");
            camera.orthographicSize = 2.1f * host.Coordinates.CellHeight;
            yield return null;
            CaptureConversationEmote(bubble, icon, camera.WorldToScreenPoint(center), "conversation-emote.png");

            for (int i = 0; i < 30 && world.Residents.ConversationSpeakerIds.Count > 0; i++) world.Tick(.1, air);
            Assert.That(world.Residents.ConversationSpeakerIds, Is.Empty);
            Assert.That(world.Residents.JournalMetrics.CompletedConversations, Is.EqualTo(1));
            Assert.That(world.Residents.GetRumors(listener).Single().EventId, Is.EqualTo(fact.EventId));
            yield return null;
            Assert.That(VisibleBubbles(), Is.Zero, "The completed conversation must hide its bubble.");
        }

        private static void CaptureConversationEmote(VisualElement bubble, VisualElement icon, Vector2 pair, string fileName)
        {
            var previous = RenderTexture.active;
            float scale = uiTarget.width / icon.panel.visualTree.worldBound.width;
            var bounds = icon.worldBound;
            var iconArea = new RectInt(Mathf.CeilToInt(bounds.xMin * scale),
                Mathf.CeilToInt(uiTarget.height - bounds.yMax * scale),
                Mathf.FloorToInt(bounds.width * scale) - 1, Mathf.FloorToInt(bounds.height * scale) - 1);
            Assert.That(iconArea.width, Is.GreaterThan(3));
            Assert.That(iconArea.height, Is.GreaterThan(3));
            Assert.That(iconArea.yMin, Is.GreaterThan(pair.y), "The emote must appear above the talking pair.");
            Assert.That(Mathf.Abs(iconArea.center.x - pair.x), Is.LessThan(iconArea.width));
            int width = Mathf.Min(uiTarget.width, Mathf.RoundToInt(520 * scale));
            int height = Mathf.Min(uiTarget.height, Mathf.RoundToInt(270 * scale));
            var area = new RectInt(Mathf.Clamp(Mathf.RoundToInt(pair.x) - width / 2, 0, uiTarget.width - width),
                Mathf.Clamp(Mathf.RoundToInt(pair.y) - height / 2, 0, uiTarget.height - height), width, height);
            Assert.That(area.Contains(iconArea.min) && area.Contains(iconArea.max - Vector2Int.one), Is.True);
            var patch = new Texture2D(iconArea.width, iconArea.height, TextureFormat.RGBA32, false);
            var frame = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = uiTarget;
                GL.Clear(true, true, Color.clear);
                RenderOffscreenPanels();
                RenderTexture.active = uiTarget;
                patch.ReadPixels(new Rect(iconArea.x, iconArea.y, iconArea.width, iconArea.height), 0, 0);
                var ink = patch.GetPixels32().Where(p => p.a > 128).ToArray();
                Assert.That(ink.Length, Is.GreaterThan(8), "The live emote must contain visible pixels.");
                Assert.That(ink.Max(p => p.r + p.g + p.b) - ink.Min(p => p.r + p.g + p.b), Is.GreaterThan(70),
                    "The icon region must contain a visible drawing inside the bubble.");

                RenderPipeline.SubmitRenderRequest(host.WorldCamera, new RenderPipeline.StandardRequest { destination = uiTarget });
                RenderTexture.active = uiTarget;
                var crop = new Rect(area.x, area.y, width, height);
                frame.ReadPixels(crop, 0, 0);
                // In the witness scene the speaker stands on the center column. Find the light head pixels
                // on the actual camera image before drawing any UI, independent of the view's anchor calculation.
                int column = Mathf.RoundToInt(pair.x) - area.x;
                var pixels = frame.GetPixels32();
                int headTop = -1;
                for (int y = height - 1; y >= Mathf.FloorToInt(pair.y) - area.y; y--)
                {
                    var p = pixels[y * width + column];
                    if (p.r < 210 || p.g < 210 || p.b < 210) continue;
                    headTop = area.y + y + 1;
                    break;
                }
                Assert.That(headTop, Is.GreaterThan(pair.y), "The camera must show the speaker's head.");
                var tail = bubble.Q(className: "conversation-bubble-tail").worldBound;
                float tip = uiTarget.height - tail.yMax * scale;
                Assert.That((tip - headTop) / scale, Is.InRange(4f, 14f), "The tail must leave a visible gap above the head.");
                Assert.That(Mathf.Abs(tail.center.x * scale - pair.x), Is.LessThan(2 * scale), "The tail must point to the speaker.");
                // The sandbox panel preserves the target color, so it draws directly over the real world camera.
                Assert.That(capturedPanel.clearColor, Is.False);
                RenderOffscreenPanels();
                RenderTexture.active = uiTarget;
                frame.ReadPixels(crop, 0, 0);
                frame.Apply();
                File.WriteAllBytes(EvidencePath(fileName), frame.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(patch);
                Object.DestroyImmediate(frame);
            }
        }
    }
}
