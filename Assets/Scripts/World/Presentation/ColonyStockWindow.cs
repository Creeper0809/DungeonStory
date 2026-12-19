using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static DungeonStory.World.Presentation.ColonyStockPanel;

namespace DungeonStory.World.Presentation
{
    internal sealed class ColonyStockWindow : IDisposable
    {
        private enum Column { Name, Free, Reserved, Spoiled, Total }
        private readonly VisualElement layer = new() { name = "stock-layer" };
        private readonly TextField search = new() { name = "stock-query", maxLength = 60 };
        private readonly Label count = Text("", "stock-result-count");
        private readonly Label empty = Text("해당 물품이 없습니다", "stock-empty-list");
        private readonly List<Entry> entries, filtered = new();
        private readonly ListView table;
        private readonly List<(Button button, Group group)> filters = new();
        private readonly List<Image> arrows = new();
        private readonly Button includeEmpty;
        private readonly Action<Entry> toggle;
        private readonly Comparison<Entry> compare;
        private Column order;
        private bool descending, showEmpty;
        private int selected;
        internal bool IsOpen { get; private set; }

        internal ColonyStockWindow(VisualElement document, Group[] groups, List<Entry> entries, Action<Entry> toggle)
        {
            this.entries = entries;
            this.toggle = toggle;
            compare = Compare;
            layer.style.display = DisplayStyle.None;
            var panel = new VisualElement { name = "stock-window" };
            // Fit complete table rows between the header, column titles and bottom margin.
            layer.RegisterCallback<GeometryChangedEvent>(evt =>
            {
                if (evt.newRect.height < 350) return;
                int rows = Mathf.Clamp(Mathf.FloorToInt((evt.newRect.height * .8f - 114) / 34), 7, 15);
                panel.style.height = 114 + rows * 34;
            });
            layer.Add(panel);
            var top = new VisualElement { name = "stock-heading" };
            top.Add(HudIcons.Image("stock-all", 28));
            top.Add(Text("전체 재고", "stock-title"));
            top.Add(count);
            var box = new VisualElement { name = "stock-search-box" };
            box.Add(HudIcons.Image("stock-search", 18));
            search.textEdition.placeholder = "물품 검색";
            box.Add(search);
            var clear = new Button(() => search.value = "") { name = "stock-clear", tooltip = "검색어 지우기" };
            clear.AddToClassList("hud-hint"); clear.Add(HudIcons.Image("close", 14));
            clear.style.display = DisplayStyle.None;
            box.Add(clear); top.Add(box);
            includeEmpty = new Button(() => { showEmpty = !showEmpty; Refresh(true); })
                { name = "stock-show-empty", tooltip = "보관 수량이 0인 품목도 표시" };
            includeEmpty.AddToClassList("hud-hint");
            includeEmpty.Add(HudIcons.Image("check", 16)); includeEmpty.Add(Text("미보유 포함", "stock-caption"));
            top.Add(includeEmpty);
            var close = new Button(Close) { name = "stock-close", tooltip = "닫기  Esc" };
            close.AddToClassList("hud-hint"); close.Add(HudIcons.Image("close", 18));
            top.Add(close); panel.Add(top);
            var body = new VisualElement { name = "stock-body" };
            var rail = new VisualElement { name = "stock-filters" };
            AddFilter(rail, "all", "전체", null);
            AddFilter(rail, "pin", "즐겨찾기", null);
            foreach (var group in groups) AddFilter(rail, group.Key, group.Name, group);
            body.Add(rail);
            var main = new VisualElement { name = "stock-main" };
            var head = new VisualElement { name = "stock-columns" };
            AddColumn(head, Column.Name, "name", "물품");
            AddColumn(head, Column.Free, "free", "사용 가능");
            AddColumn(head, Column.Reserved, "reserved", "예약");
            AddColumn(head, Column.Spoiled, "spoiled", "부패");
            AddColumn(head, Column.Total, "total", "보관");
            main.Add(head);
            table = new ListView
            {
                name = "stock-table", selectionType = SelectionType.None,
                virtualizationMethod = CollectionVirtualizationMethod.FixedHeight, fixedItemHeight = 34,
                makeItem = () => new StockLine(this.toggle),
                bindItem = (row, i) => ((StockLine)row).Bind(filtered[i], i),
                itemsSource = filtered
            };
            main.Add(table); main.Add(empty);
            body.Add(main); panel.Add(body);
            document.Add(layer);
            search.RegisterValueChangedCallback(evt =>
            {
                clear.style.display = string.IsNullOrEmpty(evt.newValue) ? DisplayStyle.None : DisplayStyle.Flex;
                Refresh(true);
            });
        }

        private void AddFilter(VisualElement rail, string key, string label, Group group)
        {
            int index = filters.Count;
            var button = new Button(() => { selected = index; Refresh(true); }) { name = "stock-filter-" + key };
            button.Add(HudIcons.Image("stock-" + key, 22));
            button.Add(Text(label, "stock-name"));
            filters.Add((button, group));
            rail.Add(button);
        }

