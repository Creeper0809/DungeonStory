using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // Read-only aggregation of the home settlement. Only the player's display choices are persisted.
    internal sealed class ColonyStockPanel : IDisposable
    {
        internal sealed class Entry
        {
            internal readonly string Id, Name, Icon;
            internal readonly Group Category;
            internal int Free, Reserved, Spoiled, Total;
            internal bool Pinned;
            internal Entry(string id, string name, Group group)
            {
                Id = id; Name = name; Category = group;
                Icon = HudIcons.Item(id, group.Icon);
            }

            internal string Detail => $"{Name}   사용 가능 {Free:N0}개\n보관 {Total:N0}개  ·  예약 {Reserved:N0}개  ·  부패 {Spoiled:N0}개";
        }

        internal sealed class Group
        {
            internal readonly string Key, Name, Icon;
            internal readonly List<Entry> Entries = new();
            internal readonly VisualElement Rows = new();
            internal readonly Image Arrow;
            internal readonly Button Fold;
            internal bool Expanded;

            internal Group(string key, string title)
            {
                Key = key; Name = title; Icon = "stock-" + key;
                Rows.AddToClassList("stock-contents");
                Fold = new Button { name = "stock-group-" + key };
                Fold.AddToClassList("stock-group");
                Arrow = HudIcons.Image("stock-fold", 12);
                Fold.Add(Arrow);
                Fold.Add(HudIcons.Image(Icon, 18));
                Fold.Add(Text(title, "stock-name"));
            }
        }

        private readonly GridWorldBehaviour host;
        private readonly Group[] groups =
        {
            new("food", "식량"), new("raw", "원자재"), new("goods", "가공품"),
            new("gear", "장비"), new("med", "의약품"), new("other", "기타")
        };
        private readonly Dictionary<string, Group> assignments = new(StringComparer.Ordinal);
        private readonly List<string> defaults = new();
        private readonly Dictionary<string, Entry> catalog = new(StringComparer.Ordinal);
        private readonly List<Entry> entries = new(), pins = new();
        private readonly Dictionary<string, (int total, int free, int spoiled)> amounts = new(StringComparer.Ordinal);
        private readonly List<ItemInstanceView> individuals = new();
        private readonly HashSet<string> stores = new(StringComparer.Ordinal);
        private readonly ScrollView favorites = new(ScrollViewMode.Vertical) { name = "stock-favorites",
            horizontalScrollerVisibility = ScrollerVisibility.Hidden };
        private readonly VisualElement rows;
        private readonly Button open;
        private readonly ColonyStockWindow window;
        private GridWorld bound;
        private long layoutRevision = -1;
        private bool rebuild;
        internal bool IsOpen => window.IsOpen;

        internal ColonyStockPanel(GridWorldBehaviour host, VisualElement document, Func<bool> canOpen)
        {
            this.host = host;
            ReadCategories();
            rows = document.Q("resource-rows");
            var list = document.Q<ScrollView>("resource-list");
            var overview = document.Q("colony-overview");
            window = new ColonyStockWindow(document, groups, entries, TogglePin);
            open = new Button(() =>
            {
                if (bound == host.World && bound != null && canOpen()) window.Open();
            }) { name = "stock-open", tooltip = "전체 재고  ·  검색 및 정렬" };
            open.AddToClassList("hud-hint");
            open.Add(HudIcons.Image("stock-all", 20));
            open.Add(Text("전체 재고", "stock-name"));
            overview.Insert(overview.IndexOf(list), open);
            overview.Insert(overview.IndexOf(list), favorites);
            foreach (var group in groups)
            {
                rows.Add(group.Fold); rows.Add(group.Rows);
                group.Fold.clicked += () =>
                {
                    group.Expanded = !group.Expanded;
                    ShowGroup(group);
                    if (group.Expanded) list.schedule.Execute(() =>
                    {
                        if (group.Rows.childCount > 0)
                            list.ScrollTo(group.Rows[Math.Min(3, group.Rows.childCount - 1)]);
                    });
                };
            }
        }

        internal static Label Text(string caption, string style)
        {
            var label = new Label(caption) { pickingMode = PickingMode.Ignore, enableRichText = false };
            label.AddToClassList(style);
            return label;
        }

        private void ReadCategories()
        {
            var table = Resources.Load<TextAsset>("StockCategories");
            if (!table) throw new InvalidDataException("Missing StockCategories.");
            foreach (string line in table.text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var group = fields.Length > 0 ? Array.Find(groups, value => value.Key == fields[0]) : null;
                if (group == null || fields.Length < 2 || fields.Length > 3 || fields.Length == 3 && fields[2] != "pin" ||
                    !assignments.TryAdd(fields[1], group))
                    throw new InvalidDataException("Invalid or duplicate StockCategories row: " + line);
                if (fields.Length == 3) defaults.Add(fields[1]);
            }
        }

        internal void Capture(GridSandboxSaveData data)
        {
            if (bound != host.World || bound == null) return;
            data.hasStockDisplay = true;
            data.stockPins = pins.ConvertAll(item => item.Id).ToArray();
            var expanded = new List<string>();
            foreach (var group in groups) if (group.Expanded) expanded.Add(group.Key);
            data.expandedStockGroups = expanded.ToArray();
        }

        internal void Validate(GridSandboxSaveData data, GridWorld world)
        {
            if (!data.hasStockDisplay) return;
            if (data.stockPins == null || data.expandedStockGroups == null)
                throw new InvalidDataException("저장한 재고 표시 정보가 누락되었습니다.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var registered = new HashSet<string>(world.Facilities.ItemIds, StringComparer.Ordinal);
            foreach (var item in data.stockPins)
                if (!registered.Contains(item) || !seen.Add(item))
                    throw new InvalidDataException("저장한 재고 즐겨찾기가 잘못되었습니다. " + item);
            seen.Clear();
            foreach (var key in data.expandedStockGroups)
                if (!Array.Exists(groups, group => group.Key == key) || !seen.Add(key))
                    throw new InvalidDataException("저장한 재고 분류가 잘못되었습니다. " + key);
        }

        internal void Bind(GridWorld world, GridSandboxSaveData saved = null)
        {
            window.Close();
            bound = world;
            layoutRevision = -1;
            entries.Clear(); pins.Clear(); catalog.Clear();
            bool restored = saved?.hasStockDisplay == true;
            foreach (var group in groups)
            {
                group.Entries.Clear();
                group.Expanded = restored && Array.IndexOf(saved.expandedStockGroups, group.Key) >= 0;
            }
            foreach (string id in world.Facilities.ItemIds)
            {
                if (!assignments.TryGetValue(id, out var group)) group = groups[groups.Length - 1];
                var item = new Entry(id, host.Definition.ItemDisplayName(id), group);
                entries.Add(item); catalog.Add(id, item); group.Entries.Add(item);
            }
            foreach (var group in groups) group.Entries.Sort((a,b) => string.CompareOrdinal(a.Name, b.Name));
            IEnumerable<string> selected = restored ? saved.stockPins : defaults;
            foreach (string id in selected)
                if (catalog.TryGetValue(id, out var item)) { item.Pinned = true; pins.Add(item); }
            favorites.scrollOffset = Vector2.zero;
            rows.GetFirstAncestorOfType<ScrollView>().scrollOffset = Vector2.zero;
            rebuild = true;
        }

        internal void Refresh(GridWorld world)
        {
            if (bound != world) Bind(world);
            amounts.Clear();
            bool updateStores = layoutRevision != world.Facilities.LayoutRevision;
            if (updateStores) stores.Clear();
            foreach (var facility in world.Facilities.Snapshots)
            {
                if (updateStores) stores.Add(IndividualContainerKey.Facility(facility.Id));
                Include(facility.Inventory);
            }
            layoutRevision = world.Facilities.LayoutRevision;
            // Construction also exposes facility warehouses. Only independent stockpiles are additional.
            foreach (var source in world.Construction.SupplySnapshots) if (source.IsStockpile) Include(source.Inventory);
            world.IndividualItems.Collect(null, individuals);
            foreach (var item in individuals)
                if (stores.Contains(item.Container))
                    Add(item.Item, 1, item.Reserved || item.Spoiled ? 0 : 1, item.Spoiled ? 1 : 0);
            individuals.Clear();

            bool changed = rebuild;
            foreach (var item in entries)
            {
                amounts.TryGetValue(item.Id, out var amount);
                if (amount.total == item.Total && amount.free == item.Free && amount.spoiled == item.Spoiled) continue;
                changed = true;
                if ((item.Total > 0) != (amount.total > 0)) rebuild = true;
                item.Free = amount.free; item.Spoiled = amount.spoiled; item.Total = amount.total;
                item.Reserved = item.Total - item.Free - item.Spoiled;
                if (!rebuild && compact.TryGetValue(item, out var count)) UpdateCount(item, count);
            }
            if (!changed) return;
            if (rebuild) ShowRows();
            if (window.IsOpen) window.Refresh(false);
        }

        private void Include(InventorySnapshot stock)
        {
            for (int i = 0; i < stock.StackCount; i++)
            {
                var stack = stock.GetStack(i);
                if (stack.Count > 0) Add(stack.Item, stack.Count, stack.Available, stack.Count - stack.Usable);
            }
        }

        private void Add(string id, int total, int free, int spoiled)
        {
            amounts.TryGetValue(id, out var prior);
            amounts[id] = (prior.total + total, prior.free + free, prior.spoiled + spoiled);
        }

        private void TogglePin(Entry item)
        {
            item.Pinned = !item.Pinned;
            if (item.Pinned) pins.Add(item); else pins.Remove(item);
            ShowRows();
            if (window.IsOpen) window.Refresh(false);
        }

        private readonly Dictionary<Entry, Label> compact = new();
        private void ShowRows()
        {
            rebuild = false;
            compact.Clear(); favorites.Clear();
            foreach (var item in pins) AddRow(favorites, item);
            favorites.style.display = pins.Count == 0 ? DisplayStyle.None : DisplayStyle.Flex;
            foreach (var group in groups) ShowGroup(group);
        }

        private void ShowGroup(Group group)
        {
            group.Rows.Clear();
            bool hasItems = false;
            foreach (var item in group.Entries)
            {
                if (item.Pinned) continue;
                compact.Remove(item);
                if (item.Total == 0) continue;
                hasItems = true;
                if (group.Expanded) AddRow(group.Rows, item);
            }
            group.Fold.style.display = hasItems ? DisplayStyle.Flex : DisplayStyle.None;
            HudIcons.SetImage(group.Arrow, group.Expanded ? "stock-open" : "stock-fold");
        }

        private void AddRow(VisualElement parent, Entry item)
        {
            var row = new VisualElement { name = "stock-row-" + item.Id };
            row.AddToClassList("stock-row"); row.AddToClassList("hud-hint");
            var pin = new Button(() => TogglePin(item)) { name = "stock-pin-" + item.Id };
            SetPin(pin, item);
            row.Add(pin);
            row.Add(HudIcons.Image(item.Icon, 16));
            row.Add(Text(item.Name, "stock-name"));
            var count = Text("", "stock-count");
            row.Add(count); parent.Add(row); compact[item] = count;
            UpdateCount(item, count);
        }

        internal static void SetPin(Button button, Entry item)
        {
            button.AddToClassList("stock-pin");
            button.AddToClassList("hud-hint");
            button.tooltip = item.Pinned ? "즐겨찾기 해제" : "즐겨찾기에 추가";
            string key = item.Pinned ? "stock-pin" : "stock-unpin";
            if (button.childCount == 0) button.Add(HudIcons.Image(key, 16));
            else HudIcons.SetImage(button[0], key);
        }

        private static void UpdateCount(Entry item, Label count)
        {
            count.text = item.Free.ToString("N0");
            var row = count.parent;
            row.EnableInClassList("stock-empty", item.Free == 0);
            row.EnableInClassList("stock-reserved", item.Free > 0 && item.Reserved > 0);
            row.tooltip = item.Detail;
        }

        internal void Close() => window.Close();
        public void Dispose()
        {
            window.Dispose();
            open.RemoveFromHierarchy(); favorites.RemoveFromHierarchy(); rows.Clear();
        }
    }
}
