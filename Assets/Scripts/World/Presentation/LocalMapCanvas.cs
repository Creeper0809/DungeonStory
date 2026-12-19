using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // UI coordinates point down, grid coordinates point up. Terrain, pins and hit tests
    // share this transform; panning the chart never pans the world camera.
    internal sealed class LocalMapCanvas : VisualElement
    {
        private readonly Image ground = new() { pickingMode = PickingMode.Ignore, scaleMode = ScaleMode.StretchToFill };
        private readonly VisualElement ink = new() { pickingMode = PickingMode.Ignore };
        private readonly LocalMapMarkers markers;
        private readonly bool overview;
        private readonly Action<Vector2> travel;
        private readonly Action<string> describe;
        private Vector2 center, span, origin, grab, initialCenter;
        private Rect camera;
        private float scale, zoom = 1;
        private int pointer = -1;
        private bool dragged;
        private int filters = ~0;

        internal LocalMapCanvas(LocalMapMarkers markers, Action<Vector2> travel = null, Action<string> describe = null)
        {
            this.markers = markers;
            this.travel = travel;
            this.describe = describe;
            overview = travel != null;
            name = overview ? "local-map-chart" : "local-map-viewport";
            style.overflow = Overflow.Hidden;
            ground.style.position = Position.Absolute;
            Add(ground);
            ink.StretchToParentSize();
            ink.generateVisualContent += Draw;
            Add(ink);
            RegisterCallback<GeometryChangedEvent>(_ => LayoutChart());
            RegisterCallback<WheelEvent>(e =>
            {
                if (e.delta.y != 0) Zoom(e.delta.y < 0 ? 1.35f : 1/1.35f,e.localMousePosition);
                e.StopPropagation();
            });
            if (!overview) return;
            RegisterCallback<PointerDownEvent>(Down);
            RegisterCallback<PointerMoveEvent>(Move);
            RegisterCallback<PointerUpEvent>(Up);
            RegisterCallback<PointerCaptureOutEvent>(_ => pointer = -1);
            RegisterCallback<PointerLeaveEvent>(_ => describe(null));
        }

        internal void Refresh(Texture2D map, int width, int height, Rect cameraArea, bool dirty)
        {
            bool resized = ground.image != map || span.x != width || span.y != height;
            if (resized)
            {
                span = new Vector2(width,height);
                ground.image = map;
                center = span * .5f;
            }
            bool moved = cameraArea != camera;
            camera = cameraArea;
            if (resized || (!overview && moved)) LayoutChart();
            if (moved || dirty) ink.MarkDirtyRepaint();
        }

        internal void SetLayer(LocalMapLayer layer, bool visible)
        {
            if (visible) filters |= (int)layer; else filters &= ~(int)layer;
            ink.MarkDirtyRepaint();
        }

        internal void Fit()
        {
            center = span * .5f;
            zoom = 1;
            LayoutChart();
        }

        internal void Zoom(float amount) => Zoom(amount,contentRect.size*.5f);
        private void Zoom(float amount, Vector2 anchor)
        {
            if (scale <= 0) return;
            var at = CellPoint(anchor);
            zoom = Mathf.Clamp(zoom*amount,overview ? 1 : .5f,overview ? 6 : 3);
            if (overview) center = at - Flip(anchor-contentRect.size*.5f)/Scale(contentRect.size);
            LayoutChart();
        }

        private float Scale(Vector2 size) => zoom * (overview
            ? Mathf.Min(size.x/span.x,size.y/span.y)
            : Mathf.Min(size.x/Mathf.Max(42,camera.width*1.7f),size.y/Mathf.Max(20,camera.height*1.7f)));

        private void LayoutChart()
        {
            Vector2 size = contentRect.size;
            if (!(size.x > 0 && size.y > 0 && span.x > 0 && span.y > 0)) return;
            scale = Scale(size);
            if (overview)
            {
                var half = Vector2.Min(span*.5f,size/(2*scale));
                center = Vector2.Max(half,Vector2.Min(center,span-half));
            }
            else center = camera.center;
            origin = size*.5f - Flip(center)*scale;
            ground.style.left = origin.x;
            ground.style.top = origin.y-span.y*scale;
            ground.style.width = span.x*scale;
            ground.style.height = span.y*scale;
            ink.MarkDirtyRepaint();
        }

        private static Vector2 Flip(Vector2 p) => new(p.x,-p.y);
        private Vector2 CellPoint(Vector2 p) => Flip(p-origin)/scale;
        private Vector2 Point(Vector2 cell) => origin+Flip(cell)*scale;
        private bool OnMap(Vector2 p) => p.x>=0 && p.x<span.x && p.y>=0 && p.y<span.y;

        private void Down(PointerDownEvent e)
        {
            if (e.button!=0 || scale<=0 || pointer!=-1) return;
            pointer = e.pointerId;
            initialCenter = center;
            grab = e.localPosition;
            dragged = false;
            this.CapturePointer(pointer);
            e.StopPropagation();
        }

        private void Move(PointerMoveEvent e)
        {
            if (scale<=0) return;
            Vector2 pos = e.localPosition;
            if (e.pointerId == pointer)
            {
                if ((pos-grab).sqrMagnitude>16) dragged = true;
                if (dragged)
                {
                    center = initialCenter-Flip(pos-grab)/scale;
                    LayoutChart();
                }
            }
            Vector2 cell = CellPoint(pos);
            describe(OnMap(cell) ? markers.Describe(cell,Mathf.Max(.65f,9/scale),filters) : null);
        }

        private void Up(PointerUpEvent e)
        {
            if (pointer != e.pointerId || e.button!=0) return;
            Vector2 pos = e.localPosition;
            var dest = CellPoint(pos);
            int id = pointer;
            pointer = -1;
            this.ReleasePointer(id);
            e.StopPropagation();
            if (!dragged && (pos-grab).sqrMagnitude<=16 && contentRect.Contains(pos) && OnMap(dest))
                travel(dest);
        }

        private void Draw(MeshGenerationContext context)
        {
            if (scale<=0) return;
            var pen = context.painter2D;
            var bounds = ink.contentRect;
            if (overview)
            {
                // A ten-cell grid also distinguishes the map from non-clickable margins.
                Vector2 min = Point(new Vector2(0,span.y)), max = Point(new Vector2(span.x,0));
                pen.BeginPath();
                for (int x=10; x<span.x; x+=10)
                {
                    var start = new Vector2(min.x+x*scale,min.y);
                    pen.MoveTo(start); pen.LineTo(new Vector2(start.x,max.y));
                }
                for (int y=10; y<span.y; y+=10)
                {
                    var start = new Vector2(min.x,max.y-y*scale);
                    pen.MoveTo(start); pen.LineTo(new Vector2(max.x,start.y));
                }
                pen.strokeColor = new Color32(135,175,176,24);
                pen.lineWidth = 1; pen.Stroke();
                pen.BeginPath();
                pen.MoveTo(min); pen.LineTo(new Vector2(max.x,min.y)); pen.LineTo(max);
                pen.LineTo(new Vector2(min.x,max.y)); pen.ClosePath();
                pen.strokeColor = new Color32(132,175,178,112); pen.Stroke();
            }
            var topLeft = Point(new Vector2(camera.xMin,camera.yMax));
            var size = camera.size*scale;
            if (size.sqrMagnitude>0)
            {
                pen.BeginPath();
                pen.MoveTo(topLeft); pen.LineTo(topLeft+Vector2.right*size.x);
                pen.LineTo(topLeft+size); pen.LineTo(topLeft+Vector2.up*size.y); pen.ClosePath();
                pen.strokeColor = new Color32(231,247,231,190); pen.lineWidth = 1.25f; pen.Stroke();
            }
            foreach (var pin in markers.Pins)
            {
                if (((int)pin.Layer & filters)==0) continue;
                Vector2 pos = Point(pin.Position);
                bool alert = pin.Kind==LocalPinKind.Hit || pin.Kind==LocalPinKind.Invader;
                if (!bounds.Contains(pos))
                {
                    if (alert) Direction(pen,pos,bounds,pin.Color);
                    continue;
                }
                float r = overview ? Mathf.Clamp(scale*.36f,3,6) : 2.75f;
                if (alert)
                {
                    pen.BeginPath();
                    pen.Arc(pos,r+4+1.5f*Mathf.Sin(Time.unscaledTime*6),Angle.Degrees(0),Angle.Degrees(360));
                    pen.lineWidth=2; pen.strokeColor=pin.Color; pen.Stroke();
                    if (pin.Kind==LocalPinKind.Hit) continue;
                }
                if (pin.Kind==LocalPinKind.Core) r+=2.5f;
                if (pin.Layer==LocalMapLayer.Resources) r*=.75f;
                pen.BeginPath();
                switch (pin.Kind)
                {
                    case LocalPinKind.Core:
                    case LocalPinKind.Ore:
                        pen.MoveTo(pos+Vector2.down*r*1.4f); pen.LineTo(pos+Vector2.right*r);
                        pen.LineTo(pos+Vector2.up*r*1.4f); pen.LineTo(pos+Vector2.left*r); pen.ClosePath();
                        break;
                    case LocalPinKind.Scout:
                    case LocalPinKind.Invader:
                        pen.MoveTo(pos+Vector2.down*r*1.5f); pen.LineTo(pos+new Vector2(r*1.3f,r));
                        pen.LineTo(pos+new Vector2(-r*1.3f,r)); pen.ClosePath();
                        break;
                    case LocalPinKind.Building:
                    case LocalPinKind.Work:
                        pen.MoveTo(pos-new Vector2(r,r)); pen.LineTo(pos+new Vector2(r,-r));
                        pen.LineTo(pos+new Vector2(r,r)); pen.LineTo(pos+new Vector2(-r,r)); pen.ClosePath();
                        break;
                    default:
                        pen.Arc(pos,r,Angle.Degrees(0),Angle.Degrees(360));
                        break;
                }
                pen.fillColor=pin.Color; pen.Fill();
                pen.lineWidth=1; pen.strokeColor=new Color32(13,22,25,235); pen.Stroke();
            }
        }

        private static void Direction(Painter2D pen, Vector2 point, Rect bounds, Color color)
        {
            Vector2 d = point-bounds.center;
            Vector2 tip = bounds.center + d*Mathf.Min((bounds.width*.5f-4)/Mathf.Max(.001f,Mathf.Abs(d.x)),
                (bounds.height*.5f-4)/Mathf.Max(.001f,Mathf.Abs(d.y)));
            Vector2 back = tip-d.normalized*10, side = Vector2.Perpendicular(d.normalized)*5;
            pen.BeginPath(); pen.MoveTo(tip); pen.LineTo(back+side); pen.LineTo(back-side);
            pen.ClosePath(); pen.fillColor=color; pen.Fill();
        }
    }
}
