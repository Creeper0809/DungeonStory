using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // One selected value and its working are always shown together, independent of the inspector tabs.
    internal sealed class GridStatSheet
    {
        private readonly VisualElement groups, split, overview;
        private readonly ScrollView list, explanation;
        private Button group, selected;
        private Button firstButton;
        private Action firstAction;

        internal GridStatSheet(VisualElement overlay)
        {
            var card = overlay.Q("inspection-detail-card");
            overview = card.Q("inspection-detail-columns");
            groups = new VisualElement { name = "stat-groups" };
            if (overview == null) card.Add(groups);
            else card.Insert(card.IndexOf(overview), groups);
            split = new VisualElement { name = "stat-split" };
            card.Add(split);
            list = Scroll("stat-list");
            explanation = Scroll("stat-explanation");
            split.Add(list);
            split.Add(explanation);
            list.contentContainer.AddToClassList("stat-items");
        }

        private static ScrollView Scroll(string name)
        {
            var scroll = new ScrollView(ScrollViewMode.Vertical)
            {
                name = name, horizontalScrollerVisibility = ScrollerVisibility.Hidden, mouseWheelScrollSize = 30
            };
            scroll.verticalScroller.AddToClassList("inspector-scrollbar");
            return scroll;
        }

        internal static string Percent(double factor) => $"{factor * 100:0.#}%";
        internal static string Times(double factor) => $"×{factor:0.###}";

        private static Label Label(VisualElement parent, string value, string style)
        {
            var label = new Label(value) { pickingMode = PickingMode.Ignore, enableRichText = false };
            label.AddToClassList(style);
            parent.Add(label);
            return label;
        }

        internal void Group(string id, string text, Action populate)
        {
            var tab = new Button { name = "stat-" + id, text = text };
            tab.clicked += () => SelectGroup(tab, populate);
            groups.Add(tab);
            if (group == null) SelectGroup(tab, populate);
        }

        internal void Finish() => Group("overview", "개요", null);

        private void SelectGroup(Button tab, Action populate)
        {
            if (tab == group) return;
            group?.RemoveFromClassList("chosen-stat");
            group = tab;
            tab.AddToClassList("chosen-stat");
            if (overview != null) overview.style.display = populate == null ? DisplayStyle.Flex : DisplayStyle.None;
            split.style.display = populate == null ? DisplayStyle.None : DisplayStyle.Flex;
            if (populate == null) return;
            list.Clear();
            firstButton = null;
            firstAction = null;
            selected = null;
            list.scrollOffset = Vector2.zero;
            populate();
            if (selected == null && firstButton != null) Select(firstButton, firstAction);
        }

        internal void Stat(string id, string label, string value, Action explain, bool first = false)
        {
            var button = new Button { name = "stat-row-" + id };
            button.AddToClassList("stat-choice");
            Label(button, label, "stat-name");
            Label(button, value, "stat-number");
            button.clicked += () => Select(button, explain);
            if (first) list.Insert(0, button);
            else list.Add(button);
            if (firstButton == null) { firstButton = button; firstAction = explain; }
            if (first) Select(button, explain);
        }

        private void Select(Button button, Action explain)
        {
            selected?.RemoveFromClassList("chosen-stat");
            selected = button;
            button.AddToClassList("chosen-stat");
            explanation.Clear();
            explanation.scrollOffset = Vector2.zero;
            explain();
        }

        internal void Result(string name, string value)
        {
            var heading = new VisualElement { name = "stat-result" };
            explanation.Add(heading);
            Label(heading, name, "stat-name");
            Label(heading, value, "stat-total").name = "stat-total";
        }

        internal void Factors(params (string title, string value)[] factors)
        {
            var line = new VisualElement { name = "stat-factors" };
            explanation.Add(line);
            foreach (var factor in factors)
            {
                if (factor.title == null) continue;
                var cell = new VisualElement();
                cell.AddToClassList("stat-factor");
                Label(cell, factor.title, "factor-title");
                Label(cell, factor.value, "factor-value");
                line.Add(cell);
            }
        }

        internal void Columns(string first, string middle, string value) =>
            Row(first, middle, value).AddToClassList("stat-columns");

        internal void Section(string title) => Label(explanation, title, "stat-caption");
        internal void Note(string text) => Label(explanation, text, "stat-note");

        internal VisualElement Row(string label, string middle, string value, VisualElement parent = null)
        {
            var row = new VisualElement();
            row.AddToClassList("stat-line");
            (parent ?? explanation.contentContainer).Add(row);
            Label(row, label, "stat-name");
            if (!string.IsNullOrEmpty(middle)) Label(row, middle, "stat-middle");
            Label(row, value, "stat-number");
            return row;
        }

        internal void Expand(string id, string title, string middle, string value, Action<VisualElement> build)
        {
            var line = new Button { name = "stat-input-" + id };
            line.AddToClassList("stat-line");
            line.AddToClassList("stat-drill");
            explanation.Add(line);
            var arrow = Label(line, "▶", "stat-arrow");
            Label(line, title, "stat-name");
            Label(line, middle, "stat-middle");
            Label(line, value, "stat-number");
            var inner = new VisualElement { name = "stat-source-" + id };
            inner.AddToClassList("stat-source");
            inner.style.display = DisplayStyle.None;
            explanation.Add(inner);
            line.clicked += () =>
            {
                bool open = inner.style.display.value == DisplayStyle.None;
                if (open && inner.childCount == 0) build(inner);
                inner.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
                arrow.text = open ? "▼" : "▶";
                line.EnableInClassList("stat-expanded", open);
                if (open) inner.schedule.Execute(() => explanation.ScrollTo(inner));
            };
        }

        internal void ContextChoice(string label, List<string> options, Action<int> changed)
        {
            var choice = new DropdownField(label, options, -1);
            choice.AddToClassList("stat-context");
            choice.RegisterValueChangedCallback(_ => changed(choice.index));
            explanation.Add(choice);
        }

        internal void ContextChanged(Action fill)
        {
            while (explanation.contentContainer.childCount > 0 &&
                !(explanation.contentContainer[explanation.contentContainer.childCount - 1] is DropdownField))
                explanation.contentContainer.RemoveAt(explanation.contentContainer.childCount - 1);
            fill();
        }
    }
}
