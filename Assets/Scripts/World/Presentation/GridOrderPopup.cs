using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // Both views live above the toolbar so its scroll viewport never clips them.
    internal sealed class GridOrderPopup : IDisposable
    {
        private readonly VisualElement root;
        private readonly VisualElement layer=new() { name="orders-filter-layer" };
        private readonly VisualElement menu=new() { name="orders-filters" };
        private readonly ScrollView options=new(ScrollViewMode.Vertical) { name="orders-filter-list" };
        private readonly Label title=new(), selection=new();
        private readonly VisualElement tip=new() { name="orders-tooltip", pickingMode=PickingMode.Ignore };
        private readonly Label toolName=new(), explanation=new(), currentTargets=new();
        private readonly VisualElement mouseHints=new(), filterHint;
        private Button hovered;
        private IVisualElementScheduledItem pending;
        private Vector2 anchor;
        private int consumedFrame=-1;
        internal bool IsOpen => menu.style.display.value==DisplayStyle.Flex;
        internal bool BlocksPointer => IsOpen || consumedFrame==Time.frameCount;

        internal GridOrderPopup(VisualElement root)
        {
            this.root=root;
            var header=new VisualElement();
            header.AddToClassList("order-filter-header");
            var close=new Button(Close) { name="orders-filters-close", tooltip="닫기" };
            close.Add(HudIcons.Image("close",14));
            selection.AddToClassList("order-filter-count");
            header.Add(title); header.Add(selection); header.Add(close);
            menu.Add(header);
            options.horizontalScrollerVisibility=ScrollerVisibility.Hidden;
            menu.Add(options);
            layer.Add(menu);
            root.Add(layer);
            menu.style.display=layer.style.display=DisplayStyle.None;
            layer.RegisterCallback<PointerDownEvent>(OnBackdrop,TrickleDown.TrickleDown);
            root.RegisterCallback<KeyDownEvent>(OnKey,TrickleDown.TrickleDown);
            menu.RegisterCallback<GeometryChangedEvent>(Place);
            root.RegisterCallback<GeometryChangedEvent>(Place);

            toolName.AddToClassList("order-tip-title");
            explanation.AddToClassList("order-tip-description");
            currentTargets.AddToClassList("order-tip-targets");
            mouseHints.AddToClassList("order-tip-inputs");
            mouseHints.Add(InputHint("mouse-left","작업 지정",24));
            filterHint=InputHint("filter-idle","대상 필터",16);
            mouseHints.Add(filterHint);
            mouseHints.Add(InputHint("mouse-right","닫기",24));
            tip.Add(toolName); tip.Add(explanation); tip.Add(currentTargets); tip.Add(mouseHints);
            foreach (var child in tip.Query<VisualElement>().ToList()) child.pickingMode=PickingMode.Ignore;
            root.Add(tip);
            tip.style.display=DisplayStyle.None;
            tip.RegisterCallback<GeometryChangedEvent>(Place);
        }

        private static VisualElement InputHint(string key,string action,int size)
        {
            var group=new VisualElement();
            group.AddToClassList("order-mouse-hint");
            var icon=HudIcons.Image(key,size);
            icon.name="orders-"+key;
            group.Add(icon); group.Add(new Label(action));
            return group;
        }

        internal void Hover(Button button,string caption,string description,string targets,bool filters)
        {
            if (IsOpen || button==hovered) return;
            HideTip();
            hovered=button;
            toolName.text=caption;
            explanation.text=description;
            currentTargets.text=targets;
            currentTargets.style.display=string.IsNullOrEmpty(targets) ? DisplayStyle.None : DisplayStyle.Flex;
            mouseHints.style.display=button.enabledInHierarchy ? DisplayStyle.Flex : DisplayStyle.None;
            filterHint.style.display=filters ? DisplayStyle.Flex : DisplayStyle.None;
            pending=button.schedule.Execute(ShowTip).StartingIn(250);
        }

        private void ShowTip()
        {
            pending=null;
            if (hovered?.panel==null || IsOpen) return;
            tip.BringToFront();
            tip.style.display=DisplayStyle.Flex;
            Place(null);
        }

        internal void HideTip()
        {
            pending?.Pause();
            pending=null;
            hovered=null;
            tip.style.display=DisplayStyle.None;
        }

        internal void Open(Vector2 pointer,string caption)
        {
            HideTip();
            anchor=root.WorldToLocal(pointer);
            title.text=caption+" 대상";
            selection.text=string.Empty;
            options.Clear();
            layer.BringToFront();
            layer.style.display=menu.style.display=DisplayStyle.Flex;
            options.scrollOffset=Vector2.zero;
            Place(null);
        }

        internal void AddOption(string key,string caption,string icon,Action toggle)
        {
            var button=new Button(toggle) { name="orders-filter-"+key, userData=key };
            button.AddToClassList("order-filter-option");
            if (icon!=null) button.Add(HudIcons.Image(icon,20));
            var label=new Label(caption) { pickingMode=PickingMode.Ignore };
            button.Add(label);
            var box=new VisualElement { pickingMode=PickingMode.Ignore };
            box.AddToClassList("order-check-box");
            box.Add(HudIcons.Image("check",16));
            button.Add(box);
            options.Add(button);
        }

        internal void Refresh(System.Collections.Generic.HashSet<string> enabled,int count,bool multiple)
        {
            selection.text=multiple ? enabled.Count+" / "+count : string.Empty;
            foreach (var button in options.Children())
            {
                var key=(string)button.userData;
                bool all=key=="all";
                bool on=all ? enabled.Count==count : enabled.Contains(key);
                button.EnableInClassList("order-filter-on",on);
                if (all) button.tooltip=on ? "전체 해제" : "전체 선택";
            }
        }

        private void OnBackdrop(PointerDownEvent evt)
        {
            if (!IsOpen || (evt.button!=1 && menu.worldBound.Contains(evt.position))) return;
            Close();
            evt.StopPropagation();
        }
        private void OnKey(KeyDownEvent evt)
        {
            if (!IsOpen || evt.keyCode!=KeyCode.Escape) return;
            Close();
            evt.StopPropagation();
        }
        private void Place(GeometryChangedEvent evt)
        {
            var bounds=root.contentRect;
            if (IsOpen)
            {
                var pos=anchor;
                if (pos.x+menu.layout.width+16>bounds.xMax) pos.x-=menu.layout.width+10;
                else pos.x+=10;
                PlaceAbove(menu,pos,bounds);
            }
            else if (hovered!=null && tip.style.display.value==DisplayStyle.Flex)
            {
                var tile=root.WorldToLocal(hovered.worldBound);
                PlaceAbove(tip,tile.min,bounds);
            }
        }

        private static void PlaceAbove(VisualElement card,Vector2 point,Rect bounds)
        {
            var size=card.layout.size;
            if (!(size.x>0 && size.y>0)) return;
            float y=point.y-size.y-8;
            if (y<bounds.yMin+6) y=point.y+8;
            card.style.left=Mathf.Round(Mathf.Clamp(point.x,bounds.xMin+6,Mathf.Max(bounds.xMin+6,bounds.xMax-size.x-6)));
            card.style.top=Mathf.Round(Mathf.Clamp(y,bounds.yMin+6,Mathf.Max(bounds.yMin+6,bounds.yMax-size.y-6)));
        }

        internal void Close()
        {
            HideTip();
            if (!IsOpen) return;
            consumedFrame=Time.frameCount;
            menu.style.display=layer.style.display=DisplayStyle.None;
            options.Clear();
        }
        public void Dispose()
        {
            Close();
            root.UnregisterCallback<KeyDownEvent>(OnKey,TrickleDown.TrickleDown);
            root.UnregisterCallback<GeometryChangedEvent>(Place);
            layer.RemoveFromHierarchy();
            tip.RemoveFromHierarchy();
        }
    }
}
