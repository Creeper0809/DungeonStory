using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridBuildPalette
    {
        private readonly GridWorldBehaviour host;
        private readonly VisualElement toolbar, categories, tiles;
        private readonly ScrollView scroll;
        private readonly Dictionary<string, (Button button, string category, Button quick)> entries = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> categoryButtons = new(StringComparer.Ordinal);
        private readonly GridBuildMaterials materials;
        private readonly Dictionary<string, FacilityArtCatalogSO.Entry> pictures;
        internal Sprite Illustration(string id) => pictures != null && pictures.TryGetValue(id, out var picture) ? picture.Body : null;
        private GridWorld unlockWorld;
        private int unlockRevision = -1;
        private string category = "전체";
        private VisualElement dock;
        private int columns;
        internal string MaterialId => materials.SelectedId;
        internal Industry.FacilityDefinition Placement => materials.Placement;

        internal GridBuildPalette(GridWorldBehaviour host, VisualElement root, Action<string> select)
        {
            this.host = host;
            toolbar = root;
            materials = new GridBuildMaterials(host, root, select);
            categories = root.Q("build-categories");
            tiles = root.Q("build-tiles");
            scroll = root.Q<ScrollView>("build-scroll");
            categories.Clear(); tiles.Clear();
            var artwork = Resources.Load<FacilityArtCatalogSO>("FacilityArtCatalog");
            pictures = artwork ? artwork.Compile() : null;
            AddCategory("전체");
            foreach (var definition in host.World.Facilities.Definitions)
            {
                string id = definition.Id;
                if (!host.Definition.Content.TryReadConstructionLabel(id, out var label, out var group)) continue;
                if (!categoryButtons.ContainsKey(group)) AddCategory(group);
                var button = new Button(() => { materials.CloseMenus(); select(id); }) { name = "build-" + id, tooltip = label };
                button.AddToClassList("build-tile"); button.AddToClassList("hud-owned");
                if (Illustration(id) is Sprite sprite)
                {
                    var image = new Image { sprite = sprite, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
                    image.AddToClassList("build-preview");
                    button.Add(image);
                }
                var caption = new Label(label) { pickingMode = PickingMode.Ignore, enableRichText = false };
                caption.AddToClassList("build-caption"); button.Add(caption);
                caption.RegisterCallback<GeometryChangedEvent>(_ => button.EnableInClassList("hud-hint", caption.isElided));
                Button quick = null;
                if (definition.MaterialChoices.Count > 1)
                {
                    quick = new Button(() => materials.ToggleQuick(button)) { name = "build-quick-" + id, tooltip = "재질 변경  ·  Shift + 휠" };
                    quick.AddToClassList("hud-owned"); quick.AddToClassList("build-quick");
                    quick.Add(HudIcons.Image(HudIcons.Item(definition.FrameMaterialId), 16));
                    quick.Add(GridBuildMaterials.Caret());
                }
                entries.Add(id, (button, group, quick));
                tiles.Add(button);
            }
            Refresh(null);
        }

        // DemoGameEntry enables the gameplay HUD after the sandbox toolbar has bound.
        private void MountDock()
        {
            dock = new VisualElement { name = "build-dock", pickingMode = PickingMode.Ignore };
            var rail = new VisualElement { name = "build-rail" };
            toolbar.Add(dock);
            dock.Add(rail);
            dock.Add(scroll);
            materials.Mount(rail, dock);
            rail.Add(categories);
            // Keep the authored order within each group, including newly unlocked blueprints.
            foreach (var entry in entries.Values.OrderBy(e => e.category switch
                     { "생산" => 0, "생활" => 1, "구조" => 2, "장식" => 4, _ => 3 }))
            {
                var cell = new VisualElement();
                cell.AddToClassList("build-cell");
                // The sandbox filters individual buttons. The dock filters the entire cell.
                entry.button.style.display = StyleKeyword.Null;
                cell.Add(entry.button);
                if (entry.quick != null) cell.Add(entry.quick);
                tiles.Add(cell);
            }
            scroll.mouseWheelScrollSize = 68;
            scroll.verticalScroller.AddToClassList("inspector-scrollbar");
            scroll.verticalScroller.valueChanged += _ => materials.CloseMenus();
            scroll.RegisterCallback<WheelEvent>(evt =>
            {
                if (!evt.shiftKey || evt.delta.y == 0 || !Cycle(-evt.delta.y, evt.mousePosition)) return;
                evt.StopImmediatePropagation();
            }, TrickleDown.TrickleDown);
            tiles.RegisterCallback<GeometryChangedEvent>(evt =>
            {
                if (evt.newRect.width <= 0) return;
                int count = Mathf.Clamp(Mathf.FloorToInt(evt.newRect.width / 81), 1, 10);
                if (count == columns) return;
                columns = count;
                foreach (var cell in tiles.Children()) cell.style.width = Length.Percent(99.99f / count);
            });
            int position = 0;
            foreach (var name in new[] { "전체", "생활", "의료", "생산", "연구", "구조", "방어", "전력", "급수", "물류", "자원", "조명", "장식", "영업", "기타" })
                if (categoryButtons.TryGetValue(name, out var button))
                {
                    button.RemoveFromHierarchy();
                    categories.Insert(position++, button);
                }
            categoryButtons["전체"].AddToClassList("build-all");
        }

        private void AddCategory(string id)
        {
            var button = new Button(() =>
            {
                category = id;
                materials.CloseMenus();
                scroll.scrollOffset = Vector2.zero;
                Refresh(materials.BlueprintId, true);
            }) { text = id };
            button.AddToClassList("build-category"); button.AddToClassList("hud-owned");
            categories.Add(button); categoryButtons.Add(id, button);
        }

        internal void Refresh(string selected, bool filterChanged = false)
        {
            bool mount = dock == null && toolbar.parent.ClassListContains("play-hud");
            if (mount) MountDock();
            bool changed = unlockWorld != host.World || unlockRevision != host.World.Research.KnowledgeRevision;
            if (!mount && !changed && !filterChanged && materials.BlueprintId == selected) return;
            unlockWorld = host.World;
            unlockRevision = unlockWorld.Research.KnowledgeRevision;
            materials.Refresh(selected, mount || changed);
            if (changed || mount)
            {
                foreach (var group in categoryButtons.Values) group.SetEnabled(false);
                foreach (var entry in entries)
                {
                    bool unlocked = unlockWorld.Facilities.IsConstructionUnlocked(entry.Key);
                    entry.Value.button.SetEnabled(unlocked);
                    if (unlocked) categoryButtons[entry.Value.category].SetEnabled(true);
                }
                categoryButtons["전체"].SetEnabled(true);
                if (!categoryButtons[category].enabledSelf) category = "전체";
            }
            foreach (var entry in entries)
            {
                var (button, group, quick) = entry.Value;
                bool visible = button.enabledSelf && (category == "전체" || category == group);
                var cell = dock == null ? button : button.parent;
                cell.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
                bool current = entry.Key == selected && visible;
                button.EnableInClassList("build-selected", current);
                if (quick == null || dock == null) continue;
                quick.style.display = current ? DisplayStyle.Flex : DisplayStyle.None;
                if (current) materials.BindQuickIcon(quick.Q<Image>());
            }
            foreach (var entry in categoryButtons) entry.Value.EnableInClassList("tab-selected", entry.Key == category);
        }

        internal bool Cycle(float delta, Vector2 panelPoint) => dock != null && materials.Cycle(delta, panelPoint);
        internal bool Dismiss() => materials.CloseMenus() || materials.Collapse();
        internal void ResetPanels() { materials.CloseMenus(); materials.Collapse(); }
        internal bool CloseMenus() => materials.CloseMenus();

        internal static string ConstructionUnlockReason(GridWorld world, string definitionId)
        {
            if (world.Facilities.IsConstructionUnlocked(definitionId)) return string.Empty;
            var alternatives = new List<string>();
            foreach (var project in world.Research.Projects)
            {
                foreach (var facility in project.Facilities)
                {
                    if (facility != definitionId) continue;
                    var stage = world.Research.FindUpgradeStage(project.Id);
                    alternatives.Add(stage != null ? stage.Label : project.Label + " 연구");
                    break;
                }
            }
            return alternatives.Count > 0 ? string.Join(" 또는 ", alternatives) + " 필요" : "해금 조건 확인 불가";
        }
    }
}
