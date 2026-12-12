using System.Collections;
using System.Collections.Generic;
using System.IO;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureFlameExposure()
        {
            host.SetSimulationSpeed(0);
            var world = FireExposureWorldTests.RescueScenario();
            host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
            var camera = host.WorldCamera;
            var document = host.GetComponent<UIDocument>(); var root = document.rootVisualElement;
            capturedPanel = document.panelSettings; previousUiTarget = capturedPanel.targetTexture;
            renderTarget = uiTarget = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGB32);
            Assert.That(renderTarget.Create(), Is.True); camera.targetTexture = renderTarget; capturedPanel.targetTexture = uiTarget;
            foreach (var child in root.Children()) child.style.display = DisplayStyle.None;
            var banner = new Label { name = "flame-contact-proof", enableRichText = false };
            banner.AddToClassList("toolbar"); banner.style.top = 12; banner.style.bottom = StyleKeyword.Auto;
            banner.style.left = 12; banner.style.right = 12; banner.style.fontSize = 28; root.Add(banner);
            CultivationCamera(0, 18);
            Directory.CreateDirectory(EvidencePath("flame-frames"));
            var rows = new List<string> { "frame\tgameSeconds\tphase\thealth\tconsciousness\twater\tburning\trescue\tburnLogs" };
            int frame = 0; double game = 0;
            void Photograph(string phaseName)
            {
                world.Bodies.TryReadVitals(FireExposureWorldTests.Person, out var vitals);
                world.Bodies.TryReadCombatVitals(FireExposureWorldTests.Person, out var combat);
                string rescue = world.Medicine.TryReadRescue(FireExposureWorldTests.Person, out var patient) ? patient.Phase.ToString() : "없음";
                double health = FireExposureWorldTests.Health(world);
                banner.text = $"{phaseName} · {game:F1}게임초\n신체 체력 합 {health:F1} · 의식 {vitals.Consciousness:P0} · 화상 잔여 {combat.BurningSeconds:F1}초 · 물 {FireWorldTests.PhysicalWater(world)}개\n구조/병상 {rescue} · 최근 20건 중 화상 기록 {FireExposureWorldTests.Burns(world)}회";
                RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = renderTarget });
                RenderOffscreenPanels(); CaptureUi("flame-frames/" + (++frame).ToString("D3") + ".png");
                rows.Add($"{frame}\t{game:F1}\t{phaseName}\t{health:F4}\t{vitals.Consciousness:F4}\t{FireWorldTests.PhysicalWater(world)}\t{combat.BurningSeconds:F2}\t{rescue}\t{FireExposureWorldTests.Burns(world)}");
            }
            for (int i = 0; i < 4; i++) yield return null;
            Photograph("화염 접촉 시작 · 디버그로 초기 위치 유지");
            int step = 0;
            while (!FireExposureWorldTests.Down(world) && step < 1800)
            {
                for (int i = 0; i < 40 && !FireExposureWorldTests.Down(world); i++)
                { FireExposureWorldTests.Step(world); game += .1; step++; }
                yield return null; Photograph("실제 화염으로 신체 손상 진행");
            }
            Assert.That(FireExposureWorldTests.Down(world), Is.True, "Flames did not cause actual collapse.");
            Photograph("쓰러짐 · 소방/의료 주민 대응 시작");
            FireExposureWorldTests.EnableResponse(world);
            bool admitted = false;
            while (!admitted && step < 3000)
            {
                for (int i = 0; i < 20 && !admitted; i++)
                {
                    FireExposureWorldTests.Step(world); game += .1; step++;
                    admitted = world.Medicine.TryReadRescue(FireExposureWorldTests.Person, out var patient) && patient.Phase == RescuePhase.InBed;
                }
                yield return null; Photograph("물 운반·진화·기존 구조로 병상 이동");
            }
            Assert.That(admitted, Is.True, "Existing rescue did not admit the burned resident.");
            world = FireWorldTests.Reload(world); host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
            yield return null; Photograph("병상에서 저장·복원 · 치료 재개");
            bool discharged = false;
            while (!discharged && step < 6500)
            {
                for (int i = 0; i < 50 && !discharged; i++)
                {
                    FireExposureWorldTests.Step(world); game += .1; step++;
                    discharged = !FireExposureWorldTests.Down(world) && !world.Medicine.TryReadRescue(FireExposureWorldTests.Person, out _);
                }
                yield return null; Photograph("기존 병상 치료·회복 진행");
            }
            Assert.That(discharged, Is.True, "Treatment did not discharge the resident.");
            world.Construction.Workforce.SetPaused(FireExposureWorldTests.Person, false);
            world.Residents.TrySetWorkPriority(FireExposureWorldTests.Person, ResidentWorkKinds.Construction, 1);
            world.Residents.TrySetWorkPriority(FireExposureWorldTests.Person, ResidentWorkKinds.Hauling, 1);
            Assert.That(world.Construction.TryStart(FireExposureWorldTests.RecoverySite, "table", new CellCoord(16, 0), 0, out var error), Is.True, error);
            while (!world.Facilities.TryGetSnapshot(FireExposureWorldTests.RecoverySite, out _) && step < 9500)
            {
                FireExposureWorldTests.Step(world, 30); game += 3; step += 30;
                yield return null; Photograph("회복한 주민의 운반·시공 복귀");
            }
            Assert.That(world.Facilities.TryGetSnapshot(FireExposureWorldTests.RecoverySite, out _), Is.True);
            Photograph("작업 복귀 완료 · 실제 식탁 완공");
            File.WriteAllLines(EvidencePath("flame-frames/frames.tsv"), rows);
            File.WriteAllText(EvidencePath("flame-play.txt"), "PASS actual flame injury, physical water suppression/cooling, rescue, bedside treatment, JSON restore, work return\n");
            for (int i = 0; i < 3; i++) yield return null;
        }
    }
}
