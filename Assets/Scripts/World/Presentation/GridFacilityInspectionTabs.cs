using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // A facility changes the available pages, never the inspector frame or the command bar.
    internal sealed class GridFacilityInspectionTabs : IDisposable
    {
        private enum Tab { Stock, Production, Sales }
        private readonly GridWorldBehaviour host;
        private readonly GridInspectorExpansion layout;
        private readonly VisualElement strip = new() { name = "facility-tabs" };
        private readonly Dictionary<Tab, (Button Button, VisualElement Body)> pages = new();
        private readonly List<(VisualElement Control, VisualElement Parent, int Index)> moved = new();
        private readonly Foldout operations;
        private readonly Label capacity;
        private readonly VisualElement stockRows;
        private readonly List<ItemInstanceView> instances = new();
        private readonly Dictionary<string, (int Total, int Reserved, int Spoiled)> amounts = new();
        private readonly List<(Image Icon, Label Name, Label State, Label Count)> rows = new();
        private (long Stock, long Items)? shownStock;
        private GridWorld world;
        private string selected;
        private long placement;
        private FacilityDefinition definition;
        private Tab? current;

        internal GridFacilityInspectionTabs(GridWorldBehaviour host, VisualElement toolbar)
        {
            this.host = host;
            layout = new GridInspectorExpansion(toolbar, strip, "facility-expansion");
            var scroll = toolbar.Q<ScrollView>("facility-controls");
            var stock = Add(Tab.Stock, "stock", "재고");
            capacity = Text(stock, "facility-stock-capacity");
            stockRows = new VisualElement { name = "facility-stock-rows" };
            stock.Add(stockRows);
            var production = Add(Tab.Production, "production", "생산");
            var sales = Add(Tab.Sales, "sales", "판매");

            // Keep the original controls and their command bindings intact.
            Move(scroll.Q("production-settings"), production);
            Move(scroll.Q("shelf-settings"), sales);
            Move(scroll.Q("dining-settings"), sales);
            Move(scroll.Q("facility-staff-settings"), sales);
            operations = scroll.Q<Foldout>("shop-operations");
        }

        private void Move(VisualElement control, VisualElement page)
        {
            moved.Add((control, control.parent, control.parent.IndexOf(control)));
            page.Add(control);
        }

        private void RestoreLast()
        {
            var (control, parent, index) = moved[moved.Count - 1];
            parent.Insert(index, control);
            moved.RemoveAt(moved.Count - 1);
        }

        private static Label Text(VisualElement body, string name)
        {
            var label = new Label { name = name, enableRichText = false };
            label.AddToClassList("facility-readout");
            body.Add(label);
            return label;
        }

        private VisualElement Add(Tab tab, string key, string caption)
        {
            var button = new Button(() => Select(tab)) { text = caption, name = "facility-tab-" + key };
            button.AddToClassList("hud-owned");
            button.AddToClassList("inspect-tab");
            strip.Add(button);
            var body = new VisualElement { name = "facility-page-" + key };
            body.style.display = DisplayStyle.None;
            layout.Panel.Add(body);
            pages.Add(tab, (button, body));
            return body;
        }

        internal static bool HasStock(in FacilitySnapshot n) =>
            n.Definition.IsDispatchStorage && n.Inventory.Capacity > 0;

        private static bool Supports(Tab tab, in FacilitySnapshot n)
        {
            var d = n.Definition;
            return tab switch
            {
                Tab.Stock => HasStock(n),
                Tab.Production => d.ProductionOptions.Count > 0,
                Tab.Sales => d.IsRestaurantKitchen || d.FindInteraction(FacilityInteractionKind.Shelf) != null ||
                    d.FindInteraction(FacilityInteractionKind.Checkout) != null,
                _ => false
            };
        }

        internal void Refresh(in FacilitySnapshot n)
        {
            if (world != host.World || selected != n.Id || placement != n.PlacementRevision || definition != n.Definition)
            {
                Hide();
                world = host.World;
                selected = n.Id;
                placement = n.PlacementRevision;
                definition = n.Definition;
                int visible = 0;
                foreach (var pair in pages)
                {
                    bool available = Supports(pair.Key, n);
                    if (available) visible++;
                    pair.Value.Button.style.display = available ? DisplayStyle.Flex : DisplayStyle.None;
                }
                if (Supports(Tab.Sales, n)) Move(operations, pages[Tab.Sales].Body);
                layout.SetVisible(visible > 0);
            }
            operations.style.display = Supports(Tab.Sales, n) ? DisplayStyle.Flex : DisplayStyle.None;
            if (current == Tab.Stock) RefreshStock(n.Inventory);
        }

        private void Select(Tab tab)
        {
            if (world == null || world != host.World || !world.Facilities.TryGetSnapshot(selected, out var n) ||
                n.PlacementRevision != placement || definition != n.Definition || !Supports(tab, n)) return;
            if (current == tab) { Collapse(); return; }
            Show(tab);
            if (tab == Tab.Stock) RefreshStock(n.Inventory);
        }

        internal bool Collapse()
        {
            if (!current.HasValue) return false;
            Show(null);
            return true;
        }

        private void Show(Tab? tab)
        {
            current = tab;
            layout.ShowPage(tab.HasValue);
            foreach (var pair in pages)
            {
                bool active = pair.Key == tab;
                pair.Value.Button.EnableInClassList("tab-selected", active);
                pair.Value.Body.style.display = active ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        internal void Hide()
        {
            if (world == null) return;
            if (operations.parent == pages[Tab.Sales].Body) RestoreLast();
            Collapse();
            layout.SetVisible(false);
            shownStock = null;
            selected = null;
            world = null;
            definition = null;
        }

        private void RefreshStock(in InventorySnapshot stock)
        {
            var revision = (stock.Revision, stock.IndividualCount > 0 ? world.IndividualItems.Revision : 0L);
            if (shownStock == revision) return;
            shownStock = revision;
            capacity.text = $"보관량   {stock.Total} / {stock.Capacity}";
            amounts.Clear();
            for (int i = 0; i < stock.StackCount; i++)
            {
                var stack = stock.GetStack(i);
                amounts[stack.Item] = (stack.Count, stack.Usable - stack.Available, stack.Count - stack.Usable);
            }
            if (stock.IndividualCount > 0)
            {
                world.IndividualItems.Collect(IndividualContainerKey.Facility(selected), instances);
                foreach (var item in instances)
                {
                    amounts.TryGetValue(item.Item, out var value);
                    value.Total++;
                    if (item.Spoiled) value.Spoiled++;
                    else if (item.Reserved) value.Reserved++;
                    amounts[item.Item] = value;
                }
                instances.Clear();
            }
            int index = 0;
            foreach (var pair in amounts)
            {
                if (index == rows.Count)
                {
                    var row = new VisualElement();
                    row.AddToClassList("facility-stock-row");
                    var icon = HudIcons.Image(HudIcons.Item(pair.Key), 18);
                    row.Add(icon);
                    rows.Add((icon, Text(row, "stock-item-name"), Text(row, "stock-item-state"), Text(row, "stock-item-count")));
                    stockRows.Add(row);
                }
                var entry = rows[index++];
                entry.Name.parent.style.display = DisplayStyle.Flex;
                HudIcons.SetImage(entry.Icon, HudIcons.Item(pair.Key));
                entry.Name.text = host.Definition.ItemDisplayName(pair.Key);
                entry.Count.text = pair.Value.Total.ToString();
                entry.State.text = (pair.Value.Reserved > 0 ? $"예약 {pair.Value.Reserved}  " : "") +
                    (pair.Value.Spoiled > 0 ? $"부패 {pair.Value.Spoiled}" : "");
            }
            for (; index < rows.Count; index++) rows[index].Name.parent.style.display = DisplayStyle.None;
        }

        public void Dispose()
        {
            Hide();
            while (moved.Count > 0) RestoreLast();
            layout.Dispose();
        }
    }
}
