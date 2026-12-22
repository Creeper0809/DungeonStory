using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // One line per cell of the indexed sheet, in reading order. Additional names are
    // presentation aliases for item IDs and authored harvest groups.
    internal static class HudIcons
    {
        private const int Cell = 32;
        // Match the two-texel outline on the shared sheet at the 1280px reference width.
        private const int MinimumSize = Cell / 2;
        private static readonly Dictionary<string, (Texture2D Sheet, Rect Uv)> tiles = new(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> items = new(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> harvests = new(StringComparer.Ordinal);
        private static readonly HashSet<string> wornIcons = new(StringComparer.Ordinal);
        private static Texture2D sheet, stockSheet, gearSheet;

        private static void Load()
        {
            if (sheet && stockSheet && gearSheet) return;
            tiles.Clear();
            items.Clear();
            wornIcons.Clear();
            harvests.Clear();
            var hud = LoadSheet("HudIcons", "HudIconKeys");
            stockSheet = LoadSheet("StockIcons", "StockIconKeys");
            gearSheet = LoadSheet("GearIcons", "GearIconKeys");
            foreach (var keys in Resources.LoadAll<TextAsset>("EquipmentHUD"))
                LoadSheet("EquipmentHUD/" + keys.name + "-icons", "EquipmentHUD/" + keys.name, worn: true);
            sheet = hud;
        }

        internal static bool TryWornIcon(string item, out string icon)
        {
            Load();
            return items.TryGetValue(item, out icon) && wornIcons.Contains(icon);
        }

        private static Texture2D LoadSheet(string sheetName, string keysName, bool worn = false)
        {
            var texture = Resources.Load<Texture2D>(sheetName);
            var catalog = Resources.Load<TextAsset>(keysName);
            if (!texture || !catalog || texture.width % Cell != 0 || texture.height % Cell != 0)
                throw new InvalidOperationException("Missing or malformed HUD sheet or catalog: " + sheetName);
            int cols = texture.width / Cell, index = 0;
            foreach (string line in catalog.text.Split(new[] {'\r','\n'},StringSplitOptions.RemoveEmptyEntries))
            {
                var fields = line.Split(' ',StringSplitOptions.RemoveEmptyEntries);
                int x = index % cols * Cell;
                int y = texture.height - (index / cols + 1) * Cell;
                if (y < 0) throw new InvalidOperationException("HUD icon sheet is missing " + fields[0]);
                if (worn) wornIcons.Add(fields[0]);
                tiles.Add(fields[0], (texture, new Rect(Origin(x, texture.width), Origin(y, texture.height),
                    Cell / (float)texture.width, Cell / (float)texture.height)));
                for (int i=1;i<fields.Length;i++)
                {
                    string alias = fields[i];
                    if (alias.StartsWith("item/",StringComparison.Ordinal)) items.Add(alias.Substring(5),fields[0]);
                    else if (alias.StartsWith("order/",StringComparison.Ordinal)) harvests.Add(alias.Substring(6),fields[0]);
                    else throw new InvalidOperationException("Unknown HUD icon alias " + alias);
                }
                index++;
            }
            return texture;
        }

        // At half size each sample lands on a texel boundary. Break the tie consistently
        // across both triangles, keeping the UV rectangle inside the sheet.
        private static float Origin(int start, int extent)
        {
            const float bias = 1f / 64f;
            return (start + (start + Cell == extent ? -bias : bias)) / extent;
        }

        internal static string Item(string id) => Item(id, "crate");

        internal static string Item(string id, string defaultIcon)
        {
            Load();
            if (items.TryGetValue(id,out string key)) return key;
            if (id.StartsWith("ammo:",StringComparison.Ordinal)) return "reload";
            if (id.StartsWith("equipment-item:weapon:",StringComparison.Ordinal) || id.StartsWith("weapon:",StringComparison.Ordinal)) return "attack";
            if (id.StartsWith("equipment-item:",StringComparison.Ordinal)) return "equipment";
            if (id.StartsWith("item:medical",StringComparison.Ordinal)) return "medicine";
            return defaultIcon;
        }

        internal static string Harvest(string group)
        {
            Load();
            return harvests.TryGetValue(group,out string key) ? key : "harvest";
        }

        internal static Image Image(string key,int size)
        {
            var icon = new Image { pickingMode=PickingMode.Ignore, scaleMode=ScaleMode.ScaleToFit };
            icon.AddToClassList("hud-symbol");
            icon.style.width=icon.style.height=Math.Max(MinimumSize, size);
            icon.style.flexShrink=0;
            SetImage(icon,key);
            return icon;
        }

        internal static void SetImage(VisualElement element,string key)
        {
            Load();
            var icon=(Image)element;
            if (!tiles.TryGetValue(key,out var tile)) throw new ArgumentException("Missing HUD icon: " + key);
            if (icon.image == tile.Sheet && icon.userData is string shown && shown == key) return;
            icon.image=tile.Sheet;
            icon.uv=tile.Uv;
            icon.userData=key;
            // The texture is unchanged when switching cells on the same sheet.
            icon.MarkDirtyRepaint();
        }

        // A child Image turns a TextElement into a container and removes the caption
        // from its intrinsic size. Draw in the padding so text still drives layout.
        private sealed class InlineIcon
        {
            internal Texture2D Sheet;
            internal Rect Uv;
            internal int Size;

            internal void Draw(MeshGenerationContext context)
            {
                var mesh = context.Allocate(4, 6, Sheet);
                float top = Mathf.Round((context.visualElement.layout.height - Size) * .5f);
                void Corner(float x, float y, float u, float v) => mesh.SetNextVertex(new Vertex
                {
                    position = new Vector3(x, y, Vertex.nearZ),
                    tint = Color.white, uv = new Vector2(u, v)
                });
                Corner(5, top, Uv.xMin, Uv.yMax);
                Corner(5 + Size, top, Uv.xMax, Uv.yMax);
                Corner(5 + Size, top + Size, Uv.xMax, Uv.yMin);
                Corner(5, top + Size, Uv.xMin, Uv.yMin);
                mesh.SetNextIndex(0); mesh.SetNextIndex(1); mesh.SetNextIndex(2);
                mesh.SetNextIndex(2); mesh.SetNextIndex(3); mesh.SetNextIndex(0);
            }
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TextElement, InlineIcon> inline = new();

        internal static void Decorate(TextElement element, string key, int size)
        {
            size = Math.Max(MinimumSize, size);
            Load();
            if (!tiles.TryGetValue(key, out var tile)) throw new ArgumentException("Missing HUD icon: " + key);
            if (!inline.TryGetValue(element, out var icon))
            {
                icon = new InlineIcon();
                inline.Add(element, icon);
                element.generateVisualContent += icon.Draw;
            }
            if (icon.Size == size && icon.Sheet == tile.Sheet && icon.Uv == tile.Uv) return;
            icon.Sheet = tile.Sheet;
            icon.Uv = tile.Uv;
            icon.Size = size;
            element.style.paddingLeft = size + 10;
            element.MarkDirtyRepaint();
        }

        internal static void Apply(Button button, string key, bool keepText=false, int size=22)
        {
            if (keepText)
            {
                Decorate(button, key, size);
                return;
            }
            var glyph=button.Q<Image>(className:"hud-button-icon");
            if (glyph == null)
            {
                glyph=Image(key,size);
                glyph.AddToClassList("hud-button-icon");
                button.Add(glyph);
                button.AddToClassList("hud-icon-only");
                button.style.paddingLeft=button.style.paddingRight=2;
                button.style.alignItems=Align.Center;
                button.style.justifyContent=Justify.Center;
            }
            else SetImage(glyph,key);
            if (!string.IsNullOrEmpty(button.text))
            {
                if (string.IsNullOrEmpty(button.tooltip) || button.tooltip == glyph.tooltip) button.tooltip=button.text;
                glyph.tooltip=button.text;
                button.text=string.Empty;
            }
        }
    }
}
