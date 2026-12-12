using System.Collections;
using System.IO;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool BuffetPlanOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_BUFFET_PLAN") == "1";
        private static IEnumerator buffetPlanChecks;
        private static float buffetPanelRefreshAt;

        private static void BeginBuffetPlanChecks()
        {
            buffetPlanChecks = VerifyBuffetPlan();
            buffetPanelRefreshAt = Time.unscaledTime;
            phase = 841;
        }

        private static void AdvanceBuffetPlanChecks()
        {
            if (Time.unscaledTime < buffetPanelRefreshAt) return;
            if (buffetPlanChecks.MoveNext())
            {
                buffetPanelRefreshAt = Time.unscaledTime + .25f;
                return;
            }
            buffetPlanChecks = null;
            if (BuffetPlanOnly) Finish(true, "Buffet production plan and live inspector passed.");
            else { phase = 85; nextFrame = Time.frameCount + 4; }
        }

        private static IEnumerator VerifyBuffetPlan()
        {
            var previousWorld = host.World;
            host.SetSimulationSpeed(0);
            host.ReplaceWorld(BuffetPlanTests.CreateScene(), host.Coordinates);
            host.SetSimulationSpeed(0);
            yield return null;

            var root = host.GetComponent<UIDocument>().rootVisualElement;
            IEnumerator OpenCounter()
            {
                if (!root.Q("toolbar").ClassListContains("industry-active"))
                {
                    SelectTool("facility-panel");
                    yield return null; // Let UI Toolkit lay out the newly visible inspector button.
                }
                Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(new CellCoord(8, 0))), Is.True);
                SelectTool("facility-inspect");
                yield return null;
            }
            var open = OpenCounter();
            while (open.MoveNext()) yield return null;

            var menu = root.Q<DropdownField>("dining-menu");
            var start = root.Q<IntegerField>("buffet-start");
            var target = root.Q<IntegerField>("buffet-target");
            var panel = root.Q("buffet-plan");
            var counts = panel.Q<Label>("buffet-counts");
            Assert.That(panel.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            menu.value = "buffet-ration-plate";
            menu.value = BuffetPlanTests.Menu;
            start.value = 3;
            target.value = 10;
            SelectTool("facility-buffet-apply", false);
            BuffetPlanTests.AdvanceToLastDish(host.World);
            yield return null;

            Assert.That(counts.text, Does.Contain("완성 9개").And.Contain("조리 중 1개"));
            Assert.That(start.value, Is.EqualTo(3));
            Assert.That(target.value, Is.EqualTo(10));
            CaptureUi("buffet-plan-active.png", panel);
            host.ReplaceWorld(BuffetPlanTests.ReloadLastDish(host.World), host.Coordinates);
            host.SetSimulationSpeed(0);
            yield return null;
            open = OpenCounter();
            while (open.MoveNext()) yield return null;
            menu.value = BuffetPlanTests.Menu;
            BuffetPlanTests.FillAndCheck(host.World);
            yield return null;

            Assert.That(counts.text, Does.Contain("완성 10개").And.Contain("조리 중 0개"));
            Assert.That(start.value, Is.EqualTo(3));
            Assert.That(target.value, Is.EqualTo(10));
            CaptureUi("buffet-plan-full.png", panel);
            File.WriteAllText(EvidencePath("buffet-plan.txt"),
                "PASS\nTwo eligible cooks, two buffet instances. UI configured stew at 3/10. " +
                "4 ready stayed idle. One paying visitor collected a stew, leaving 3. " +
                "Saved and restored 9 ready + 1 cooking with its reserved ingredients. " +
                "7 stews cooked, 7 each of food and water consumed, 10 ready + 0 cooking after extra ticks. " +
                "The second buffet kept its 1/2 ration plan and untouched stock. Invalid plans were rejected.\n");
            if (!BuffetPlanOnly)
            {
                host.ReplaceWorld(previousWorld, host.Coordinates);
                host.SetSimulationSpeed(0);
            }
        }
    }
}
