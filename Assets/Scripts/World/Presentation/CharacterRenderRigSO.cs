using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Residents;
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
            [SerializeField] private bool separateOutline;
            [SerializeField] private BodyCapacitySO shownCapacity;
            [SerializeField] private string capacityLabel;
            [SerializeField] private Vector2[] outline = Array.Empty<Vector2>();
            internal HealthContour Compile(BodyPlanSO body, Vector2 canvas, string owner)
            {
                RequireSlot(body, slot, owner);
                if (shownCapacity && string.IsNullOrWhiteSpace(capacityLabel))
                    throw new ArgumentException("Missing health capacity label on " + slot.Id);
                return new HealthContour(slot.Id, CopyContour(outline, canvas, owner), internalOverlay,
                    separateOutline || body.IsSupplementarySlot(slot), shownCapacity ? shownCapacity.Id : null, capacityLabel);
            }
        }

        [Serializable]
        private struct EquipmentCell
        {
            public EquipmentWearLayerSO layer;
            public BodySlotSO slot;
            public Vector2Int cell;
            [Tooltip("비어 있을 때 흐리게 보일 물품입니다. 비워 두면 장착했을 때만 칸을 그립니다.")]
            public WorldItemSO emptyIcon;
        }

        [SerializeField, Tooltip("주민 장비 탭에서 착용 층이나 부위가 표시될 칸입니다. 왼쪽 위부터 열과 행을 셉니다.")]
        private EquipmentCell[] equipmentCells = Array.Empty<EquipmentCell>();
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

        [Serializable]
        private struct ContourOverride
        {
            public BodySlotSO slot;
            public Vector2[] points;
        }

        [Serializable]
        private struct HealthShape
        {
            public CharacterSpeciesSO species;
            public CharacterSex sex;
            public Vector2[] outline;
            public ContourOverride[] contours;
        }

        [SerializeField, Tooltip("종족 또는 성별로 달라지는 윤곽만 지정합니다. 종족별 부위 형태가 우선합니다.")]
        private HealthShape[] healthShapes = Array.Empty<HealthShape>();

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
            internal bool SeparateOutline { get; }
            internal string Capacity { get; }
            internal string CapacityLabel { get; }
            internal HealthContour(string slot, IReadOnlyList<Vector2> outline, bool internalOverlay, bool separateOutline,
                string capacity, string capacityLabel)
            {
                Slot = slot; Outline = outline; InternalOverlay = internalOverlay; SeparateOutline = separateOutline;
                Capacity = capacity; CapacityLabel = capacityLabel;
            }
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
            private readonly Dictionary<(string species, CharacterSex sex, string slot), IReadOnlyList<Vector2>> healthShapes = new();

            internal IReadOnlyList<Vector2> HealthPoints(string species, CharacterSex sex, string slot, IReadOnlyList<Vector2> common)
            {
                if (species != null && healthShapes.TryGetValue((species, CharacterSex.Unknown, slot), out var specific)) return specific;
                return healthShapes.TryGetValue((null, sex, slot), out var points) ? points : common;
            }
            internal CharacterRenderRigSO Source { get; }
            internal BodyPlanSO Body { get; }
            internal string BodyId => Body.Id;
            internal string MedicalStatusSlot { get; }
            internal IReadOnlyList<RigPiece> Pieces { get; }
            internal IReadOnlyList<(string layer, string slot, string label, Vector2Int cell, string emptyIcon)> EquipmentCells { get; }
            internal IReadOnlyList<(string slot, Vector2Int cell, string example)> PartPositions { get; }
            internal Vector2 HealthCanvas { get; }
            internal IReadOnlyList<Vector2> HealthOutline { get; }
            internal IReadOnlyList<HealthContour> HealthRegions { get; }
            internal CompiledRig(CharacterRenderRigSO source, BodyPlanSO body, RigPiece[] pieces, Dictionary<string, Vector2> anchors)
            {
                Source = source; Body = body; Pieces = Array.AsReadOnly(pieces); this.anchors = anchors;
                MedicalStatusSlot = source.medicalStatusSlot != null ? source.medicalStatusSlot.Id : null;
                var partPositions = new List<(string slot, Vector2Int cell, string example)>();
                foreach (var hint in body.EquipmentPositions())
                {
                    if (hint.cell.x >= GridEquipmentSlots.Columns)
                        throw new ArgumentException("Invalid equipment anchor for " + hint.slot + " in " + source.name);
                    if (!partPositions.Contains(hint)) partPositions.Add(hint);
                }
                PartPositions = partPositions.AsReadOnly();
                var occupied = new HashSet<Vector2Int>();
                EquipmentCells = Array.AsReadOnly(Array.ConvertAll(source.equipmentCells, entry =>
                {
                    if ((entry.layer != null) == (entry.slot != null) || !occupied.Add(entry.cell) ||
                        !GridEquipmentSlots.IsCell(entry.cell))
                        throw new ArgumentException($"Invalid or repeated equipment cell {entry.cell} in {source.name}.");
                    if (entry.slot) RequireSlot(body, entry.slot, source.name);
                    return (entry.layer ? entry.layer.Id : null, entry.slot ? entry.slot.Id : null,
                        entry.layer ? entry.layer.Label : null, entry.cell, entry.emptyIcon ? entry.emptyIcon.Id : null);
                }));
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
                foreach (var shape in source.healthShapes)
                {
                    if ((shape.species != null) == (shape.sex != CharacterSex.Unknown) ||
                        shape.species && (!shape.species.Body || shape.species.Body.Id != body.Id))
                        throw new ArgumentException("Choose a matching species or a sex for the health shape on " + source.name);
                    string species = shape.species ? shape.species.Id : null;
                    if (shape.outline?.Length > 0 && !healthShapes.TryAdd((species, shape.sex, null),
                        CopyContour(shape.outline, HealthCanvas, source.name)))
                        throw new ArgumentException("Repeated health outline on " + source.name);
                    foreach (var replacement in shape.contours)
                    {
                        if (!replacement.slot || !slots.Contains(replacement.slot.Id) ||
                            !healthShapes.TryAdd((species, shape.sex, replacement.slot.Id),
                                CopyContour(replacement.points, HealthCanvas, source.name)))
                            throw new ArgumentException("Invalid or repeated health contour on " + source.name);
                    }
                }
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
