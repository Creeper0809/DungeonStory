using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool FireSafetyOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_FIRE_SAFETY") == "1";
        private static IEnumerator CaptureFireSafety()
        {
            host.SetSimulationSpeed(0);
            var world = FireSafetyWorldTests.Create(3, 3);
            Assert.That(world.Facilities.TryDepositItem(FireSafetyWorldTests.Cabinet, "wood", 3), Is.True);
            host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
            var camera = host.WorldCamera;
            var document = host.GetComponent<UIDocument>(); var root = document.rootVisualElement;
            capturedPanel = document.panelSettings; previousUiTarget = capturedPanel.targetTexture;
            renderTarget = uiTarget = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGB32);
            Assert.That(renderTarget.Create(), Is.True); camera.targetTexture = renderTarget; capturedPanel.targetTexture = uiTarget;
            foreach (var child in root.Children()) child.style.display = DisplayStyle.None;
            var banner = new Label { name = "fire-safety-proof", enableRichText = false };
            banner.AddToClassList("toolbar"); banner.style.top = 12; banner.style.bottom = StyleKeyword.Auto;
            banner.style.left = 12; banner.style.right = 12; banner.style.fontSize = 24; root.Add(banner);
            CultivationCamera(0, 17);
            Directory.CreateDirectory(EvidencePath("fire-safety-frames"));
            var rows = new List<string> { "frame\tphase\tdurability\truined\twood\tfluid\tintensity" }; int frame = 0;
            void Photo(string phaseName)
            {
                var node = FireSafetyWorldTests.Read(world, FireSafetyWorldTests.Cabinet);
                world.Fire.TryRead(node.Id, out var fire);
                int water = world.Facilities.Snapshots.Sum(n => n.FluidUnits);
                banner.text = $"{phaseName} · 내구 {node.Durability:F1} · {(node.Ruined ? "잔해" : "정상")} · 목재 {node.Inventory.Count("wood")} · 배관 물 {water} · 불 {fire.Intensity:P0}";
                RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = renderTarget });
                RenderOffscreenPanels();
                CaptureUi("fire-safety-frames/" + (++frame).ToString("D3") + ".png");
                rows.Add($"{frame}\t{phaseName}\t{node.Durability:F2}\t{node.Ruined}\t{node.Inventory.Count("wood")}\t{water}\t{fire.Intensity:F3}");
            }
            for (int i = 0; i < 4; i++) yield return null;
            Photo("목재 보관 시설"); FireSafetyWorldTests.Ignite(world);
            for (int i = 0; i < 12; i++)
            {
                FireSafetyWorldTests.Tick(world, 1); yield return null; yield return null;
                Photo("연소에 따른 시설 파괴");
            }
            Assert.That(FireSafetyWorldTests.Read(world, FireSafetyWorldTests.Cabinet).Ruined, Is.True);
            world = FireWorldTests.Reload(world); host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
            for (int i = 0; i < 3; i++) yield return null;
            Photo("잔해 저장 복원 · 목재 보존");
            world = FireSafetyWorldTests.Create(); FireSafetyWorldTests.Pipeline(world, powered: false); FireSafetyWorldTests.Ignite(world);
            host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0); CultivationCamera(0, 17);
            FireSafetyWorldTests.Tick(world, 15);
            for (int i = 0; i < 4; i++) yield return null;
            Photo("정전 · 물 소비 없음");
            FireSafetyWorldTests.Place(world, FireSafetyWorldTests.Generator, "generator", 9);
            bool restored = false;
            for (int i = 0; i < 60; i++)
            {
                FireSafetyWorldTests.Tick(world, 1); yield return null; yield return null;
                Photo("전력 복구 · 배관 물로 진화");
                int water = world.Facilities.Snapshots.Sum(n => n.FluidUnits);
                if (!restored && water < 8)
                {
                    world = FireWorldTests.Reload(world); host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0); restored = true;
                    for (int tick = 0; tick < 3; tick++) yield return null;
                    Photo("분사 중 저장 복원");
                }
                if (world.Fire.TryRead(FireSafetyWorldTests.Cabinet, out var fire) && !fire.Burning) break;
            }
            Assert.That(restored, Is.True);
            Assert.That(world.Fire.TryRead(FireSafetyWorldTests.Cabinet, out var final) && !final.Burning, Is.True);
            Assert.That(world.Facilities.Snapshots.Sum(n => n.FluidUnits), Is.EqualTo(4));
            Photo("진화 완료 · 물 4개 소비");
            Assert.That(world.TryRemove(FireSafetyWorldTests.Generator, out _, out var removal), Is.True, removal.ToString());
            for (int i = 0; i < 3; i++) yield return null;
            Photo("발전기 철거 · 연결 기하 갱신");
            FireSafetyWorldTests.Place(world, FireSafetyWorldTests.Generator, "generator", 9);
            for (int i = 0; i < 3; i++) yield return null;
            Photo("발전기 재설치 · 연결 기하 복원");
            File.WriteAllLines(EvidencePath("fire-safety-frames/frames.tsv"), rows);
            banner.RemoveFromHierarchy();
        }
    }
}
