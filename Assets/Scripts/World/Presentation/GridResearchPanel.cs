using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Research;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridResearchPanel
    {
        private readonly GridWorldBehaviour host;
        private readonly VisualElement panel, root, unlocks, fill, commands;
        private readonly ScrollView info, queue;
        private readonly Label title, status, requires, error, queueTitle;
        private readonly Button add, remove, earlier, later;
        private readonly DropdownField station;
        private readonly Foldout menu, trade;
        private readonly Dictionary<string, ResearchDefinition> projects = new();
        private readonly List<(string id, Button row, Label progress)> rows = new();
        private readonly Label empty = new("예약된 연구 없음");
        private Dictionary<string, FacilityArtCatalogSO.Entry> art;
        private GridResearchTree tree;
        private ResearchLedger ledger;
        private GridWorld World => host.World;
        private ResearchDefinition selected;
        private int revision, knowledge;
        private long layout;
        private double nextRefresh;
        internal bool IsOpen { get; private set; }

        internal GridResearchPanel(VisualElement root, GridWorldBehaviour host)
        {
            this.host = host;
            this.root = root;
            panel = root.Q("research-settings");
            menu = root.Q<Foldout>("game-menu");
            trade = root.Q<Foldout>("trade-panel");
            menu.RegisterValueChangedCallback(OnFoldout);
            trade.RegisterValueChangedCallback(OnFoldout);
            title = panel.Q<Label>("research-title");
            status = panel.Q<Label>("research-status");
            requires = panel.Q<Label>("research-requires");
            error = panel.Q<Label>("research-error");
            unlocks = panel.Q("research-unlocks");
            info = panel.Q<ScrollView>("research-info");
            fill = panel.Q("research-progress");
            queue = panel.Q<ScrollView>("research-queue");
            queueTitle = panel.Q<Label>("research-queue-title");
            commands = panel.Q("research-actions");
            station = panel.Q<DropdownField>("research-station");
            station.formatListItemCallback = station.formatSelectedValueCallback = StationLabel;
            station.RegisterValueChangedCallback(OnStation);
            add = panel.Q<Button>("research-add");
            remove = panel.Q<Button>("research-remove");
            earlier = panel.Q<Button>("research-earlier");
            later = panel.Q<Button>("research-later");
            HudIcons.Decorate(title, "research", 24);
            HudIcons.Decorate(queueTitle, "clock", 20);
            HudIcons.Apply(earlier, "earlier", false, 18);
            HudIcons.Apply(later, "later", false, 18);
            HudIcons.Apply(remove, "research-remove", true, 18);
            empty.AddToClassList("study-empty");
        }

        private void OnFoldout(ChangeEvent<bool> ev)
        {
            if (ev.newValue && (ev.target == menu || ev.target == trade)) Hide();
        }

        private void OnStation(ChangeEvent<string> ev)
        {
            error.text = "";
            Refresh(true);
        }

        internal void Open()
        {
            root.AddToClassList("research-active");
            IsOpen = true;
            error.text = "";
            Refresh(true);
        }

        internal void Hide()
        {
            if (!IsOpen) return;
            root.RemoveFromClassList("research-active");
            IsOpen = false;
        }

        internal void Unbind()
        {
            Hide();
            station.UnregisterValueChangedCallback(OnStation);
            station.formatListItemCallback = station.formatSelectedValueCallback = null;
            menu.UnregisterValueChangedCallback(OnFoldout);
            trade.UnregisterValueChangedCallback(OnFoldout);
            tree?.Unbind();
            queue.Clear();
            unlocks.Clear();
        }

        private void BindLedger()
        {
            tree?.Unbind();
            ledger = World.Research;
            projects.Clear();
            foreach (var project in ledger.Projects) projects.Add(project.Id, project);
            tree = new GridResearchTree(panel, ledger, Select, CanQueue);
            revision = knowledge = -1;
            rows.Clear();
            queue.Clear();
            error.text = "";
            Select(tree.InitialSelection());
        }

        private void Select(string id)
        {
            selected = id == null ? null : projects[id];
            error.text = "";
            info.scrollOffset = Vector2.zero;
            tree.Focus(id);
            Refresh(true);
        }

        private string StationLabel(string id)
        {
            if (id == null || !World.Facilities.TryGetSnapshot(id, out var place)) return "";
            return $"{FacilityLabel(place.Definition.Id)}  ({place.Cell.X}, {place.Cell.Y})";
        }

        private bool CanQueue(string id)
        {
            var facilities = World.Facilities;
            for (int i = 0; i < facilities.ResearchStationCount; i++)
            {
                var key = facilities.ReadResearchStation(i).Id;
                if (ledger.SupportsStation(id, key) && ledger.CanQueueAt(id, key, out _)) return true;
            }
            return false;
        }

        private void ReadStations()
        {
            var options = new List<string>();
            var facilities = World.Facilities;
            for (int i = 0; i < facilities.ResearchStationCount; i++)
            {
                var id = facilities.ReadResearchStation(i).Id;
                if (ledger.SupportsStation(selected.Id, id)) options.Add(id);
            }
            if (!options.Contains(station.value))
            {
                int ready = options.FindIndex(key => ledger.CanQueueAt(selected.Id, key, out _));
                if (ready > 0) (options[0], options[ready]) = (options[ready], options[0]);
            }
            GridSandboxTools.SetChoices(station, options);
            layout = facilities.LayoutRevision;
        }

        internal void Refresh(bool force = false)
        {
            if (!IsOpen) return;
            if (ledger != World.Research) { BindLedger(); return; }
            bool changed = force || layout != World.Facilities.LayoutRevision || ledger.KnowledgeRevision != knowledge;
            double now = Time.unscaledTimeAsDouble;
            if (!changed && now < nextRefresh) return;
            nextRefresh = now + .2;
            tree.Refresh(changed);
            if (changed || revision != ledger.Revision)
            {
                RefreshQueue();
                knowledge = ledger.KnowledgeRevision;
                revision = ledger.Revision;
            }
            if (selected == null)
            {
                title.text = "연구 과제 없음";
                info.style.display = add.style.display = station.style.display = DisplayStyle.None;
                layout = World.Facilities.LayoutRevision;
                return;
            }
            if (changed)
            {
                title.text = selected.Label;
                info.style.display = DisplayStyle.Flex;
                ReadStations();
                Describe();
            }
            string id = selected.Id;
            if (!ledger.TryRead(id, out var state)) return;
            int index = QueueIndex(id);
            bool queued = index >= 0;
            bool delivery = selected.Materials.Count > 0 && selected.Submission == ResearchMaterialSubmission.AtStation;
            station.style.display = delivery && !state.MaterialSubmitted && !state.IsCompleted && !queued && station.choices.Count > 1
                ? DisplayStyle.Flex : DisplayStyle.None;
            string phase = state.IsCompleted ? "완료" : state.IsActive ? "연구 중" :
                state.ResearcherId != null ? "연구대로 이동 중" : state.MaterialStationId != null ? "자재 운반 대기" :
                queued ? "연구원 대기" : "미예약";
            string actor = state.ResearcherId != null ? "  ·  " + World.CharacterDisplayName(state.ResearcherId) : "";
            string supplies = selected.Materials.Count == 0 ? "" : state.MaterialSubmitted ? "\n표본 제출됨" :
                "\n" + string.Join(" · ", selected.Materials.Select(m => $"{m.Label} {m.Units}개"));
            status.text = $"{phase}    {state.Work:0.#} / {state.RequiredWork:0.#}{actor}{supplies}";
            fill.style.width = Length.Percent(Percent(state));
            var order = ledger.Queue;
            earlier.SetEnabled(index > 0 && !ledger.IsUpgrade(order[index - 1]));
            later.SetEnabled(queued && index + 1 < order.Count && !ledger.IsUpgrade(order[index + 1]));
            remove.SetEnabled(queued);
            commands.style.display = rows.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            for (int i = 0; i < rows.Count; i++) rows[i].row.EnableInClassList("current", rows[i].id == id);
            bool canQueue = ledger.CanQueueAt(id, station.value, out string reason);
            if (station.value == null && !state.IsCompleted && !queued && (canQueue || delivery))
            {
                canQueue = false;
                reason = "연구 시설 필요";
            }
            add.SetEnabled(canQueue);
            add.text = state.IsCompleted ? "연구 완료" : queued ? "예약됨" : canQueue ? "연구 예약" : reason;
            add.EnableInClassList("ready", canQueue);
            HudIcons.Decorate(add, state.IsCompleted ? "check" : queued ? "clock" : canQueue ? "research-add" : "lock", 19);
        }

        private static int Percent(ResearchView view) =>
            view.IsCompleted ? 100 : Mathf.Clamp((int)(100 * view.Work / view.RequiredWork), 0, 99);

        private void RefreshQueue()
        {
            int k = 0;
            foreach (string id in ledger.Queue)
            {
                if (ledger.IsUpgrade(id)) continue;
                if (k >= rows.Count || rows[k].id != id)
                {
                    while (rows.Count > k) RemoveTail();
                    empty.RemoveFromHierarchy();
                    var item = new Button(() => Select(id)) { name = "queued-" + id };
                    item.AddToClassList("study-order");
                    var number = new Label((k + 1).ToString()) { pickingMode = PickingMode.Ignore };
                    number.AddToClassList("study-number");
                    item.Add(number);
                    var caption = new Label(projects[id].Label) { pickingMode = PickingMode.Ignore, enableRichText = false };
                    caption.AddToClassList("study-caption");
                    item.Add(caption);
                    var progress = new Label { pickingMode = PickingMode.Ignore };
                    item.Add(progress);
                    queue.Add(item);
                    rows.Add((id, item, progress));
                }
                if (ledger.TryRead(id, out var state))
                {
                    rows[k].progress.text = Percent(state) + "%";
                    rows[k].row.EnableInClassList("working", state.IsActive);
                }
                k++;
            }
            while (rows.Count > k) RemoveTail();
            if (k == 0 && empty.parent == null) queue.Add(empty);
        }

        private void RemoveTail()
        {
            int index = rows.Count - 1;
            rows[index].row.RemoveFromHierarchy();
            rows.RemoveAt(index);
        }

        private int QueueIndex(string id)
        {
            var order = ledger.Queue;
            for (int i = 0; i < order.Count; i++) if (order[i] == id) return i;
            return -1;
        }

        internal void Submit(string command)
        {
            if (!IsOpen || World.DemoEnded || selected == null) return;
            if (World.Research != ledger) { BindLedger(); return; }
            if (layout != World.Facilities.LayoutRevision)
            {
                string previous = station.value;
                Refresh(true);
                if (command == "research-add" && station.value != previous)
                {
                    error.text = "연구 시설이 바뀌었습니다. 입고처를 확인하세요.";
                    return;
                }
            }
            string id = selected.Id;
            switch (command)
            {
                case "research-add":
                    if (station.value == null) error.text = "연구 시설이 필요합니다.";
                    else error.text = ledger.TryQueueAt(id, station.value, out string reason) ? "" : reason;
                    break;
                case "research-remove":
                    error.text = ledger.TryRemove(id) ? "" : "예약된 연구를 선택하세요.";
                    break;
                case "research-earlier":
                case "research-later":
                    int index = QueueIndex(id);
                    int delta = command == "research-earlier" ? -1 : 1;
                    error.text = index >= 0 && ledger.TryMove(id, index + delta) ? "" : "이 위치로 옮길 수 없습니다.";
                    break;
                default: throw new ArgumentException("Unknown research command: " + command);
            }
            Refresh(true);
        }
        private void Describe()
        {
            string id = selected.Id;
            var prereqs = new List<string>();
            if (selected.RequiredStageProject != null) prereqs.Add(selected.RequiredStageProject);
            foreach (var key in selected.Prerequisites)
                if (!prereqs.Contains(key)) prereqs.Add(key);
            requires.style.display = prereqs.Count == 0 ? DisplayStyle.None : DisplayStyle.Flex;
            requires.text = "선행   " + string.Join(" · ", prereqs.Select(key =>
            {
                bool done = ledger.TryRead(key, out var state) && state.IsCompleted;
                var name = ledger.FindUpgradeStage(key)?.Label ?? projects[key].Label;
                return done ? $"<color=#95CEAA>{name}</color>" : name;
            }));
            if (station.value == null)
            {
                var sites = World.Facilities.Definitions.Where(d => d.ResearchWorkRate > 0 && selected.Accepts(d.ResearchTags))
                    .Select(d => FacilityLabel(d.Id)).Distinct().ToArray();
                if (sites.Length > 0)
                {
                    requires.text = (prereqs.Count == 0 ? "" : requires.text + "\n") + "필요 시설   " + string.Join(" · ", sites);
                    requires.style.display = DisplayStyle.Flex;
                }
            }

            unlocks.Clear();
            var caption = new Label("해금");
            caption.AddToClassList("study-section");
            unlocks.Add(caption);
            if (art == null)
            {
                var catalog = Resources.Load<FacilityArtCatalogSO>("FacilityArtCatalog");
                if (catalog) art = catalog.Compile();
            }
            foreach (var facility in selected.Facilities)
            {
                var item = new VisualElement();
                item.AddToClassList("study-item");
                if (art != null && art.TryGetValue(facility, out var picture) && picture.Body != null)
                {
                    var image = new Image { sprite = picture.Body, scaleMode = ScaleMode.ScaleToFit };
                    image.style.width = image.style.height = 24;
                    item.Add(image);
                }
                else item.Add(HudIcons.Image("build", 24));
                item.Add(new Label(FacilityLabel(facility)));
                unlocks.Add(item);
            }
            foreach (var recipe in selected.Recipes)
                AddEffect("craft", RecipeLabel(World, host, recipe));
            var crops = new HashSet<string>();
            foreach (var site in World.Crops.Definitions)
            foreach (var slot in site.Slots)
            foreach (var crop in slot.Crops)
                if (crop.RequiredResearch == id && crops.Add(crop.Label)) AddEffect("seed", crop.Label + " 재배");
            foreach (var target in ledger.Projects)
                if (ledger.IsUpgrade(target.Id) && target.Prerequisites.Contains(id))
                    AddEffect("upgrade", ledger.FindUpgradeStage(target.Id).Label + " 업그레이드 조건");
            caption.style.display = unlocks.childCount > 1 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void AddEffect(string key, string text)
        {
            var line = new Label(text);
            line.AddToClassList("study-effect");
            HudIcons.Decorate(line, key, 18);
            unlocks.Add(line);
        }

        private string FacilityLabel(string id) => host.Definition.Content.TryReadFacilityLabel(id, out var label, out _) ? label : "시설";

        internal static string RecipeLabel(GridWorld world, GridWorldBehaviour host, ResearchRecipeTarget unlock)
        {
            string FacilityLabel(string id) => host.Definition.Content.TryReadFacilityLabel(id, out var label, out _) ? label : "시설";
            foreach (var definition in world.Facilities.Definitions)
                if (definition.Id == unlock.FacilityDefinition)
                    foreach (var recipe in definition.ProductionOptions)
                        if (recipe.Key == unlock.RecipeKey)
                            return FacilityLabel(definition.Id) + " · " + host.Definition.ItemDisplayName(recipe.Product);
            return FacilityLabel(unlock.FacilityDefinition) + " 생산법";
        }

    }
}
