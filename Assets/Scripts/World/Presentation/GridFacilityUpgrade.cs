using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Exploration;
using DungeonStory.World.Industry;
using DungeonStory.World.Research;
using DungeonStory.World.Runtime;
using DungeonStory.World.Trade;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridFacilityUpgrade
    {
        private readonly GridWorldBehaviour host;
        private readonly Button tile, demolish;
        private readonly List<VisualElement> blocked = new();
        private VisualElement overlay;
        private string facility;

        internal GridFacilityUpgrade(VisualElement toolbar, GridWorldBehaviour host)
        {
            this.host = host;
            tile = toolbar.Q<Button>("facility-upgrade");
            demolish = toolbar.Q<Button>("facility-remove");
            GridCommandTiles.Decorate(tile, "업그레이드", GridCommandTiles.Symbol.Upgrade);
            Hide();
        }

        internal void Hide()
        {
            if (facility != null) { demolish.SetEnabled(true); demolish.tooltip = null; }
            facility = null;
            tile.style.display = DisplayStyle.None;
            Close();
        }

        internal void Refresh(in FacilitySnapshot node)
        {
            if (node.Ruined || !node.Definition.SupportsStageUpgrade)
            {
                if (facility != null) Hide();
                return;
            }
            facility = node.Id;
            var world = host.World;
            demolish.SetEnabled(world.Facilities.CanRemove(node.Id, out var refusal));
            demolish.tooltip = refusal;
            var ledger = world.Research;
            var next = ledger.NextUpgrade;
            tile.style.display = next == null ? DisplayStyle.None : DisplayStyle.Flex;
            if (next == null || !ledger.TryRead(next.EntryProject, out var state)) return;
            tile.EnableInClassList("command-active", state.IsQueued);
            string caption = !state.IsQueued ? "업그레이드" : !state.MaterialSubmitted
                ? MaterialStatus(world, state.MaterialStationId ?? node.Id, ledger.Projects.Single(p => p.Id == next.EntryProject))
                : state.IsActive ? $"진행 {Mathf.FloorToInt((float)(state.Work / state.RequiredWork * 100))}%" : "작업 대기";
            GridCommandTiles.SetLabel(tile, caption);
            tile.tooltip = $"{ledger.CurrentStage.Label} → {next.Label}";
        }

        internal string Open(string id)
        {
            var world = host.World;
            var ledger = world.Research;
            var next = ledger.NextUpgrade;
            if (host.GameplayBlocked || id == null || id != facility || next == null ||
                !world.Facilities.TryGetSnapshot(id, out var node) || node.Ruined || !node.Definition.SupportsStageUpgrade ||
                !ledger.TryRead(next.EntryProject, out var state)) return "업그레이드할 시설을 선택하세요.";

            var project = ledger.Projects.Single(p => p.Id == next.EntryProject);
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            overlay = new VisualElement { name = "upgrade-overlay" };
            overlay.styleSheets.Add(Resources.Load<StyleSheet>("FacilityUpgrade"));
            var card = new VisualElement { name = "upgrade-card", focusable = true };
            overlay.Add(card);
            card.Add(Text("upgrade-title", FacilityName(node.Definition.Id) + " 업그레이드"));
            var stages = Row(card, "upgrade-stages");
            stages.Add(Text("upgrade-from", ShortLevel(ledger.CurrentStage.Label)));
            stages.Add(Text("upgrade-arrow", "→"));
            stages.Add(Text("upgrade-to", ShortLevel(next.Label)));
            stages.tooltip = $"{ledger.CurrentStage.Label} → {next.Label}";

            var scroll = new ScrollView(ScrollViewMode.Vertical) { name = "upgrade-content" };
            scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            card.Add(scroll);
            var content = new VisualElement { name = "upgrade-body" };
            scroll.Add(content);
            if (world.HasDemoGoal && project.Id == world.DemoCompletionProjectId)
                content.Add(Text("upgrade-warning", $"{next.Label}에 도달하면 데모가 끝납니다."));
            var missing = project.Prerequisites.Where(key => !ledger.TryRead(key, out var prior) || !prior.IsCompleted)
                .Select(key => ledger.Projects.Single(p => p.Id == key).Label).ToList();
            if (missing.Count > 0) content.Add(Text("upgrade-prerequisites", "남은 연구   " + string.Join(" · ", missing)));
            Unlocks(content, world, project);
            if (project.Materials.Count > 0 && !state.MaterialSubmitted)
            {
                var station = state.MaterialStationId != null && world.Facilities.TryGetSnapshot(state.MaterialStationId, out var bound) ? bound : node;
                Materials(content, world, station, project, state.IsQueued);
            }
            else if (state.MaterialSubmitted)
                content.Add(Text("upgrade-paid", "재료 제출 완료   ·   다시 시작해도 재료가 더 들지 않습니다."));

            var progress = Row(content, "upgrade-work");
            progress.Add(Text("upgrade-work-title", !state.IsQueued ? "작업량" :
                state.IsActive ? "작업 중" : !state.MaterialSubmitted && project.Materials.Count > 0
                    ? MaterialStatus(world, state.MaterialStationId ?? id, project)
                    : state.ResearcherId != null ? "작업 준비 중" : "작업 배정 대기"));
            progress.Add(Text("upgrade-work-count", $"{state.Work:0.#} / {state.RequiredWork:0.#}"));
            var track = new VisualElement { name = "upgrade-track" };
            var fill = new VisualElement { name = "upgrade-progress" };
            fill.style.width = Length.Percent((float)(state.Work / state.RequiredWork * 100));
            track.Add(fill); content.Add(track);

            bool allowed = ledger.CanUpgradeAt(project.Id, id, out var reason);
            bool elsewhere = state.IsQueued && state.MaterialStationId != id;
            var error = Text("upgrade-error", elsewhere ? "다른 시설에서 업그레이드 중입니다." :
                allowed || state.IsQueued || missing.Count > 0 ? "" : reason);
            content.Add(error);
            var actions = Row(card, "upgrade-actions");
            var back = new Button(Close) { name = "upgrade-back", text = "돌아가기" };
            var confirm = new Button(() =>
            {
                if (overlay == null || host.World != world || facility != id) { Close(); return; }
                string failure;
                bool ok = state.IsQueued ? ledger.TryCancelUpgrade(project.Id, id, out failure)
                    : ledger.TryUpgradeAt(project.Id, id, out failure);
                if (!ok) { error.text = failure; return; }
                Close();
                if (world.Facilities.TryGetSnapshot(id, out var refreshed)) Refresh(refreshed);
            }) { name = "upgrade-confirm", text = state.IsQueued ? "업그레이드 취소" :
                state.Work > 0 || state.MaterialSubmitted ? "이어서 진행" : "업그레이드" };
            HudIcons.Apply(back, "back", true, 16);
            HudIcons.Apply(confirm, state.IsQueued ? "cancel" : allowed ? "check" : "lock", true, 16);
            confirm.SetEnabled(allowed || state.IsQueued && !elsewhere);
            confirm.EnableInClassList("cancel-upgrade", state.IsQueued);
            actions.Add(back); actions.Add(confirm);
            overlay.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode == KeyCode.Escape) { evt.StopPropagation(); Close(); }
            });
            foreach (var child in root.Children())
                if (child.enabledSelf) { child.SetEnabled(false); blocked.Add(child); }
            host.UpgradePromptOpen = true;
            root.Add(overlay);
            card.Focus();
            return string.Empty;
        }

        internal static long AvailableStock(GridWorld world, string item)
        {
            long free = 0;
            foreach (var place in world.Facilities.Snapshots) free += place.Inventory.Available(item);
            foreach (var supply in world.Construction.SupplySnapshots)
                if (supply.IsStockpile) free += supply.Inventory.Available(item);
            foreach (var pile in world.Construction.Ground.PileSnapshots) free += pile.Inventory.Available(item);
            return free;
        }

        private void Materials(VisualElement content, GridWorld world, FacilitySnapshot node, ResearchDefinition project, bool queued)
        {
            var header = Row(content, "upgrade-columns");
            header.Add(Text("upgrade-material-name", "필요 재료"));
            header.Add(Text("upgrade-stock", "보유 / 부족"));
            header.Add(Text("upgrade-delivery", "입고 / 필요"));
            content.Add(Text("upgrade-recipe", "보유량에는 이곳으로 운반할 물품도 포함합니다. 다른 작업의 예약분은 뺍니다."));
            foreach (var material in project.Materials)
            {
                long free = AvailableStock(world, material.Item);
                long incoming = world.Facilities.IncomingUnits(node.Id, material.Item);
                long held = free + incoming;
                long missing = Math.Max(0, material.Units - held);
                var row = Row(content, "upgrade-material");
                int delivered = node.Inventory.Available(material.Item);
                var icon = HudIcons.Image(HudIcons.Item(material.Item), 16);
                icon.style.marginRight = 5;
                row.Add(icon);
                row.Add(Text("upgrade-material-name", material.Label));
                var stock = Text("upgrade-stock", $"{held} / {missing}");
                stock.AddToClassList(missing == 0 ? "supplied" : "missing");
                row.Add(stock);
                row.Add(Text("upgrade-delivery", $"{delivered} / {material.Units}"));
                if (queued || incoming > 0)
                {
                    var carriers = Carriers(world, node.Id, material.Item).ToArray();
                    long carrying = carriers.Sum(w => (long)Math.Min(w.Units, w.Bag.Count(material.Item)));
                    string delivery = carrying > 0
                        ? $"운반 중 {carrying}개 · {string.Join(" · ", carriers.Select(w => world.CharacterDisplayName(w.Id)))}"
                        : world.Construction.Workforce.WorkerSnapshots.Any(w => w.SiteId == node.Id && w.Item == material.Item && w.Stage == ConstructionWorkerStage.ToRestockSupply)
                            ? "수거 배정" : incoming > 0 ? "수거 대기" : delivered >= material.Units ? "입고 완료" : missing > 0 ? "재료 부족" : "입고 대기";
                    content.Add(Text("upgrade-recipe", incoming > 0 ? $"입고 예약 {incoming}개 · {delivery}" : delivery));
                }
                Acquisition(content, world, material);
            }
        }

        private void Acquisition(VisualElement content, GridWorld world, ResearchMaterialRequirement material)
        {
            var sources = new VisualElement { name = "upgrade-acquisition-" + material.Item };
            content.Add(sources);
            var hints = new HashSet<string>(StringComparer.Ordinal);
            foreach (var source in world.Construction.Ground.HarvestDefinitions)
            {
                if (source.Item != material.Item) continue;
                bool observed = world.Construction.Ground.NodeSnapshots.Any(n => n.DefinitionId == source.Id &&
                    (world.Exploration == null || world.Exploration.Read(n.Cell) == CellKnowledge.Visible));
                if (!observed && !source.ExcavatesTerrain && DungeonResourceSiteView.IsMineral(world, source.Item)) continue;
                string action = source.ExcavatesTerrain ? "굴착" : "채취";
                string label = host.Definition.Content.HarvestDisplayName(source.Id);
                hints.Add((observed ? action : "탐사 후 " + action) + " · " + label);
            }
            foreach (var merchant in world.Trade.Definitions)
                foreach (var offer in merchant.Offers)
                    if (offer.Item == material.Item && offer.Direction == TradeDirection.Buy)
                        hints.Add($"상단 방문 시 구매 · {merchant.Label} · 개당 {offer.UnitPrice}");
            foreach (var definition in world.Facilities.Definitions)
            {
                if (!world.Facilities.IsConstructionUnlocked(definition.Id)) continue;
                foreach (var recipe in definition.ProductionOptions)
                    if (recipe.Product == material.Item && world.Facilities.IsRecipeUnlocked(definition.Id, recipe.Key))
                    {
                        var inputs = recipe.Inputs.Select(input => host.Definition.ItemDisplayName(input.item) + " " + input.units);
                        hints.Add("제작 · " + FacilityName(definition.Id) + "   ·   " + string.Join(" + ", inputs) +
                            " → " + material.Label + " " + recipe.UnitsPerBatch);
                    }
            }
            foreach (string hint in hints) sources.Add(Text("upgrade-recipe", hint));
            if (hints.Count == 0) sources.Add(Text("upgrade-recipe", "현재 해금된 획득 경로가 없습니다. 선행 연구를 확인하세요."));
        }

        private void Unlocks(VisualElement content, GridWorld world, ResearchDefinition project)
        {
            var unlocks = new VisualElement { name = "upgrade-unlocks" };
            content.Add(unlocks);
            if (project.Facilities.Count > 0)
                unlocks.Add(Text("upgrade-recipe", "해금 시설   " + string.Join(" · ", project.Facilities.Select(FacilityName))));
            var recipes = project.Recipes.Select(target => GridResearchPanel.RecipeLabel(world, host, target)).Distinct().ToList();
            if (recipes.Count > 0) unlocks.Add(Text("upgrade-recipe", "해금 제작법   " + string.Join("  /  ", recipes)));
        }

        private static IEnumerable<ConstructionWorkerSnapshot> Carriers(GridWorld world, string station, string item) =>
            world.Construction.Workforce.WorkerSnapshots.Where(w => w.SiteId == station && w.Item == item &&
                w.Stage == ConstructionWorkerStage.ToRestockDestination && w.Bag.Count(item) > 0 && w.Units > 0);

        private static string MaterialStatus(GridWorld world, string station, ResearchDefinition project)
        {
            if (project.Materials.Count == 0) return "작업 대기";
            if (world.Facilities.TryGetSnapshot(station, out var node) &&
                project.Materials.All(m => node.Inventory.Available(m.Item) >= m.Units)) return "재료 준비 완료";
            foreach (var material in project.Materials)
                if (Carriers(world, station, material.Item).Any()) return "재료 운반 중";
            if (world.Construction.Workforce.WorkerSnapshots.Any(w => w.SiteId == station &&
                w.Stage == ConstructionWorkerStage.ToRestockSupply && project.Materials.Any(m => m.Item == w.Item))) return "재료 수거 배정";
            if (project.Materials.Any(m => world.Facilities.IncomingUnits(station, m.Item) > 0)) return "입고 예약 대기";
            foreach (var material in project.Materials)
                if (AvailableStock(world, material.Item) < material.Units) return "재료 부족";
            return "재료 입고 대기";
        }

        private static string ShortLevel(string label)
        {
            int level = label.IndexOf("Lv.", StringComparison.Ordinal);
            return level < 0 ? label : label.Substring(level);
        }

        private string FacilityName(string id) =>
            host.Definition.Content.TryReadFacilityLabel(id, out var label, out _) ? label : "시설";

        private static Label Text(string name, string value) =>
            new(value) { name = name, enableRichText = false, pickingMode = PickingMode.Ignore };

        private static VisualElement Row(VisualElement parent, string name)
        {
            var row = new VisualElement { name = name };
            row.AddToClassList("upgrade-row");
            parent.Add(row);
            return row;
        }

        private void Close()
        {
            if (overlay == null) return;
            overlay.RemoveFromHierarchy();
            overlay = null;
            foreach (var child in blocked) child.SetEnabled(true);
            blocked.Clear();
            host.UpgradePromptOpen = false;
            if (facility != null) tile.Focus();
        }
    }
}
