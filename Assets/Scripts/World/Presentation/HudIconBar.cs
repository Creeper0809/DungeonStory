using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal interface IHudHint
    {
        string ReadHint();
    }

    internal sealed class HudIconBar : IDisposable
    {
        private readonly VisualElement root;
        private readonly Label hint = new() { name="hud-icon-tip", pickingMode=PickingMode.Ignore, enableRichText=false };
        private VisualElement current;

        internal HudIconBar(VisualElement document,VisualElement toolbar)
        {
            root=document;

            foreach (var id in new[] { "pause", "speed1", "speed3", "speed4" })
                HudIcons.Apply(toolbar.Q<Button>(id),"time-"+id,false,23);
            HudIcons.Apply(toolbar.Q<Button>("save"),"save",true,16);
            HudIcons.Apply(toolbar.Q<Button>("load"),"load",true,16);
            hint.style.display=DisplayStyle.None;
            root.Add(hint);
            root.RegisterCallback<PointerOverEvent>(OnOver,TrickleDown.TrickleDown);
            root.RegisterCallback<PointerOutEvent>(OnOut,TrickleDown.TrickleDown);
            root.RegisterCallback<FocusInEvent>(OnFocus);
            root.RegisterCallback<FocusOutEvent>(OnBlur);
        }

        private void OnOver(PointerOverEvent evt) => Show(evt.target as VisualElement);
        private void OnOut(PointerOutEvent evt) => Hide();
        private void OnFocus(FocusInEvent evt) => Show(evt.target as VisualElement);
        private void OnBlur(FocusOutEvent evt) => Hide();

        private void Show(VisualElement target)
        {
            for (; target!=null && target!=root; target=target.parent)
            {
                if (!target.ClassListContains("hud-icon-only") && !target.ClassListContains("hud-hint")) continue;
                var message = target is IHudHint dynamicHint ? dynamicHint.ReadHint() : target.tooltip;
                if (string.IsNullOrEmpty(message)) break;
                current=target;
                var rect=root.WorldToLocal(target.worldBound);
                hint.text=message;
                hint.style.display=DisplayStyle.Flex;
                hint.BringToFront();
                for (var group=target.parent; group!=null && group!=root; group=group.parent)
                {
                    if (group.ClassListContains("hud-hint-right"))
                    {
                        var edge = root.WorldToLocal(group.worldBound).xMax + 18f;
                        if (edge + hint.resolvedStyle.maxWidth.value <= root.layout.width)
                        {
                            hint.style.right = StyleKeyword.Auto;
                            hint.style.left = edge;
                            bool below = rect.center.y < root.layout.height * .5f;
                            hint.style.top = below ? new StyleLength(rect.yMin) : StyleKeyword.Auto;
                            hint.style.bottom = below ? StyleKeyword.Auto : new StyleLength(root.layout.height - rect.yMax);
                            return;
                        }
                    }
                    if (!group.ClassListContains("hud-hint-above")) continue;
                    var bounds=root.WorldToLocal(group.worldBound);
                    if (bounds.yMin>=45f)
                    {
                        hint.style.right=StyleKeyword.Auto;
                        hint.style.left=Mathf.Max(5,bounds.xMin);
                        hint.style.top=StyleKeyword.Auto;
                        hint.style.bottom=root.layout.height-bounds.yMin+5;
                        return;
                    }
                    break;
                }
                if (rect.center.x < root.layout.width*.5f)
                {
                    hint.style.right=StyleKeyword.Auto;
                    hint.style.left=Mathf.Max(5,rect.xMin);
                }
                else
                {
                    hint.style.left=StyleKeyword.Auto;
                    hint.style.right=Mathf.Max(5,root.layout.width-rect.xMax);
                }
                if (rect.center.y < root.layout.height*.5f)
                {
                    hint.style.bottom=StyleKeyword.Auto;
                    hint.style.top=rect.yMax+5;
                }
                else
                {
                    hint.style.top=StyleKeyword.Auto;
                    hint.style.bottom=root.layout.height-rect.yMin+5;
                }
                return;
            }
            Hide();
        }

        private void Hide()
        {
            if (current==null) return;
            current=null;
            hint.style.display=DisplayStyle.None;
        }

        public void Dispose()
        {
            root.UnregisterCallback<PointerOverEvent>(OnOver,TrickleDown.TrickleDown);
            root.UnregisterCallback<PointerOutEvent>(OnOut,TrickleDown.TrickleDown);
            root.UnregisterCallback<FocusInEvent>(OnFocus);
            root.UnregisterCallback<FocusOutEvent>(OnBlur);
            hint.RemoveFromHierarchy();
        }
    }
}
