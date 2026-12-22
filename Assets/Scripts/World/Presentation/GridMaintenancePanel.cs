using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Runtime;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridMaintenancePanel
    {
        private readonly GridWorldBehaviour host;
        private readonly VisualElement anchor, panel, actions, commandBar;
        private readonly Label state, message;
        internal VisualElement Options { get; } = new() { name = "maintenance-options" };
        private readonly Toggle automatic;
        private readonly DropdownField priority;
        private readonly Button repair, rebuild, demolish, cancel, apply;
        private GridWorld world;
        private string facility;
        private long placement;
        private (bool damaged, bool ruined, bool maintenance,
            ConstructionProjectKind? kind, bool cancelled, double done, double required)? shown;

        internal GridMaintenancePanel(GridWorldBehaviour host, VisualElement root)
        {
            this.host = host;
            commandBar = root.Q("facility-command-buttons");
            anchor = root.Q("selection-facts");
            panel = new VisualElement { name = "maintenance-settings" };
            state = new Label { name = "maintenance-status" };
            state.AddToClassList("status");
            panel.Add(state);
            actions = new VisualElement();
            actions.AddToClassList("tools");
            repair = new Button(Repair) { name = "maintenance-repair", text = "수리 요청" };
            rebuild = new Button(Rebuild) { name = "maintenance-rebuild", text = "재건 요청" };
            demolish = new Button(Demolish)
            {
                name = "maintenance-demolish", text = "잔해 철거 요청",
                tooltip = "진화 후 잔해의 유체·개별 물품·예약을 정리하면 주민이 철거합니다. 수량 재고는 바닥에 회수합니다."
            };
            cancel = new Button(Cancel) { name = "maintenance-cancel", text = "정비 작업 취소" };
            repair.tooltip = "주민에게 수리를 맡깁니다.";
            GridCommandTiles.Decorate(repair, "수리", GridCommandTiles.Symbol.Repair);
            GridCommandTiles.Decorate(rebuild, "재건", GridCommandTiles.Symbol.Repair);
            GridCommandTiles.Decorate(demolish, "잔해 철거", GridCommandTiles.Symbol.Demolish);
            GridCommandTiles.Decorate(cancel, "정비 취소", GridCommandTiles.Symbol.Cancel);
            foreach (var button in new[] { repair, rebuild, demolish, cancel }) button.AddToClassList("hud-owned");
            Options.AddToClassList("tools");
            automatic = new Toggle { name = "maintenance-automatic", text = "자동 수리" };
            automatic.AddToClassList("facility-field");
            priority = new DropdownField("우선순위", new List<string>
            {
                "1 · 최우선", "2 · 높음", "3 · 보통", "4 · 낮음"
            }, 0) { name = "maintenance-priority", tooltip = "건설 업무 내 수리 우선순위" };
            priority.AddToClassList("facility-type");
            apply = new Button(Apply) { name = "maintenance-apply", text = "적용" };
            Options.Add(automatic);
            Options.Add(priority);
            Options.Add(apply);
            // The sandbox uses this panel directly. The play HUD moves the controls into its repair tab.
            panel.Add(Options);
            message = new Label { name = "maintenance-message" };
            message.AddToClassList("status");
            panel.Add(message);
        }

        private bool HasCurrentSelection() => world != null && ReferenceEquals(host.World, world) &&
            world.Facilities.TryGetSnapshot(facility, out var current) && current.PlacementRevision == placement;

        private void Repair()
        {
            if (!HasCurrentSelection()) return;
            message.text = world.Construction.TryRequestRepair(facility, out var reason) ? string.Empty : reason;
            RefreshSelected();
        }

        private void Rebuild()
        {
            if (!HasCurrentSelection()) return;
            message.text = world.Construction.TryRequestRebuild(facility, out var reason) ? string.Empty : reason;
            RefreshSelected();
        }

        private void Demolish()
        {
            if (!HasCurrentSelection()) return;
            message.text = world.Construction.TryRequestDemolition(facility, out var reason) ? string.Empty : reason;
            RefreshSelected();
        }

        private void Cancel()
        {
            if (!HasCurrentSelection()) return;
            message.text = world.Construction.TryCancel(facility, out var reason) ? string.Empty : reason;
            RefreshSelected();
        }

        private void Apply()
        {
            if (!HasCurrentSelection()) return;
            message.text = world.Facilities.TryConfigureRepair(facility, automatic.value, priority.index + 1, out var reason)
                ? string.Empty : reason;
            RefreshSelected();
        }

        private void RefreshSelected()
        {
            if (world.Facilities.TryGetSnapshot(facility, out var selected)) Refresh(world, selected);
        }

        internal void Refresh(GridWorld current, in FacilitySnapshot selected)
        {
            if (selected.Definition.Durability == null) { Hide(); return; }
            if (world != current || facility != selected.Id || placement != selected.PlacementRevision)
            {
                Hide();
                world = current;
                facility = selected.Id;
                placement = selected.PlacementRevision;
                automatic.SetValueWithoutNotify(selected.AutomaticRepair);
                priority.SetValueWithoutNotify(priority.choices[selected.RepairPriority - 1]);
                message.text = "";
            }
            if (panel.parent == null) anchor.parent.Insert(anchor.parent.IndexOf(anchor) + 1, panel);
            bool damaged = selected.Durability < selected.Definition.Durability.Capacity;
            ConstructionProjectKind? kind = null;
            bool cancelled = false;
            double done = 0, required = 0;
            // A cancelled site can still hold materials while the maintenance permit is released.
            if (damaged || selected.UnderMaintenance)
            {
                foreach (var site in current.Construction.SiteSnapshots)
                {
                    if (site.Id != selected.Id) continue;
                    kind = site.Kind;
                    cancelled = site.IsCancelled;
                    done = Math.Round(site.WorkDone, 1);
                    required = Math.Round(site.WorkRequired, 1);
                    break;
                }
            }
            var display = (damaged, selected.Ruined, selected.UnderMaintenance, kind, cancelled, done, required);
            if (shown == display) return;
            shown = display;
            bool busy = kind.HasValue || selected.UnderMaintenance;
            ShowAction(repair, !busy && damaged && !selected.Ruined);
            ShowAction(rebuild, !busy && selected.Ruined);
            ShowAction(demolish, !busy && selected.Ruined);
            ShowAction(cancel, kind.HasValue && !cancelled);
            if (actions.childCount == 0) actions.RemoveFromHierarchy();
            else if (actions.parent == null) commandBar.Add(actions);

            state.style.display = busy ? DisplayStyle.Flex : DisplayStyle.None;
            state.text = kind.HasValue ? $"{ProjectLabel(kind.Value)} {(cancelled ? "취소 · 정리 중" : $"{done:0.0}/{required:0.0}")}"
                : selected.UnderMaintenance ? "정비 중" : "";
        }

        private void ShowAction(Button button, bool visible)
        {
            if (visible && button.parent == null) actions.Add(button);
            else if (!visible) button.RemoveFromHierarchy();
        }

        private static string ProjectLabel(ConstructionProjectKind kind) => kind switch
        {
            ConstructionProjectKind.Build => "건설",
            ConstructionProjectKind.Repair => "수리",
            ConstructionProjectKind.Rebuild => "재건",
            ConstructionProjectKind.Demolish => "잔해 철거",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        internal void Hide()
        {
            world = null;
            facility = null;
            shown = null;
            panel.RemoveFromHierarchy();
            actions.RemoveFromHierarchy();
        }

        internal void Unbind()
        {
            repair.clicked -= Repair;
            rebuild.clicked -= Rebuild;
            demolish.clicked -= Demolish;
            cancel.clicked -= Cancel;
            apply.clicked -= Apply;
            Hide();
        }
    }
}
