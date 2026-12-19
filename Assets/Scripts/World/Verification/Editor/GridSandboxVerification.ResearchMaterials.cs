using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureResearchMaterialInspector(string report)
        {
            var original = host.World;
            var mapping = host.Coordinates;
            var camera = host.WorldCamera;
            var position = camera.transform.position;
            float size = camera.orthographicSize;
            using var fixture = new MultiResearchMaterialsContractTests.Fixture();
            var previousInput = InputSystem.settings;
            var previousInputFlags = previousInput.hideFlags;
            var verificationInput = Object.Instantiate(previousInput);
            Mouse mouse = null;
            try
            {
                var world = fixture.Create();
                Assert.That(world.Facilities.TryPlaceForSetup("sample-bench", "research-bench", new CellCoord(5, 0), 0, out var reason), Is.True, reason);
                Assert.That(world.Construction.TryAddSupply("samples", new CellCoord(12, 0), 32, out reason), Is.True, reason);
                Assert.That(world.Construction.TryDepositSupply("samples", "wood", 3), Is.True);
                Assert.That(world.Construction.TryDepositSupply("samples", "stone", 2), Is.True);
                host.ReplaceWorld(world, mapping);
                host.SetSimulationSpeed(0);
                camera.orthographicSize = 4;
                camera.transform.position = mapping.GetCellCenterWorld(new CellCoord(7, 1)) + new Vector3(0, 0, -10);
                var controls = host.GetComponent<UIDocument>().rootVisualElement;
                for (int i = 0; i < 8; i++) yield return null;
                // Drive the normal click action with an isolated test device. TrySelect
                // only changes selection; it does not dispatch a player's CellClicked event.
                verificationInput.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                verificationInput.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                // InputManager deletes a HideAndDontSave default when replacing it.
                // Retain that exact temporary object until it becomes the active settings again.
                if (previousInputFlags == HideFlags.HideAndDontSave) previousInput.hideFlags = HideFlags.DontSave;
                InputSystem.settings = verificationInput;
                mouse = InputSystem.AddDevice<Mouse>("ResearchInspectorMouse");
                Vector3 screen = camera.WorldToScreenPoint(mapping.GetCellCenterWorld(new CellCoord(5, 0)));
                var pointer = new MouseState { position = new Vector2(screen.x, screen.y) };
                InputSystem.QueueStateEvent(mouse, pointer);
                yield return null;
                InputSystem.QueueStateEvent(mouse, pointer.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left));
                yield return null;
                InputSystem.QueueStateEvent(mouse, pointer);
                for (int i = 0; i < 4; i++) yield return null;
                SaveDemoGame("research-materials-inspector-probe.png");
                Assert.That(host.Selection.SelectedCell, Is.EqualTo(new CellCoord(5, 0)),
                    "The queued mouse click must select the research bench cell. pointer=" + screen + " camera=" + camera.pixelRect);
                SelectTool("research-open", false);
                for (int i = 0; i < 4; i++) yield return null;
                var panel = controls.Q("research-settings");
                Assert.That(panel.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                SelectStudy(controls, fixture.ProjectAsset.Id);
                yield return null;
                var description = panel.Q<Label>("research-status");
                Assert.That(description.text, Does.Contain(fixture.Wood.DisplayName + " 3개"));
                Assert.That(description.text, Does.Contain(fixture.Stone.DisplayName + " 2개"));
                var scroll = description.GetFirstAncestorOfType<ScrollView>();
                Assert.That(scroll, Is.Not.Null, "The research detail must scroll.");
                scroll.ScrollTo(description);
                for (int i = 0; i < 3; i++) yield return null;
                Assert.That(description.worldBound.yMax, Is.LessThanOrEqualTo(scroll.contentViewport.worldBound.yMax + 1));
                SaveDemoGame("research-materials-before.png");
                Assert.That(panel.Q<Button>("research-add").enabledSelf, Is.True);
                SelectTool("research-add", false);
                for (int i = 0; i < 3; i++) yield return null;
                Assert.That(world.Research.TryRead(fixture.ProjectAsset.Id, out var submitted) && submitted.IsQueued && submitted.MaterialSubmitted, Is.True);
                Assert.That(description.text, Does.Contain("표본 제출됨"));
                scroll.ScrollTo(description);
                for (int i = 0; i < 2; i++) yield return null;
                var stock = world.Construction.SupplySnapshots.Single(value => value.Id == "samples").Inventory;
                Assert.That(stock.Count("wood") + stock.Count("stone"), Is.Zero);
                SaveDemoGame("research-materials-submitted.png");
                var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                File.WriteAllText(EvidencePath("research-materials.json"), JsonUtility.ToJson(saved));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out reason), Is.True, reason);
                Assert.That(restored.Research.TryRead(fixture.ProjectAsset.Id, out var resumed) && resumed.IsQueued && resumed.MaterialSubmitted, Is.True);
                Assert.That(restored.Construction.SupplySnapshots.Single(value => value.Id == "samples").Inventory.Total, Is.Zero);
                File.AppendAllText(EvidencePath(report), "PASS actual research tab shows both sample labels/quantities; its queue button consumes both once, and JSON retains the submitted queue without replay. Controlled sample world.\n");
            }
            finally
            {
                if (mouse != null) InputSystem.RemoveDevice(mouse);
                InputSystem.settings = previousInput;
                previousInput.hideFlags = previousInputFlags;
                if (verificationInput) Object.DestroyImmediate(verificationInput);
                host.ReplaceWorld(original, mapping);
                camera.transform.position = position;
                camera.orthographicSize = size;
            }
            Assert.That(InputSystem.settings, Is.SameAs(previousInput));
            Assert.That(previousInput.hideFlags, Is.EqualTo(previousInputFlags));
            File.AppendAllText(EvidencePath(report), "PASS isolated input device removed and exact prior InputSettings object/flags restored.\n");
        }
    }
}
