using System;
using System.Collections.Generic;
using DungeonStory.World.Navigation;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    // Selection overlay only. The three movement owners retain their paths and timing.
    internal sealed class SelectedCharacterPathView : IDisposable
    {
        private readonly GridWorldBehaviour host;
        private readonly GridFacilityView figures;
        private readonly List<TraversalStep> steps = new(64);
        private readonly GameObject drawing;
        private readonly LineRenderer line;
        private readonly Material material;

        internal SelectedCharacterPathView(GridWorldBehaviour host, GridFacilityView figures)
        {
            this.host = host; this.figures = figures;
            var shader = Resources.Load<Shader>("SelectedCharacterPath");
            if (shader == null) throw new InvalidOperationException("Missing SelectedCharacterPath shader.");
            material = new Material(shader) { name = "Selected character route" };
            drawing = new GameObject("Selected Character Path", typeof(LineRenderer));
            drawing.transform.SetParent(figures.transform, false);
            line = drawing.GetComponent<LineRenderer>();
            line.sharedMaterial = material;
            line.useWorldSpace = true; line.positionCount = 0;
            line.startColor = line.endColor = Color.white;
            line.shadowCastingMode = ShadowCastingMode.Off; line.receiveShadows = false;
            line.numCapVertices = line.numCornerVertices = 0;
        }

        internal void Draw(string actor, Vector2 position, float bodyHeight)
        {
            if (!host.World.TryCopyCharacterMovementPath(actor, steps) || steps.Count == 0) { Hide(); return; }
            int count = 0;
            // A portal has no intervening walkable line. Stop at its entrance.
            while (count < steps.Count && steps[count].Kind != TraversalKind.Portal) count++;
            if (count == 0) { Hide(); return; }
            line.enabled = true; line.positionCount = count + 1;
            var camera = Camera.main;
            float cellSize = host.Coordinates.CellWidth;
            line.widthMultiplier = Mathf.Max(cellSize / 32f,
                camera != null && camera.orthographic ? 2f * camera.orthographicSize / Mathf.Max(1, camera.pixelHeight) : 0);
            line.SetPosition(0, World(position));
            for (int i = 0; i < count; i++)
            {
                var cell = steps[i].To;
                line.SetPosition(i + 1, World(new Vector2(cell.X + .5f,
                    cell.Y + bodyHeight + figures.WalkingOffset(cell.X, cell.Y))));
            }
        }

        private Vector3 World(Vector2 point)
        {
            point.x = Mathf.Round(point.x * 64f) / 64f;
            point.y = Mathf.Round(point.y * 64f) / 64f;
            return host.Coordinates.CellToWorld.MultiplyPoint3x4(point) - host.Coordinates.Normal * .25f;
        }
        internal void Hide() { line.enabled = false; line.positionCount = 0; }
        public void Dispose() { UnityEngine.Object.Destroy(drawing); UnityEngine.Object.Destroy(material); }
    }
}
