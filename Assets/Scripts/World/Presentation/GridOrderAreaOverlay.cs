using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridOrderAreaOverlay : IDisposable
    {
        private const float Margin = 8;
        private readonly GridWorldBehaviour host;
        private readonly VisualElement root, toolbar, orders;
        private readonly VisualElement area = new() { name = "orders-area-preview", pickingMode = PickingMode.Ignore };
        private readonly Label label = new() { name = "orders-preview-summary", pickingMode = PickingMode.Ignore, enableRichText = false };
        private readonly List<CellCoord> cells = new();
        private readonly List<RectInt> footprints = new();
        private CellCoord first, last;
        private Vector2 origin, horizontal, vertical, pointer, labelPosition;
        private Rect viewport;
        private float labelBottom;
        private bool shown, cornersOnly;

        internal GridOrderAreaOverlay(VisualElement root, GridWorldBehaviour host)
        {
            this.host = host;
            this.root = root;
            toolbar = root.Q("toolbar");
            orders = toolbar.Q("orders-panel");
            area.style.position = Position.Absolute;
            area.style.left = area.style.right = area.style.top = area.style.bottom = 0;
            area.style.display = DisplayStyle.None;
            area.generateVisualContent += Draw;
            root.Insert(0, area);

            var style = label.style;
            style.position = Position.Absolute;
            style.left = style.top = 0;
            style.marginTop = style.marginBottom = style.marginLeft = style.marginRight = 0;
            style.paddingLeft = style.paddingRight = 10;
            style.paddingTop = style.paddingBottom = 7;
            style.borderLeftWidth = 3;
            style.borderLeftColor = (Color)new Color32(110, 225, 200, 255);
            style.backgroundColor = (Color)new Color32(19, 32, 36, 248);
            style.color = (Color)new Color32(255, 230, 163, 255);
            style.fontSize = 14;
            style.whiteSpace = WhiteSpace.Normal;
            style.display = DisplayStyle.None;
            label.RegisterCallback<GeometryChangedEvent>(OnLabelSize);
            root.Add(label);
        }

        internal void Show(CellCoord start, CellCoord end, IReadOnlyList<CellCoord> targets, string summary, bool onlyCorners,
            IReadOnlyList<RectInt> buildings = null)
        {
            if (root.panel == null) { Hide(); return; }
            var lower = new CellCoord(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y));
            var upper = new CellCoord(Math.Max(start.X, end.X), Math.Max(start.Y, end.Y));
            var offset = host.Selection.AreaOffset;
            var a = Project(lower.X, lower.Y, offset);
            var dx = Project(upper.X + 1, lower.Y, offset) - a;
            var dy = Project(lower.X, upper.Y + 1, offset) - a;
            var screen = host.WorldCamera.pixelRect;
            var topLeft = ToPanel(new Vector2(screen.xMin, screen.yMax));
            var bounds = new Rect(topLeft, ToPanel(new Vector2(screen.xMax, screen.yMin)) - topLeft);
            bool targetsChanged = !SameTargets(targets, buildings);
            if (targetsChanged)
            {
                cells.Clear();
                footprints.Clear();
                for (int i = 0; i < targets.Count; i++) cells.Add(targets[i]);
                if (buildings != null)
                    for (int i = 0; i < buildings.Count; i++) footprints.Add(buildings[i]);
            }
            if (!shown || cornersOnly != onlyCorners || targetsChanged || lower != first || upper != last || a != origin || dx != horizontal ||
                dy != vertical || bounds != viewport)
            {
                cornersOnly = onlyCorners;
                first = lower;
                last = upper;
                origin = a;
                horizontal = dx;
                vertical = dy;
                viewport = bounds;
                area.MarkDirtyRepaint();
            }

            if (!shown)
            {
                shown = true;
                area.style.display = DisplayStyle.Flex;
            }
            if (summary.Length == 0)
            {
                if (label.style.display.value != DisplayStyle.None)
                {
                    label.style.display = DisplayStyle.None;
                    label.text = string.Empty;
                }
                return;
            }
            pointer = ToPanel(host.Selection.PointerScreen);
            labelBottom = viewport.yMax;
            if (orders.resolvedStyle.display != DisplayStyle.None && orders.worldBound.height > 0)
                labelBottom = Mathf.Min(labelBottom, root.WorldToLocal(orders.worldBound).yMin);
            if (label.text != summary) label.text = summary;
            float maxWidth = Mathf.Clamp(viewport.width - 2 * Margin, 0, 360);
            if (label.style.maxWidth.value.value != maxWidth) label.style.maxWidth = maxWidth;
            if (label.style.display.value == DisplayStyle.None)
            {
                label.style.unityFont = toolbar.resolvedStyle.unityFont;
                label.style.display = DisplayStyle.Flex;
            }
            PlaceLabel(label.layout.size);
        }

        private Vector2 Project(int x, int y, Vector3 offset) =>
            ToPanel(host.WorldCamera.WorldToScreenPoint(host.Coordinates.GetCellOriginWorld(new CellCoord(x, y)) + offset));

        private Vector2 ToPanel(Vector2 point) => root.WorldToLocal(RuntimePanelUtils.ScreenToPanel(root.panel,
            new Vector2(point.x, host.Selection.PointerScreenHeight - point.y)));

        private bool SameTargets(IReadOnlyList<CellCoord> targets, IReadOnlyList<RectInt> buildings)
        {
            if (cells.Count != targets.Count || footprints.Count != (buildings?.Count ?? 0)) return false;
            for (int i = 0; i < footprints.Count; i++)
                if (!footprints[i].Equals(buildings[i])) return false;
            for (int i = 0; i < cells.Count; i++)
                if (cells[i] != targets[i]) return false;
            return true;
        }

        private void OnLabelSize(GeometryChangedEvent change) => PlaceLabel(change.newRect.size);

        private void PlaceLabel(Vector2 size)
        {
            if (!shown || !(size.x > 0 && size.y > 0)) return;
            const float gap = 18;
            float x = pointer.x + gap;
            float y = pointer.y + gap;
            if (x + size.x + Margin > viewport.xMax) x = pointer.x - gap - size.x;
            if (y + size.y + Margin > labelBottom) y = pointer.y - gap - size.y;
            var next = new Vector2(
                Mathf.Round(Mathf.Max(viewport.xMin + Margin, Mathf.Min(x, viewport.xMax - size.x - Margin))),
                Mathf.Round(Mathf.Max(viewport.yMin + Margin, Mathf.Min(y, labelBottom - size.y - Margin))));
            if (next == labelPosition) return;
            labelPosition = next;
            label.style.translate = new Translate(next.x, next.y, 0);
        }

        private void Draw(MeshGenerationContext context)
        {
            if (!shown) return;
            var pen = context.painter2D;
            if (!cornersOnly)
            {
                pen.BeginPath();
                pen.MoveTo(origin);
                pen.LineTo(origin + horizontal);
                pen.LineTo(origin + horizontal + vertical);
                pen.LineTo(origin + vertical);
                pen.ClosePath();
                pen.fillColor = new Color32(61, 206, 177, 34);
                pen.Fill();
                pen.lineWidth = 1.5f;
                pen.strokeColor = new Color32(112, 233, 209, 235);
                pen.Stroke();
            }

            // The orthographic grid shares both projected cell axes, even while zooming or panning.
            var dx = horizontal / (last.X - first.X + 1);
            var dy = vertical / (last.Y - first.Y + 1);
            var extent = new Vector2(Mathf.Abs(dx.x) + Mathf.Abs(dy.x), Mathf.Abs(dx.y) + Mathf.Abs(dy.y));
            float unit = Mathf.Min(dx.magnitude, dy.magnitude);
            var x = dx.normalized;
            var y = dy.normalized;
            float inset = Mathf.Min(4, unit * .14f);
            float length = Mathf.Min(10, unit * .22f);
            int pending = 0;
            foreach (var cell in cells) Frame(cell.X,cell.Y,1,1);
            foreach (var rect in footprints) Frame(rect.x,rect.y,rect.width,rect.height);
            if (pending > 0) StrokeCorners();

            void Frame(int left,int bottom,int width,int height)
            {
                var p = origin + dx * (left - first.X) + dy * (bottom - first.Y);
                var across = dx * width;
                var up = dy * height;
                var center = p + (across + up) * .5f;
                var size = width == 1 && height == 1 ? extent : new Vector2(
                    Mathf.Abs(across.x)+Mathf.Abs(up.x), Mathf.Abs(across.y)+Mathf.Abs(up.y));
                if (!viewport.Overlaps(new Rect(center - size * .5f, size))) return;
                if (pending == 0) pen.BeginPath();
                Corner(p, x, y);
                Corner(p + across, -x, y);
                Corner(p + across + up, -x, -y);
                Corner(p + up, x, -y);
                // Bound the tessellated path size when a zoomed-out drag covers thousands of cells.
                if (++pending == 128) StrokeCorners();
            }
            void Corner(Vector2 point, Vector2 along, Vector2 across)
            {
                point += (along + across) * inset;
                pen.MoveTo(point + along * length);
                pen.LineTo(point);
                pen.LineTo(point + across * length);
            }

            void StrokeCorners()
            {
                pen.lineWidth = Mathf.Clamp(unit * .05f, 1.4f, 2.5f) + 2;
                pen.strokeColor = new Color32(40, 30, 20, 200);
                pen.Stroke();
                pen.lineWidth -= 2;
                pen.strokeColor = new Color32(255, 215, 113, 255);
                pen.Stroke();
                pending = 0;
            }
        }

        internal void Hide()
        {
            if (!shown) return;
            shown = false;
            area.style.display = label.style.display = DisplayStyle.None;
            if (label.text.Length>0) label.text = string.Empty;
            cells.Clear();
            footprints.Clear();
        }

        public void Dispose()
        {
            area.generateVisualContent -= Draw;
            label.UnregisterCallback<GeometryChangedEvent>(OnLabelSize);
            area.RemoveFromHierarchy();
            label.RemoveFromHierarchy();
        }
    }
}
