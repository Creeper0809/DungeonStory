using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool StockProof => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_STOCK_HUD") is "1" or "install";

        private static IEnumerable CaptureStockHud(DemoScenarioSO scenario, VisualElement root)
        {
            using var log = new StreamWriter(EvidencePath("stock-hud.txt")) { AutoFlush = true };
            var tools = host.GetComponent<GridSandboxTools>();
            void Hit(string key) => DemoRunClick(root, key);
            Label Amount(string id) => root.Q("stock-row-" + id)?.Q<Label>(className: "stock-count");
            ListView Table() => root.Q<ListView>("stock-table");
            foreach (var f in DemoRunFrames(15)) yield return f;
            SaveDemoGame("01-start.png");
            var originals = CheckStockOutlines(root, log);
            // Resize the same paused world; keep the camera, stock and selection unchanged.
            foreach (int width in new[] { 1920, 2560, 1280 })
            {
                ReleaseDemoCapture();
                BindDemoCapture(host.GetComponent<UIDocument>(), width, width * 9 / 16);
                foreach (var f in DemoRunFrames(10)) yield return f;
                CheckCalendarHeader(root);
                CheckTimePanelLayout(root, log);
                if (width == 1280) continue;
                SaveDemoGame($"stock-{width}.png");
                CollectionAssert.AreEqual(originals, CheckStockOutlines(root, log));
                Assert.That(Amount("drinking-water").text, Is.EqualTo("36"));
            }
            log.WriteLine("PASS same 32px cells, no mipmaps and visible outlines at HD, FHD and QHD");
            Assert.That(Amount("ration-plate").text, Is.EqualTo("54"));
            Assert.That(Amount("drinking-water").text, Is.EqualTo("36"));
            Assert.That(Amount("field-rope"), Is.Null);
            var initial = tools.CaptureCheckpoint();
            Assert.That(initial.stockPins, Is.EquivalentTo(new[] { "ration-plate", "drinking-water" }));
            log.WriteLine("PASS new game pins and available quantities");
            Hit("stock-open");
            foreach (var f in DemoRunFrames(10)) yield return f;
            Assert.That(Table().itemsSource.Count, Is.EqualTo(4));
            var resultCount = root.Q<Label>(className: "stock-result-count");
            Assert.That(resultCount.text, Is.Empty);
            Hit("stock-show-empty");
            var expected = host.World.Facilities.ItemIds.Count;
            Assert.That(Table().itemsSource.Count, Is.EqualTo(expected));
            var search = root.Q<TextField>("stock-query");
            var labels = UnityEditor.AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            foreach (var id in host.World.Facilities.ItemIds)
                Assert.That(labels.ItemDisplayName(id), Does.Not.Contain("WorldItemSO"), id);
            Assert.That(labels.ItemDisplayName("wood"), Is.Not.EqualTo(labels.ItemDisplayName("material:lumber")));
            Assert.That(labels.ItemDisplayName("ingot"), Is.Not.EqualTo(labels.ItemDisplayName("material:iron-ingot")));
            search.value = labels.ItemDisplayName("wood");
            foreach (var f in DemoRunFrames(7)) yield return f;
            Hit("stock-mark-wood");
            Hit("stock-close");
            Assert.That(Amount("wood").text, Is.EqualTo("0"));
            Assert.That(Amount("wood").parent.ClassListContains("stock-empty"), Is.True);
            Hit("stock-group-gear");
            Assert.That(Amount("field-rope").text, Is.EqualTo("1"));
            var saved = DemoSaveFile.Thaw(DemoSaveFile.Freeze(tools.CaptureCheckpoint()));
            Hit("stock-pin-wood");
            Hit("stock-group-gear");
            Assert.That(Amount("wood"), Is.Null);
            Assert.That(Amount("field-rope"), Is.Null);
            tools.PrepareCheckpoint(saved, scenario, out _)();
            foreach (var f in DemoRunFrames(12)) yield return f;
            Assert.That(Amount("wood").text, Is.EqualTo("0"));
            Assert.That(Amount("field-rope").text, Is.EqualTo("1"));
            log.WriteLine("PASS empty pin, pin removal and JSON checkpoint restores both pins and expanded category");
            Hit("stock-group-gear");
            int added = SeedStockFixture();
            log.WriteLine($"Seeded {added} additional material and equipment types via stockpile and facility");
            double deadline = Time.realtimeSinceStartupAsDouble + 5;
            while (Amount("wood").text == "0" && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            Assert.That(Amount("wood").text, Is.Not.EqualTo("0"));
            foreach (var f in DemoRunFrames(12)) yield return f;
            SaveDemoGame("02-folded.png");
            Hit("stock-group-raw");
            foreach (var f in DemoRunFrames(8)) yield return f;
            Assert.That(Amount("ore"), Is.Not.Null);
            Hit("stock-pin-ore");
            foreach (var f in DemoRunFrames(10)) yield return f;
            var scroll = root.Q<ScrollView>("resource-list");
            var category = root.Q<Button>("stock-group-raw");
            var contents = category.parent[category.parent.IndexOf(category) + 1];
            Assert.That(contents.childCount, Is.Positive);
            Assert.That(contents[contents.childCount - 1].worldBound.yMax,
                Is.LessThanOrEqualTo(root.Q<Button>("stock-group-goods").worldBound.yMin + 0.5f), "No overlap after expansion");
            SaveDemoGame("03-expanded.png");
            Hit("stock-group-raw"); Hit("stock-group-gear");
            foreach (var f in DemoRunFrames(9)) yield return f;
            scroll.ScrollTo(root.Q("stock-group-other"));
            foreach (var f in DemoRunFrames(8)) yield return f;
            Assert.That(scroll.scrollOffset.y, Is.Positive);
            Assert.That(root.Q("stock-group-other").worldBound.yMax, Is.LessThanOrEqualTo(scroll.worldBound.yMax + 1));
            Assert.That(Amount("wood").worldBound.yMax, Is.LessThanOrEqualTo(scroll.worldBound.yMin + 1));
            Hit("stock-group-gear");
            foreach (var f in DemoRunFrames(8)) yield return f;
            log.WriteLine("PASS 80-item HUD scroll, fixed pins and expanded rows without overlap");
            Hit("stock-open");
            foreach (var f in DemoRunFrames(12)) yield return f;
            int actual = Table().itemsSource.Count;
            log.WriteLine($"Listed {actual} of {expected} catalog entries");
            Assert.That(actual, Is.EqualTo(expected));
            Hit("stock-sort-free");
            foreach (var f in DemoRunFrames(9)) yield return f;
            SaveDemoGame("04-stock.png");
            int[] VisibleCounts() => Table().Query<Label>(className: "stock-free").ToList()
                .Where(label => label.worldBound.Overlaps(Table().worldBound)).OrderBy(label => label.worldBound.y)
                .Select(label => int.Parse(label.text, System.Globalization.NumberStyles.Number)).ToArray();
            var descending = VisibleCounts();
            Assert.That(descending.Length, Is.GreaterThan(5));
            CollectionAssert.AreEqual(descending.OrderByDescending(n => n).ToArray(), descending);
            Hit("stock-sort-free");
            foreach (var f in DemoRunFrames(6)) yield return f;
            var ascending = VisibleCounts();
            CollectionAssert.AreEqual(ascending.OrderBy(n => n).ToArray(), ascending);
            Assert.That(ascending.First(), Is.LessThan(descending.First()));
            Hit("stock-filter-gear");
            foreach (var f in DemoRunFrames(8)) yield return f;
            int gear = Table().itemsSource.Count;
            Assert.That(gear, Is.GreaterThan(20).And.LessThan(expected));
            Table().ScrollToItem(gear - 1);
            foreach (var f in DemoRunFrames(8)) yield return f;
            Assert.That(Table().Q<ScrollView>().scrollOffset.y, Is.Positive);
            Assert.That(resultCount.text, Is.Empty);
            SaveDemoGame("05-equipment.png");
            Hit("stock-filter-all");
            search.value = "철";
            foreach (var f in DemoRunFrames(8)) yield return f;
            Assert.That(resultCount.text, Is.EqualTo(Table().itemsSource.Count + "건"));
            SaveDemoGame("06-search.png");
            Assert.That(Table().itemsSource.Count, Is.GreaterThan(1).And.LessThan(expected));
            log.WriteLine($"PASS counts, equipment ({gear}), ascending/descending sort, virtual scroll and search ({Table().itemsSource.Count})");
            search.value = "해당없음_0";
            Assert.That(Table().itemsSource.Count, Is.Zero);
            Assert.That(resultCount.text, Is.EqualTo("0건"));
            Hit("stock-clear");
            Assert.That(resultCount.text, Is.Empty);
            Hit("stock-filter-pin");
            Assert.That(Table().itemsSource.Count, Is.EqualTo(4));
            Hit("stock-close");
            foreach (var f in DemoRunFrames(6)) yield return f;
            var current = tools.CaptureCheckpoint();
            CollectionAssert.AreEquivalent(new[] { "ration-plate", "drinking-water", "wood", "ore" }, current.stockPins);
            Assert.That(current.expandedStockGroups, Is.Empty);
            initial.hasStockDisplay = false;
            initial.stockPins = initial.expandedStockGroups = null;
            tools.PrepareCheckpoint(initial, scenario, out _)();
            foreach (var f in DemoRunFrames(8)) yield return f;
            Assert.That(Amount("wood"), Is.Null);
            Assert.That(Amount("ration-plate").text, Is.EqualTo("54"));
            log.WriteLine("PASS clearing filters and previous checkpoint without stock preferences");
            Hit("stock-pin-ration-plate"); Hit("stock-pin-drinking-water");
            var cleared = DemoSaveFile.Thaw(DemoSaveFile.Freeze(tools.CaptureCheckpoint()));
            Assert.That(cleared.stockPins, Is.Empty);
            tools.PrepareCheckpoint(cleared, scenario, out _)();
            foreach (var f in DemoRunFrames(8)) yield return f;
            Assert.That(Amount("ration-plate"), Is.Null);
            Assert.That(root.Q("stock-favorites").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
            log.WriteLine("PASS explicitly empty favorites remain empty");
        }

        private static (string, Texture, Rect)[] CheckStockOutlines(VisualElement root, TextWriter log)
        {
            var icons = root.Q("stock-favorites").Query<Image>(className: "hud-symbol").ToList();
            Assert.That(icons.Count, Is.EqualTo(4));
            icons.Add(root.Q("core-level-row").Q<Image>(className: "hud-symbol"));
            icons.Add(root.Q("core-health-row").Q<Image>(className: "hud-symbol"));
            icons.Add(root.Q("stock-open").Q<Image>(className: "hud-symbol"));
            Assert.That(icons[4].userData, Is.EqualTo("core"));
            Assert.That(icons[5].userData, Is.EqualTo("heart"));
            var pixels = frameScene.GetPixelData<Color32>(0);
            float scale = frameScene.width / root.worldBound.width;
            foreach (var icon in icons)
            {
                var sheet = (Texture2D)icon.image;
                Assert.That(sheet.filterMode, Is.EqualTo(FilterMode.Point), sheet.name);
                Assert.That(sheet.mipmapCount, Is.EqualTo(1), sheet.name);
                Assert.That(icon.uv.width * sheet.width, Is.EqualTo(32).Within(.001f));
                Assert.That(icon.uv.height * sheet.height, Is.EqualTo(32).Within(.001f));
                int left = Mathf.RoundToInt((icon.worldBound.xMin - root.worldBound.xMin) * scale);
                int bottom = Mathf.RoundToInt((root.worldBound.yMax - icon.worldBound.yMax) * scale);
                int size = Mathf.RoundToInt(icon.worldBound.width * scale);
                int ink = 0;
                for (int y = 0; y < size; ++y)
                for (int x = 0; x < size; ++x)
                {
                    var c = pixels[(bottom + y) * frameScene.width + left + x];
                    if (Mathf.Abs(c.r - 8) <= 2 && Mathf.Abs(c.g - 6) <= 2 && Mathf.Abs(c.b - 9) <= 2) ++ink;
                }
                log.WriteLine($"icon {frameScene.width} {icon.userData} {left} {frameScene.height - bottom - size} {size} {ink}");
                Assert.That(ink, Is.GreaterThanOrEqualTo(2 * size), $"{icon.userData} outline at {frameScene.width}px");
            }
            return icons.Select(i => ((string)i.userData, i.image, i.uv)).ToArray();
        }
    }
}
