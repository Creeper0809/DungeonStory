using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Industry
{
    internal sealed class RoomArrangementQuery : IRoomArrangementQuery
    {
        private readonly RoomMap rooms;
        private readonly Func<IReadOnlyList<RoomArrangementObject>> readInstalled;
        private IReadOnlyList<RoomArrangementObject> evaluatedInput;
        private long evaluatedRoomRevision = -1;
        private readonly Dictionary<(string anchor, RoomArrangementRequirements requirements), RoomArrangementResult> results = new();
        internal RoomArrangementQuery(RoomMap rooms, Func<IReadOnlyList<RoomArrangementObject>> readInstalled)
        { this.rooms = rooms ?? throw new ArgumentNullException(nameof(rooms)); this.readInstalled = readInstalled ?? throw new ArgumentNullException(nameof(readInstalled)); }
        private readonly struct Task
        {
            internal readonly RoomArrangementRequirement Requirement;
            internal readonly RoomArrangementObject Parent;
            internal readonly string AfterPhysicalId;
            internal Task(RoomArrangementRequirement requirement, RoomArrangementObject parent, string afterPhysicalId = null)
            { Requirement = requirement; Parent = parent; AfterPhysicalId = afterPhysicalId; }
        }
        public RoomArrangementResult Evaluate(string anchorFacilityId, RoomArrangementRequirements requirements)
        {
            if (requirements == null) throw new ArgumentNullException(nameof(requirements));
            var input = readInstalled() ?? throw new InvalidOperationException("Installed furniture source is unavailable.");
            // The facility owner retains an immutable input until placement, attachment or
            // structural accessibility changes. Stock/seat reservations do not change it.
            if (!ReferenceEquals(input, evaluatedInput) || rooms.Revision != evaluatedRoomRevision)
            {
                results.Clear(); evaluatedInput = input; evaluatedRoomRevision = rooms.Revision;
            }
            var key = (anchorFacilityId, requirements);
            if (results.TryGetValue(key, out var cached)) return cached;
            var result = EvaluateCurrent(anchorFacilityId, requirements, input);
            results.Add(key, result);
            return result;
        }

        private RoomArrangementResult EvaluateCurrent(string anchorFacilityId, RoomArrangementRequirements requirements,
            IReadOnlyList<RoomArrangementObject> input)
        {
            RoomArrangementObject anchor = null;
            var identities = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in input)
            {
                if (item == null || !identities.Add(item.PhysicalId)) throw new InvalidOperationException("Missing or duplicate installed physical identity.");
                if (item.FacilityId == anchorFacilityId && item.AttachedToFacilityId == null) anchor = item;
            }
            var candidates = new List<RoomArrangementObject>();
            bool available = anchor != null && anchor.Operational && rooms.TryGetRoom(anchor.InteriorCell, out var room) && !room.IsExterior;
            if (available)
                foreach (var item in input)
                    if (item.Operational && rooms.AreInSameRoom(anchor.InteriorCell, item.InteriorCell)) candidates.Add(item);
            candidates.Sort((a, b) => StringComparer.Ordinal.Compare(a.PhysicalId, b.PhysicalId));
            var matching = new Dictionary<RoomArrangementRequirement, List<RoomArrangementObject>>();
            var demand = new Dictionary<RoomArrangementRequirement, long>();
            Collect(requirements.Entries, 1);
            var used = new HashSet<string>(StringComparer.Ordinal);
            var onFeasibility = new Dictionary<(RoomArrangementRequirement, string), bool>();
            bool sufficient = available;
            long totalDemand = 0;
            foreach (var pair in demand)
            {
                if (matching[pair.Key].Count < pair.Value) sufficient = false;
                totalDemand = Math.Min(candidates.Count + 1L, totalDemand + pair.Value);
            }
            if (totalDemand > candidates.Count) sufficient = false;
            if (sufficient)
            {
                var pending = new List<Task>(); AddTasks(pending, requirements.Entries, null);
                if (Search(pending))
                {
                    var result = new List<string>(used); result.Sort(StringComparer.Ordinal);
                    return new RoomArrangementResult(true, true, Array.Empty<string>(), result);
                }
            }
            // Failure reports one deterministic, non-duplicating allocation, not an exhaustive best partial match.
            used.Clear(); var missing = new List<string>(); Diagnose(requirements.Entries, null);
            var partial = new List<string>(used); partial.Sort(StringComparer.Ordinal);
            return new RoomArrangementResult(available, false, missing, partial);

            void Collect(IReadOnlyList<RoomArrangementRequirement> entries, long parents)
            {
                foreach (var entry in entries)
                {
                    long count = parents > candidates.Count / entry.Count ? candidates.Count + 1L : parents * entry.Count;
                    if (!matching.ContainsKey(entry))
                    {
                        var values = new List<RoomArrangementObject>();
                        foreach (var item in candidates) if (Matches(item, entry)) values.Add(item);
                        matching.Add(entry, values); demand.Add(entry, 0);
                    }
                    demand[entry] = Math.Min(candidates.Count + 1L, demand[entry] + count);
                    Collect(entry.Related, count);
                }
            }
            bool SupportsOn(RoomArrangementObject parent, RoomArrangementRequirement requirement)
            {
                var key = (requirement, parent.PhysicalId);
                if (onFeasibility.TryGetValue(key, out bool prior)) return prior;
                foreach (var child in requirement.Related)
                {
                    if (child.Relation != RoomArrangementRelation.On) continue;
                    int count = 0;
                    foreach (var item in matching[child])
                        if (Related(item, parent, child.Relation) && SupportsOn(item, child)) count++;
                    if (count < child.Count) { onFeasibility[key] = false; return false; }
                }
                onFeasibility[key] = true; return true;
            }
            bool Eligible(RoomArrangementObject item, Task task) =>
                !used.Contains(item.PhysicalId) && (task.AfterPhysicalId == null || StringComparer.Ordinal.Compare(item.PhysicalId, task.AfterPhysicalId) > 0) &&
                Related(item, task.Parent, task.Requirement.Relation) && SupportsOn(item, task.Requirement);
            bool Search(List<Task> tasks)
            {
                if (tasks.Count == 0) return true;
                var union = new HashSet<string>(StringComparer.Ordinal);
                for (int index = 0; index < tasks.Count; index++)
                {
                    var task = tasks[index]; bool checkedGroup = false; int required = 0;
                    for (int i = 0; i < tasks.Count; i++)
                        if (ReferenceEquals(tasks[i].Requirement, task.Requirement) && ReferenceEquals(tasks[i].Parent, task.Parent))
                        { required++; if (i < index) checkedGroup = true; }
                    if (checkedGroup) continue;
                    int count = 0;
                    foreach (var item in matching[task.Requirement])
                        if (Eligible(item, task)) { count++; union.Add(item.PhysicalId); }
                    if (count < required) return false;
                }
                if (union.Count < tasks.Count) return false;
                var first = tasks[0];
                foreach (var item in matching[first.Requirement])
                {
                    if (!Eligible(item, first)) continue;
                    used.Add(item.PhysicalId);
                    var next = new List<Task>(); AddTasks(next, first.Requirement.Related, item);
                    for (int i = 1; i < tasks.Count; i++)
                    {
                        var later = tasks[i];
                        next.Add(ReferenceEquals(later.Requirement, first.Requirement) && ReferenceEquals(later.Parent, first.Parent)
                            ? new Task(later.Requirement, later.Parent, item.PhysicalId) : later);
                    }
                    if (Search(next)) return true;
                    used.Remove(item.PhysicalId);
                }
                return false;
            }
            void Diagnose(IReadOnlyList<RoomArrangementRequirement> entries, RoomArrangementObject parent)
            {
                foreach (var entry in entries)
                    for (int unit = 0; unit < entry.Count; unit++)
                    {
                        RoomArrangementObject selected = null;
                        foreach (var item in matching[entry])
                            if (!used.Contains(item.PhysicalId) && Related(item, parent, entry.Relation)) { selected = item; break; }
                        if (selected == null) { if (!missing.Contains(entry.Key)) missing.Add(entry.Key); break; }
                        used.Add(selected.PhysicalId); Diagnose(entry.Related, selected);
                    }
            }
        }
        private static void AddTasks(List<Task> tasks, IReadOnlyList<RoomArrangementRequirement> entries, RoomArrangementObject parent)
        { foreach (var entry in entries) for (int i = 0; i < entry.Count; i++) tasks.Add(new Task(entry, parent)); }
        private static bool Matches(RoomArrangementObject item, RoomArrangementRequirement requirement)
        {
            if (requirement.RequiredKind.HasValue && requirement.RequiredKind.Value != item.Kind ||
                requirement.DefinitionId != null && requirement.DefinitionId != item.DefinitionId || item.UsableSeatCount < requirement.MinimumUsableSeats) return false;
            foreach (var tag in requirement.Tags)
            {
                bool found = false;
                foreach (var actual in item.Tags) if (actual == tag) { found = true; break; }
                if (!found) return false;
            }
            return true;
        }
        private bool Related(RoomArrangementObject item, RoomArrangementObject parent, RoomArrangementRelation relation)
        {
            if (parent == null) return true;
            if (relation == RoomArrangementRelation.On) return parent.FacilityId != null && item.AttachedToFacilityId == parent.FacilityId;
            if (relation == RoomArrangementRelation.SameRoom) return rooms.AreInSameRoom(item.InteriorCell, parent.InteriorCell);
            foreach (var a in item.Cells) foreach (var b in parent.Cells)
                if (Math.Abs((long)a.X - b.X) + Math.Abs((long)a.Y - b.Y) == 1) return true;
            return false;
        }
    }
}
