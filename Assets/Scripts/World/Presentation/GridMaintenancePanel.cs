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
        private readonly Toggle automatic;
        private readonly DropdownField priority;
        private readonly Button repair, rebuild, demolish, cancel, apply;
        private GridWorld world;
        private string facility;
        private long placement;
        private (double health, double capacity, bool damaged, bool ruined, bool maintenance, bool automatic, int priority,
            ConstructionProjectKind? kind, bool cancelled, double done, double required)? shown;

        internal GridMaintenancePanel(GridWorldBehaviour host, VisualElement root)
        {
            this.host = host;
            commandBar = root.Q("facility-command-buttons");
            anchor = root.Q("cooling-settings");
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
            GridCommandTiles.Decorate(repair, "수리", GridCommandTiles.Symbol.Repair);
            GridCommandTiles.Decorate(rebuild, "재건", GridCommandTiles.Symbol.Repair);
            GridCommandTiles.Decorate(demolish, "잔해 철거", GridCommandTiles.Symbol.Demolish);
            GridCommandTiles.Decorate(cancel, "정비 취소", GridCommandTiles.Symbol.Cancel);
            foreach (var button in new[] { repair, rebuild, demolish, cancel }) button.AddToClassList("hud-owned");
            var settings = new VisualElement();
            settings.AddToClassList("tools");
            automatic = new Toggle("자동 수리") { name = "maintenance-automatic" };
            automatic.AddToClassList("facility-field");
            priority = new DropdownField("건설 업무 내 우선순위", new List<string>
            {
                "1 · 최우선", "2 · 높음", "3 · 보통", "4 · 낮음"
            }, 0) { name = "maintenance-priority" };
            priority.AddToClassList("facility-type");
            apply = new Button(Apply) { name = "maintenance-apply", text = "수리 설정 적용" };
            settings.Add(automatic);
            settings.Add(priority);
            settings.Add(apply);
            panel.Add(settings);
            message = new Label { name = "maintenance-message" };
            message.AddToClassList("status");
            panel.Add(message);
        }

        private bool HasCurrentSelection() => world != null && ReferenceEquals(host.World, world);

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
            if (actions.parent == null) commandBar.Add(actions);
            ConstructionProjectKind? kind = null;
            bool cancelled = false;
            double done = 0, required = 0;
            foreach (var site in current.Construction.SiteSnapshots)
                if (site.Id == selected.Id)
                {
                    kind = site.Kind;
                    cancelled = site.IsCancelled;
                    done = Math.Round(site.WorkDone, 1);
                    required = Math.Round(site.WorkRequired, 1);
                    break;
                }
            double health = Math.Round(selected.Durability, 1), capacity = Math.Round(selected.Definition.Durability.Capacity, 1);
            bool damaged = selected.Durability < selected.Definition.Durability.Capacity;
            var display = (health, capacity, damaged, selected.Ruined, selected.UnderMaintenance,
                selected.AutomaticRepair, selected.RepairPriority, kind, cancelled, done, required);
            if (shown == display) return;
            shown = display;
            bool busy = kind.HasValue || selected.UnderMaintenance;
            ShowAction(repair, !selected.Ruined);
            ShowAction(rebuild, selected.Ruined);
            ShowAction(demolish, selected.Ruined);
            ShowAction(cancel, kind.HasValue);
            repair.SetEnabled(!busy && damaged);
            repair.tooltip = busy ? "이미 정비 작업이 진행 중입니다." : !damaged ? "수리할 손상이 없습니다." : "주민에게 수리를 맡깁니다.";
            rebuild.SetEnabled(!busy);
            demolish.SetEnabled(!busy);
            cancel.SetEnabled(kind.HasValue && !cancelled);
            string condition = selected.Ruined ? "파괴된 잔해" : $"내구 {health:0.0}/{capacity:0.0}";
            string policy = $"자동 수리 {(selected.AutomaticRepair ? "켜짐" : "꺼짐")} · 건설 업무 내 우선순위 {selected.RepairPriority}";
            string project = kind.HasValue ? $" · {ProjectLabel(kind.Value)} {(cancelled ? "취소 · 정리 중" : $"{done:0.0}/{required:0.0}")}"
                : selected.UnderMaintenance ? " · 정비 중" : "";
            state.text = $"{condition}{project}\n{policy}";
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
