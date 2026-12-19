using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridInspectionTabs : IDisposable
    {
        private readonly GridWorldBehaviour host;
        private readonly GridEquipmentPanel equipment;
        private readonly Action<string> pageChanged;
        private readonly VisualElement toolbar, strip, content;
        private readonly ScrollView scroll;
        private readonly Button profileButton;
        private GridInspectorExpansion layout;
        private readonly Dictionary<string, VisualElement> pages = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> buttons = new(StringComparer.Ordinal);
        private readonly Dictionary<string, NeedMeter> needs = new(StringComparer.Ordinal);
        private readonly NeedMeter mood = new("resident-mood");
        private readonly Label facts;
        private readonly Label hygiene;
        private readonly VisualElement needMeters, moodCauses;
        private readonly List<MoodContribution> contributions = new();
        private readonly List<(Label reason, Label amount)> causeRows = new();
        private string shownActor, page;
        private GridInspectionSubject shownKind;
        private bool character;
        internal string ActivePage => character ? page : null;
        internal bool ShowingResident => layout != null && character && shownKind == GridInspectionSubject.Worker;
        internal GridInspectionTabs(GridWorldBehaviour host, VisualElement toolbar, GridEquipmentPanel equipment, VisualElement profile, Action<string> pageChanged)
        {
            this.pageChanged = pageChanged;
            this.host = host; this.toolbar = toolbar; this.equipment = equipment; strip = toolbar.Q("inspect-tabs"); strip.Clear();
            content = toolbar.Q("inspect-pages");
            scroll = toolbar.Q<ScrollView>("facility-controls");
            // Pin the common heading and tabs while only the selected content scrolls.
            scroll.hierarchy.Insert(0, scroll.Q(className: "inspector-heading"));
            scroll.hierarchy.Add(strip);
            scroll.verticalScroller.AddToClassList("inspector-scrollbar");
            scroll.mouseWheelScrollSize = 22;
            AddPage("info", "정보", "resident-traits", "dungeon-membership");
            AddPage("needs", "욕구");
            AddPage("health", "건강", "body-inspector");
            hygiene = new Label { name = "resident-hygiene", enableRichText = false };
            hygiene.AddToClassList("information-text");
            hygiene.style.display = DisplayStyle.None;
            pages["health"].Q("health-summary").Insert(0, hygiene);
            AddPage("equipment", "장비");
            AddPage("social", "관계", "resident-sleep");
            AddPage("journal", "기록", "resident-journal");
            // The heading shortcut shares the expansion and its dismissal rules with the six tabs.
            profileButton = PageButton("profile");
            profileButton.name = "inspect-profile";
            profileButton.tooltip = "캐릭터 상세 정보";
            profileButton.AddToClassList("hud-hint");
            profileButton.style.display = DisplayStyle.None;
            profileButton.Add(new Label("i") { pickingMode = PickingMode.Ignore });
            toolbar.Q("facility-close").parent.Add(profileButton);
            profile.style.display = DisplayStyle.None;
            pages.Add("profile", profile);
            content.Add(profile);
            pages["needs"].Clear();
            pages["info"].Q<ProgressBar>()?.RemoveFromHierarchy();
            pages["info"].Q<Label>(className: "inspection-facts")?.RemoveFromHierarchy();
            var columns = new VisualElement(); columns.AddToClassList("needs-columns");
            needMeters = new VisualElement { name = "need-meters" }; needMeters.AddToClassList("needs-column");
            var moodColumn = new VisualElement { name = "mood-details" }; moodColumn.AddToClassList("mood-column");
            mood.tooltip = "각 항목은 기분 100점 기준의 영향치입니다. 최종 기분은 0~100으로 제한됩니다.";
            moodCauses = new VisualElement { name = "mood-causes" };
            moodColumn.Add(mood); moodColumn.Add(moodCauses);
            columns.Add(needMeters); columns.Add(moodColumn); pages["needs"].Add(columns);
            facts = new Label(); facts.AddToClassList("inspection-facts");
            pages["info"].Insert(0, facts);
        }
        private void AddPage(string id, string label, params string[] elements)
        {
            var panel = toolbar.Q("inspect-page-" + id) ?? new VisualElement { name = "inspect-page-" + id }; panel.AddToClassList("inspect-page");
            content.Add(panel); pages.Add(id, panel);
            foreach (var name in elements)
            {
                var element = toolbar.Q(name); panel.Add(element);
                if (element is Foldout foldout) { foldout.value = true; foldout.AddToClassList("tab-section"); }
            }
            var button = PageButton(id);
            button.name = "inspect-tab-" + id;
            button.text = label;
            button.AddToClassList("inspect-tab");
            strip.Add(button);
        }
        private Button PageButton(string id)
        {
            var button = new Button(() =>
            {
                if (layout != null && page == id) Collapse();
                else SelectPage(id);
            });
            button.AddToClassList("hud-owned");
            buttons.Add(id, button);
            return button;
        }
        internal void SelectPage(string id)
        {
            if (!pages.ContainsKey(id)) throw new ArgumentException("Unknown inspection page: " + id);
            page = id;
            if (layout != null) layout.ShowPage(true);
            else scroll.scrollOffset = Vector2.zero;
            Apply();
            RefreshPage();
            pageChanged(ActivePage);
        }
        internal bool Collapse()
        {
            if (!character || page == null || layout == null) return false;
            page = null;
            layout.ShowPage(false);
            Apply();
            return true;
        }
        internal void Refresh(GridInspectionSelection selection)
        {
            character = selection.IsCharacter;
            if (character && layout == null && toolbar.parent.ClassListContains("play-hud"))
            {
                layout = new GridInspectorExpansion(toolbar, strip, "inspect-expansion");
                layout.Panel.Add(content);
            }
            if (shownActor != selection.Id || shownKind != selection.Kind)
            {
                shownActor = selection.Id;
                shownKind = selection.Kind;
                page = character && layout == null ? "info" : null;
                layout?.ShowPage(false);
                scroll.scrollOffset = Vector2.zero;
            }
            Apply();
            RefreshPage();
        }
        private void RefreshPage()
        {
            if (!character) return;
            if (page == "health") { RefreshHygiene(); return; }
            if (page == "needs") { RefreshNeeds(); return; }
            if (page != "info") return;
            if (ShowingResident) { facts.style.display = DisplayStyle.None; return; }
            facts.style.display = DisplayStyle.Flex;
            var world = host.World;
            if (world.Residents.TryRead(shownActor, out var resident))
            {
                facts.text = world.Construction.Workforce.TryReadWorker(shownActor,out var swimmer) &&
                    world.TryReadSwimming(shownActor,swimmer.Cell,out _,out _) ? "수영 이동" :
                    !string.IsNullOrEmpty(resident.SelfCareStatus) ? resident.SelfCareStatus : resident.ActivityLabel ?? string.Empty;
            }
            else facts.text = string.Empty;
        }
        private void RefreshHygiene()
        {
            if (host.World != null && host.World.Residents.TryReadHygiene(shownActor, out var state) && state.Enabled)
            {
                hygiene.style.display = StyleKeyword.Null;
                hygiene.text = "몸 상태 · " + state.BodyLabel + (state.DirtyHands ? " · 손 오염" : "");
            }
            else { hygiene.style.display = DisplayStyle.None; hygiene.text = ""; }
        }
        private sealed class NeedMeter : VisualElement
        {
            private readonly Label caption = new() { enableRichText = false };
            private readonly Label percent = new();
            private readonly ProgressBar bar;

            internal NeedMeter(string id)
            {
                AddToClassList("need-row");
                var heading = new VisualElement();
                heading.AddToClassList("need-heading");
                caption.AddToClassList("need-name");
                percent.AddToClassList("need-percent");
                heading.Add(caption);
                heading.Add(percent);
                Add(heading);
                bar = new ProgressBar { name = id, lowValue = 0, highValue = 100 };
                bar.AddToClassList("need-meter");
                Add(bar);
            }

            internal void Show(string label, double? value)
            {
                caption.text = label;
                bar.value = (float)(value ?? 0) * 100;
                percent.text = value.HasValue ? bar.value.ToString("0") + "%" : "정보 없음";
                bar.style.display = value.HasValue ? DisplayStyle.Flex : DisplayStyle.None;
            }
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
                    meter = new NeedMeter("need-" + id);
                    needs.Add(id, meter);
                    needMeters.Add(meter);
                }
                bool found = world.Residents.TryReadSatisfaction(shownActor, id, out double satisfaction);
                meter.style.display = found ? DisplayStyle.Flex : DisplayStyle.None;
                if (!found) continue;
                meter.Show(host.Definition.Content.NeedDisplayName(id), satisfaction);
            }
        }
        private void RefreshMood()
        {
            bool found = host.World.Residents.TryReadMoodBreakdown(shownActor, contributions, out double value);
            mood.Show("기분", found ? value : null);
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
        }
        private void Apply()
        {
            scroll.EnableInClassList("resident-overview", ShowingResident);
            profileButton.style.display = ShowingResident ? DisplayStyle.Flex : DisplayStyle.None;
            bool showEquipment = character && page == "equipment";
            if (showEquipment) equipment.ShowInInspector(shownActor, pages["equipment"]);
            else equipment.HideInInspector();
            if (layout != null) layout.SetVisible(character);
            else strip.style.display = character ? DisplayStyle.Flex : DisplayStyle.None;
            layout?.Panel.EnableInClassList("health-expanded", character && page == "health");
            content.style.display = character && page != null ? DisplayStyle.Flex : DisplayStyle.None;
            foreach (var entry in pages) entry.Value.style.display = character && entry.Key == page ? DisplayStyle.Flex : DisplayStyle.None;
            foreach (var entry in buttons) entry.Value.EnableInClassList("tab-selected", entry.Key == page);

        }
        internal void Hide()
        {
            character = false;
            page = shownActor = null;
            Apply();
            scroll.scrollOffset = Vector2.zero;
        }
        public void Dispose()
        {
            Hide();
            profileButton.RemoveFromHierarchy();
            hygiene.RemoveFromHierarchy();
            if (layout == null) return;
            layout.Dispose();
            var single = toolbar.Q("single-inspector");
            single.Add(strip);
            single.Add(content);
        }
    }
}
