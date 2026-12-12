using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Construction;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureMaintenance()
        {
            var camera = host.WorldCamera;
            var document = host.GetComponent<UIDocument>(); var root = document.rootVisualElement;
            capturedPanel = document.panelSettings; previousUiTarget = capturedPanel.targetTexture;
            renderTarget = uiTarget = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGB32);
            Assert.That(renderTarget.Create(), Is.True); camera.targetTexture = renderTarget; capturedPanel.targetTexture = uiTarget;
            var banner = new Label { name = "maintenance-proof", enableRichText = false };
            banner.AddToClassList("toolbar"); banner.style.top = 12; banner.style.bottom = StyleKeyword.Auto;
            banner.style.left = 12; banner.style.right = 12; banner.style.fontSize = 22;
            root.Add(banner);
            var hudDisplay = root.Children().Where(child => child != banner).ToDictionary(child => child, child => child.style.display);
            void ShowHud(bool visible)
            {
                foreach (var entry in hudDisplay) entry.Key.style.display = visible ? entry.Value : new StyleEnum<DisplayStyle>(DisplayStyle.None);
            }
            Directory.CreateDirectory(EvidencePath("maintenance-frames"));
            var rows = new List<string> { "frame\tcase\tphase\tdurability\twork\tbagWood\tstoredWood\tfloorWood\tlampPower" };
            int frame = 0;
            for (int scenario = 0; scenario < 3; scenario++)
            {
                string target = scenario == 1 ? "maintenance-source" : "maintenance-store";
                string label = scenario == 0 ? "손상 수리" : scenario == 1 ? "발전기 재건" : "잔해 철거·자원 회수";
                var world = FacilityMaintenanceWorldTests.Create(scenario == 0 ? 20 : .01);
                if (scenario == 1)
                {
                    FireSafetyWorldTests.Place(world, target, "maintenance-generator", 15);
                    FireSafetyWorldTests.Place(world, "maintenance-lamp", "lamp", 16);
                }
                if (scenario == 2) Assert.That(world.Facilities.TryDepositItem(target, "wood", 3), Is.True);
                if (scenario == 0) FacilityMaintenanceWorldTests.DamageAndExtinguish(world, target);
                else FacilityMaintenanceWorldTests.Ruin(world, target);
                Assert.That(world.Construction.TryDepositSupply(FireWorldTests.Stock, "wood", 24), Is.True);
                host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0); CultivationCamera(0, 18);
                ShowHud(false);
                for (int i = 0; i < 4; i++) yield return null;
                void Photo(string phaseName)
                {
                    world.Facilities.TryGetSnapshot(target, out var node);
                    var sites = world.Construction.SiteSnapshots;
                    var project = sites.FirstOrDefault(s => s.Id == target && !s.IsCancelled);
                    int bags = world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count("wood"));
                    int stored = world.Construction.SupplySnapshots.First(s => s.Id == FireWorldTests.Stock).Inventory.Count("wood");
                    int floor = world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count("wood"));
                    double lamp = world.Facilities.TryGetSnapshot("maintenance-lamp", out var consumer) ? consumer.PowerFraction : 0;
                    bool exists = node.Definition != null;
                    string health = !exists ? "철거 완료" : node.Ruined ? "파괴 · 가동 중단" : $"내구 {node.Durability:F2}/{node.Definition.Durability?.Capacity:F2}";
                    banner.text = $"{label} · {phaseName} · {health}\n작업 {project.WorkDone:F1}/{project.WorkRequired:F1} · 손의 목재 {bags} · 창고 {stored} · 바닥 {floor}" +
                        (scenario == 1 ? $" · 램프 전력 {lamp:P0}" : "");
                    RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = renderTarget });
                    RenderOffscreenPanels(); CaptureUi("maintenance-frames/" + (++frame).ToString("D3") + ".png");
                    rows.Add($"{frame}\t{label}\t{phaseName}\t{node.Durability:F2}\t{project.WorkDone:F2}\t{bags}\t{stored}\t{floor}\t{lamp:F2}");
                    File.WriteAllLines(EvidencePath("maintenance-frames/frames.tsv"), rows);
                }
                Photo("작업 전");
                // Exercise the actual facility UI; its buttons invoke the same domain commands as autonomous work.
                ShowHud(true);
                for (int i = 0; i < 3; i++) yield return null;
                if (!root.Q("toolbar").ClassListContains("industry-active")) SelectTool("facility-panel");
                float inspectUntil = Time.realtimeSinceStartup + 1;
                while (root.Q<Button>("facility-inspect").worldBound.width == 0 && Time.realtimeSinceStartup < inspectUntil) yield return null;
                Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(new CellCoord(scenario == 1 ? 15 : 10, 0))), Is.True);
                SelectTool("facility-inspect");
                float readUntil = Time.realtimeSinceStartup + .35f;
                while (Time.realtimeSinceStartup < readUntil) yield return null;
                var button = scenario == 0 ? "maintenance-repair" : scenario == 1 ? "maintenance-rebuild" : "maintenance-demolish";
                SelectTool(button, false);
                Assert.That(world.Construction.SiteSnapshots.Any(s => s.Id == target), Is.True, "Facility UI did not register the requested work.");
                for (int i = 0; i < 3; i++) yield return null;
                Photo("시설 화면에서 일감 등록");
                SelectTool("facility-panel", false);
                ShowHud(false);
                FacilityMaintenanceWorldTests.Work(world, true);
                foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
                    Assert.That(world.Residents.TrySetWorkPriority(worker.Id, ResidentWorkKinds.Hauling, 1), Is.True);
                bool restored = false, finished = false;
                string prior = "";
                for (int tick = 0; tick < 3000; tick++)
                {
                    world.Tick(.1, FireWorldTests.Ambient);
                    var workers = world.Construction.Workforce.WorkerSnapshots;
                    bool carrying = workers.Any(w => w.Bag.Count("wood") > 0);
                    var job = world.Construction.SiteSnapshots.FirstOrDefault(s => s.Id == target && !s.IsCancelled);
                    string phaseName = carrying ? "주민이 실제 자재 운반" : job.Definition != null && job.WorkDone > 0 ? "현장에서 작업" : "이동·예약";
                    if (!restored && scenario != 2 && job.WorkDone > 0 && job.WorkDone < job.WorkRequired)
                    {
                        world = FireWorldTests.Reload(world); host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
                        restored = true; phaseName = "작업 중 저장·복원";
                    }
                    if (tick % 60 == 0 || prior != phaseName)
                    {
                        prior = phaseName; yield return null; yield return null; Photo(phaseName);
                    }
                    if (world.Construction.SiteSnapshots.Any(s => s.Id == target)) continue;
                    bool recovered = scenario != 2 || world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count("wood")) == 0 &&
                        workers.All(w => w.Bag.Count("wood") == 0);
                    if (!recovered) continue;
                    for (int i = 0; i < 4; i++) { world.Tick(.1, FireWorldTests.Ambient); yield return null; }
                    Photo(scenario == 1 ? "재건 완료 · 전력 복구" : scenario == 2 ? "철거 완료 · 창고에 자원 회수" : "수리 완료");
                    if (scenario == 1) Assert.That(FireSafetyWorldTests.Read(world, "maintenance-lamp").PowerFraction, Is.GreaterThan(0));
                    finished = true; break;
                }
                Assert.That(finished, Is.True, "Maintenance capture did not complete: " + label);
            }
            File.WriteAllLines(EvidencePath("maintenance-frames/frames.tsv"), rows);
            File.WriteAllText(EvidencePath("maintenance-play.txt"), "PASS actual UI requests, physical supply haul, repair/rebuild JSON continuation, generator power and resident salvage recovery.\n");
        }
    }
}
