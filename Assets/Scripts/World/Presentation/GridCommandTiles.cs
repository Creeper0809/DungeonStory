using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // Reusable presentation only. Each button keeps its existing command handler.
    internal static class GridCommandTiles
    {
        internal enum Symbol { Draft, Cancel, Harvest, Work, Demolish, Repair }

        internal static Button Create(string name, string label, Symbol symbol, Action clicked)
        {
            var button = new Button(clicked) { name = name };
            button.AddToClassList("hud-owned");
            Decorate(button, label, symbol);
            return button;
        }

        internal static void Decorate(Button button, string label, Symbol symbol)
        {
            if (button.ClassListContains("command-tile")) { SetLabel(button, label); return; }
            button.text = "";
            button.AddToClassList("command-tile");
            button.Add(new Glyph(symbol));
            var caption = new Label(label) { pickingMode = PickingMode.Ignore };
            caption.AddToClassList("command-caption"); button.Add(caption);
        }

        internal static void SetLabel(Button button, string label) => button.Q<Label>(className: "command-caption").text = label;

        private sealed class Glyph : VisualElement
        {
            private readonly Symbol symbol;
            internal Glyph(Symbol symbol)
            {
                this.symbol = symbol; pickingMode = PickingMode.Ignore;
                AddToClassList("command-glyph"); generateVisualContent += Draw;
            }
            private void Draw(MeshGenerationContext context)
            {
                var pen = context.painter2D;
                pen.lineWidth = 3; pen.strokeColor = new Color(.78f, .81f, .72f);
                void Line(params Vector2[] points)
                {
                    pen.BeginPath(); pen.MoveTo(points[0]);
                    for (int i = 1; i < points.Length; i++) pen.LineTo(points[i]);
                    pen.Stroke();
                }
                void Box(float x, float y, float width, float height, Color color)
                {
                    pen.fillColor = color; pen.BeginPath(); pen.MoveTo(new Vector2(x,y));
                    pen.LineTo(new Vector2(x+width,y)); pen.LineTo(new Vector2(x+width,y+height));
                    pen.LineTo(new Vector2(x,y+height)); pen.ClosePath(); pen.Fill();
                }
                var iron = new Color(.66f,.72f,.72f); var wood = new Color(.62f,.47f,.28f);
                switch (symbol)
                {
                    case Symbol.Draft:
                        Line(new(7,31),new(29,9),new(32,5),new(27,8),new(5,30));
                        Line(new(10,22),new(17,29)); Line(new(8,5),new(31,28)); Line(new(22,26),new(29,19)); break;
                    case Symbol.Cancel:
                        pen.strokeColor = new Color(.82f,.40f,.32f); pen.lineWidth = 5;
                        Line(new(8,8),new(30,30)); Line(new(30,8),new(8,30)); break;
                    case Symbol.Harvest:
                        pen.strokeColor = wood; pen.lineWidth = 5; Line(new(9,32),new(25,10));
                        pen.strokeColor = iron; pen.lineWidth = 4; Line(new(8,11),new(17,6),new(25,8),new(32,15)); break;
                    case Symbol.Work:
                        Box(5,14,22,20,wood); Box(8,17,16,3,new Color(.37f,.28f,.19f));
                        pen.strokeColor=iron; Line(new(17,7),new(32,7),new(27,2)); Line(new(32,7),new(27,12)); break;
                    case Symbol.Demolish:
                        Box(8,25,8,9,wood); Box(18,25,12,9,iron); Box(18,15,8,8,wood);
                        pen.strokeColor=iron; pen.lineWidth=5; Line(new(7,24),new(24,5)); Line(new(18,3),new(30,13)); break;
                    case Symbol.Repair:
                        pen.strokeColor=iron; pen.lineWidth=5; Line(new(9,31),new(24,15));
                        Line(new(24,15),new(31,12),new(32,5)); Line(new(24,15),new(19,10),new(20,4)); break;
                }
            }
        }
    }
}