        private void AddColumn(VisualElement head, Column column, string key, string label)
        {
            var button = new Button(() =>
            {
                descending = order == column ? !descending : column != Column.Name;
                order = column;
                Refresh(true);
            }) { name = "stock-sort-" + key };
            button.AddToClassList(column == Column.Name ? "stock-item" : "stock-value");
            button.Add(Text(label, "stock-caption"));
            var arrow = HudIcons.Image("stock-up", 12);
            if (column == Column.Name) button.Add(arrow); else button.Insert(0, arrow);
            arrows.Add(arrow); head.Add(button);
        }

        internal void Open()
        {
            if (IsOpen) return;
            IsOpen = true;
            selected = 0; showEmpty = false;
            search.SetValueWithoutNotify("");
            layer.Q("stock-clear").style.display = DisplayStyle.None;
            layer.style.display = DisplayStyle.Flex;
            layer.BringToFront();
            layer.parent.Q("hud-icon-tip")?.BringToFront();
            Refresh(true);
        }

        internal void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            search.Blur();
            layer.style.display = DisplayStyle.None;
            filtered.Clear();
            table.RefreshItems();
        }

        internal void Refresh(bool resetScroll)
        {
            string term = search.value?.Trim() ?? "";
            var chosen = filters[selected].group;
            filtered.Clear();
            foreach (var item in entries)
            {
                if (item.Total == 0 && !showEmpty && !item.Pinned) continue;
                if (term.Length != 0 && item.Name.IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (selected == 0 || (selected == 1 && item.Pinned) || chosen == item.Category) filtered.Add(item);
            }
            for (int i = 0; i < filters.Count; ++i)
                filters[i].button.EnableInClassList("stock-active", selected == i);
            filtered.Sort(compare);
            count.text = term.Length == 0 ? string.Empty : filtered.Count + "건";
            includeEmpty.EnableInClassList("stock-active", showEmpty);
            for (int i = 0; i < arrows.Count; i++)
            {
                var arrow = arrows[i];
                bool active = i == (int)order;
                arrow.parent.EnableInClassList("stock-active", active);
                arrow.style.visibility = active ? Visibility.Visible : Visibility.Hidden;
                if (active) HudIcons.SetImage(arrow, descending ? "stock-down" : "stock-up");
            }
            empty.style.display = filtered.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            table.RefreshItems();
            if (resetScroll) table.Q<ScrollView>().scrollOffset = Vector2.zero;
        }

        private int Compare(Entry left, Entry right)
        {
            int result = order switch
            {
                Column.Free => left.Free.CompareTo(right.Free),
                Column.Reserved => left.Reserved.CompareTo(right.Reserved),
                Column.Spoiled => left.Spoiled.CompareTo(right.Spoiled),
                Column.Total => left.Total.CompareTo(right.Total),
                _ => string.CompareOrdinal(left.Name, right.Name)
            };
            if (result != 0) return descending ? -result : result;
            int byName = string.CompareOrdinal(left.Name, right.Name);
            return byName != 0 ? byName : string.CompareOrdinal(left.Id, right.Id);
        }

        private sealed class StockLine : VisualElement
        {
            private readonly Button pin;
            private readonly Image icon = HudIcons.Image("crate", 22);
            private readonly Label title = Text("", "stock-item"), free = Text("", "stock-value"),
                reserved = Text("", "stock-value"), spoiled = Text("", "stock-value"), total = Text("", "stock-value");
            private Entry entry;

            internal StockLine(Action<Entry> toggle)
            {
                AddToClassList("stock-line");
                pin = new Button(() => toggle(entry));
                Add(pin); Add(icon); Add(title); Add(free); Add(reserved); Add(spoiled); Add(total);
                free.AddToClassList("stock-free");
            }

            internal void Bind(Entry item, int index)
            {
                entry = item;
                name = "stock-line-" + item.Id;
                pin.name = "stock-mark-" + item.Id;
                SetPin(pin, item);
                HudIcons.SetImage(icon, item.Icon);
                title.text = item.Name;
                free.text = item.Free.ToString("N0");
                reserved.text = item.Reserved == 0 ? "–" : item.Reserved.ToString("N0");
                spoiled.text = item.Spoiled == 0 ? "–" : item.Spoiled.ToString("N0");
                total.text = item.Total.ToString("N0");
                reserved.EnableInClassList("stock-held", item.Reserved > 0);
                spoiled.EnableInClassList("stock-bad", item.Spoiled > 0);
                free.EnableInClassList("stock-bad", item.Free == 0);
                EnableInClassList("stock-alt", (index & 1) != 0);
            }
        }

        public void Dispose() => layer.RemoveFromHierarchy();
    }
}
