using System.Collections;
using System.IO;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Presentation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool ProductionOrdersOnly =>
            System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_PRODUCTION_ORDERS") == "1";
        private static IEnumerator productionOrderChecks;
        private static float productionPanelRefreshAt;

        private static void BeginProductionOrderChecks()
        {
            productionOrderChecks = VerifyProductionOrderPanel();
            productionPanelRefreshAt = Time.unscaledTime;
            phase = 842;
        }

        private static void AdvanceProductionOrderChecks()
        {
            if (Time.unscaledTime < productionPanelRefreshAt) return;
            if (productionOrderChecks.MoveNext())
            {
                productionPanelRefreshAt = Time.unscaledTime + .25f;
                return;
            }
            productionOrderChecks = null;
            Finish(true, "Mixed recipe UI orders, resident staffing and unattended production passed.");
        }

        private static IEnumerator VerifyProductionOrderPanel()
        {
            WorldContentContractTests.ProductionQuantityUsesWholePrimaryOutputBatches();
            ProductionStockTests.ReservationsProtectInputsAndOutputSpace();
            ProductionBatchFailureTests.ReleaseFailurePreservesActiveBatch();
            ProductionOrderTests.PausedOperatorLeavesCompletionToTheArrivingCoworker();
            ProductionOrderTests.UnattendedKilnChangesFromContinuousToOrderedProduction();
            BuffetPlanTests.TwoCooksStopAtTheSelectedCountersTargetAfterReload();
            host.SetSimulationSpeed(0);
            host.ReplaceWorld(ProductionOrderTests.CreateStaffedScene(), host.Coordinates);
            host.SetSimulationSpeed(0);
            yield return null;
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            if (!root.Q("toolbar").ClassListContains("industry-active"))
            {
                SelectTool("facility-panel");
                yield return null;
            }
            void InspectStation(int x = 8)
            {
                Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(new CellCoord(x, 0))), Is.True);
                SelectTool("facility-inspect");
            }
            InspectStation();
            yield return null;
            var panel = root.Q("production-settings");
            var status = panel.Q<Label>("production-status");
            Assert.That(panel.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            var amount = panel.Q<IntegerField>("production-units");
            amount.value = 3;
            SelectTool("facility-production-add", false);
            amount.value = 2;
            SelectTool("facility-production-add", false);
            ProductionOrderTests.ReachSecondBatch(host.World);
            yield return null;
            Assert.That(status.text, Does.Contain("현재 주문 3개").And.Contain("작업 중 1개").And.Contain("다음 주문 1건"));
            CaptureUi("production-orders-active.png", panel);
            host.ReplaceWorld(ProductionOrderTests.ReloadSecondBatch(host.World), host.Coordinates);
            host.SetSimulationSpeed(0);
            yield return null;
            InspectStation();
            yield return null;
            SelectTool("facility-production-cancel", false);
            ProductionOrderTests.FinishSecondOrder(host.World);
            yield return null;
            Assert.That(status.text, Is.EqualTo("주문 대기"));
            Assert.That(panel.Q<Button>("facility-production-cancel").enabledSelf, Is.False);
            var previousSave = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_PRIOR_PRODUCTION_SAVE");
            if (!string.IsNullOrEmpty(previousSave))
            {
                var data = DungeonStory.World.Persistence.GridSandboxSaveFile.Read(previousSave);
                Assert.That(DungeonStory.World.Persistence.GridWorldPersistence.TryRestoreForSceneReload(
                    data.world, MixedProductionOrderTests.CreateScene(), out var restored, out var error), Is.True, error);
                MixedProductionOrderTests.AssertPartialHead(restored);
                Assert.That(restored.Facilities.TryCancelProduction("kiln"), Is.True);
                MixedProductionOrderTests.ReachStoneBatch(restored, true);
                MixedProductionOrderTests.FinishStoneOrder(restored, true);
                File.WriteAllText(EvidencePath("prior-production-save.txt"),
                    "PASS\nRestored earlier queue and reservation. Cancelled ingots and completed four dressed stone.\n");
            }
            host.ReplaceWorld(MixedProductionOrderTests.CreateScene(), host.Coordinates);
            host.SetSimulationSpeed(0);
            yield return null;
            InspectStation();
            yield return null;
            var choice = panel.Q<DropdownField>("production-recipe-choice");
            var waiting = panel.Q<Label>("production-queue");
            var details = root.Q<Label>("facility-details");
            Assert.That(choice.choices[0], Is.EqualTo(MixedProductionOrderTests.Ingot));
            Assert.That(choice.choices, Does.Contain(MixedProductionOrderTests.StoneRecipe));
            choice.value = MixedProductionOrderTests.Ingot;
            amount.value = 2;
            SelectTool("facility-production-add", false);
            choice.value = MixedProductionOrderTests.StoneRecipe;
            amount.value = 4;
            SelectTool("facility-production-add", false);
            MixedProductionOrderTests.ReachPartialHead(host.World);
            yield return null;
            Assert.That(status.text, Does.Contain("ingot").And.Contain("완료 1개"));
            Assert.That(waiting.text, Does.Contain("대기 1").And.Contain("dressed-stone 4개"));
            CaptureUi("mixed-production-before.png", panel);
            var tools = host.GetComponent<GridSandboxTools>();
            tools.SavePath = EvidencePath("mixed-production.grid.gz");
            Assert.That(tools.SaveCheckpoint(), Is.True, tools.LastPersistenceError);
            double savedProgress = ReadProgress();
            MixedProductionOrderTests.ReachStoneBatch(host.World, false);
            MixedProductionOrderTests.FinishStoneOrder(host.World, false);
            yield return null;
            Assert.That(details.text, Does.Contain("ingot 2").And.Contain("slag 2").And.Contain("dressed-stone 4"));
            Assert.That(status.text, Is.EqualTo("주문 대기"));
            CaptureUi("mixed-production-complete.png", details);
            Assert.That(tools.LoadCheckpoint(), Is.True, tools.LastPersistenceError);
            MixedProductionOrderTests.AssertPartialHead(host.World);
            Assert.That(ReadProgress(), Is.EqualTo(savedProgress).Within(1e-6));
            yield return null;
            InspectStation();
            yield return null;
            Assert.That(waiting.text, Does.Contain("dressed-stone 4개"));
            SelectTool("facility-production-cancel", false);
            MixedProductionOrderTests.ReachStoneBatch(host.World, true);
            host.ReplaceWorld(MixedProductionOrderTests.ReloadStoneBatch(host.World, true), host.Coordinates);
            host.SetSimulationSpeed(0);
            yield return null;
            InspectStation();
            yield return null;
            choice.value = MixedProductionOrderTests.StoneRecipe;
            Assert.That(status.text, Does.Contain("dressed-stone").And.Contain("작업 중 2개"));
            Assert.That(waiting.text, Is.Empty);
            CaptureUi("mixed-production-next.png", panel);
            MixedProductionOrderTests.FinishStoneOrder(host.World, true);
            yield return null;
            Assert.That(status.text, Is.EqualTo("주문 대기"));
            Assert.That(details.text, Does.Contain("ingot 1").And.Contain("slag 1").And.Contain("dressed-stone 4"));
            CaptureUi("mixed-production-result.png", details);

            double ReadProgress()
            {
                Assert.That(host.World.Facilities.TryGetSnapshot("kiln", out var facility), Is.True);
                return facility.Progress;
            }

            var buffet = ProductionOrderTests.RestoreLastServing(ProductionOrderTests.CreateUnattendedBuffet());
            host.ReplaceWorld(buffet, host.Coordinates);
            host.SetSimulationSpeed(0);
            yield return null;
            InspectStation();
            yield return null;
            var buffetPanel = root.Q("buffet-plan");
            Assert.That(root.Q<Label>("dining-status").text, Does.Contain("무인 조리"));
            Assert.That(root.Q("facility-staff-settings").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
            Assert.That(root.Q("facility-dining-cook").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
            Assert.That(buffetPanel.Q<Label>("buffet-counts").text, Does.Contain("조리 중 1개").And.Contain("남음 0개"));
            SelectTool("facility-buffet-cancel", false);
            host.ReplaceWorld(ProductionOrderTests.ReloadPausedBuffet(host.World), host.Coordinates);
            host.SetSimulationSpeed(0);
            yield return null;
            InspectStation();
            yield return null;
            Assert.That(buffetPanel.Q<Label>("buffet-counts").text, Does.Contain("보충 중지").And.Contain("완성 1개"));
            Assert.That(root.Q<Button>("facility-buffet-cancel").enabledSelf, Is.False);
            CaptureUi("unattended-buffet-paused.png", buffetPanel);
            SelectTool("facility-buffet-apply", false);
            ProductionOrderTests.FinishUnattendedBuffet(host.World);
            var interruptions = VerifyProductionInterruptions(root, InspectStation);
            while (interruptions.MoveNext()) yield return null;
            File.WriteAllText(EvidencePath("production-orders.txt"),
                "PASS\nStaffed kiln: two eligible residents, UI orders of 3 and 2 ingots, restored after one completed and one active batch. " +
                "Cancelled the unfinished head and filled the remaining order. Final stock: 3 ingots, 3 slag, 4 ore, 2 wood, 3 resident completions.\n" +
                "Paused an operator one work step before completion. Stock and journal stayed unchanged until a coworker arrived and completed the order.\n" +
                "Automatic kiln: continuous production, two identical quantity orders, idle after reload with spare materials.\n" +
                "Mixed UI queue: 2 ingots, then 4 dressed stone. Saved with one ingot complete and the next batch reserved. Both orders finished normally: 2 ingots, 2 slag, 4 dressed stone. " +
                "Loaded the same file, cancelled the incomplete ingot order, then restored the stone batch with two stone and one wood reserved. Final stock: 1 ingot, 1 slag, 4 dressed stone, 2 ore, 1 wood. " +
                "Resident journal: one entry per completed batch (2 + 2 normally, 1 + 2 after cancellation). Powered progress matched 2 seconds per ingot batch and 4 seconds per stone batch. " +
                "Unknown recipe in a pending save entry was rejected with the active world intact. Version 41 quantities migrated to two default ingot orders with the worker and partial progress preserved.\n" +
                "Buffets: restored a reserved unattended batch with one ready serving, stopped replenishment in the UI, released ingredients, restored the pause and menu price, then resumed and served the target of two with no cook record. Staffed buffet preserved its stock, cook records and second counter.\n");
        }

        private static IEnumerator VerifyProductionInterruptions(VisualElement root, System.Action<int> inspect)
        {
            host.ReplaceWorld(ProductionInterruptionTests.CreateKiln(), host.Coordinates);
            host.SetSimulationSpeed(0);
            yield return null;
            inspect(8);
            yield return null;
            root.Q<DropdownField>("production-recipe-choice").value = MixedProductionOrderTests.StoneRecipe;
            root.Q<IntegerField>("production-units").value = 4;
            SelectTool("facility-production-add", false);
            double progress = ProductionInterruptionTests.ReachOutage(host.World);
            yield return null;
            var details = root.Q<Label>("facility-details");
            Assert.That(details.text, Does.Contain("power 0").And.Contain("reserved").And.Contain("dressed-stone 2"));
            CaptureUi("production-power-outage.png", details);
            inspect(7);
            yield return null;
            root.Q<TextField>("facility-item").value = "wood";
            root.Q<IntegerField>("facility-units").value = 1;
            SelectTool("facility-add", false);
            ProductionInterruptionTests.ResumeKiln(host.World, progress);
            inspect(8);
            yield return null;
            Assert.That(root.Q<Label>("production-status").text, Is.EqualTo("주문 대기"));
            Assert.That(details.text, Does.Contain("power 100").And.Contain("dressed-stone 4"));
            CaptureUi("production-power-restored.png", details);

            host.ReplaceWorld(ProductionOrderTests.CreateUnattendedBuffet(), host.Coordinates);
            host.SetSimulationSpeed(0);
            yield return null;
            inspect(8);
            yield return null;
            var buffet = root.Q("buffet-plan");
            var counts = buffet.Q<Label>("buffet-counts");
            var start = buffet.Q<IntegerField>("buffet-start");
            var target = buffet.Q<IntegerField>("buffet-target");
            root.Q<DropdownField>("dining-menu").value = BuffetPlanTests.Menu;
            void Apply(int minimum, int goal)
            {
                start.value = minimum;
                target.value = goal;
                SelectTool("facility-buffet-apply", false);
            }
            Apply(1, 4);
            double elapsed = ProductionInterruptionTests.ReachActiveServing(host.World, 4);
            Apply(1, 2);
            ProductionInterruptionTests.AssertRetainedServing(host.World, elapsed);
            yield return null;
            Assert.That(counts.text, Does.Contain("완성 1개").And.Contain("조리 중 1개"));
            Assert.That(target.value, Is.EqualTo(2));
            CaptureUi("buffet-lower-target-keep.png", buffet);
            Apply(0, 1);
            ProductionInterruptionTests.AssertReleasedServing(host.World, 1, false);
            yield return null;
            Assert.That(counts.text, Does.Contain("완성 1개").And.Contain("조리 중 0개"));
            Assert.That(target.value, Is.EqualTo(1));
            CaptureUi("buffet-lower-target-release.png", buffet);
            Apply(1, 2);
            ProductionInterruptionTests.ReachActiveServing(host.World, 2);
            SelectTool("facility-buffet-cancel", false);
            ProductionInterruptionTests.AssertReleasedServing(host.World, 2, true);
            yield return null;
            Assert.That(counts.text, Does.Contain("보충 중지").And.Contain("완성 1개").And.Contain("조리 중 0개"));
            CaptureUi("buffet-cancel-release.png", buffet);
            File.WriteAllText(EvidencePath("production-interruptions.txt"),
                $"PASS\nFuel outage: second stone batch at {progress:P0}, 2 stone and 1 wood reserved for five unpowered seconds. " +
                "Refuelled the generator through the inspector and finished with exactly 4 dressed stone.\n" +
                "Worker departure released ore and wood, discarded partial work and allowed exactly one completion by the arriving coworker.\n" +
                $"Buffet target 4 to 2: kept one reserved serving and {elapsed:g}s of work. Lowering to 1 released both ingredients and kept the finished stew. " +
                "Restarting and explicitly cancelling returned both ingredients again and paused replenishment.\n" +
                "The release failure contract preserved the active batch.\n");
        }
    }
}
