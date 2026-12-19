using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Industry
{
    public sealed partial class DefenseSystem
    {
        private readonly IRaidFacilities facilities;
        private readonly IRaidLootGround ground;
        // Until ground space is available, these units belong to the raid ledger.
        private readonly List<(CellCoord cell, string item, StockInventory stock)> pendingLoot = new();
        private long lastLootGroundRevision = -1;
        internal bool HasPendingLoot => pendingLoot.Count != 0;
        private Dictionary<string, RaidObjectiveDefinition> objectives = new(StringComparer.Ordinal);
        // Only the actor actually attacking or loading occupies a work face.
        private readonly Dictionary<CellCoord, int> workFaces = new();
        public IReadOnlyList<string> ObjectiveKinds { get; private set; } = Array.Empty<string>();
        public int CoreStrikes { get; private set; }
        public int DestroyedCores { get; private set; }
        public int LootTaken { get; private set; }
        public int LootEscaped { get; private set; }
        public int LootDropped { get; private set; }
        public int LootConsumed { get; private set; }
        internal event Action<long, string> ScoutObserved;

        internal void ConfigureObjectives(RaidObjectiveDefinition[] values)
        {
            if (HasRaidSchedule || RaidInProgress) throw new InvalidOperationException("Cannot replace objectives during a raid.");
            var mapped = new Dictionary<string, RaidObjectiveDefinition>(StringComparer.Ordinal);
            var names = new List<string>(values.Length);
            foreach (var value in values)
            {
                if (value == null || !mapped.TryAdd(value.Id, value)) throw new ArgumentException("Missing or duplicate raid objective.");
                names.Add(value.Id);
            }
            objectives = mapped; ObjectiveKinds = names.AsReadOnly();
        }

        public bool TryAnnounceRaid(string objectiveId, string targetFacilityId, out RaidNotice notice)
        {
            notice = null;
            if (HasRaidSchedule || objectiveId == null || !objectives.TryGetValue(objectiveId, out var objective) ||
                !facilities.TryGet(targetFacilityId, out var target) || !objective.Accepts(target) || !objective.HasWork(target)) return false;
            if (!objective.IsScout) evacuate();
            notice = new RaidNotice(objective, target);
            return true;
        }

        public bool TrySendRaider(RaidNotice notice, string invaderKind, CellCoord entry)
        {
            if (HasRaidSchedule || notice == null || !IsCurrent(notice) || !notice.Definition.HasWork(notice.Target) ||
                invaderKind == null || !definitions.TryGetValue(invaderKind, out var kind) || Entered == int.MaxValue) return false;
            return TryAdmitMission(notice, kind, entry);
        }

        private bool TryAdmitMission(RaidNotice notice, InvaderDefinition kind, CellCoord entry, string travellingParty = null, string travellingCharacter = null, long planId = 0)
        {
            if (!TryResolveRaidEntrance(entry, kind.Traversal, planId != 0, out entry,notice.Definition.IsScout ? null : kind)) return false;
            if (!navigation.CanOccupy(entry, kind.Traversal)) return false;
            // Arrival and access to the objective are separate. A sealed target does not
            // leave an arrived army invisible in Travel while evacuation stays active.
            // The existing mission tick waits for a valid route and retries on spatial changes.
            var goal = entry;
            (PathResult path, int step) route = default;
            if (!notice.Definition.IsScout && !TryApproach(notice, entry, kind.Traversal, out goal, out route))
            { goal = entry; route = default; }
            return AddInvader(kind, entry, goal, route, notice, travellingParty: travellingParty, travellingCharacter: travellingCharacter, planId: planId);
        }

        private bool IsCurrent(RaidNotice notice) => facilities.TryGet(notice.TargetId, out var target) &&
            ReferenceEquals(target, notice.Target) && objectives.TryGetValue(notice.ObjectiveId, out var objective) &&
            ReferenceEquals(notice.Definition, objective);

        private bool TryApproach(RaidNotice notice, CellCoord start, TraversalPolicy policy, out CellCoord goal,
            out (PathResult path, int step) route)
        {
            var perimeter = notice.Perimeter;
            // Prefer the nearest accessible face. Check alternate faces only if that approach lacks a route.
            int nearest = -1; long best = long.MaxValue;
            for (int i = 0; i < perimeter.StandCount; i++)
            {
                var stand = perimeter.Stand(i);
                long distance = Math.Abs((long)start.X - stand.X) + Math.Abs((long)start.Y - stand.Y);
                if (distance >= best || !perimeter.AccessibleFrom(navigation, policy, i, stand)) continue;
                nearest = i; best = distance;
            }
            goal = default; route = default;
            if (nearest < 0) return false;
            goal = perimeter.Stand(nearest);
            route = Route(start, goal, policy);
            if (route.path.Status == PathStatus.Success) return true;
            for (int i = 0; i < perimeter.StandCount; i++)
            {
                if (i == nearest) continue;
                goal = perimeter.Stand(i);
                if (!perimeter.AccessibleFrom(navigation, policy, i, goal)) continue;
                route = Route(start, goal, policy);
                if (route.path.Status == PathStatus.Success) return true;
            }
            return false;
        }

        private RaidNotice NextTarget(Invader actor, out CellCoord goal, out (PathResult path, int step) route,out BoundaryPassageRoute breach)
        {
            goal = default; route = default;breach=null;
            if (!actor.Objective.CanSeekAnother(actor.Cargo)) return null;
            RaidNotice best = null;
            foreach (var target in facilities.Targets)
            {
                if (target.Id == actor.TargetId || !actor.Objective.Accepts(target) || !actor.Objective.HasWork(target)) continue;
                var candidate = new RaidNotice(actor.Objective, target);
                if (!TryApproach(candidate, actor.Cell, InvaderPolicy(actor), out var stand, out var travel)) continue;
                if (best != null && (travel.path.Cost > route.path.Cost ||
                    travel.path.Cost == route.path.Cost && string.CompareOrdinal(target.Id, best.TargetId) >= 0)) continue;
                best = candidate; goal = stand; route = travel;
            }
            if(best!=null)return best;
            for(int stage=0;stage<2;stage++)
            {
                foreach(var target in facilities.Targets)
                {
                    if(target.Id==actor.TargetId || !actor.Objective.Accepts(target) || !actor.Objective.HasWork(target))continue;
                    var candidate=new RaidNotice(actor.Objective,target);
                    if(!TryFindBreachApproach(actor,candidate,stage==1,out var planned) ||
                        breach!=null && (planned.TotalCost>breach.TotalCost || planned.TotalCost==breach.TotalCost && string.CompareOrdinal(target.Id,best.TargetId)>=0))continue;
                    best=candidate;breach=planned;goal=planned.Destination;route=(planned.Approach,0);
                }
                if(best!=null)break;
            }
            return best;
        }

        private void SeekOrRetreat(Invader actor)
        {
            var next = NextTarget(actor, out var goal, out var route,out var breach);
            if (next == null) { Retreat(actor); return; }
            EndWork(actor);
            actor.Notice = next; actor.TargetId = next.TargetId;
            InstallMissionRoute(actor,goal,route,breach);
            actor.BlockedGrid = actor.BlockedLinks = actor.ApproachCheckedAt = -1;
        }

        private void AdvanceMission(int index, double seconds)
        {
            var actor = incoming[index];
            InvaderPolicy(actor);
            if(actor.Breach!=null && (actor.BreachGrid!=grid.Revision || actor.BreachLinks!=navigation.GetTraversalRevision(InvaderPolicy(actor))))
            {actor.Breach=null;actor.ApproachCheckedAt=-1;InvalidateRoute(actor);}
            if (actor.Activity != RaidActivity.Retreating &&
                (!IsCurrent(actor.Notice) || !actor.Objective.HasWork(actor.Notice.Target))) SeekOrRetreat(actor);
            if(TryAdvanceSiege(index,seconds))return;
            if (actor.Activity == RaidActivity.Retreating)
            {
                if(actor.Breach!=null){AdvanceBreach(index,seconds);return;}
                Move(index, seconds);
                if(actor.BlockedGrid>=0)PlanRetreatBreach(actor);
                if (actor.Cell == actor.Entry && !TraversalInProgress(actor))
                {
                    BeginDefenseTimingPhase(DefenseTimingPhase.NeedsBody);
                    bool downedAtExit = characters.IsDowned(actor.CharacterId);
                    EndDefenseTimingPhase();
                    if (!downedAtExit) Exit(actor);
                }
                return;
            }
            if (actor.BlockedGrid == grid.Revision && actor.BlockedLinks == navigation.GetTraversalRevision(InvaderPolicy(actor))) return;
            bool approachChecked = actor.ApproachCheckedAt == grid.Revision && actor.CheckedApproach == actor.Goal;
            if (actor.BlockedGrid >= 0 || (actor.Path != null && actor.Path.Status != PathStatus.Success) ||
                !approachChecked && !actor.Notice.Perimeter.CanInteract(navigation, InvaderPolicy(actor), actor.Goal))
            {
                EndWork(actor);
                if (!TryFindMissionRoute(actor,actor.Notice,out var goal,out var route,out var breach))
                {
                    InvalidateRoute(actor);
                    actor.BlockedGrid=grid.Revision;actor.BlockedLinks=navigation.GetTraversalRevision(InvaderPolicy(actor));
                    return;
                }
                InstallMissionRoute(actor,goal,route,breach);
            }
            // The interaction face depends on support, walls and access. Movement still checks
            // the next edge (including live environmental limits) as the raider advances.
            actor.ApproachCheckedAt = grid.Revision;
            actor.CheckedApproach = actor.Goal;
            if(actor.Breach!=null){AdvanceBreach(index,seconds);return;}
            if (actor.Cell != actor.Goal || TraversalInProgress(actor))
            {
                Move(index, seconds);
                if (actor.BlockedGrid >= 0)
                {
                    // A route to the selected face can close while another face remains reachable.
                    if (TryFindMissionRoute(actor,actor.Notice,out var goal,out var route,out var breach))
                    {
                        InstallMissionRoute(actor,goal,route,breach);
                    }
                }
                return;
            }
            if (actor.Activity != RaidActivity.Working)
            {
                if (!workFaces.TryAdd(actor.Cell, actor.Id)) return;
                actor.Activity = RaidActivity.Working;
            }
            string task = actor.Objective.WorkTask;
            actor.WorkSeconds += task == null ? seconds : seconds * characters.WorkRate(actor.CharacterId, task);
            if (actor.WorkSeconds + 1e-10 < actor.Objective.Windup) return;
            actor.WorkSeconds = 0;
            var result = actor.Objective.Perform(facilities, actor.Notice.Target,
                performanceRate?.Invoke(actor.CharacterId, actor.Objective.OutcomePerformance) ?? 1, actor.Cargo, actor.Loot?.Transfers ?? default);
            if (result.Struck) CoreStrikes++;
            if (result.Destroyed) DestroyedCores++;
            if (result.Taken > 0)
            {
                LootTaken += result.Taken;
                characters.RecordPlunder(actor.CharacterId, actor.TargetId, actor.Cell, result.Taken);
            }
            if (result.Next == RaidNextAction.SeekAnother) SeekOrRetreat(actor);
            else if (result.Next == RaidNextAction.Retreat) Retreat(actor);
        }

        private void AdvanceScoutMission(int index, double seconds)
        {
            var actor = incoming[index];
            // The shared exterior approach must finish before the caller reaches this method.
            // This mission observes arrival at the settlement, not its unseen interior.
            if (actor.Activity != RaidActivity.Retreating && (!IsCurrent(actor.Notice) || !actor.Objective.HasWork(actor.Notice.Target)))
                Retreat(actor);
            if (actor.Cell != actor.Entry || TraversalInProgress(actor))
            {
                EndWork(actor);
                actor.Goal = actor.Entry;
                Move(index, seconds);
                return;
            }
            if (actor.Activity == RaidActivity.Retreating) { Exit(actor); return; }
            if (actor.Activity != RaidActivity.Working)
            {
                if (!workFaces.TryAdd(actor.Cell, actor.Id)) return;
                actor.Activity = RaidActivity.Working;
            }
            string task = actor.Objective.WorkTask;
            actor.WorkSeconds += task == null ? seconds : seconds * characters.WorkRate(actor.CharacterId, task);
            if (actor.WorkSeconds + 1e-10 < actor.Objective.Windup) return;
            // Retreat is the durable completion state. Restoring it never reissues an observation.
            Retreat(actor);
            ScoutObserved?.Invoke(actor.PlanId, actor.CharacterId);
        }

        private void EndWork(Invader actor)
        {
            if (actor.Activity != RaidActivity.Working) return;
            workFaces.Remove(actor.Cell);
            actor.WorkSeconds = 0; actor.Activity = RaidActivity.Marching;
        }

        private void Retreat(Invader actor)
        {
            ReleaseSiegeWork(actor.CharacterId);
            EndWork(actor);
            actor.Breach=null;actor.BreachSeconds=0;
            actor.ApproachCheckedAt=-1;
            actor.Activity = RaidActivity.Retreating;
            actor.Goal = actor.Entry; InvalidateRoute(actor);
            actor.BlockedGrid = actor.BlockedLinks = -1;
        }

        private void Exit(Invader actor)
        {
            TraceEscape(actor); actor.Exited = true; Escaped++;
            LootEscaped += actor.Cargo;
            RetireLoot(actor.Loot, leaving: true); actor.Loot = null;
        }

        private void CaptureMission(Invader actor, SavedInvader row)
        {
            row.food = actor.Loot?.CaptureLots() ?? Array.Empty<SavedStockLot>();
            row.entry = new SavedCell(actor.Entry);
            if (actor.Objective == null) return;
            row.objective = actor.Objective.Id; row.target = actor.TargetId; row.entry = new SavedCell(actor.Entry);
            var phase = actor.Activity;
            if (phase != RaidActivity.Retreating && (!IsCurrent(actor.Notice) || !actor.Objective.HasWork(actor.Notice.Target)))
            {
                var next = NextTarget(actor, out var goal, out _,out _);
                phase = next == null ? RaidActivity.Retreating : RaidActivity.Marching;
                if (next != null) { row.target = next.TargetId; row.goal = new SavedCell(goal); }
            }
            row.activity = (int)phase; row.cargo = row.food.Length == 0 ? actor.Cargo : 0;
            row.workSeconds = phase == RaidActivity.Working ? actor.WorkSeconds : 0;
            if (phase == RaidActivity.Retreating) row.goal = row.entry;
        }

        private void RestoreMission(Invader actor, SavedInvader row)
        {
            if (string.IsNullOrEmpty(row.objective))
            {
                if (!string.IsNullOrEmpty(row.target) || row.activity != 0 || row.cargo != 0 || row.food is { Length: > 0 } || row.workSeconds != 0)
                    throw new ArgumentException("Objective state on a transit invader.");
                actor.Entry = row.entry.Coordinate;
                return;
            }
            if (!objectives.TryGetValue(row.objective, out var objective) || string.IsNullOrWhiteSpace(row.target) ||
                !grid.Contains(row.entry.Coordinate) || (uint)row.activity > (uint)RaidActivity.Retreating ||
                !double.IsFinite(row.workSeconds) || row.workSeconds < 0 || row.workSeconds >= objective.Windup ||
                row.activity != (int)RaidActivity.Working && row.workSeconds != 0 ||
                row.cargo < 0 || SavedLootUnits(row.cargo, row.food) > objective.CarryLimit)
                throw new ArgumentException("Invalid saved raid objective.");
            actor.Entry = row.entry.Coordinate; actor.Objective = objective; actor.TargetId = row.target;
            actor.Activity = (RaidActivity)row.activity; actor.WorkSeconds = row.workSeconds;
            RestoreLoot(actor, row.cargo, row.food);
            if (actor.Activity == RaidActivity.Retreating)
            {
                if (actor.Goal != actor.Entry) throw new ArgumentException("Invalid retreat destination.");
                return;
            }
            if (actor.Cargo != 0 && !objective.CanSeekAnother(actor.Cargo) || !facilities.TryGet(row.target, out var target) || !objective.Accepts(target))
                throw new ArgumentException("Missing or invalid raid target.");
            actor.Notice = new RaidNotice(objective, target);
            if (actor.Activity == RaidActivity.Working && (actor.Cell != actor.Goal || !workFaces.TryAdd(actor.Cell, actor.Id)))
                throw new ArgumentException("Invalid or duplicate raid work position.");
        }

        private void RetryPendingLoot()
        {
            if (pendingLoot.Count == 0 || ground.Revision == lastLootGroundRevision) return;
            for (int i = pendingLoot.Count - 1; i >= 0; i--)
            {
                var drop = pendingLoot[i];
                int moved = DropLoot(drop.stock, drop.cell, drop.item);
                if (moved == 0) continue;
                LootDropped += moved;
                if (drop.stock.Total > 0) continue;
                RetireLoot(drop.stock);
                pendingLoot.RemoveAt(i);
                Revision++;
            }
            lastLootGroundRevision = ground.Revision;
        }

        private SavedRaidLoot[] CapturePendingLoot()
        {
            var rows = new SavedRaidLoot[pendingLoot.Count];
            for (int i = 0; i < rows.Length; i++)
            {
                var drop = pendingLoot[i];
                var food = drop.stock.CaptureLots();
                rows[i] = new SavedRaidLoot { cell = new SavedCell(drop.cell), item = drop.item,
                    units = food.Length == 0 ? drop.stock.Total : 0, food = food };
            }
            return rows;
        }

        private void RestoreMissionTotals(DefenseCheckpoint data, int version)
        {
            long carried = 0;
            foreach (var actor in incoming) carried += actor.Cargo;
            if (version >= 26 && data.pendingLoot == null || version < 26 && data.pendingLoot?.Length > 0)
                throw new ArgumentException("Invalid pending raid loot for this save version.");
            foreach (var row in data.pendingLoot ?? Array.Empty<SavedRaidLoot>())
            {
                if (row == null || row.units < 0 || SavedLootUnits(row.units, row.food) <= 0 || !grid.Contains(row.cell.Coordinate) ||
                    !facilities.IsLootItem(row.item))
                    throw new ArgumentException("Invalid pending raid loot.");
                var cell = row.cell.Coordinate;
                var stock = RestoreLootStock(SavedLootUnits(row.units, row.food), row.item, row.units, row.food);
                bindStorage?.Invoke(stock, () => cell, row.food);
                pendingLoot.Add((cell, row.item, stock));
                carried += stock.Total;
            }
            if (data.coreStrikes < 0 || data.destroyedCores < 0 || data.destroyedCores > data.coreStrikes ||
                version < 58 && pendingLoot.Count > data.defeated ||
                data.lootEscaped < 0 || data.lootDropped < 0 || data.lootConsumed < 0 ||
                version < 57 && data.lootConsumed != 0 ||
                (long)data.lootTaken != carried + data.lootEscaped + data.lootDropped + data.lootConsumed)
                throw new ArgumentException("Invalid raid objective totals.");
            CoreStrikes = data.coreStrikes; DestroyedCores = data.destroyedCores;
            LootTaken = data.lootTaken; LootDropped = data.lootDropped; LootEscaped = data.lootEscaped;
            LootConsumed = data.lootConsumed;
        }
    }
}
