using System;
using System.Collections;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator workBoardChecks;
        private static float workBoardRefreshAt;

        private static IEnumerator VerifyWorkBoard()
        {
            const string diner = ResidentRestaurantTests.Diner;
            var world = host.World;
            var residents = world.Residents;
            var workers = world.Construction.Workforce;
            var kinds = new[] { ResidentWorkKinds.Construction, ResidentWorkKinds.Hauling, ResidentWorkKinds.Harvesting,
                ResidentWorkKinds.Cooking, ResidentWorkKinds.Checkout, ResidentWorkKinds.Production };
            string[] families = { "강", "김", "박", "서", "송", "오", "유", "이", "정", "최" };
            string[] names = { "가람", "나래", "다온", "도윤", "민서", "서진", "수현", "윤재", "지안", "하늘" };
            int enrolled = workers.WorkerSnapshots.Count(worker => residents.TryRead(worker.Id, out _));
            var additions = (from family in families from name in names select family + name).Take(100 - enrolled);
            int index = 0;
            foreach (var id in additions)
            {
                Assert.That(workers.TryAdd(id, new CellCoord(1, 0), 4), Is.True, id);
                Assert.That(residents.TryEnroll(id), Is.True, id);
                Assert.That(residents.TrySetWorkPriority(id, kinds[index % kinds.Length], 1), Is.True);
                Assert.That(residents.TrySetWorkPriority(id, kinds[(index + 2) % kinds.Length], index % 3 == 0 ? 0 : 4), Is.True);
                index++;
            }
            // The roster must exclude a worker who has not joined the resident routine.
            Assert.That(workers.TryAdd("대기자", new CellCoord(1, 0), 4), Is.True);
            var ids = workers.WorkerSnapshots.Select(worker => worker.Id).Where(id => residents.TryRead(id, out _))
                .OrderBy(id => id, StringComparer.Ordinal).ToArray();
            Assert.That(ids.Length, Is.EqualTo(100));
            var haulingBefore = ids.ToDictionary(id => id, id => residents.WorkPriority(id, ResidentWorkKinds.Hauling));
            string last = ids[ids.Length - 1];
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            Assert.That(root.Q("resident-work-priorities"), Is.Null);
            SelectTool("work-board-open", false);
            yield return null;

            var board = root.Q("work-board");
            var list = board.Q<ListView>("work-board-list");
            VisualElement Row(string id)
            {
                var row = list.Q("work-row-" + id);
                if (row == null)
                {
                    var scroll = list.Q<ScrollView>();
                    CaptureUi("work-board-missing-row.png", board);
                    Assert.Fail($"Missing row {id}. List={list.layout} viewport={scroll.contentViewport.layout} " +
                        $"content={scroll.contentContainer.layout} offset={scroll.scrollOffset} max={scroll.verticalScroller.highValue}. " +
                        $"Bound: {string.Join(", ", list.Query<Label>(className: "work-person").ToList().Select(label => label.text))}");
                }
                return row;
            }
            Assert.That(list.itemsSource.Cast<string>(), Is.EqualTo(ids));
            Assert.That(list.worldBound.height, Is.GreaterThanOrEqualTo(list.fixedItemHeight));
            Assert.That(board.worldBound.height, Is.LessThan(root.worldBound.height * .5f));
            Assert.That(board.worldBound.yMax, Is.EqualTo(root.Q("toolbar").worldBound.yMin).Within(2));
            Assert.That(residents.TrySetWorkPriority(diner, ResidentWorkKinds.Production, 1), Is.True);
            Assert.That(residents.WorkPriority(diner, ResidentWorkKinds.Production), Is.EqualTo(1));
            Assert.That(residents.TrySetWorkPriority(diner, ResidentWorkKinds.Construction, 4), Is.True);
            yield return null;

            var cell = Row(diner).Q<Button>("work-construction");
            Assert.That(Row(diner).Q<Button>("work-production").text, Is.EqualTo("1"));
            Assert.That(cell.text, Is.EqualTo("4"));
            using (var submit = NavigationSubmitEvent.GetPooled()) { submit.target = cell; cell.SendEvent(submit); }
            Assert.That(residents.WorkPriority(diner, ResidentWorkKinds.Construction), Is.Zero);
            yield return null;

            Assert.That(Row(diner).Q<Button>("work-construction").text, Is.EqualTo("—"));
            for (int i = 0; i < 3; i++)
                using (var submit = NavigationSubmitEvent.GetPooled()) { submit.target = cell; cell.SendEvent(submit); }
            Assert.That(residents.WorkPriority(diner, ResidentWorkKinds.Construction), Is.EqualTo(3));
            yield return null;
            Assert.That(Row(diner).Q<Button>("work-construction").text, Is.EqualTo("3"));
            Row(diner).Q<Toggle>("work-select").value = true;
            list.ScrollToItem(ids.Length - 1);
            yield return null;

            var lastSelection = Row(last).Q<Toggle>("work-select");
            Assert.That(lastSelection.value, Is.False, "Recycled rows must reflect their current resident's selection.");
            lastSelection.value = true;
            board.Q<DropdownField>("work-bulk-kind").value = ResidentWorkKinds.Hauling;
            board.Q<DropdownField>("work-bulk-priority").value = "1순위";
            SelectTool("work-apply", false);
            foreach (var id in ids)
            {
                int expected = id == diner || id == last ? 1 : haulingBefore[id];
                Assert.That(residents.WorkPriority(id, ResidentWorkKinds.Hauling), Is.EqualTo(expected), id);
            }
            list.ScrollToItem(0);
            yield return null;

            Assert.That(Row(diner).Q<Button>("work-construction").text, Is.EqualTo("3"));
            Assert.That(Row(diner).Q<Button>("work-hauling").text, Is.EqualTo("1"));
            CaptureUi("work-board.png", board);
            var search = board.Q<TextField>("work-search");
            search.value = "김";
            yield return null;

            var filtered = ids.Where(id => id.Contains("김")).ToArray();
            Assert.That(list.itemsSource.Count, Is.EqualTo(filtered.Length));
            Assert.That(filtered.Length, Is.GreaterThan(1));
            var checkoutBefore = ids.ToDictionary(id => id, id => residents.WorkPriority(id, ResidentWorkKinds.Checkout));
            SelectTool("work-select-all", false);
            board.Q<DropdownField>("work-bulk-kind").value = ResidentWorkKinds.Checkout;
            board.Q<DropdownField>("work-bulk-priority").value = "허용 안 함";
            SelectTool("work-apply", false);
            foreach (var id in ids)
                Assert.That(residents.WorkPriority(id, ResidentWorkKinds.Checkout),
                    Is.EqualTo(id.Contains("김") ? 0 : checkoutBefore[id]), id);

            search.value = "";
            SelectTool("work-board-open", false);
            yield return null;
            var layer = root.Q("work-board-layer");
            Assert.That(layer.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
            SelectTool("work-board-open", false);
            yield return null;
            Assert.That(layer.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(list.itemsSource.Count, Is.EqualTo(100));
            Assert.That(Row(diner).Q<Button>("work-hauling").text, Is.EqualTo("1"));

            host.ReplaceWorld(ResidentRestaurantTests.StockedBuffetScene(), host.Coordinates);
            host.SetSimulationSpeed(0);
            yield return null;
            int replacementCount = host.World.Construction.Workforce.WorkerSnapshots.Count(
                worker => host.World.Residents.TryRead(worker.Id, out _));
            Assert.That(replacementCount, Is.LessThan(100));
            Assert.That(list.itemsSource.Count, Is.EqualTo(replacementCount));
            SelectTool("work-board-open", false);
        }
    }
}
