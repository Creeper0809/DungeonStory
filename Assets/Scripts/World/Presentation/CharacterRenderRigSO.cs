using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Appearance/Character Render Rig")]
    public sealed class CharacterRenderRigSO : ScriptableObject
    {
        [Serializable]
        private sealed class BodyPiece
        {
            [SerializeField] private BodySlotSO slot;
            [SerializeField] private Sprite sprite;
            [SerializeField] private Vector2 position;
            [SerializeField] private Vector2 scale = Vector2.one;
            [SerializeField] private int band;
            internal RigPiece Compile(BodyPlanSO body, string owner, int index)
            {
                RequireSlot(body, slot, owner);
                if (sprite == null) throw new ArgumentException($"Missing body sprite at {owner}[{index}].");
                RequireTransform(position, scale, owner);
                return new RigPiece(slot.Id, sprite, position, scale, band);
            }
        }

        [Serializable]
        private sealed class Anchor
        {
            [SerializeField] private BodySlotSO slot;
            [SerializeField] private Vector2 position;
            internal string Slot(BodyPlanSO body, string owner)
            {
                RequireSlot(body, slot, owner);
                if (!Finite(position)) throw new ArgumentException($"Invalid body anchor position on {owner}.");
                return slot.Id;
            }
            internal Vector2 Position => position;
        }

        [Serializable]
        private sealed class HealthRegion
        {
            [SerializeField] private BodySlotSO slot;
            [SerializeField, Tooltip("Overlay inside the body. Visible only while this region has a condition.")]
            private bool internalOverlay;
            [SerializeField] private Vector2[] outline = Array.Empty<Vector2>();
            internal HealthContour Compile(BodyPlanSO body, Vector2 canvas, string owner)
            {
                RequireSlot(body, slot, owner);
                return new HealthContour(slot.Id, CopyContour(outline, canvas, owner), internalOverlay);
            }
        }

        [SerializeField] private BodyPlanSO bodyPlan;
        [SerializeField, Tooltip("Body region used to show whole-body medical procedures in the health panel.")]
        private BodySlotSO medicalStatusSlot;
        [SerializeField] private BodyPiece[] bodyPieces = Array.Empty<BodyPiece>();
        [SerializeField] private Anchor[] anchors = Array.Empty<Anchor>();
        [Header("Health silhouette")]
        [SerializeField] private Vector2 healthCanvas = new(128, 256);
        [SerializeField, Tooltip("Health panel outline in canvas coordinates; Y grows downward. Independent from world/equipment sprites.")]
        private Vector2[] healthOutline = Array.Empty<Vector2>();
        [SerializeField] private HealthRegion[] healthRegions = Array.Empty<HealthRegion>();

        internal CompiledRig Compile()
        {
            if (bodyPlan == null || bodyPieces == null || bodyPieces.Length == 0 || anchors == null)
                throw new ArgumentException($"Missing render rig body, pieces or anchors on {name}.");
            if (medicalStatusSlot != null) RequireSlot(bodyPlan, medicalStatusSlot, name);
            var pieces = new RigPiece[bodyPieces.Length];
            for (int i = 0; i < pieces.Length; i++)
            {
                if (bodyPieces[i] == null) throw new ArgumentException($"Missing body piece at {name}[{i}].");
                pieces[i] = bodyPieces[i].Compile(bodyPlan, name, i);
            }
            var positions = new Dictionary<string, Vector2>(StringComparer.Ordinal);
            foreach (var anchor in anchors)
            {
                if (anchor == null) throw new ArgumentException($"Missing body anchor on {name}.");
                var slot = anchor.Slot(bodyPlan, name);
                if (!positions.TryAdd(slot, anchor.Position)) throw new ArgumentException($"Duplicate anchor {slot} on {name}.");
            }
            return new CompiledRig(this, bodyPlan, pieces, positions);
        }

        internal static void RequireSlot(BodyPlanSO body, BodySlotSO slot, string owner)
        {
            if (slot == null || !body.ContainsSlot(slot))
                throw new ArgumentException($"Missing or foreign body slot on {owner} for {body.name}.");
        }
        internal static void RequireTransform(Vector2 position, Vector2 scale, string owner)
        {
            if (!Finite(position) || !Finite(scale) || scale.x == 0 || scale.y == 0)
                throw new ArgumentException($"Invalid appearance transform on {owner}.");
        }
        private static bool Finite(Vector2 value) => float.IsFinite(value.x) && float.IsFinite(value.y);

        private static IReadOnlyList<Vector2> CopyContour(Vector2[] points, Vector2 canvas, string owner)
        {
            if (!Finite(canvas) || canvas.x <= 0 || canvas.y <= 0 || points == null || points.Length < 3)
                throw new ArgumentException("Missing health contour or invalid canvas on " + owner);
            double area = 0;
            for (int i = 0; i < points.Length; i++)
            {
                var p = points[i]; var next = points[(i + 1) % points.Length];
                if (!Finite(p) || p.x < 0 || p.y < 0 || p.x > canvas.x || p.y > canvas.y)
                    throw new ArgumentException("Health contour outside canvas on " + owner);
                area += p.x * next.y - next.x * p.y;
            }
            if (Math.Abs(area) < .01) throw new ArgumentException("Empty health contour on " + owner);
            return Array.AsReadOnly((Vector2[])points.Clone());
        }

        internal readonly struct HealthContour
        {
            internal string Slot { get; }
            internal IReadOnlyList<Vector2> Outline { get; }
            internal bool InternalOverlay { get; }
            internal HealthContour(string slot, IReadOnlyList<Vector2> outline, bool internalOverlay)
            { Slot = slot; Outline = outline; InternalOverlay = internalOverlay; }
        }

        internal readonly struct RigPiece
        {
            internal string Slot { get; }
            internal Sprite Sprite { get; }
            internal Vector2 Position { get; }
            internal Vector2 Scale { get; }
            internal int Band { get; }
            internal RigPiece(string slot, Sprite sprite, Vector2 position, Vector2 scale, int band)
            { Slot = slot; Sprite = sprite; Position = position; Scale = scale; Band = band; }
        }

        internal sealed class CompiledRig
        {
            private readonly Dictionary<string, Vector2> anchors;
            internal CharacterRenderRigSO Source { get; }
            internal BodyPlanSO Body { get; }
            internal string BodyId => Body.Id;
            internal string MedicalStatusSlot { get; }
            internal IReadOnlyList<RigPiece> Pieces { get; }
            internal Vector2 HealthCanvas { get; }
            internal IReadOnlyList<Vector2> HealthOutline { get; }
            internal IReadOnlyList<HealthContour> HealthRegions { get; }
            internal CompiledRig(CharacterRenderRigSO source, BodyPlanSO body, RigPiece[] pieces, Dictionary<string, Vector2> anchors)
            {
                Source = source; Body = body; Pieces = Array.AsReadOnly(pieces); this.anchors = anchors;
                MedicalStatusSlot = source.medicalStatusSlot != null ? source.medicalStatusSlot.Id : null;
                HealthCanvas = source.healthCanvas;
                var definitions = source.healthRegions ?? throw new ArgumentException("Missing health regions on " + source.name);
                var shapes = new HealthContour[definitions.Length]; var slots = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < shapes.Length; i++)
                {
                    shapes[i] = definitions[i]?.Compile(body, HealthCanvas, source.name)
                        ?? throw new ArgumentException("Missing health region on " + source.name);
                    if (!slots.Add(shapes[i].Slot)) throw new ArgumentException("Duplicate health region on " + source.name);
                }
                HealthRegions = Array.AsReadOnly(shapes);
                HealthOutline = shapes.Length > 0 ? CopyContour(source.healthOutline, HealthCanvas, source.name) : Array.Empty<Vector2>();
            }
            internal Vector2 RequireAnchor(BodySlotSO slot, string owner)
            {
                RequireSlot(Body, slot, owner);
                return RequireAnchor(slot.Id, owner);
            }
            internal Vector2 RequireAnchor(string slot, string owner)
            {
                if (slot == null || !anchors.TryGetValue(slot, out var position))
                    throw new ArgumentException($"Missing rig anchor {slot} for {owner} on {Source.name}.");
                return position;
            }
        }
    }
}
