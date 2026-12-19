using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // The ghost has no occupants, inventory, world registration or hit targets.
    internal sealed class GridPlacementPreview : IDisposable
    {
        private readonly GridWorldBehaviour host;
        private readonly GridFacilityView facilities;
        private readonly VisualElement root, layer, outline;
        private readonly Image body, front;
        private readonly HashSet<CellCoord> occupied = new();
        private Footprint shape;
        private Vector2 origin, right, up, spriteCorner;
        private FacilityArtCatalogSO.Entry picture;
        private int facing;
        private Color32 accent;
        private bool visible, allowed;

        internal GridPlacementPreview(VisualElement root, GridWorldBehaviour host, GridFacilityView facilities)
        {
            this.root = root;
            this.host = host;
            this.facilities = facilities;
            layer = Surface("build-placement");
            layer.style.display = DisplayStyle.None;
            root.Insert(0, layer);
            body = AddImage("build-ghost-body");
            front = AddImage("build-ghost-front");
            outline = Surface("build-footprint");
            outline.generateVisualContent += Draw;
            layer.Add(outline);
        }

        private static VisualElement Surface(string name)
        {
            var surface = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            surface.style.position = Position.Absolute;
            surface.style.left = surface.style.top = surface.style.right = surface.style.bottom = 0;
            return surface;
        }

        private Image AddImage(string name)
        {
            var image = new Image { name = name, pickingMode = PickingMode.Ignore, scaleMode = ScaleMode.StretchToFill };
            image.style.position = Position.Absolute;
            layer.Add(image);
            return image;
        }

        private Vector2 Project(Vector2 position)
        {
            var world = host.Coordinates.CellToWorld.MultiplyPoint3x4(position);
            var point = host.WorldCamera.WorldToScreenPoint(world);
            return root.WorldToLocal(RuntimePanelUtils.ScreenToPanel(root.panel,
                new Vector2(point.x, host.Selection.PointerScreenHeight - point.y)));
        }

        internal void Show(FacilityDefinition definition, CellCoord cell, int rotation, bool valid)
        {
            var footprint = definition.ShapeAt(rotation);
            var art = facilities.PlacementArt(definition.Id, cell, footprint, out var foot);
            var anchor = new Vector2(cell.X, foot.y);
            var next = Project(anchor);
            var stepX = Project(anchor + Vector2.right) - next;
            var stepY = Project(anchor + Vector2.up) - next;
            var corner = art == null ? foot : foot + art.MountOffset - art.FloorPixel / art.PixelsPerCell;
            if (visible && allowed == valid && shape == footprint && facing == rotation && picture == art &&
                origin == next && right == stepX && up == stepY && spriteCorner == corner) return;
            if (shape != footprint)
            {
                occupied.Clear();
                for (int i = 0; i < footprint.Count; i++) occupied.Add(footprint.GetOffset(i));
                shape = footprint;
            }
            visible = true;
            layer.style.display = DisplayStyle.Flex;
            allowed = valid;
            origin = next;
            right = stepX;
            up = stepY;
            facing = rotation;
            picture = art;
            spriteCorner = corner;
            accent = valid ? new Color32(126, 242, 160, 255) : new Color32(255, 103, 92, 255);
            outline.MarkDirtyRepaint();

            // The finished sprite stays upright. Rotation changes the occupied cells and ports.
            var lowerLeft = origin + right * (corner.x - anchor.x) + up * (corner.y - anchor.y);
            DrawLayer(body, art?.Body == art?.Foreground ? null : art?.Body);
            DrawLayer(front, art?.Foreground);

            void DrawLayer(Image image, Sprite sprite)
            {
                if (!sprite)
                {
                    if (image.sprite) image.sprite = null;
                    return;
                }
                if (image.sprite != sprite) image.sprite = sprite;
                image.tintColor = valid ? new Color32(149, 255, 178, 209) : new Color32(255, 114, 105, 207);
                var size = sprite.rect.size / art.PixelsPerCell;
                image.style.left = lowerLeft.x;
                image.style.top = lowerLeft.y + up.y * size.y;
                image.style.width = right.x * size.x;
                image.style.height = -up.y * size.y;
            }
        }

        private void Draw(MeshGenerationContext context)
        {
            if (!visible) return;
            var pen = context.painter2D;
            // Touching subpaths in one Fill can leave triangular holes in the preview.
            pen.fillColor = new Color32(accent.r, accent.g, accent.b, 45);
            if (shape.Count == (shape.MaxX + 1) * (shape.MaxY + 1))
                Fill(origin, right * (shape.MaxX + 1), up * (shape.MaxY + 1));
            else
                foreach (var offset in occupied)
                    Fill(origin + right * offset.X + up * offset.Y, right, up);

            void Fill(Vector2 start, Vector2 width, Vector2 height)
            {
                pen.BeginPath();
                pen.MoveTo(start);
                pen.LineTo(start + width);
                pen.LineTo(start + width + height);
                pen.LineTo(start + height);
                pen.ClosePath();
                pen.Fill();
            }

            // Stroke only exposed edges, including notches in non-rectangular plans.
            pen.BeginPath();
            foreach (var offset in occupied)
            {
                var start = origin + right * offset.X + up * offset.Y;
                if (!occupied.Contains(new CellCoord(offset.X, offset.Y - 1))) Edge(start, start + right);
                if (!occupied.Contains(new CellCoord(offset.X + 1, offset.Y))) Edge(start + right, start + right + up);
                if (!occupied.Contains(new CellCoord(offset.X, offset.Y + 1))) Edge(start + right + up, start + up);
                if (!occupied.Contains(new CellCoord(offset.X - 1, offset.Y))) Edge(start + up, start);
            }
            pen.strokeColor = new Color32(14, 22, 24, 196);
            pen.lineWidth = 2.5f;
            pen.Stroke();
            pen.strokeColor = accent;
            pen.lineWidth = 1.25f;
            pen.Stroke();

            void Edge(Vector2 a, Vector2 b)
            {
                pen.MoveTo(a);
                pen.LineTo(b);
            }

            var halfWidth = right * ((shape.MaxX + 1) * .5f);
            var halfHeight = up * ((shape.MaxY + 1) * .5f);
            var edge = facing switch { 0 => halfWidth, 1 => halfHeight, 2 => -halfWidth, _ => -halfHeight };
            var direction = edge.normalized;
            var side = new Vector2(-direction.y, direction.x);
            var point = origin + halfWidth + halfHeight + edge + direction * 10;
            pen.BeginPath();
            pen.MoveTo(point - direction * 6 + side * 5);
            pen.LineTo(point);
            pen.LineTo(point - direction * 6 - side * 5);
            pen.lineWidth = 5;
            pen.strokeColor = new Color32(14, 22, 24, 240);
            pen.Stroke();
            pen.lineWidth = 2.5f;
            pen.strokeColor = accent;
            pen.Stroke();
        }

        internal void Hide()
        {
            if (!visible) return;
            layer.style.display = DisplayStyle.None;
            visible = false;
            shape = null;
            picture = null;
        }

        public void Dispose()
        {
            outline.generateVisualContent -= Draw;
            layer.RemoveFromHierarchy();
        }
    }
}
