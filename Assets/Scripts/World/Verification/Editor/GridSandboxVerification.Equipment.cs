using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Runtime;
using DungeonStory.World.Inventory;
using DungeonStory.World.Environment;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool EquipmentOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_EQUIPMENT") == "1";
        private static IEnumerable CaptureEquipment()
        {
            var results = new List<string>();
            foreach (var check in new Action[] {
                EquipmentWorldTests.WorldTick_WalksToSharedStockCollectsAndEquips_RejectsCompetingOwnerAndSameClothingLayer,
                () => EquipmentWorldTests.WorldSave_DuringTravelOrWear_ResumesOrCancelsWithoutLosingPhysicalIdentity(false, false),
                () => EquipmentWorldTests.WorldSave_DuringTravelOrWear_ResumesOrCancelsWithoutLosingPhysicalIdentity(true, false),
                () => EquipmentWorldTests.WorldSave_DuringTravelOrWear_ResumesOrCancelsWithoutLosingPhysicalIdentity(false, true),
                () => EquipmentWorldTests.WorldSave_DuringTravelOrWear_ResumesOrCancelsWithoutLosingPhysicalIdentity(true, true) })
            {
                try { check(); results.Add("PASS " + check.Method.Name); }
                catch (Exception e) { results.Add("FAIL " + check.Method.Name + " " + e); }
            }
            File.WriteAllLines(EvidencePath("equipment-world-contracts.txt"), results);
            Assert.That(results.All(r => r.StartsWith("PASS ")), Is.True, string.Join("\n", results));
            host.SetSimulationSpeed(0);
            var world = EquipmentWorldTests.Create(); host.ReplaceWorld(world, host.Coordinates);
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            var document = host.GetComponent<UIDocument>();
            capturedPanel = document.panelSettings; previousUiTarget = capturedPanel.targetTexture;
            uiTarget = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGB32);
            Assert.That(uiTarget.Create(), Is.True); capturedPanel.targetTexture = uiTarget;
            var camera = host.WorldCamera; var previousCamera = camera.targetTexture; camera.targetTexture = uiTarget;
            var folder = EvidencePath("equipment-frames"); Directory.CreateDirectory(folder);
            var banner = new Label("검증용 리그 · 주민이 창고로 이동해 실물을 가져온 뒤 착용합니다.");
            banner.style.unityFontDefinition = FontDefinition.FromFont(UnityEditor.AssetDatabase.LoadAssetAtPath<Font>("Assets/Font/Maplestory Light.ttf"));
            banner.style.position = Position.Absolute; banner.style.left = 18; banner.style.top = 68;
            banner.style.fontSize = 24; banner.style.color = Color.white; banner.style.backgroundColor = new Color(.04f,.09f,.12f,.92f);
            banner.style.paddingLeft = 14; banner.style.paddingRight = 14; banner.style.paddingTop = 10; banner.style.paddingBottom = 10;
            banner.pickingMode = PickingMode.Ignore; root.Add(banner);
            int frame = 0;
            var rows = new List<string> { "frame\titem\tcellX\tcontainer\tlayers\tprogress" };
            IEnumerable ClickEquipment(string name)
            {
                var button = root.Q<Button>(name);
                root.Q<ScrollView>("equipment-scroll").ScrollTo(button);
                for (int layout = 0; layout < 3; layout++) yield return null;
                var picked = root.panel.Pick(button.worldBound.center);
                Assert.That(picked == button || button.Contains(picked), Is.True, "Equipment button must be visible and hit-testable: " + name);
                SelectTool(name, false);
            }
            var fullCenter = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(8, .8f, 0));
            camera.transform.position = fullCenter - host.Coordinates.Normal * 10;
            camera.orthographicSize = Mathf.Max(host.Coordinates.CellHeight * 1.25f, host.Coordinates.CellWidth * 17 / (2 * camera.aspect));
            void Photograph(string moment, string instance)
            {
                var previous = RenderTexture.active;
                var image = new Texture2D(2560, 1440, TextureFormat.RGB24, false);
                try
                {
                    RenderTexture.active = uiTarget; GL.Clear(true, true, camera.backgroundColor);
                    if (camera.enabled) RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = uiTarget });
                    RenderOffscreenPanels(); RenderTexture.active = uiTarget;
                    image.ReadPixels(new Rect(0, 0, 2560, 1440), 0, 0); image.Apply();
                    string name = (++frame).ToString("D3") + "-" + moment;
                    File.WriteAllBytes(Path.Combine(folder, name + ".png"), image.EncodeToPNG());
                    world.IndividualItems.TryRead(instance, out var item);
                    world.Construction.Workforce.TryReadWorker(EquipmentWorldTests.Actor, out var worker);
                    world.EquipmentQuery.TryReadTask(EquipmentWorldTests.Actor, out var task);
                    rows.Add(string.Join("\t", name, item.Item, worker.Cell.X, item.Container,
                        string.Join(",", world.EquipmentQuery.ReadLoadout(EquipmentWorldTests.Actor).Select(w => w.Definition.Label)), task.Progress));
                }
                finally { RenderTexture.active = previous; Object.DestroyImmediate(image); }
            }
            foreach (var item in new[] { "equipment-item:clothing:underwear", EquipmentWorldTests.Shirt,
                "equipment-item:armor:cuirass", "equipment-item:clothing:coat", "equipment-item:weapon:longsword" })
            {
                Assert.That(world.TryCreateIndividualItemForSetup(EquipmentWorldTests.Storage, item, out var instance), Is.True);
                SelectTool("equipment-open", false);
                for (int layout = 0; layout < 3; layout++) yield return null;
                root.Q<TextField>("equipment-actor").value = EquipmentWorldTests.Actor;
                foreach (var step in ClickEquipment("equipment-select-actor")) yield return step;
                double until = Time.realtimeSinceStartupAsDouble + .25;
                while (Time.realtimeSinceStartupAsDouble < until) yield return null;
                root.Q<DropdownField>("equipment-candidate").value = instance;
                yield return null; yield return null;
                Assert.That(root.Q<Button>("equipment-equip").enabledInHierarchy, Is.True, root.Q<Label>("equipment-availability").text);
                foreach (var step in ClickEquipment("equipment-equip")) yield return step;
                Assert.That(world.EquipmentQuery.TryReadTask(EquipmentWorldTests.Actor, out _), Is.True);
                banner.text = "착용 지시 · " + world.EquipmentQuery.Definitions.Single(d => d.Item == item).Label;
                for (int i = 0; i < 3; i++) yield return null;
                Photograph("ui-order", instance); SelectTool("equipment-close", false);
                int ticks = 0;
                while (world.EquipmentQuery.TryReadTask(EquipmentWorldTests.Actor, out var task))
                {
                    Assert.That(ticks++, Is.LessThan(1800));
                    world.Tick(.05, new EnvironmentStepInputs(20, 70));
                    if (ticks % 8 != 0) continue;
                    banner.text = "실물 운반·착용 · " + item + " · " + task.Progress.ToString("P0");
                    yield return null; yield return null; Photograph("walk-and-wear", instance);
                }
                Assert.That(world.EquipmentQuery.ReadLoadout(EquipmentWorldTests.Actor).Any(w => w.Instance == instance), Is.True);
                world.Construction.Workforce.TryReadWorker(EquipmentWorldTests.Actor, out var closeWorker);
                var closePoint = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(closeWorker.Cell.X + .5f, closeWorker.Cell.Y + .5f, 0));
                camera.transform.position = closePoint - host.Coordinates.Normal * 10;
                camera.orthographicSize = host.Coordinates.CellHeight * .68f;
                banner.text = "착용 완료 · " + string.Join(" → ", world.EquipmentQuery.ReadLoadout(EquipmentWorldTests.Actor).Select(w => w.Definition.Label));
                for (int i = 0; i < 3; i++) yield return null;
                Photograph("layer-complete", instance);
                world = EquipmentWorldTests.Reload(world); host.ReplaceWorld(world, host.Coordinates); root.Add(banner);
                for (int i = 0; i < 3; i++) yield return null;
                Photograph("same-id-restored", instance);
            }
            var oldShirt = world.EquipmentQuery.ReadLoadout(EquipmentWorldTests.Actor).Single(w => w.Definition.Item == EquipmentWorldTests.Shirt).Instance;
            var replacement = EquipmentWorldTests.CreateShirt(world);
            SelectTool("equipment-open", false);
            for (int layout = 0; layout < 3; layout++) yield return null;
            root.Q<TextField>("equipment-actor").value = EquipmentWorldTests.Actor;
            foreach (var step in ClickEquipment("equipment-select-actor")) yield return step;
            double ready = Time.realtimeSinceStartupAsDouble + .25;
            while (Time.realtimeSinceStartupAsDouble < ready) yield return null;
            foreach (var step in ClickEquipment("equipment-item-" + oldShirt)) yield return step;
            root.Q<DropdownField>("equipment-candidate").value = replacement;
            foreach (var step in ClickEquipment("equipment-replace")) yield return step;
            Assert.That(world.EquipmentQuery.TryReadTask(EquipmentWorldTests.Actor, out _), Is.True);
            banner.text = "티셔츠 교체 · 기존 장비를 입은 채 수거·착용 준비";
            Photograph("replacement-started", replacement);
            world = EquipmentWorldTests.Reload(world); host.ReplaceWorld(world, host.Coordinates); root.Add(banner);
            for (int layout = 0; layout < 3; layout++) yield return null;
            Photograph("replacement-restored", replacement);
            int swapTicks = 0;
            while (world.EquipmentQuery.TryReadTask(EquipmentWorldTests.Actor, out _))
            {
                Assert.That(swapTicks++, Is.LessThan(1800)); world.Tick(.05, new EnvironmentStepInputs(20, 70));
                if (swapTicks % 4 != 0) continue;
                yield return null; yield return null; Photograph("replacement-wear", replacement);
            }
            Assert.That(world.EquipmentQuery.ReadLoadout(EquipmentWorldTests.Actor).Any(w => w.Instance == replacement), Is.True);
            Assert.That(world.IndividualItems.TryRead(oldShirt, out var previousShirt) && !previousShirt.Reserved &&
                previousShirt.Container == IndividualContainerKey.Character(EquipmentWorldTests.Actor), Is.True);
            banner.text = "교체 완료 · 기존 티셔츠 실물은 소지품에 보관";
            for (int layout = 0; layout < 3; layout++) yield return null;
            Photograph("replacement-complete", replacement);
            world.Construction.Workforce.TryReadWorker(EquipmentWorldTests.Actor, out var finalWorker);
            var point = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(finalWorker.Cell.X + .5f, finalWorker.Cell.Y + .5f, 0));
            camera.transform.position = point - host.Coordinates.Normal * 10;
            camera.orthographicSize = host.Coordinates.CellHeight * .68f;
            for (int i = 0; i < 3; i++) yield return null;
            Photograph("all-layers-closeup", null);
            SelectTool("equipment-open", false); root.Q<TextField>("equipment-actor").value = EquipmentWorldTests.Actor;
            for (int layout = 0; layout < 3; layout++) yield return null;
            foreach (var step in ClickEquipment("equipment-select-actor")) yield return step;
            root.Q<ScrollView>("equipment-scroll").ScrollTo(root.Q<Label>("equipment-current"));
            for (int i = 0; i < 6; i++) yield return null;
            Photograph("final-equipment-ui", null);
            int VisibleCharacterIndices()
            {
                int count = 0;
                foreach (var filter in host.GetComponentsInChildren<MeshFilter>())
                {
                    var mesh = filter.sharedMesh;
                    if (mesh == null || mesh.name != "Layered characters" || !filter.GetComponent<MeshRenderer>().enabled) continue;
                    for (int sub = 0; sub < mesh.subMeshCount; sub++)
                    {
                        var indices = mesh.GetIndices(sub);
                        Assert.That(indices.All(index => index >= 0 && index < mesh.vertexCount), Is.True, "Sprite indices must stay in the uploaded vertex buffer.");
                        count += indices.Length;
                    }
                }
                return count;
            }
            var hands = new List<DungeonStory.World.Residents.BodyAttachmentPoint>();
            world.Bodies.CollectCompatibleAttachments(EquipmentWorldTests.Actor, "attachment:hand", .25, hands);
            Assert.That(hands.Count, Is.GreaterThan(0));
            int intact = VisibleCharacterIndices(); Assert.That(intact, Is.GreaterThan(0));
            Assert.That(world.Bodies.TryInjure(EquipmentWorldTests.Actor, hands[0].Slot, .01), Is.True);
            world.Tick(.1, new EnvironmentStepInputs(20, 70));
            for (int i = 0; i < 3; i++) yield return null;
            Assert.That(VisibleCharacterIndices(), Is.EqualTo(intact), "Non-severing injury must retain the same visible parts.");
            Assert.That(world.Bodies.TrySever(EquipmentWorldTests.Actor, hands[0].Slot), Is.True);
            world.Tick(.1, new EnvironmentStepInputs(20, 70));
            for (int i = 0; i < 3; i++) yield return null;
            int severed = VisibleCharacterIndices(); Assert.That(severed, Is.LessThan(intact), "Severed parts must invalidate the appearance plan.");
            banner.text = "부위 손실 반영 · 외형 캐시 갱신 확인";
            Photograph("severed-appearance", null);
            world = EquipmentWorldTests.Reload(world); host.ReplaceWorld(world, host.Coordinates); root.Add(banner);
            for (int i = 0; i < 3; i++) yield return null;
            Assert.That(VisibleCharacterIndices(), Is.EqualTo(severed));
            Photograph("severed-restored", null);
            results.Add("PASS AppearanceRetainsGeometryOnInjuryAndUpdatesOnSeverAndRestoreWithValidIndices");
            File.WriteAllLines(Path.Combine(folder, "frames.tsv"), rows);
            results.Add("PASS ActualUiRequestsFiveLayersAndSameIdentityRestores");
            results.Add("PASS VisibleReplacementUiPreservesBothPhysicalItemsAcrossJsonRestore");
            File.WriteAllLines(EvidencePath("equipment-world-contracts.txt"), results);
            banner.RemoveFromHierarchy(); camera.targetTexture = previousCamera;
        }
    }
}
