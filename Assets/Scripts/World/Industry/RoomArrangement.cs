using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Industry
{
    public enum RoomArrangementRelation { SameRoom, Adjacent, On }
    public enum RoomArrangementObjectKind { Facility, Attachment }
    public sealed class RoomArrangementRequirement
    {
        public string Key { get; }
        public string DefinitionId { get; }
        public RoomArrangementObjectKind? RequiredKind { get; }
        public IReadOnlyList<string> Tags { get; }
        public int Count { get; }
        public int MinimumUsableSeats { get; }
        public RoomArrangementRelation Relation { get; }
        public IReadOnlyList<RoomArrangementRequirement> Related { get; }
        public RoomArrangementRequirement(string key, int count, IReadOnlyList<string> tags = null, string definitionId = null,
            int minimumUsableSeats = 0, RoomArrangementRelation relation = RoomArrangementRelation.SameRoom,
            IReadOnlyList<RoomArrangementRequirement> related = null, RoomArrangementObjectKind? requiredKind = null)
        {
            if (string.IsNullOrWhiteSpace(key) || count < 1 || minimumUsableSeats < 0 || !Enum.IsDefined(typeof(RoomArrangementRelation), relation)) throw new ArgumentException("Invalid arrangement requirement.");
            if (requiredKind.HasValue && !Enum.IsDefined(typeof(RoomArrangementObjectKind), requiredKind.Value)) throw new ArgumentException("Invalid arrangement object kind.");
            RequiredKind = requiredKind;
            Key = key; Count = count; Tags = RoomArrangementValues.Copy(tags); DefinitionId = definitionId;
            MinimumUsableSeats = minimumUsableSeats; Relation = relation;
            var copy = new List<RoomArrangementRequirement>();
            foreach (var entry in related ?? Array.Empty<RoomArrangementRequirement>()) copy.Add(entry ?? throw new ArgumentException("Missing related requirement."));
            Related = copy.AsReadOnly();
        }
    }
    public sealed class RoomArrangementRequirements
    {
        public IReadOnlyList<RoomArrangementRequirement> Entries { get; }
        public RoomArrangementRequirements(IReadOnlyList<RoomArrangementRequirement> entries)
        {
            var values = new List<RoomArrangementRequirement>(); var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in entries ?? throw new ArgumentNullException(nameof(entries)))
                if (entry == null || !keys.Add(entry.Key)) throw new ArgumentException("Missing or duplicate arrangement requirement."); else values.Add(entry);
            if (values.Count == 0) throw new ArgumentException("An arrangement needs requirements.");
            Entries = values.AsReadOnly();
        }
    }
    public sealed class RoomArrangementObject
    {
        public RoomArrangementObjectKind Kind => AttachedToFacilityId == null ? RoomArrangementObjectKind.Facility : RoomArrangementObjectKind.Attachment;
        public string PhysicalId { get; }
        public string FacilityId { get; }
        public string DefinitionId { get; }
        public string AttachedToFacilityId { get; }
        public string SlotId { get; }
        public CellCoord InteriorCell { get; }
        public IReadOnlyList<CellCoord> Cells { get; }
        public IReadOnlyList<string> Tags { get; }
        public int UsableSeatCount { get; }
        public bool Operational { get; }
        public RoomArrangementObject(string physicalId, string facilityId, string definitionId, CellCoord interiorCell,
            IReadOnlyList<CellCoord> cells, IReadOnlyList<string> tags, bool operational, int usableSeatCount = 0,
            string attachedToFacilityId = null, string slotId = null)
        {
            if (string.IsNullOrWhiteSpace(physicalId) || string.IsNullOrWhiteSpace(definitionId) || usableSeatCount < 0 ||
                (attachedToFacilityId == null) != (slotId == null)) throw new ArgumentException("Invalid installed arrangement object.");
            PhysicalId = physicalId; FacilityId = facilityId; DefinitionId = definitionId; InteriorCell = interiorCell;
            Tags = RoomArrangementValues.Copy(tags); Cells = new List<CellCoord>(cells ?? throw new ArgumentNullException(nameof(cells))).AsReadOnly();
            Operational = operational; UsableSeatCount = usableSeatCount; AttachedToFacilityId = attachedToFacilityId; SlotId = slotId;
        }
    }
    public interface IRoomArrangementQuery
    {
        RoomArrangementResult Evaluate(string anchorFacilityId, RoomArrangementRequirements requirements);
    }
    public sealed class RoomArrangementResult
    {
        public bool AnchorAvailable { get; }
        public bool Satisfied { get; }
        public IReadOnlyList<string> MissingRequirementKeys { get; }
        public IReadOnlyList<string> MatchedPhysicalIds { get; }
        internal RoomArrangementResult(bool anchorAvailable, bool satisfied, IReadOnlyList<string> missing, IReadOnlyList<string> matched)
        { AnchorAvailable = anchorAvailable; Satisfied = satisfied; MissingRequirementKeys = RoomArrangementValues.Copy(missing); MatchedPhysicalIds = RoomArrangementValues.Copy(matched); }
    }
}
