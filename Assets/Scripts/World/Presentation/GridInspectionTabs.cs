using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridInspectionTabs
    {
        private readonly GridWorldBehaviour host;
        private readonly GridEquipmentPanel equipment;
        private readonly Action<string> pageChanged;
        private readonly VisualElement toolbar, strip;
        private readonly ScrollView scroll;
        private readonly Dictionary<string, VisualElement> pages = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> buttons = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ProgressBar> needs = new(StringComparer.Ordinal);
        private readonly ProgressBar mood;
        private readonly Label facts;
        private readonly Label hygiene;
        private readonly VisualElement needMeters, moodCauses;
        private readonly List<MoodContribution> contributions = new();
        private readonly List<(Label reason, Label amount)> causeRows = new();
        private string shownActor, page = "info";
        private GridInspectionSubject shownKind;
        private bool character;
        internal string ActivePage => character ? page : null;
        internal GridInspectionTabs(GridWorldBehaviour host, VisualElement toolbar, GridEquipmentPanel equipment, Action<string> pageChanged)
        {
            this.pageChanged = pageChanged;
            this.host = host; this.toolbar = toolbar; this.equipment = equipment; strip = toolbar.Q("inspect-tabs"); strip.Clear();
            scroll = toolbar.Q<ScrollView>("facility-controls");
            // Keep navigation outside the scrolling content, inside the same inspection window.
            scroll.hierarchy.Add(strip);
            AddPage("info", "정보", "resident-traits", "dungeon-membership");
            AddPage("needs", "욕구");
            AddPage("health", "건강", "body-inspector");
            hygiene = new Label { name = "resident-hygiene", enableRichText = false };
            hygiene.AddToClassList("information-text");
            hygiene.style.display = DisplayStyle.None;
            pages["health"].Insert(0, hygiene);
            AddPage("equipment", "장비");
            AddPage("social", "관계", "resident-sleep");
            AddPage("journal", "기록", "resident-journal");
            pages["needs"].Clear();
            pages["info"].Q<ProgressBar>()?.RemoveFromHierarchy();
            pages["info"].Q<Label>(className: "inspection-facts")?.RemoveFromHierarchy();
            var columns = new VisualElement(); columns.AddToClassList("needs-columns");
            needMeters = new VisualElement { name = "need-meters" }; needMeters.AddToClassList("needs-column");
            var moodColumn = new VisualElement { name = "mood-details" }; moodColumn.AddToClassList("mood-column");
            needMeters.Add(new Label("욕구") { name = "needs-heading" });
            moodColumn.Add(new Label("기분") { name = "mood-heading" });
            mood = new ProgressBar { name = "resident-mood", title = "기분", lowValue = 0, highValue = 100 }; mood.AddToClassList("need-meter");
            moodCauses = new VisualElement { name = "mood-causes" };
            moodColumn.Add(mood); moodColumn.Add(moodCauses);
            columns.Add(needMeters); columns.Add(moodColumn); pages["needs"].Add(columns);
            facts = new Label(); facts.AddToClassList("inspection-facts");
            pages["info"].Insert(0, facts);
        }
        private void AddPage(string id, string label, params string[] elements)
        {
            var panel = toolbar.Q("inspect-page-" + id) ?? new VisualElement { name = "inspect-page-" + id }; panel.AddToClassList("inspect-page");
            toolbar.Q("inspect-pages").Add(panel); pages.Add(id, panel);
            foreach (var name in elements)
            {
                var element = toolbar.Q(name); panel.Add(element);
                if (element is Foldout foldout) { foldout.value = true; foldout.AddToClassList("tab-section"); }
            }
            var button = new Button(() => SelectPage(id)) { name = "inspect-tab-" + id, text = label };
            button.AddToClassList("inspect-tab"); button.AddToClassList("hud-owned"); strip.Add(button); buttons.Add(id, button);
        }
        internal void SelectPage(string id)
        {
            if (!pages.ContainsKey(id)) throw new ArgumentException("Unknown inspection page: " + id);
            page = id; scroll.scrollOffset = Vector2.zero; Apply();
            if (character && page == "needs") RefreshNeeds();
            if (character && page == "health") RefreshHygiene();
            pageChanged(ActivePage);
        }
        internal void Refresh(GridInspectionSelection selection)
        {
            character = selection.IsCharacter;
            if (shownActor != selection.Id || shownKind != selection.Kind)
            { shownActor = selection.Id; shownKind = selection.Kind; page = "info"; scroll.scrollOffset = Vector2.zero; }
            Apply();
            if (!character) return;
            var world = host.World;
            if (world.Residents.TryRead(shownActor, out var resident))
            {
                facts.text = world.Construction.Workforce.TryReadWorker(shownActor,out var swimmer) &&
                    world.TryReadSwimming(shownActor,swimmer.Cell,out _,out _) ? "수영 이동" :
                    !string.IsNullOrEmpty(resident.SelfCareStatus) ? resident.SelfCareStatus : resident.ActivityLabel ?? string.Empty;
            }
            else facts.text = string.Empty;
            if (page == "health") RefreshHygiene();
            if (page != "needs") return;
            RefreshNeeds();
        }
        private void RefreshHygiene()
        {
            if (host.World != null && host.World.Residents.TryReadHygiene(shownActor, out var state) && state.Enabled)
            {
                hygiene.style.display = DisplayStyle.Flex;
                hygiene.text = "몸 상태 · " + state.BodyLabel + (state.DirtyHands ? " · 손 오염" : "");
            }
            else { hygiene.style.display = DisplayStyle.None; hygiene.text = ""; }
        }
        private void RefreshNeeds()
        {
            var world = host.World;
            RefreshMood();
            foreach (var meter in needs.Values) meter.style.display = DisplayStyle.None;
            for (int i = 0; i < world.Residents.NeedCount; i++)
            {
                string id = world.Residents.GetNeedId(i);
                if (!host.Definition.Content.ShowInNeeds(id)) continue;
                if (!needs.TryGetValue(id, out var meter))
                {
                    meter = new ProgressBar { name = "need-" + id, lowValue = 0, highValue = 100 };
                    meter.AddToClassList("need-meter"); needs.Add(id, meter); needMeters.Add(meter);
                }
                bool found = world.Residents.TryReadSatisfaction(shownActor, id, out double satisfaction);
                meter.style.display = found ? DisplayStyle.Flex : DisplayStyle.None;
                if (!found) continue;
                meter.value = (float)satisfaction * 100;
                meter.title = host.Definition.Content.NeedDisplayName(id) + "  " + meter.value.ToString("0") + "%";
            }
        }
        private void RefreshMood()
        {
            bool found = host.World.Residents.TryReadMoodBreakdown(shownActor, contributions, out double value);
            mood.value = (float)value * 100;
            mood.title = found ? "기분  " + mood.value.ToString("0") + "%" : "기분 정보 없음";
            for (int i = 0; i < contributions.Count; i++)
            {
                if (i == causeRows.Count)
                {
                    var line = new VisualElement(); line.AddToClassList("mood-cause-row");
                    var reason = new Label(); reason.AddToClassList("mood-cause-label");
                    var amount = new Label(); amount.AddToClassList("mood-cause-amount");
                    line.Add(reason); line.Add(amount); moodCauses.Add(line); causeRows.Add((reason, amount));
                }
                var entry = contributions[i]; var row = causeRows[i];
                row.reason.parent.style.display = DisplayStyle.Flex;
                string label = entry.NeedId == null ? entry.Label : host.Definition.Content.NeedDisplayName(entry.NeedId) + " " + entry.Label;
                row.reason.text = entry.Stacks > 1 ? label + " ×" + entry.Stacks : label;
                row.amount.text = (entry.Amount * 100).ToString("+0.#;−0.#;0");
                row.amount.EnableInClassList("mood-negative", entry.Amount < 0);
                row.amount.EnableInClassList("mood-positive", entry.Amount > 0);
            }
            for (int i = contributions.Count; i < causeRows.Count; i++) causeRows[i].reason.parent.style.display = DisplayStyle.None;
            mood.tooltip = "각 항목은 기분 100점 기준의 영향치입니다. 최종 기분은 0~100으로 제한됩니다.";
        }
        private void Apply()
        {
            bool showEquipment = character && page == "equipment";
            if (showEquipment) equipment.ShowInInspector(shownActor, pages["equipment"]);
            else equipment.HideInInspector();
            strip.style.display = character ? DisplayStyle.Flex : DisplayStyle.None;
            toolbar.Q("inspect-pages").style.display = character ? DisplayStyle.Flex : DisplayStyle.None;
            foreach (var entry in pages) entry.Value.style.display = character && entry.Key == page ? DisplayStyle.Flex : DisplayStyle.None;
            foreach (var entry in buttons) entry.Value.EnableInClassList("tab-selected", entry.Key == page);

        }
        internal void Hide() => equipment.HideInInspector();
    }
}
