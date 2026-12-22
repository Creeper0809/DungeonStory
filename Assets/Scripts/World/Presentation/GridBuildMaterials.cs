using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridBuildMaterials
    {
        private readonly GridWorldBehaviour host;
        private readonly Action<string> place;
        private readonly VisualElement toolbar, panel, options;
        private readonly Label summary;
        private readonly Dictionary<string, string> remembered = new(StringComparer.Ordinal);
        private GridWorld world;
        private FacilityDefinition current;
        private VisualElement dock, details, bill, quick, menu;
        private ScrollView description;
        private Label title, purpose, durabilityValue, workValue, fireValue, feedback;
        private Image quickIcon;
        private IVisualElementScheduledItem hideFeedback;
        private bool expanded;
        internal string BlueprintId => current?.Id;
        internal string SelectedId => current?.FrameMaterialId;
        internal FacilityDefinition Placement => menu == null ? current : null;

        internal GridBuildMaterials(GridWorldBehaviour host, VisualElement root, Action<string> place)
        {
            this.host = host;
            this.place = place;
            toolbar = root;
            panel = root.Q("build-materials");
            options = panel.Q("build-frame-options");
            summary = panel.Q<Label>("build-frame-summary");
        }

        private static Label Text(string value, string style)
        {
            var label = new Label(value) { pickingMode = PickingMode.Ignore, enableRichText = false };
            label.AddToClassList(style);
            return label;
        }

        private static Button Control(string name, Action click)
        {
            var button = new Button(click) { name = name };
            button.AddToClassList("hud-owned");
            return button;
        }

        internal static VisualElement Caret()
        {
            var caret = new VisualElement { pickingMode = PickingMode.Ignore };
            caret.AddToClassList("frame-caret");
            for (int i = 1; i <= 7; i += 2)
            {
                var row = new VisualElement { pickingMode = PickingMode.Ignore };
                row.style.width = i;
                caret.Add(row);
            }
            return caret;
        }

        internal void Mount(VisualElement rail, VisualElement parent)
        {
            dock = parent;
            rail.Add(panel);
            panel.AddToClassList("hud-hint-above");
            options.AddToClassList("hud-hint-above");
            var toggle = Control("build-detail-toggle", () => { CloseMenus(); SetExpanded(!expanded); });
            toggle.tooltip = "시설 상세정보";
            title = Text("", "build-title");
            toggle.Add(title);
            toggle.Add(Text("i", "build-info"));
            panel.Add(toggle);
            details = new VisualElement { name = "build-details" };
            panel.Add(details);
            purpose = Text("", "build-purpose");
            description = new ScrollView(ScrollViewMode.Vertical) { name = "build-description", horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            description.verticalScroller.AddToClassList("inspector-scrollbar");
            description.Add(purpose);
            details.Add(description);
            var stats = new VisualElement { name = "build-stats" };
            summary.RemoveFromHierarchy();
            durabilityValue = AddStat(stats, "내구도");
            workValue = AddStat(stats, "작업량");
            workValue.parent.AddToClassList("hud-hint");
            fireValue = AddStat(stats, "가연성");
            details.Add(stats);
            bill = new VisualElement { name = "build-bill" };
            panel.Add(bill);
            options.style.display = DisplayStyle.None;
            options.BringToFront();
            quick = new VisualElement { name = "build-quick-options" };
            quick.style.display = DisplayStyle.None;
            dock.Add(quick);
            feedback = Text("", "build-feedback");
            feedback.style.display = DisplayStyle.None;
            dock.Add(feedback);
            SetExpanded(false);
        }

        private static Label AddStat(VisualElement stats, string caption)
        {
            var row = new VisualElement();
            row.Add(Text(caption, "build-stat-name"));
            var value = Text("", "build-stat-value");
            row.Add(value);
            stats.Add(row);
            return value;
        }

        private void SetExpanded(bool show)
        {
            expanded = show;
            panel.EnableInClassList("expanded", show);
            details.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
        }

        internal bool Collapse()
        {
            if (!expanded) return false;
            SetExpanded(false);
            return true;
        }

        internal bool CloseMenus()
        {
            if (menu == null) return false;
            menu.style.display = DisplayStyle.None;
            menu = null;
            return true;
        }

        private void ToggleMenu(VisualElement target)
        {
            feedback.style.display = DisplayStyle.None;
            bool alreadyOpen = menu == target;
            CloseMenus();
            if (alreadyOpen) return;
            menu = target;
            menu.style.display = DisplayStyle.Flex;
        }

        internal void ToggleQuick(Button tile)
        {
            var at = dock.WorldToLocal(tile.worldBound.center);
            float width = Mathf.Min(74 * current.MaterialChoices.Count + 8, dock.layout.width - 180);
            quick.style.width = width;
            quick.style.left = Mathf.Clamp(at.x - width / 2, 180, dock.layout.width - width);
            quick.style.bottom = -dock.WorldToLocal(tile.worldBound.min).y + 3;
            ToggleMenu(quick);
        }

        internal void BindQuickIcon(Image icon)
        {
            quickIcon = icon;
            HudIcons.SetImage(icon, HudIcons.Item(SelectedId));
        }

        internal void Refresh(string id, bool force)
        {
            if (world != host.World)
            {
                world = host.World;
                remembered.Clear();
                Collapse();
            }
            if (!force && BlueprintId == id) return;
            CloseMenus();
            quickIcon = null;
            if (feedback != null) feedback.style.display = DisplayStyle.None;
            current = null;
            options.Clear();
            quick?.Clear();
            panel.style.display = DisplayStyle.None;
            if (id == null || !world.Facilities.IsConstructionUnlocked(id)) return;
            foreach (var blueprint in world.Facilities.Definitions)
            {
                if (blueprint.Id != id) continue;
                if (dock == null && blueprint.MaterialChoices.Count == 0) return;
                if (!host.Definition.Content.TryReadConstructionLabel(id, out var label, out _)) return;
                remembered.TryGetValue(id, out var material);
                if (!blueprint.TrySelectMaterial(material, out current))
                    throw new InvalidOperationException($"Unknown frame {material} for {id}");
                panel.style.display = DisplayStyle.Flex;
                if (dock != null)
                {
                    title.text = label;
                    title.tooltip = label;
                    purpose.text = Purpose(host, blueprint);
                    description.style.display = purpose.text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                    description.scrollOffset = Vector2.zero;
                    if (blueprint.MaterialChoices.Count > 1)
                    {
                        var row = new VisualElement();
                        row.AddToClassList("frame-header");
                        AddComparison(row, "구조재", "내구도", "작업량", "연소");
                        options.Add(row);
                    }
                }
                foreach (var choice in blueprint.MaterialChoices)
                {
                    var key = choice.FrameMaterialId;
                    string item = host.Definition.ItemDisplayName(key);
                    var button = Control("frame-" + key, () => Select(choice));
                    button.Add(HudIcons.Image(HudIcons.Item(key), 18));
                    if (dock == null) button.Add(Text($"{item} {choice.FrameUnits}", "frame-name"));
                    else
                    {
                        var work = AddComparison(button, item, Durability(choice), Work(choice), Fire(choice));
                        work.pickingMode = PickingMode.Position;
                        work.AddToClassList("hud-hint");
                        work.tooltip = WorkHint(choice);
                        var compact = Control("quick-frame-" + key, () => Select(choice));
                        compact.Add(HudIcons.Image(HudIcons.Item(key), 18));
                        compact.Add(Text(item, "frame-name"));
                        quick.Add(compact);
                    }
                    options.Add(button);
                }
                Show();
                return;
            }
        }

        private static Label AddComparison(VisualElement row, string name, string durability, string work, string fire)
        {
            row.Add(Text(name, "frame-name"));
            row.Add(Text(durability, "frame-number"));
            var amount = Text(work, "frame-number");
            row.Add(amount);
            row.Add(Text(fire, "frame-fire"));
            return amount;
        }

        private void Select(FacilityDefinition choice)
        {
            CloseMenus();
            if (feedback != null) feedback.style.display = DisplayStyle.None;
            current = choice;
            remembered[choice.Id] = SelectedId;
            Show();
            place(choice.Id);
        }

        internal bool Cycle(float delta, Vector2 panelPoint)
        {
            if (current == null || current.MaterialChoices.Count < 2) return false;
            var choices = current.MaterialChoices;
            for (int i = 0; i < choices.Count; i++)
            {
                if (choices[i].FrameMaterialId != SelectedId) continue;
                Select(choices[(i + (delta > 0 ? -1 : 1) + choices.Count) % choices.Count]);
                var point = dock.WorldToLocal(panelPoint);
                feedback.text = Cost(SelectedId);
                feedback.style.left = Mathf.Clamp(point.x + 12, 0, dock.layout.width - 110);
                feedback.style.bottom = Mathf.Clamp(-point.y + 12, 0, dock.worldBound.yMin - 36);
                feedback.style.display = DisplayStyle.Flex;
                if (hideFeedback == null) hideFeedback = feedback.schedule.Execute(() => feedback.style.display = DisplayStyle.None);
                hideFeedback.ExecuteLater(850);
                return true;
            }
            return false;
        }

        private static string Durability(FacilityDefinition choice) => choice.Durability?.Capacity.ToString("0.#") ?? "—";
        internal static string FormatWork(double amount) => amount.ToString("0.##");
        private static string Work(FacilityDefinition choice) => FormatWork(choice.Construction.Seconds);
        private static string WorkHint(FacilityDefinition choice) => $"기본 작업 속도 기준 {Work(choice)}초";
        private static string Fire(FacilityDefinition choice) => choice.Combustion == null ? "불연" : "가연";
        private string Cost(string key) => $"{host.Definition.ItemDisplayName(key)} {current.Construction.Quantity(key)}";

        private void Show()
        {
            foreach (var button in options.Children())
                if (button is Button) button.EnableInClassList("frame-selected", button.name == "frame-" + SelectedId);
            if (dock == null)
            {
                var costs = new List<string>();
                foreach (string key in current.Construction.Items) costs.Add(Cost(key));
                summary.text = $"{string.Join(" + ", costs)}   내구도 {Durability(current)}   작업량 {Work(current)}   {Fire(current)}";
                return;
            }
            foreach (var button in quick.Children()) button.EnableInClassList("frame-selected", button.name == "quick-frame-" + SelectedId);
            if (quickIcon != null) BindQuickIcon(quickIcon);
            bill.Clear();
            if (SelectedId != null) AddCost(SelectedId, current.MaterialChoices.Count > 1);
            foreach (string key in current.Construction.Items)
                if (key != SelectedId) AddCost(key, false);
            durabilityValue.text = Durability(current);
            workValue.text = Work(current);
            workValue.parent.tooltip = WorkHint(current);
            fireValue.text = Fire(current);
        }

        private void AddCost(string key, bool swappable)
        {
            VisualElement line = swappable ? Control("build-frame-trigger", () => ToggleMenu(options)) : new VisualElement();
            line.AddToClassList("build-cost");
            line.Add(HudIcons.Image(HudIcons.Item(key), 18));
            line.Add(Text(Cost(key), "cost-label"));
            if (swappable)
            {
                line.Add(Caret());
                line.tooltip = "구조재 변경  ·  Shift + 휠";
                int fixedUnits = current.Construction.Quantity(key) - current.FrameUnits;
                if (fixedUnits > 0) line.Add(Text($"고정 {fixedUnits} 포함", "cost-included"));
            }
            else line.tooltip = "고정 재료";
            bill.Add(line);
        }

        internal static string Purpose(GridWorldBehaviour host, FacilityDefinition facility, bool includeUtilities = true)
        {
            var facts = new List<string>();
            string Quantity(string key, int units) => $"{host.Definition.ItemDisplayName(key)} {units}";
            foreach (var recipe in facility.ProductionOptions)
            {
                if (!host.World.Facilities.IsRecipeUnlocked(facility.Id, recipe.Key)) continue;
                var inputs = new List<string>();
                var outputs = new List<string>();
                foreach (var item in recipe.Inputs) inputs.Add(Quantity(item.item, item.units));
                foreach (var fluid in recipe.FluidInputs) inputs.Add(Quantity(fluid.Kind, fluid.Units));
                foreach (var item in recipe.Outputs) outputs.Add(Quantity(item.item, item.units));
                foreach (var fluid in recipe.FluidOutputs) outputs.Add(Quantity(fluid.Kind, fluid.Units));
                if (outputs.Count == 0) continue;
                string from = inputs.Count == 0 ? "생산  " : string.Join(" + ", inputs) + " → ";
                facts.Add(from + string.Join(" + ", outputs));
            }
            if (facility.HasDiningService) facts.Add("식사 자리 " + facility.Seats + "석");
            foreach (var interaction in facility.Interactions)
            {
                var use = interaction.Kind switch
                {
                    FacilityInteractionKind.Bed => "주민이 잠을 자고 휴식합니다.",
                    FacilityInteractionKind.Tap => "물을 받아 마십니다.",
                    FacilityInteractionKind.Shelf => "판매할 물품을 진열합니다.",
                    FacilityInteractionKind.Checkout => "손님의 구매 대금을 받습니다.",
                    _ => null
                };
                if (use != null && !facts.Contains(use)) facts.Add(use);
            }
            if (facility.ResearchWorkRate > 0) facts.Add("연구 속도 ×" + facility.ResearchWorkRate.ToString("0.##"));
            if (facility.HasDefense) facts.Add("침입자를 공격합니다.");
            if (facility.ThermalControl != null) facts.Add("실내 온도를 조절합니다.");
            if (facility.Extraction != null) facts.Add("자원 채취");
            if (includeUtilities && facility.FluidCapacity > 0) facts.Add($"유체 용량  {facility.FluidCapacity}");
            if (includeUtilities && facility.Generation > 0) facts.Add($"발전량  {facility.Generation}");
            if (includeUtilities && facility.Demand > 0) facts.Add($"필요 전력  {facility.Demand}");
            return string.Join("\n", facts);
        }
    }
}
