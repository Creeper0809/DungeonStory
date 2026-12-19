using System;
using System.Collections.Generic;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // A stopped world stays untouched while the presentation plays out in real time.
    internal sealed class DemoEndingSequence : IDisposable
    {
        internal GridWorld World { get; }
        private readonly Camera camera;
        private readonly GridFacilityView facilities;
        private readonly string coreId;
        private readonly Vector3 origin, focus;
        private readonly float fromSize, toSize;
        private readonly List<(VisualElement element, StyleEnum<DisplayStyle> display)> hud = new();
        private readonly VisualElement frame = new(), heading = new(), choices = new() { name = "ending-choices" };
        private readonly VisualElement shade = new(), flash = new(), top = new(), bottom = new();
        private readonly Label summary;
        private readonly bool lost;
        private Button selected;
        private float elapsed;

        internal DemoEndingSequence(GridWorldBehaviour host, string id, VisualElement root, bool canRestart)
        {
            World = host.World;
            lost = World.DemoLost;
            if (!World.Facilities.TryGetSnapshot(id, out var node))
                throw new InvalidOperationException("종료 장면에 표시할 던전석 위치를 찾을 수 없습니다.");
            coreId = id;
            facilities = host.GetComponent<GridFacilityView>();
            camera = host.WorldCamera;
            origin = camera.transform.position;
            fromSize = camera.orthographicSize;
            var shape = node.Definition.ShapeAt(node.Rotation);
            var center = new Vector3(node.Cell.X + (shape.MaxX + 1) * .5f, node.Cell.Y + (shape.MaxY + 1) * .42f, -10f);
            focus = host.Coordinates.CellToWorld.MultiplyPoint3x4(center);
            toSize = Mathf.Max(2.65f, (shape.MaxY + 1) * .86f);

            foreach (var child in root.Children())
            {
                hud.Add((child, child.style.display));
                child.style.display = DisplayStyle.None;
            }
            frame.name = lost ? "core-fracture" : "demo-complete";
            frame.styleSheets.Add(Resources.Load<StyleSheet>("DemoRun"));
            frame.AddToClassList("demo-ending");
            frame.StretchToParentSize();
            frame.focusable = true;
            root.Add(frame);
            frame.Focus();
            shade.StretchToParentSize();
            shade.generateVisualContent += Vignette;
            frame.Add(shade);
            flash.StretchToParentSize();
            frame.Add(flash);
            foreach (var bar in new[] { top, bottom })
            {
                bar.style.position = Position.Absolute;
                bar.style.left = bar.style.right = 0;
                bar.style.backgroundColor = new Color(.018f,.012f,.035f);
                frame.Add(bar);
            }
            top.style.top = bottom.style.bottom = 0;

            var caption = new VisualElement { name = "ending-caption" };
            heading.name = "ending-heading";
            heading.Add(new VisualElement { name = "ending-left" });
            heading.Add(new Label(lost ? "패배" : "데모 완주") { name = "demo-result" });
            heading.Add(new VisualElement { name = "ending-right" });
            caption.Add(heading);
            string stage = World.Research.CurrentStage.Label;
            string stats = $"{stage}    ·    {World.Calendar.Minute / 1440 + 1}일차    ·    생존 주민 {World.Residents.EnrolledResidents.Count}명";
            if (!canRestart) stats += "\n시작 기록이 없어 같은 조건으로 다시 시작할 수 없습니다.";
            summary = new Label(stats) { name = "ending-summary", enableRichText = false };
            caption.Add(summary);
            frame.Add(caption);
            choices.SetEnabled(false);
            bottom.Add(choices);
        }

        internal Button AddChoice(string name, string label, Action action)
        {
            var button = new Button { name = name, text = label };
            button.clicked += () =>
            {
                if (frame.parent == null || !button.enabledInHierarchy) return;
                selected = button;
                action();
            };
            choices.Add(button);
            selected ??= button;
            return button;
        }

        internal void RestoreFocus() => selected.Focus();

        internal void Advance(float seconds)
        {
            float duration = lost ? 3f : 1.8f;
            if (elapsed >= duration) return;
            elapsed = Mathf.Min(duration, elapsed + Mathf.Min(seconds, .1f));
            float zoom = Mathf.SmoothStep(0, 1, elapsed / .8f);
            camera.orthographicSize = Mathf.Lerp(fromSize, toSize, zoom);
            camera.transform.position = Vector3.Lerp(origin, focus, zoom);
            if (lost) Fracture(elapsed);

            top.style.height = bottom.style.height = Length.Percent(8.5f * zoom);
            shade.style.opacity = zoom;
            float reveal = elapsed - (duration - 1.1f);
            float fade = Mathf.SmoothStep(0, 1, reveal / .75f);
            frame.style.backgroundColor = lost
                ? new Color(.034f, .014f, .065f, .34f * fade)
                : new Color(.06f, .035f, .045f, .21f * fade);
            heading.style.opacity = fade;
            heading.style.translate = new Translate(0, 10 * (1 - fade), 0);
            summary.style.opacity = Mathf.SmoothStep(0, 1, (reveal - .28f) / .6f);
            choices.style.opacity = Mathf.SmoothStep(0, 1, (reveal - .68f) / .42f);
            if (elapsed >= duration)
            {
                choices.SetEnabled(true);
                RestoreFocus();
            }
        }

        private void Fracture(float t)
        {
            float rupture = Mathf.Max(0, t - 1.1f);
            float shock = Mathf.Exp(-8f * rupture);
            float shake = t < 1.1f ? .032f * Mathf.InverseLerp(.55f, 1.1f, t) : .105f * shock;
            camera.orthographicSize += .24f * Mathf.SmoothStep(0, 1, rupture / .42f);
            camera.transform.position += shake * new Vector3(Mathf.Sin(t * 91), Mathf.Cos(t * 73), 0);
            facilities.SetCoreFracture(coreId, t);
            flash.style.backgroundColor = t < 1.1f
                ? new Color(.63f, .34f, .96f, .14f * Mathf.InverseLerp(.78f, 1.1f, t))
                : new Color(.985f, .84f, 1, .63f * shock);
        }

        private static void Vignette(MeshGenerationContext context)
        {
            const int segments = 40;
            Vector2 half = context.visualElement.contentRect.size * .5f;
            var mesh = context.Allocate(segments * 2, segments * 6);
            for (int i = 0; i < segments; i++)
            {
                float angle = i * (Mathf.PI * 2 / segments);
                Vector2 delta = new(half.x * Mathf.Cos(angle), half.y * Mathf.Sin(angle));
                mesh.SetNextVertex(new Vertex { position = half + delta * .3f, tint = new Color32(9, 4, 17, 0) });
                mesh.SetNextVertex(new Vertex { position = half + delta * 1.45f, tint = new Color32(9, 4, 17, 255) });
            }
            for (int i = 0; i < segments; i++)
            {
                int a = i * 2, b = (i + 1) % segments * 2;
                mesh.SetNextIndex((ushort)a); mesh.SetNextIndex((ushort)(a + 1)); mesh.SetNextIndex((ushort)b);
                mesh.SetNextIndex((ushort)b); mesh.SetNextIndex((ushort)(a + 1)); mesh.SetNextIndex((ushort)(b + 1));
            }
        }

        public void Dispose()
        {
            if (lost && facilities) facilities.ClearCoreFracture();
            frame.RemoveFromHierarchy();
            foreach (var entry in hud) entry.element.style.display = entry.display;
            hud.Clear();
        }
    }
}
