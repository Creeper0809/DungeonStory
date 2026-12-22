using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // Keep the tab strip and its own scroll view outside the base inspector's viewport.
    internal sealed class GridInspectorExpansion : IDisposable
    {
        private readonly VisualElement hud, overview, inspector, strip;
        private bool visible, expanded;
        internal ScrollView Panel { get; }

        internal GridInspectorExpansion(VisualElement toolbar, VisualElement strip, string name)
        {
            this.strip = strip;
            hud = toolbar.parent;
            overview = hud.Q("colony-overview");
            Panel = new ScrollView(ScrollViewMode.Vertical)
            {
                name = name,
                mouseWheelScrollSize = 24,
                horizontalScrollerVisibility = ScrollerVisibility.Hidden,
                verticalScrollerVisibility = ScrollerVisibility.Auto
            };
            Panel.verticalScroller.AddToClassList("inspector-scrollbar");
            Panel.style.display = strip.style.display = DisplayStyle.None;
            inspector = toolbar.Q<ScrollView>("facility-controls");
            inspector.hierarchy.Add(Panel);
            inspector.hierarchy.Add(strip);
            inspector.RegisterCallback<GeometryChangedEvent>(FitOverview);
            Panel.RegisterCallback<GeometryChangedEvent>(FitOverview);
            strip.RegisterCallback<GeometryChangedEvent>(FitOverview);
            hud.RegisterCallback<GeometryChangedEvent>(FitOverview);
        }

        internal void SetVisible(bool show)
        {
            if (visible == show) return;
            visible = show;
            strip.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (show) FitOverview(null);
            else
            {
                ShowPage(false);
                overview.style.maxHeight = StyleKeyword.Null;
                overview.RemoveFromClassList("facility-expanded");
            }
        }

        internal void ShowPage(bool open)
        {
            Panel.scrollOffset = Vector2.zero;
            if (expanded == open) return;
            expanded = open;
            Panel.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
            FitOverview(null);
        }

        private void FitOverview(GeometryChangedEvent evt)
        {
            if (!visible) return;
            var edge = expanded ? Panel : strip;
            float room = edge.worldBound.yMin - overview.worldBound.yMin - 8f;
            if (!(room > 0)) return;
            overview.style.maxHeight = Mathf.Min(hud.layout.height * .62f, room);
            overview.EnableInClassList("facility-expanded", expanded);
        }

        public void Dispose()
        {
            SetVisible(false);
            hud.UnregisterCallback<GeometryChangedEvent>(FitOverview);
            inspector.UnregisterCallback<GeometryChangedEvent>(FitOverview);
            Panel.UnregisterCallback<GeometryChangedEvent>(FitOverview);
            strip.UnregisterCallback<GeometryChangedEvent>(FitOverview);
            Panel.RemoveFromHierarchy();
            strip.RemoveFromHierarchy();
        }
    }
}
