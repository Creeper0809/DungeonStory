using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public enum AttachmentOwnershipScope { Facility = 0, AssignedResident = 1 }
    public enum AttachmentAlignment { BottomCenter = 0, Center = 1 }

    public sealed class FacilityAttachmentSlotDefinition
    {
        public string Id { get; }
        public IReadOnlyList<string> AllowedItems { get; }
        public IReadOnlyList<string> Tags { get; }
        public AttachmentOwnershipScope Ownership { get; }
        public float OffsetX { get; }
        public float OffsetY { get; }
        public float DisplayDepth { get; }
        public AttachmentAlignment Alignment { get; }
        public FacilityAttachmentSlotDefinition(string id, IReadOnlyList<string> allowedItems, IReadOnlyList<string> tags,
            AttachmentOwnershipScope ownership = AttachmentOwnershipScope.Facility, float offsetX = 0, float offsetY = 0,
            float displayDepth = .119f, AttachmentAlignment alignment = AttachmentAlignment.BottomCenter)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException(nameof(id));
            if (ownership is not (AttachmentOwnershipScope.Facility or AttachmentOwnershipScope.AssignedResident) ||
                alignment is not (AttachmentAlignment.BottomCenter or AttachmentAlignment.Center) ||
                !float.IsFinite(offsetX) || !float.IsFinite(offsetY) || !float.IsFinite(displayDepth))
                throw new ArgumentException("Invalid attachment ownership or display settings: " + id);
            Id = id; AllowedItems = RoomArrangementValues.Copy(allowedItems); Tags = RoomArrangementValues.Copy(tags);
            if (AllowedItems.Count == 0) throw new ArgumentException("An attachment slot needs an allowed item.");
            Ownership = ownership; OffsetX = offsetX; OffsetY = offsetY; DisplayDepth = displayDepth; Alignment = alignment;
        }
    }
    public sealed class FacilityFurnishingDefinition
    {
        public CellCoord InteriorLocalCell { get; }
        public IReadOnlyList<string> Tags { get; }
        public IReadOnlyList<FacilityAttachmentSlotDefinition> Slots { get; }
        public FacilityFurnishingDefinition(CellCoord interiorLocalCell, IReadOnlyList<string> tags,
            IReadOnlyList<FacilityAttachmentSlotDefinition> slots = null)
        {
            InteriorLocalCell = interiorLocalCell; Tags = RoomArrangementValues.Copy(tags);
            var values = new List<FacilityAttachmentSlotDefinition>(); var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var slot in slots ?? Array.Empty<FacilityAttachmentSlotDefinition>())
                if (slot == null || !ids.Add(slot.Id)) throw new ArgumentException("Missing or duplicate attachment slot."); else values.Add(slot);
            Slots = values.AsReadOnly();
        }
    }
    internal static class RoomArrangementValues
    {
        internal static IReadOnlyList<string> Copy(IReadOnlyList<string> source)
        {
            var result = new List<string>(); var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var value in source ?? Array.Empty<string>())
                if (string.IsNullOrWhiteSpace(value) || !seen.Add(value)) throw new ArgumentException("Missing or duplicate arrangement value."); else result.Add(value);
            return result.AsReadOnly();
        }
    }
}
