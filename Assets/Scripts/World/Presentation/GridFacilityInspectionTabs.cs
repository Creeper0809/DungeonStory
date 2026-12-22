using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // A facility changes the available pages, never the inspector frame or the command bar.
    internal sealed class GridFacilityInspectionTabs : IDisposable
    {
        private enum Tab { Stock, Bed, Production, Sales, Cultivation, Temperature, Drainage, Furnishing, Trap, Logistics, Access, Repair, Dyeing }
        private readonly GridWorldBehaviour host;
        private readonly GridInspectorExpansion layout;
        private readonly VisualElement strip = new() { name = "facility-tabs" };
        private readonly Dictionary<Tab, (Button Button, VisualElement Body)> pages = new();
        private readonly List<(VisualElement Control, VisualElement Slot)> moved = new();
        private readonly Dictionary<Tab, VisualElement> settings = new();
        private readonly VisualElement operations, repairOptions, doorAutomatic, doorMode;
        private readonly VisualElement item, fluid, filter, target, rate, fixedOutput, demand;
        private BoundaryCoord? door;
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
        private readonly DropdownField dyeResident = new() { name = "facility-dye-resident", label = "주민" };
        private readonly GridCharacterDyePanel dyes;
        private readonly List<string> dyeResidents = new();

        internal GridFacilityInspectionTabs(GridWorldBehaviour host, VisualElement toolbar, VisualElement repairOptions)
        {
            this.host = host;
            layout = new GridInspectorExpansion(toolbar, strip, "facility-expansion");
            var scroll = toolbar.Q<ScrollView>("facility-controls");
            var dyePage = Add(Tab.Dyeing, "dyeing", "염색");
            dyeResident.formatSelectedValueCallback = id => GridDisplayNames.Character(host.World, id);
            dyeResident.formatListItemCallback = id => GridDisplayNames.Character(host.World, id);
            dyePage.Add(dyeResident);
            dyes = new GridCharacterDyePanel(host.Definition.CharacterAppearance.Compile().Palette, RefreshDyes);
            dyePage.Add(dyes);
            dyeResident.RegisterValueChangedCallback(_ => RefreshDyes());
            var stock = Add(Tab.Stock, "stock", "재고");
            capacity = Text(stock, "facility-stock-capacity");
            stockRows = new VisualElement { name = "facility-stock-rows" };
            stock.Add(stockRows);
            // Each controller decides if its settings apply to this selection before tabs refresh.
            AddSettings(Tab.Bed, "bed", "배정", scroll.Q("facility-bed-assignments"));
            AddSettings(Tab.Production, "production", "생산", scroll.Q("production-settings"));
            var sales = Add(Tab.Sales, "sales", "판매");
            Move(scroll.Q("shelf-settings"), sales);
            Move(scroll.Q("dining-settings"), sales);
            Move(scroll.Q("facility-staff-settings"), sales);
            operations = scroll.Q("shop-operations");
            Move(operations, sales);
            AddSettings(Tab.Cultivation, "cultivation", "재배", scroll.Q("cultivation-settings"));
            AddSettings(Tab.Temperature, "cooling", "냉방", scroll.Q("cooling-settings"));
            AddSettings(Tab.Drainage, "drainage", "배수", scroll.Q("drainage-settings"));
            AddSettings(Tab.Furnishing, "furnishing", "장식", scroll.Q("furnishing-settings"));
            AddSettings(Tab.Trap, "trap", "함정", toolbar.Q("trap-tuning-settings"));

            // Keep the ground quantity foldout available for split harvests.
            var logistics = Add(Tab.Logistics, "logistics", "물류");
            item = scroll.Q("facility-item");
            fluid = scroll.Q("facility-fluid");
            filter = scroll.Q("facility-filter");
            target = scroll.Q("facility-target");
            rate = scroll.Q("facility-rate");
            fixedOutput = scroll.Q("facility-fixed");
            demand = scroll.Q("facility-demand");
            Move(item, logistics);
            Move(fluid, logistics);
            Move(filter.parent, logistics);

            doorMode = scroll.Q("door-admission");
            var access = Add(Tab.Access, "access", "출입");
            Move(doorMode, access);
            Move(scroll.Q("door-legacy"), access);
            Move(scroll.Q("door-residents"), access);
            var repair = Add(Tab.Repair, "repair", "수리");
            this.repairOptions = repairOptions;
            doorAutomatic = scroll.Q("door-auto-repair");
            Move(repairOptions, repair);
            Move(doorAutomatic, repair);

            var commands = toolbar.Q("single-actions");
            var doorRepair = toolbar.Q<Button>("door-repair");
            GridCommandTiles.Decorate(doorRepair, "수리", GridCommandTiles.Symbol.Repair);
            Move(doorRepair, commands);
            var cycle = toolbar.Q<Button>("facility-next");
            GridCommandTiles.Decorate(cycle, "대상 전환", "target-next");
            Move(cycle, commands);
        }

        private void AddSettings(Tab tab, string key, string caption, VisualElement control)
        {
            settings.Add(tab, control);
            Move(control, Add(tab, key, caption));
        }

        private void Move(VisualElement control, VisualElement page)
        {
            // Other inspector panels can be inserted or removed while the control is in a tab.
            var parent = control.parent;
            var slot = new VisualElement { pickingMode = PickingMode.Ignore };
            slot.style.display = DisplayStyle.None;
            parent.Insert(parent.IndexOf(control), slot);
            moved.Add((control, slot));
            page.Add(control);
        }

        private void RestoreLast()
        {
            var (control, slot) = moved[moved.Count - 1];
            var parent = slot.parent;
            parent.Insert(parent.IndexOf(slot), control);
            slot.RemoveFromHierarchy();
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

        private void SetAvailable(Tab tab, bool available)
        {
            var button = pages[tab].Button;
            if (!available && current == tab) Collapse();
            var display = available ? DisplayStyle.Flex : DisplayStyle.None;
            if (button.style.display.value != display || button.style.display.keyword == StyleKeyword.Null)
                button.style.display = display;
        }

        internal void Refresh(in FacilitySnapshot n, bool sleepingPlace)
        {
            if (world != host.World || selected != n.Id || placement != n.PlacementRevision || definition != n.Definition)
            {
                Hide();
                world = host.World;
                selected = n.Id;
                placement = n.PlacementRevision;
                definition = n.Definition;
                SetAvailable(Tab.Access, false);
                SetAvailable(Tab.Dyeing, definition.AllowsDyeing);
                SetAvailable(Tab.Stock, !sleepingPlace && HasStock(n));
                SetAvailable(Tab.Repair, definition.Durability != null);
                repairOptions.style.display = DisplayStyle.Flex;
                doorAutomatic.style.display = DisplayStyle.None;
                bool sales = definition.IsRestaurantKitchen ||
                    definition.FindInteraction(FacilityInteractionKind.Shelf) != null ||
                    definition.FindInteraction(FacilityInteractionKind.Checkout) != null;
                SetAvailable(Tab.Sales, sales);
                operations.style.display = sales ? DisplayStyle.Flex : DisplayStyle.None;
                bool dispatch = definition.CanConfigureDispatch;
                var medium = definition.FilterMedium;
                SetAvailable(Tab.Logistics, dispatch || medium.HasValue);
                bool pipe = medium == PortMedium.Pipe;
                item.style.display = dispatch || medium.HasValue && !pipe ? DisplayStyle.Flex : DisplayStyle.None;
                fluid.style.display = pipe ? DisplayStyle.Flex : DisplayStyle.None;
                filter.style.display = medium.HasValue ? DisplayStyle.Flex : DisplayStyle.None;
                target.style.display = rate.style.display = fixedOutput.style.display = demand.style.display =
                    dispatch ? DisplayStyle.Flex : DisplayStyle.None;
            }
            foreach (var entry in settings)
                SetAvailable(entry.Key, entry.Value.style.display.value == DisplayStyle.Flex);
            bool any = false;
            foreach (var page in pages.Values)
                if (page.Button.style.display.value == DisplayStyle.Flex) { any = true; break; }
            layout.SetVisible(any);
            if (current == Tab.Stock) RefreshStock(n.Inventory);
            if (current == Tab.Dyeing) RefreshDyes();
        }

        internal void RefreshDoor(BoundaryCoord edge, bool canRepair)
        {
            if (world != host.World || !Nullable.Equals(door, edge))
            {
                Hide();
                world = host.World;
                door = edge;
                foreach (var tab in pages.Keys) SetAvailable(tab, false);
                repairOptions.style.display = DisplayStyle.None;
            }
            bool access = doorMode.style.display.value == DisplayStyle.Flex;
            doorAutomatic.style.display = canRepair ? DisplayStyle.Flex : DisplayStyle.None;
            SetAvailable(Tab.Access, access);
            SetAvailable(Tab.Repair, canRepair);
            layout.SetVisible(access || canRepair);
        }

        private void Select(Tab tab)
        {
            if (world == null || world != host.World || pages[tab].Button.style.display.value != DisplayStyle.Flex) return;
            if (current == tab) { Collapse(); return; }
            if (door.HasValue) { Show(tab); return; }
            if (!world.Facilities.TryGetSnapshot(selected, out var n) ||
                n.PlacementRevision != placement || definition != n.Definition) return;
            Show(tab);
            if (tab == Tab.Stock) RefreshStock(n.Inventory);
            if (tab == Tab.Dyeing) RefreshDyes();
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
            door = null;
            Collapse();
            layout.SetVisible(false);
            shownStock = null;
            selected = null;
            world = null;
            definition = null;
        }

        private void RefreshDyes()
        {
            if (world == null || world != host.World || current != Tab.Dyeing ||
                !world.Facilities.TryGetSnapshot(selected, out var facility) ||
                facility.PlacementRevision != placement || !facility.Definition.AllowsDyeing || !facility.Operational)
            {
                dyes.Refresh(null, null);
                return;
            }
            var workers = world.Construction.Workforce.WorkerSnapshots;
            bool changed = false;
            int count = 0;
            foreach (var worker in workers)
            {
                if (!world.Residents.TryRead(worker.Id, out _) || !world.Appearance.TryRead(worker.Id, out _)) continue;
                if (count == dyeResidents.Count) { dyeResidents.Add(worker.Id); changed = true; }
                else if (dyeResidents[count] != worker.Id) { dyeResidents[count] = worker.Id; changed = true; }
                count++;
            }
            if (count < dyeResidents.Count) { dyeResidents.RemoveRange(count, dyeResidents.Count - count); changed = true; }
            if (changed) dyeResident.choices = new List<string>(dyeResidents);
            if (!dyeResidents.Contains(dyeResident.value))
                dyeResident.SetValueWithoutNotify(dyeResidents.Count > 0 ? dyeResidents[0] : null);
            dyeResident.SetEnabled(dyeResidents.Count > 0);
            dyes.Refresh(dyeResident.value, world.Appearance);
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
