using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class LocalMapGlyph : VisualElement
    {
        private readonly Image symbol;
        private string icon, highlightedIcon;

        internal LocalMapGlyph(string key)
        {
            pickingMode=PickingMode.Ignore;
            AddToClassList("map-glyph");
            icon=key;
            symbol=HudIcons.Image(key,24);
            symbol.style.width=symbol.style.height=Length.Percent(100);
            Add(symbol);
        }

        internal void SetIcon(string key, bool highlighted)
        {
            icon = key;
            highlightedIcon = null;
            SetHighlighted(highlighted);
        }

        internal void SetHighlighted(bool highlighted)
        {
            if (highlighted) highlightedIcon ??= icon + "-hover";
            HudIcons.SetImage(symbol, highlighted ? highlightedIcon : icon);
        }
    }
}
