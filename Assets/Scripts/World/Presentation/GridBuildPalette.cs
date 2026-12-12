using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridBuildPalette
    {
        private readonly GridWorldBehaviour host;
        private readonly VisualElement categories, tiles;
        private readonly Dictionary<string, (Button button, string category)> entries = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> categoryButtons = new(StringComparer.Ordinal);
        private readonly Action<string> select;
        private string category = "전체";
        internal GridBuildPalette(GridWorldBehaviour host, VisualElement root, Action<string> select)
        {
            this.host = host; this.select = select;
            categories = root.Q("build-categories"); tiles = root.Q("build-tiles");
            categories.Clear(); tiles.Clear();
            AddCategory("전체");
            foreach (var definition in host.World.Facilities.Definitions)
            {
                string id = definition.Id;
                // The palette offers authored content. The sandbox keeps its legacy prototype dropdown.
                if (!host.Definition.Content.TryReadConstructionLabel(id, out var label, out var group)) continue;
                if (!categoryButtons.ContainsKey(group)) AddCategory(group);
                var button = new Button(() => select(id)) { name = "build-" + id, text = label };
                button.AddToClassList("build-tile"); button.AddToClassList("hud-owned");
                entries.Add(id, (button, group)); tiles.Add(button);
            }
            Refresh(null);
        }
        private void AddCategory(string id)
        {
            var button = new Button(() => { category = id; Refresh(null); }) { text = id };
            button.AddToClassList("build-category"); button.AddToClassList("hud-owned"); categories.Add(button); categoryButtons.Add(id, button);
        }
        internal void Refresh(string selected)
        {
            foreach (var entry in entries)
            {
                var button = entry.Value.button;
                button.style.display = category == "전체" || category == entry.Value.category ? DisplayStyle.Flex : DisplayStyle.None;
                bool unlocked = host.World.Facilities.IsConstructionUnlocked(entry.Key);
                button.SetEnabled(unlocked); button.tooltip = unlocked ? button.text : "연구 필요";
                button.EnableInClassList("build-selected", entry.Key == selected);
            }
            foreach (var entry in categoryButtons) entry.Value.EnableInClassList("tab-selected", entry.Key == category);
        }
    }
}
