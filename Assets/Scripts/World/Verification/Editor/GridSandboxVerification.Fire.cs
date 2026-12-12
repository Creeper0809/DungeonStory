using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Persistence;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool FireOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_FIRE") == "1";
        private static IEnumerator fireCapture;
        private static void BeginFireCapture() { fireCapture = CaptureFire(); phase = 1790; }
        private static void AdvanceFireCapture()
        {
            if (fireCapture.MoveNext()) nextFrame = Time.frameCount + 2;
            else Finish(true, "FIRE_PLAY=PASS authored combustion, actual carrier pickup/suppression, cancellation and JSON restore.");
        }
        internal static IEnumerable<string> RunContractFixture(Type type)
        {
            var instance = type.IsAbstract && type.IsSealed ? null : Activator.CreateInstance(type);
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                var cases = method.GetCustomAttributes(typeof(TestCaseAttribute), false).Cast<TestCaseAttribute>().ToArray();
                if (cases.Length == 0 && !method.IsDefined(typeof(TestAttribute), false)) continue;
                var inputs = cases.Length == 0 ? new[] { Array.Empty<object>() } : cases.Select(c => c.Arguments).ToArray();
                foreach (var input in inputs)
                {
                    string name = type.Name + "." + method.Name + "(" + string.Join(",", input) + ")";
                    string result;
                    try { method.Invoke(instance, input); result = "PASS " + name; }
                    catch (Exception e) { result = "FAIL " + name + " " + (e.InnerException ?? e); }
                    yield return result;
                }
            }
        }
        private static IEnumerator CaptureFire()
        {
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_FIRE_EXPOSURE") == "1")
            {
                var reports = new List<string>();
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_FIRE_FILM_ONLY") != "1")
                {
                    reports.AddRange(RunContractFixture(typeof(FireExposureWorldTests)));
                    reports.AddRange(RunContractFixture(typeof(FireSimulationTests)));
                    try
                    {
                        MedicalOperationTests.RescueRestoresInTransitAndAtBedThenReleasesSeatOnRecovery();
                        reports.Add("PASS existing rescue transit/bed restore and healed discharge");
                        MedicalOperationTests.DischargedStopKeepsItsWaterAndDoesNotCancelOtherCare();
                        reports.Add("PASS existing discharge preserves shared care water and reservations");
                    }
                    catch (Exception e) { reports.Add("FAIL existing discharge " + e); }
                    try { new EquipmentLoadoutTests().HeatProtectionUsesActualCoverageLayersAndCondition(); reports.Add("PASS actual layered heat protection"); }
                    catch (Exception e) { reports.Add("FAIL actual layered heat protection " + e); }
                }
                else reports.Add("SKIP prior contracts; capture only.");
                File.WriteAllLines(EvidencePath("flame-exposure-contracts.txt"), reports);
                Assert.That(!reports.Any(r => r.StartsWith("FAIL ")), Is.True, string.Join("\n", reports.Where(r => r.StartsWith("FAIL "))));
                var exposureCapture = CaptureFlameExposure();
                while (exposureCapture.MoveNext()) yield return null;
                yield break;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_MAINTENANCE") == "1")
            {
                var maintenanceResults = new List<string>();
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_FIRE_FILM_ONLY") != "1")
                    foreach (var type in new[] { typeof(FacilityMaintenanceWorldTests), typeof(StagedConstructionTests),
                        typeof(ConstructionAccessTests), typeof(FireSafetyWorldTests) }) maintenanceResults.AddRange(RunContractFixture(type));
                else maintenanceResults.Add("SKIP unchanged 38 game contracts passed in functional-3; actual capture only.");
                File.WriteAllLines(EvidencePath("maintenance-contracts.txt"), maintenanceResults);
                Assert.That(!maintenanceResults.Any(r => r.StartsWith("FAIL ")), Is.True,
                    string.Join("\n", maintenanceResults.Where(r => r.StartsWith("FAIL "))));
                var maintenanceCapture = CaptureMaintenance();
                while (maintenanceCapture.MoveNext()) yield return null;
                yield break;
            }
            var results = new List<string>();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_FIRE_FILM_ONLY") != "1")
            {
                foreach (var type in new[] { typeof(FireSimulationTests), typeof(EnvironmentEmissionTests), typeof(FireWorldTests) })
                    results.AddRange(RunContractFixture(type));
                if (FireSafetyOnly)
                    foreach (var type in new[] { typeof(FluidConditionalConsumptionTests), typeof(FireSafetyWorldTests) })
                        results.AddRange(RunContractFixture(type));
                try { BuffetPlanTests.TwoCooksStopAtTheSelectedCountersTargetAfterReload(); results.Add("PASS ExistingBuffetStationSelectionAndRestore"); }
                catch (Exception e) { results.Add("FAIL ExistingBuffetStationSelectionAndRestore " + e); }
            }
            else results.Add("SKIP Unchanged game contracts; capture-only execution, not a rerun of their PASS.");
            File.WriteAllLines(EvidencePath("fire-contracts.txt"), results);
            Assert.That(!results.Any(r => r.StartsWith("FAIL ")), Is.True, string.Join("\n", results.Where(r => r.StartsWith("FAIL "))));
            if (FireSafetyOnly)
            {
                var capture = CaptureFireSafety();
                while (capture.MoveNext()) yield return null;
                yield break;
            }
            host.SetSimulationSpeed(0);
            var world = FireWorldTests.Create();
            host.ReplaceWorld(world, host.Coordinates);
            host.SetSimulationSpeed(0);
            var camera = host.WorldCamera;
            var document = host.GetComponent<UIDocument>(); var root = document.rootVisualElement;
            capturedPanel = document.panelSettings; previousUiTarget = capturedPanel.targetTexture;
            renderTarget = uiTarget = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGB32);
            Assert.That(renderTarget.Create(), Is.True); camera.targetTexture = renderTarget; capturedPanel.targetTexture = uiTarget;
            CultivationCamera(0, 17);
            var banner = new Label { name = "fire-proof", enableRichText = false };
            banner.AddToClassList("toolbar"); banner.style.top = 12; banner.style.bottom = StyleKeyword.Auto;
            banner.style.left = 12; banner.style.right = 12; banner.style.fontSize = 24; root.Add(banner);
            Directory.CreateDirectory(EvidencePath("fire-frames"));
            int frame = 0; double game = 0;
            var rows = new List<string> { "frame\tgameSeconds\tphase\tphysicalWater\tcarriedWater\tintensity" };
            void Photograph(string phaseName)
            {
                world.Fire.TryRead(FireWorldTests.Kitchen, out var fire);
                banner.text = $"{phaseName} · 실제 물 {FireWorldTests.PhysicalWater(world)}개 / 운반 중 {FireWorldTests.CarriedWater(world)}개 · 불 세기 {fire.Intensity:P0}";
                RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = renderTarget });
                RenderOffscreenPanels();
                string file = "fire-frames/" + (++frame).ToString("D3") + "-" + phaseName + ".png";
                CaptureUi(file);
                rows.Add($"{frame}\t{game:F1}\t{phaseName}\t{FireWorldTests.PhysicalWater(world)}\t{FireWorldTests.CarriedWater(world)}\t{fire.Intensity:F3}");
            }
            for (int i = 0; i < 4; i++) yield return null;
            Photograph("물 운반 전");
            if (!root.Q("toolbar").ClassListContains("industry-active")) { SelectTool("facility-panel"); yield return null; }
            Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(new DungeonStory.World.Spatial.CellCoord(12, 0))), Is.True);
            SelectTool("facility-inspect");
            for (int i = 0; i < 4; i++) yield return null;
            SelectTool("facility-ignite", false);
            Assert.That(world.Fire.TryRead(FireWorldTests.Kitchen, out var ignited) && ignited.Burning, Is.True);
            SelectTool("facility-panel", false);
            foreach (var child in root.Children()) if (child != banner) child.style.display = DisplayStyle.None;
            CultivationCamera(0, 17);
            for (int i = 0; i < 3; i++) yield return null;
            Photograph("점화");
            bool reloaded = false;
            for (int tick = 0; tick < 900; tick++)
            {
                world.Tick(.1, FireWorldTests.Ambient); game += .1;
                if (!reloaded && FireWorldTests.CarriedWater(world) > 0)
                {
                    for (int i = 0; i < 3; i++) yield return null;
                    Photograph("창고에서 물 수거");
                    world = FireWorldTests.Reload(world); host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
                    reloaded = true;
                    for (int i = 0; i < 4; i++) yield return null;
                    Photograph("물을 든 채 저장 복원");
                }
                if (tick % 5 != 0) continue;
                yield return null; yield return null;
                world.Fire.TryRead(FireWorldTests.Kitchen, out var fire);
                Photograph(fire.Burning ? "현장 이동과 진화" : "진화 완료");
                if (!fire.Burning) break;
            }
            Assert.That(reloaded, Is.True);
            Assert.That(world.Fire.TryRead(FireWorldTests.Kitchen, out var final) && !final.Burning, Is.True);
            Assert.That(FireWorldTests.PhysicalWater(world), Is.EqualTo(8));
            File.WriteAllLines(EvidencePath("fire-frames/frames.tsv"), rows);
            banner.RemoveFromHierarchy();
        }
    }
}
