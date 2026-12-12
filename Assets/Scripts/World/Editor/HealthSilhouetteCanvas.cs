using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    internal sealed class HealthSilhouetteCanvas : VisualElement
    {
        internal enum EditTool { Move, Insert, Delete, Draw }
        private readonly Action<Vector2[]> commit;
        private readonly List<Vector2> points = new();
        private IReadOnlyList<Vector2[]> background = Array.Empty<Vector2[]>();
        private Vector2[] outline = Array.Empty<Vector2>();
        private Vector2 size = new(128, 256);
        private int dragged = -1, selected = -1;
        internal EditTool Tool { get; set; }
        internal bool Snap { get; set; } = true;
        internal Vector2[] Points => points.ToArray();

        internal HealthSilhouetteCanvas(Action<Vector2[]> commit)
        {
            this.commit = commit; name = "silhouette-canvas"; focusable = true;
            generateVisualContent += Paint;
            RegisterCallback<PointerDownEvent>(Down);
            RegisterCallback<PointerMoveEvent>(Move);
            RegisterCallback<PointerUpEvent>(Up);
            RegisterCallback<PointerCaptureOutEvent>(_ => dragged = -1);
            RegisterCallback<GeometryChangedEvent>(_ => MarkDirtyRepaint());
        }

        internal void Load(Vector2 canvasSize, Vector2[] body, IReadOnlyList<Vector2[]> regions, Vector2[] edited)
        {
            size = canvasSize; outline = body; background = regions;
            points.Clear(); points.AddRange(edited); dragged = selected = -1; MarkDirtyRepaint();
        }

        internal Vector2 ToLocal(Vector2 point) => Origin + point * Scale;
        private float Scale => Mathf.Max(.01f, Mathf.Min((contentRect.width - 56) / size.x, (contentRect.height - 56) / size.y));
        private Vector2 Origin => (contentRect.size - size * Scale) * .5f;
        private Vector2 ToPoint(Vector2 local)
        {
            var point = (local - Origin) / Scale;
            if (Snap) point = new Vector2(Mathf.Round(point.x), Mathf.Round(point.y));
            return new Vector2(Mathf.Clamp(point.x, 0, size.x), Mathf.Clamp(point.y, 0, size.y));
        }

        private void Down(PointerDownEvent evt)
        {
            if (evt.button != 0) return;
            Focus(); var local = (Vector2)evt.localPosition;
            if (!new Rect(Origin, size * Scale).Contains(local)) return;
            var point = ToPoint(local);
            if (Tool == EditTool.Draw) { points.Add(point); selected = points.Count - 1; MarkDirtyRepaint(); }
            else if (Tool == EditTool.Insert)
            {
                int index = -1; float distance = 144;
                for (int i = 0; i < points.Count; i++)
                {
                    var a = ToLocal(points[i]); var b = ToLocal(points[(i + 1) % points.Count]);
                    var edge = b - a;
                    float t = Mathf.Clamp01(Vector2.Dot(local - a, edge) / Mathf.Max(.001f, edge.sqrMagnitude));
                    float d = (local - a - edge * t).sqrMagnitude;
                    if (d < distance) { index = i + 1; distance = d; point = ToPoint(a + edge * t); }
                }
                if (index >= 0) { points.Insert(index, point); commit(Points); }
            }
            else
            {
                int hit = -1; float distance = 100;
                for (int i = 0; i < points.Count; i++)
                {
                    float d = (local - ToLocal(points[i])).sqrMagnitude;
                    if (d < distance) { hit = i; distance = d; }
                }
                selected = hit;
                if (hit >= 0 && Tool == EditTool.Delete) { points.RemoveAt(hit); commit(Points); }
                else if (hit >= 0) { dragged = hit; this.CapturePointer(evt.pointerId); }
                MarkDirtyRepaint();
            }
            evt.StopPropagation();
        }

        private void Move(PointerMoveEvent evt)
        {
            if (dragged < 0 || !this.HasPointerCapture(evt.pointerId)) return;
            points[dragged] = ToPoint(evt.localPosition); MarkDirtyRepaint(); evt.StopPropagation();
        }

        private void Up(PointerUpEvent evt)
        {
            if (dragged < 0) return;
            points[dragged] = ToPoint(evt.localPosition); dragged = -1;
            this.ReleasePointer(evt.pointerId); commit(Points); evt.StopPropagation();
        }

        private void Paint(MeshGenerationContext context)
        {
            if (contentRect.width < 1 || contentRect.height < 1) return;
            var pen = context.painter2D; pen.lineWidth = 1; pen.lineJoin = LineJoin.Round;
            pen.strokeColor = new Color(.18f, .21f, .23f);
            float step = Mathf.Max(16, Mathf.Ceil(Mathf.Max(size.x, size.y) / 32));
            for (float x = 0; x <= size.x; x += step) Line(pen, new Vector2(x, 0), new Vector2(x, size.y));
            for (float y = 0; y <= size.y; y += step) Line(pen, new Vector2(0, y), new Vector2(size.x, y));
            foreach (var region in background)
                if (region.Length >= 3) { Path(pen, region, true); pen.fillColor = new Color(.24f, .29f, .32f); pen.Fill(); }
            if (outline.Length >= 3)
            { Path(pen, outline, true); pen.strokeColor = new Color(.8f, .84f, .83f); pen.Stroke(); }
            if (points.Count > 0)
            {
                Path(pen, points, Tool != EditTool.Draw);
                if (points.Count >= 3 && Tool != EditTool.Draw) { pen.fillColor = new Color(.22f, .62f, .77f, .6f); pen.Fill(); }
                pen.strokeColor = new Color(.45f, .85f, 1); pen.lineWidth = 2; pen.Stroke();
                for (int i = 0; i < points.Count; i++)
                {
                    pen.BeginPath(); pen.Arc(ToLocal(points[i]), i == selected ? 5 : 3.5f, Angle.Degrees(0), Angle.Degrees(360));
                    pen.fillColor = i == selected ? new Color(1, .8f, .25f) : Color.white; pen.Fill();
                }
            }
        }

        private void Line(Painter2D pen, Vector2 a, Vector2 b)
        { pen.BeginPath(); pen.MoveTo(ToLocal(a)); pen.LineTo(ToLocal(b)); pen.Stroke(); }
        private void Path(Painter2D pen, IReadOnlyList<Vector2> polygon, bool closed)
        {
            pen.BeginPath(); pen.MoveTo(ToLocal(polygon[0]));
            for (int i = 1; i < polygon.Count; i++) pen.LineTo(ToLocal(polygon[i]));
            if (closed) pen.ClosePath();
        }
    }
}
