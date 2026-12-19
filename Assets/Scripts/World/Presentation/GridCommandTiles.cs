using System;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // Reusable presentation only. Each button keeps its existing command handler.
    internal static class GridCommandTiles
    {
        internal enum Symbol { Draft, Cancel, Harvest, Work, Demolish, Upgrade, Repair }

        internal static Button Create(string name, string label, Symbol symbol, Action clicked)
            => Create(name, label, Key(symbol), clicked);

        internal static Button Create(string name, string label, string key, Action clicked, int size = 32)
        {
            var button = new Button(clicked) { name = name };
            button.AddToClassList("hud-owned");
            Decorate(button, label, key, size);
            return button;
        }

        internal static void Decorate(Button button, string label, Symbol symbol)
            => Decorate(button, label, Key(symbol));

        internal static void Decorate(Button button, string label, string key, int size = 32)
        {
            if (button.ClassListContains("command-tile"))
            {
                SetLabel(button, label);
                HudIcons.SetImage(button.Q<Image>(className: "command-glyph"), key);
                return;
            }
            button.text = "";
            button.AddToClassList("command-tile");
            var glyph = HudIcons.Image(key, size);
            glyph.AddToClassList("command-glyph");
            button.Add(glyph);
            var caption = new Label(label) { pickingMode = PickingMode.Ignore };
            caption.AddToClassList("command-caption"); button.Add(caption);
        }

        internal static void SetLabel(Button button, string label) => button.Q<Label>(className: "command-caption").text = label;

        private static string Key(Symbol symbol) => symbol switch
        {
            Symbol.Draft => "draft", Symbol.Cancel => "cancel", Symbol.Harvest => "harvest",
            Symbol.Work => "work", Symbol.Demolish => "demolish", Symbol.Upgrade => "upgrade",
            Symbol.Repair => "repair", _ => throw new ArgumentOutOfRangeException(nameof(symbol))
        };
    }
}
