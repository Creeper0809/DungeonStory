using System;
using System.Collections.Generic;
using DungeonStory.World.Equipment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridEquipmentBag : VisualElement
    {
        private const int PageSize = 3;
        private readonly List<(string item, string label, string details, string instance, int count, long grams)> entries = new();
        private readonly VisualElement content = new() { name = "gear-bag-content" };
        private readonly VisualElement pages = new() { name = "gear-bag-pages" };
        private readonly Label counter = new();
        private readonly Button previous, next;
        private readonly Action<string> fit;
        private readonly GridWorldBehaviour host;
        private GridWorld shown;
        private string actor;
        private int page;
        private long revision = -1, items = -1;
        private IReadOnlyList<EquippedItemView> worn;

        internal GridEquipmentBag(GridWorldBehaviour host, Action<string> fit)
        {
            this.host = host; this.fit = fit;
            name = "gear-bag";
            var header = new VisualElement { name = "gear-bag-header" };
            header.Add(new Label("소지품") { tooltip = "착용한 장비를 제외한 소지품" });
            previous = new Button(() => ShowPage(page - 1)) { text = "‹", name = "gear-bag-previous" };
            next = new Button(() => ShowPage(page + 1)) { text = "›", name = "gear-bag-next" };
            pages.Add(previous); pages.Add(counter); pages.Add(next);
            header.Add(pages); Add(header); Add(content);
        }

        internal void Refresh(GridWorld world, string id, IReadOnlyList<EquippedItemView> equipped,
            List<ItemInstanceView> instances, Dictionary<string, EquipmentDefinition> equipment)
        {
            bool known = world.Construction.Workforce.TryReadWorker(id, out var worker);
            var bag = known ? worker.Bag : default;
            bool same = world == shown && actor == id;
            long version = known ? bag.Revision : -1;
            if (same && items == world.IndividualItems.Revision && revision == version && ReferenceEquals(worn, equipped)) return;
            entries.Clear(); shown = world; actor = id; worn = equipped;
            revision = version; items = world.IndividualItems.Revision;
            for (int i = 0; i < bag.StackCount; i++)
            {
                var stack = bag.GetStack(i);
                string label = host.Definition.ItemDisplayName(stack.Item);
                entries.Add((stack.Item, label, $"{label}\n사용 가능 {stack.Available} / {stack.Count}", null,
                    stack.Count, (long)world.Facilities.GetItemMassGrams(stack.Item) * stack.Count));
            }
            string owner = IndividualContainerKey.Character(id);
            foreach (var item in instances)
            {
                if (item.Container != owner) continue;
                bool wearing = false;
                foreach (var gear in equipped) if (gear.Instance == item.Id) { wearing = true; break; }
                if (wearing) continue;
                bool wearable = equipment.TryGetValue(item.Item, out var def);
                string label = wearable ? def.Label : host.Definition.ItemDisplayName(item.Item);
                string details = $"{label}\n상태 {item.Condition:P0}" + (item.Reserved ? " · 예약 중" : "") +
                    (item.Spoiled ? " · 부패" : "") + (wearable ? "\n눌러서 착용 또는 교체" : "");
                entries.Add((item.Item, label, details, wearable ? item.Id : null, 1, world.Facilities.GetItemMassGrams(item.Item)));
            }
            entries.Sort((a,b) => StringComparer.Ordinal.Compare(a.label, b.label));
            ShowPage(same ? page : 0);
        }

        internal bool IsCarried(string instance)
        {
            foreach (var entry in entries)
                if (entry.instance == instance) return true;
            return false;
        }

        private void ShowPage(int target)
        {
            int count = Math.Max(1, (entries.Count + PageSize - 1) / PageSize);
            page = Mathf.Clamp(target, 0, count - 1);
            content.Clear(); pages.style.display = count > 1 ? DisplayStyle.Flex : DisplayStyle.None;
            counter.text = $"{page + 1}/{count}"; previous.SetEnabled(page > 0); next.SetEnabled(page + 1 < count);
            if (entries.Count == 0) content.Add(new Label("비어 있음") { name = "gear-bag-empty" });
            for (int i = page * PageSize; i < Math.Min((page + 1) * PageSize, entries.Count); i++)
            {
                var entry = entries[i];
                VisualElement row = entry.instance == null ? new VisualElement() : new Button(() => fit(entry.instance)) { name = "gear-bag-item-" + entry.instance };
                row.AddToClassList("gear-bag-row");
                row.tooltip = entry.details;
                row.Add(HudIcons.Image(HudIcons.Item(entry.item), 18));
                var title = new Label(entry.label + (entry.count > 1 ? " ×" + entry.count : "")) { pickingMode = PickingMode.Ignore };
                title.AddToClassList("gear-bag-name"); row.Add(title);
                row.Add(new Label(entry.grams < 1000 ? $"{entry.grams} g" : $"{entry.grams / 1000d:0.###} kg") { pickingMode = PickingMode.Ignore });
                if (entry.instance != null) row.Add(new Label(" ›") { pickingMode = PickingMode.Ignore });
                content.Add(row);
            }
        }
    }
}
