using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Exploration
{
    internal sealed class SurveyOrders
    {
        private readonly ExplorationKnowledge knowledge;
        private readonly int width, height;
        private Dictionary<string, Order> orders = new(StringComparer.Ordinal);
        private long nextId = 1;
        private long cachedWorkKnowledge = -1, cachedWorkRevision = -1, topologyRevision;
        private bool cachedHasWork;
        internal long Revision { get; private set; }
        internal bool HasWork
        {
            get
            {
                if (cachedWorkKnowledge == knowledge.KnowledgeRevision && cachedWorkRevision == Revision) return cachedHasWork;
                cachedWorkKnowledge = knowledge.KnowledgeRevision; cachedWorkRevision = Revision; cachedHasWork = false;
                foreach (var order in orders.Values) foreach (var cell in order.Area)
                    if (knowledge.Read(cell) == CellKnowledge.Unknown) return cachedHasWork = true;
                return cachedHasWork;
            }
        }
        private sealed class Order
        {
            internal string Id, Resident;
            internal HashSet<CellCoord> Area;
            internal CellCoord? Destination;
            internal string Status = "조사 대기";
            internal readonly Dictionary<(CellCoord Foot, int EyeHeight), int> Visited = new();
            internal readonly List<(CellCoord Foot, int EyeHeight)> InvalidVisited = new();
            internal readonly HashSet<CellCoord> Candidates = new();
            internal readonly Dictionary<string, FailedAttempt> Failures = new(StringComparer.Ordinal);
            internal Order(string id, HashSet<CellCoord> area) { Id = id; Area = area; }
        }
        private readonly struct FailedAttempt
        {
            internal readonly CellCoord Origin;
            internal readonly int Radius;
            internal readonly int EyeHeight;
            internal readonly long Knowledge, Topology, Navigation;
            internal FailedAttempt(CellCoord origin, int radius, int eyeHeight, long knowledge, long topology, long navigation)
            { Origin = origin; Radius = radius; EyeHeight = eyeHeight; Knowledge = knowledge; Topology = topology; Navigation = navigation; }
        }
        internal SurveyOrders(ExplorationKnowledge knowledge, int width, int height)
        { this.knowledge = knowledge; this.width = width; this.height = height; }
        private bool Contains(CellCoord cell) => cell.X >= 0 && cell.X < width && cell.Y >= 0 && cell.Y < height;
        internal bool TryRequest(IEnumerable<CellCoord> area, out string id, out string failure)
        {
            id = null; failure = null;
            if (area == null) { failure = "조사 범위가 없습니다."; return false; }
            var cells = new HashSet<CellCoord>();
            foreach (var cell in area)
            {
                if (!Contains(cell)) { failure = "조사 범위가 지도를 벗어납니다."; return false; }
                cells.Add(cell);
            }
            if (cells.Count == 0) { failure = "조사 범위가 비어 있습니다."; return false; }
            foreach (var order in orders.Values) if (order.Area.SetEquals(cells)) { failure = "같은 범위의 조사 요청이 있습니다."; return false; }
            if (nextId == long.MaxValue) { failure = "조사 요청 ID가 소진됐습니다."; return false; }
            id = "survey-" + nextId++;
            orders.Add(id, new Order(id, cells)); Revision++; return true;
        }
        internal bool TryCancel(string id, out string failure)
        {
            failure = null;
            if (id == null || !orders.Remove(id)) { failure = "조사 요청이 없습니다."; return false; }
            Revision++; return true;
        }
        internal bool TryRead(string resident, out SurveyAssignment assignment)
        {
            assignment = default;
            if (resident == null) return false;
            foreach (var order in orders.Values) if (order.Resident == resident && order.Destination.HasValue)
            { assignment = new SurveyAssignment(order.Id, resident, order.Destination.Value); return true; }
            return false;
        }
        internal bool CanInspectDoor(string resident, CellCoord origin, BoundaryCoord edge)
        {
            if (string.IsNullOrWhiteSpace(resident) || !Contains(origin) || edge.Axis != BoundaryAxis.Vertical || edge.Y != origin.Y ||
                edge.X != origin.X && (long)edge.X != (long)origin.X + 1 ||
                !knowledge.TryReadBoundary(edge, out var memory) || memory.Boundary.Kind != BoundaryKind.ClosedDoor) return false;
            var opposite = new CellCoord(edge.X == origin.X ? origin.X - 1 : origin.X + 1, origin.Y);
            if (!Contains(opposite) || knowledge.Read(opposite) != CellKnowledge.Unknown) return false;
            foreach (var order in orders.Values)
                if (order.Resident == resident && order.Destination == origin && order.Area.Contains(opposite)) return true;
            return false;
        }
        internal bool TryClaim(string resident, CellCoord origin, Predicate<CellCoord> canReach, out SurveyAssignment assignment, long navigationRevision = 0, int observationRadius = 0, Predicate<BoundaryCoord> canOpenDoor = null)
        {
            assignment = default;
            if (string.IsNullOrWhiteSpace(resident) || !Contains(origin) || canReach == null) return false;
            int radius = observationRadius == 0 ? knowledge.ObserverRadius(resident) : observationRadius;
            int eyeHeight = knowledge.ObserverEyeHeight(resident);
            if (radius < 1 || radius > 32) throw new ArgumentOutOfRangeException(nameof(observationRadius));
            if (TryRead(resident, out assignment)) return true;
            foreach (var order in orders.Values)
            {
                if (order.Resident != null) continue;
                if (order.Failures.TryGetValue(resident, out var failure) && failure.Origin == origin && failure.Radius == radius && failure.EyeHeight == eyeHeight && failure.Knowledge == knowledge.KnowledgeRevision && failure.Topology == topologyRevision && failure.Navigation == navigationRevision) continue;
                if (!FindFrontier(order, origin, canReach, radius, eyeHeight, canOpenDoor, out var target))
                {
                    order.Failures[resident] = new FailedAttempt(origin, radius, eyeHeight, knowledge.KnowledgeRevision, topologyRevision, navigationRevision); continue;
                }
                order.Failures.Remove(resident);
                order.Resident = resident; order.Destination = target; order.Status = "조사 중";
                assignment = new SurveyAssignment(order.Id, resident, target); Revision++; return true;
            }
            return false;
        }
        internal bool TryAdvance(string resident, CellCoord origin, Predicate<CellCoord> canReach, out SurveyAssignment assignment, int observationRadius = 0, Predicate<BoundaryCoord> canOpenDoor = null)
        {
            assignment = default;
            if (resident == null || canReach == null || !Contains(origin)) return false;
            int radius = observationRadius == 0 ? knowledge.ObserverRadius(resident) : observationRadius;
            int eyeHeight = knowledge.ObserverEyeHeight(resident);
            if (radius < 1 || radius > 32) throw new ArgumentOutOfRangeException(nameof(observationRadius));
            foreach (var order in orders.Values)
            {
                if (order.Resident != resident || !order.Destination.HasValue) continue;
                // Only the real logical destination may report arrival.
                if (origin != order.Destination.Value) { assignment = new SurveyAssignment(order.Id, resident, order.Destination.Value); return true; }
                var visit = (origin, eyeHeight);
                if (!order.Visited.TryGetValue(visit, out int previous) || previous < radius) order.Visited[visit] = radius;
                if (FindFrontier(order, origin, canReach, radius, eyeHeight, canOpenDoor, out var next))
                {
                    order.Destination = next; assignment = new SurveyAssignment(order.Id, resident, next); Revision++; return true;
                }
                order.Resident = null; order.Destination = null; Revision++; return false;
            }
            return false;
        }
        private bool FindFrontier(Order order, CellCoord origin, Predicate<CellCoord> canReach, int radius, int eyeHeight, Predicate<BoundaryCoord> canOpenDoor, out CellCoord destination)
        {
            destination = default;
            bool unknown = false, found = false;
            long best = long.MaxValue;
            var candidates = order.Candidates; candidates.Clear();
            foreach (var cell in order.Area)
            {
                if (knowledge.Read(cell) != CellKnowledge.Unknown) continue;
                unknown = true;
                // Only unknown cells on the remembered frontier can be the first unseen point of a ray.
                if (!KnownOpen(new CellCoord(cell.X - 1, cell.Y)) && !KnownOpen(new CellCoord(cell.X + 1, cell.Y)) &&
                    !KnownOpen(new CellCoord(cell.X, cell.Y - 1)) && !KnownOpen(new CellCoord(cell.X, cell.Y + 1))) continue;
                if (canOpenDoor != null) { Add(new CellCoord(cell.X - 1, cell.Y), cell); Add(new CellCoord(cell.X + 1, cell.Y), cell); }
                for (int y = (int)Math.Max(0L, (long)cell.Y - radius - eyeHeight); y <= Math.Min(height - 1L, (long)cell.Y + radius); y++)
                    for (int x = Math.Max(0, cell.X - radius); x <= Math.Min(width - 1, cell.X + radius); x++) Add(new CellCoord(x, y), cell);
            }
            // Selection reads remembered geometry only, never hidden Grid cells.
            foreach (var cell in candidates)
            {
                long distance = Math.Abs((long)cell.X - origin.X) + Math.Abs((long)cell.Y - origin.Y);
                if (distance > best || distance == best && found && (cell.Y > destination.Y || cell.Y == destination.Y && cell.X >= destination.X) || !canReach(cell)) continue;
                best = distance; destination = cell; found = true;
            }
            if (!found)
            {
                string status = unknown ? "관찰 가능한 경계 없음 / 굴착·문·이동 조건 확인" : "조사 완료";
                if (order.Status != status) { order.Status = status; Revision++; }
            }
            return found;
            bool KnownOpen(CellCoord cell) => Contains(cell) && knowledge.TryRead(cell, out var memory) && memory.Data.Area != CellArea.Blocked;
            void Add(CellCoord cell, CellCoord target)
            {
                if (candidates.Contains(cell) || order.Visited.TryGetValue((cell, eyeHeight), out int seenRadius) && seenRadius >= radius ||
                    !KnownOpen(cell) || !knowledge.CanGainObservation(cell, target, radius, canOpenDoor, eyeHeight)) return;
                candidates.Add(cell);
            }
        }
        internal void TopologyChanged(GridChange change)
        {
            topologyRevision++;
            foreach (var order in orders.Values)
            {
                var invalid = order.InvalidVisited; invalid.Clear();
                foreach (var pair in order.Visited)
                {
                    bool touches = false;
                    if (change.Cells != null) foreach (var row in change.Cells) if (Near(pair.Key.Foot, pair.Key.EyeHeight, pair.Value, row.Cell)) { touches = true; break; }
                    if (!touches && change.Boundaries != null) foreach (var row in change.Boundaries)
                        if (Near(pair.Key.Foot, pair.Key.EyeHeight, pair.Value, new CellCoord(row.Edge.X, row.Edge.Y))) { touches = true; break; }
                    if (!touches && change.Placement != null) for (int i = 0; i < change.Placement.Footprint.Count; i++)
                        if (Near(pair.Key.Foot, pair.Key.EyeHeight, pair.Value, change.Placement.GetCell(i))) { touches = true; break; }
                    if (touches) invalid.Add(pair.Key);
                }
                foreach (var cell in invalid) order.Visited.Remove(cell);
            }
            static bool Near(CellCoord foot, int eyeHeight, int radius, CellCoord cell) => Math.Abs((long)foot.X - cell.X) <= radius + 1L &&
                cell.Y >= (long)foot.Y - radius - 1 && cell.Y <= (long)foot.Y + eyeHeight + radius + 1;
        }
        internal bool IsAllowed(string resident, CellCoord cell)
        {
            if (!knowledge.TryRead(cell, out var memory) || memory.Data.Area == CellArea.Blocked) return false;
            if (knowledge.IsWorkAllowed(cell)) return true;
            foreach (var order in orders.Values) if (order.Resident == resident &&
                (order.Area.Contains(cell) || order.Destination == cell)) return true;
            return false;
        }
        internal void Release(string resident)
        {
            foreach (var order in orders.Values) if (order.Resident == resident && resident != null)
            { order.Resident = null; order.Destination = null; order.Status = "조사 대기"; Revision++; }
        }
        internal void CopyOrders(List<SurveyOrderSnapshot> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            foreach (var order in orders.Values) destination.Add(new SurveyOrderSnapshot(order.Id, order.Resident, order.Area.Count, order.Destination, order.Status));
        }
        internal void CopyTargets(List<(string OrderId, CellCoord Cell)> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            foreach (var order in orders.Values)
                foreach (var cell in order.Area) destination.Add((order.Id, cell));
        }
        internal void Capture(ExplorationCheckpoint data)
        {
            data.nextSurveyId = nextId;
            var records = new List<SavedSurveyOrder>();
            foreach (var order in orders.Values)
            {
                var cells = new List<SavedSurveyCell>();
                foreach (var cell in order.Area) cells.Add(new SavedSurveyCell { x = cell.X, y = cell.Y });
                records.Add(new SavedSurveyOrder { id = order.Id, resident = order.Resident, hasDestination = order.Destination.HasValue,
                    destinationX = order.Destination?.X ?? 0, destinationY = order.Destination?.Y ?? 0, area = cells.ToArray() });
            }
            data.surveys = records.ToArray();
        }
        internal void Restore(ExplorationCheckpoint data, Predicate<string> residentExists)
        {
            if (data.surveys == null || data.nextSurveyId < 1) throw new ArgumentException("Invalid survey records.");
            var residents = new HashSet<string>(StringComparer.Ordinal);
            long maximum = 0;
            foreach (var row in data.surveys)
            {
                if (row == null || string.IsNullOrWhiteSpace(row.id) || !row.id.StartsWith("survey-", StringComparison.Ordinal) ||
                    !long.TryParse(row.id.Substring(7), out long id) || id < 1 || row.area == null || row.area.Length == 0 || orders.ContainsKey(row.id))
                    throw new ArgumentException("Invalid or duplicate survey request.");
                maximum = Math.Max(maximum, id);
                var area = new HashSet<CellCoord>();
                foreach (var cell in row.area) if (cell == null || !Contains(new CellCoord(cell.x, cell.y)) || !area.Add(new CellCoord(cell.x, cell.y)))
                    throw new ArgumentException("Invalid or duplicate survey coordinate.");
                foreach (var existing in orders.Values) if (existing.Area.SetEquals(area)) throw new ArgumentException("Duplicate survey area.");
                var order = new Order(row.id, area);
                bool hasResident = !string.IsNullOrWhiteSpace(row.resident);
                if (hasResident != row.hasDestination || row.resident != null && !hasResident || hasResident && (!residents.Add(row.resident) || residentExists != null && !residentExists(row.resident)))
                    throw new ArgumentException("Invalid or duplicate survey assignment.");
                if (hasResident)
                {
                    var target = new CellCoord(row.destinationX, row.destinationY);
                    if (!knowledge.TryRead(target, out var memory) || memory.Data.Area == CellArea.Blocked) throw new ArgumentException("Survey destination is not known open terrain.");
                    // Eye height is derived on resume. Validate the intent against its remembered clear body column.
                    int maxEyeY = target.Y;
                    while (maxEyeY + 1 < height && knowledge.TryRead(new CellCoord(target.X, maxEyeY + 1), out var above) && above.Data.Area != CellArea.Blocked &&
                        knowledge.TryReadBoundary(new BoundaryCoord(target.X, maxEyeY + 1, BoundaryAxis.Horizontal), out var ceiling) && !ceiling.Boundary.IsSolid) maxEyeY++;
                    bool touches = false;
                    foreach (var cell in area)
                    {
                        int possibleEyeY = Math.Max(target.Y, Math.Min(maxEyeY, cell.Y));
                        long dx = (long)cell.X - target.X, dy = (long)cell.Y - possibleEyeY;
                        if (dx * dx + dy * dy <= 32L * 32L) { touches = true; break; }
                    }
                    if (!touches) throw new ArgumentException("Survey destination is outside its request.");
                    // Saved assignment is validated as intent. Reacquire through real navigation after load.
                    order.Status = "조사 재개 대기";
                }
                orders.Add(order.Id, order);
            }
            if (data.nextSurveyId <= maximum) throw new ArgumentException("Survey ID sequence is invalid.");
            nextId = data.nextSurveyId;
        }
        internal void ReplaceWith(SurveyOrders other) { orders = other.orders; nextId = other.nextId; Revision++; }
    }
}
