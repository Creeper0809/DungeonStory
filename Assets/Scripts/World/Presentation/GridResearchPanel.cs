using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Industry;
using DungeonStory.World.Research;
using DungeonStory.World.Runtime;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridResearchPanel
    {
        private readonly VisualElement panel;
        private readonly DropdownField choice;
        private readonly Label status, queue;
        private readonly Button add, remove, earlier, later;
        private readonly Dictionary<string, ResearchDefinition> projects = new();
        private GridWorld world;
        private string bench, shown;
        private int revision;
        private long choicesRevision = -1;
        private string shownReason;
        private bool shownCanQueue;

        private readonly GridWorldBehaviour host;

        internal GridResearchPanel(VisualElement toolbar, GridWorldBehaviour host)
        {
            this.host = host;
            panel = toolbar.Q("research-settings");
            choice = panel.Q<DropdownField>("research-project");
            choice.formatListItemCallback = Label;
            choice.formatSelectedValueCallback = Label;
            status = panel.Q<Label>("research-status");
            queue = panel.Q<Label>("research-queue");
            add = panel.Q<Button>("facility-research-add");
            remove = panel.Q<Button>("facility-research-remove");
            earlier = panel.Q<Button>("facility-research-earlier");
            later = panel.Q<Button>("facility-research-later");
            choice.RegisterValueChangedCallback(SelectProject);
            Hide();
        }

        private void SelectProject(ChangeEvent<string> change) => RefreshState();
        internal void Unbind()
        {
            choice.UnregisterValueChangedCallback(SelectProject);
            choice.formatListItemCallback = null;
            choice.formatSelectedValueCallback = null;
        }

        private string Label(string key) => key != null && projects.TryGetValue(key, out var project) ? project.Label : key;

        internal void Hide()
        {
            world = null;
            bench = shown = null;
            panel.style.display = DisplayStyle.None;
        }

        internal void Refresh(GridWorld current, in FacilitySnapshot facility)
        {
            if (facility.Definition.ResearchWorkRate <= 0 || current.Research.Projects.Count == 0)
            {
                if (world != null) Hide();
                return;
            }
            var research = current.Research;
            string stationId = facility.Id;
            if (world != current || bench != facility.Id || choicesRevision != current.Facilities.LayoutRevision)
            {
                world = current;
                projects.Clear();
                foreach (var p in research.Projects) projects.Add(p.Id, p);
                GridSandboxTools.SetChoices(choice, research.Projects.Where(p => research.SupportsStation(p.Id, stationId)).Select(p => p.Id).ToList());
                choicesRevision = current.Facilities.LayoutRevision;
                revision = -1;
                panel.style.display = DisplayStyle.Flex;
            }
            bench = facility.Id;
            RefreshState();
        }

        internal void RefreshState()
        {
            if (world == null) return;
            var research = world.Research;
            string id = choice.value;
            bool canQueue = research.CanQueueAt(id, bench, out string reason);
            if (shown == id && revision == research.Revision && shownCanQueue == canQueue && shownReason == reason) return;
            shownCanQueue = canQueue; shownReason = reason;
            shown = id;
            revision = research.Revision;
            if (id == null || !projects.TryGetValue(id, out var selected) || !research.TryRead(id, out var state))
            {
                status.text = "이 연구대에서 진행할 수 있는 연구가 없습니다.";
                queue.text = research.Queue.Count == 0 ? "예약된 연구 없음" : "연구 순서  " + string.Join(" → ", research.Queue.Select(Label));
                add.SetEnabled(false); remove.SetEnabled(false); earlier.SetEnabled(false); later.SetEnabled(false);
                return;
            }
            string phase = state.MaterialStationId != null ? "자재 운반 대기" : state.IsCompleted ? "완료" : state.IsQueued ? "연구원 대기" : "대기";
            if (!state.IsCompleted && !state.IsQueued && !canQueue) phase = reason;
            if (!string.IsNullOrEmpty(state.ResearcherId))
                phase = state.IsActive ? "연구 중" : "연구대로 이동 중";
            string description = $"{phase}    {state.Work:0.#} / {state.RequiredWork:0.#}";
            if (selected.Materials.Count > 0)
                description += state.MaterialSubmitted ? "    표본 제출됨" :
                    "    " + string.Join(", ", selected.Materials.Select(sample => $"{sample.Label} {sample.Units}개"));
            if (selected.Prerequisites.Count > 0)
                description += "    선행 연구  " + string.Join(", ", selected.Prerequisites.Select(Label));
            var unlocks = selected.Facilities.Select(FacilityLabel).Concat(selected.Recipes.Select(RecipeLabel));
            status.text = (research.CurrentStage == null ? "" : research.CurrentStage.Label + "\n") + description + (selected.Facilities.Count + selected.Recipes.Count == 0 ? "" :
                "\n해금  " + string.Join(", ", unlocks));
            queue.text = research.Queue.Count == 0 ? "예약된 연구 없음" :
                "연구 순서  " + string.Join(" → ", research.Queue.Select(Label));
            int index = QueueIndex(id);
            add.SetEnabled(canQueue);
            add.tooltip = canQueue ? "" : reason;
            remove.SetEnabled(index >= 0);
            earlier.SetEnabled(index > 0);
            later.SetEnabled(index >= 0 && index + 1 < research.Queue.Count);
        }

        private string FacilityLabel(string id) => host.Definition.Content.TryReadFacilityLabel(id, out var label, out _) ? label : "시설";

        private string RecipeLabel(ResearchRecipeTarget unlock)
        {
            foreach (var definition in world.Facilities.Definitions)
                if (definition.Id == unlock.FacilityDefinition)
                    foreach (var recipe in definition.ProductionOptions)
                        if (recipe.Key == unlock.RecipeKey)
                            return FacilityLabel(definition.Id) + " · " + host.Definition.ItemDisplayName(recipe.Product);
            return FacilityLabel(unlock.FacilityDefinition) + " 생산법";
        }

        internal string Submit(string command, GridWorld current, string selected)
        {
            if (world != current || bench == null || bench != selected ||
                !world.Facilities.TryGetSnapshot(bench, out var station) || station.Definition.ResearchWorkRate <= 0)
                return "연구대를 선택하세요.";
            string id = choice.value;
            if (command == "facility-research-add")
                return current.Research.TryQueueAt(id, bench, out string reason) ? string.Empty : reason;
            if (command == "facility-research-remove")
                return current.Research.TryRemove(id) ? string.Empty : "예약된 연구를 선택하세요.";
            int index = QueueIndex(id);
            int offset = command == "facility-research-earlier" ? -1 : 1;
            return index >= 0 && current.Research.TryMove(id, index + offset) ? string.Empty : "이 위치로 옮길 수 없습니다.";
        }

        private int QueueIndex(string id)
        {
            var order = world.Research.Queue;
            for (int i = 0; i < order.Count; i++) if (order[i] == id) return i;
            return -1;
        }
    }
}
