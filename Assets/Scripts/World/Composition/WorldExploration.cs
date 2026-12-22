using System;
using System.Collections.Generic;
using DungeonStory.World.Exploration;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private ExplorationDefinition explorationDefinition;
        private readonly HashSet<string> explorationObservers = new(StringComparer.Ordinal);
        private readonly HashSet<string> currentExplorationObservers = new(StringComparer.Ordinal);
        private readonly List<CellCoord> initialExplorationArea = new();
        private readonly CellCoord[] excavationPermission = new CellCoord[1];
        private long exploredLiquidRevision = -1, exploredGridRevision = -1;
        private long observedLightRevision = -1, observedTopologyRevision = -1;
        public LocalExploration Exploration { get; private set; }

        internal void ConfigureExploration(ExplorationDefinition definition)
        {
            if (definition == null || Exploration != null) throw new InvalidOperationException("Exploration can only be configured once.");
            if (!Environment.TryGetChannel(definition.LightChannel, out _))
                throw new ArgumentException("Missing exploration lighting channel: " + definition.LightChannel);
            explorationDefinition = definition;
            Exploration = new LocalExploration(Grid, definition);
            if (HasRuneWorkshop) Exploration.RuneDropAwarded += ReceiveRuneDrop;
            Exploration.UseLightingVisibility();
            Exploration.DiscoveryRecorded += discovery =>
            {
                if (discovery.ObserverId != null && discovery.ObservationCell is { } observed)
                    residentSimulation.RecordCharacterExperience(discovery.ObserverId,
                        discovery.Kind switch { DiscoveryKind.Cavity => "지하 공동 발견", DiscoveryKind.Liquid => "액체 발견",
                            _ => throw new InvalidOperationException("Unlabelled discovery: " + discovery.Kind) }, observed);
            };
            Exploration.BindObservedCellDetails(new ObservedCellDetails(this));
            Changed += Exploration.ApplyTopologyChange;
            residentSimulation.BindSurveyWork(new WorldSurveyWork(this));
            Navigation.BindCellAccess(new ExplorationTraversal(this));
            Construction.Ground.BindExcavationKnowledge(cell => Exploration.Read(cell) != CellKnowledge.Unknown, Exploration.IsWorkAllowed);
        }

        private void RefreshExploration(bool measureLight = false)
        {
            if (Exploration == null) return;
            // Query once before any observer samples the field. This also resolves pending topology changes.
            long lightRevision = Environment.GetChannelRevision(explorationDefinition.LightChannel);
            if (measureLight) FinishPhaseTiming(WorkPhase.LightRefresh);
            currentExplorationObservers.Clear();
            foreach (string id in Residents.EnrolledResidents)
            {
                if (!actors.TryFind(id, out var actor) || actor.OnExpedition || actor.IsVisiting || battlefields.IsDeployed(id) ||
                    !Residents.CanObserveSurroundings(id) || !Residents.TryReadAllegiance(id, out var side) || side != CharacterAllegiance.Ally) continue;
                // A body without physiology has no consciousness simulation, matching existing witness rules.
                if (actor.HasCombatBody && (!Bodies.TryReadVitals(id, out var vitals) || !vitals.IsConscious)) continue;
                currentExplorationObservers.Add(id);
                RefreshExplorationObserver(id, actor.Cell);
            }
            foreach (string id in explorationObservers)
                if (!currentExplorationObservers.Contains(id)) Exploration.RemoveObserver(id);
            explorationObservers.Clear();
            foreach (string id in currentExplorationObservers) explorationObservers.Add(id);
            bool initialSurvey = !Exploration.Initialized && currentExplorationObservers.Count > 0;
            if (observedLightRevision != lightRevision || observedTopologyRevision != Grid.Revision)
            {
                if (!Environment.Query.TryGetCellValues(explorationDefinition.LightChannel, out var levels))
                    throw new InvalidOperationException("Exploration requires a cell lighting field.");
                Exploration.UpdateIllumination(levels, explorationDefinition.VisibilityThreshold, initialSurvey);
                observedLightRevision = lightRevision; observedTopologyRevision = Grid.Revision;
                // UpdateIllumination has already observed all visible liquid and facility details.
                exploredLiquidRevision = liquids?.Revision ?? -1;
                exploredGridRevision = Grid.Revision;
            }
            if (initialSurvey)
            {
                // The authored starting settlement is familiar even before its first lamp is built.
                // This records navigation memory only; illumination still owns screen visibility.
                initialExplorationArea.Clear();
                for (int y = 0; y < Grid.Height; y++)
                    for (int x = 0; x < Grid.Width; x++)
                    {
                        var cell = new CellCoord(x, y);
                        if (Grid.TryGetCell(cell, out var data) && data.Area == CellArea.Interior && !data.IsNaturalTerrain && !data.IsExcavated)
                            initialExplorationArea.Add(cell);
                    }
                Exploration.RememberInitialBuiltArea(initialExplorationArea);
                initialExplorationArea.Clear();
                for (int y = 0; y < Grid.Height; y++)
                    for (int x = 0; x < Grid.Width; x++)
                    {
                        var cell = new CellCoord(x, y);
                        if (Exploration.Read(cell) != CellKnowledge.Unknown) initialExplorationArea.Add(cell);
                    }
                Exploration.AllowInitialArea(initialExplorationArea);
            }
            // A retained dig designation authorizes its face when it becomes known.
            foreach (var cell in Construction.Ground.PendingExcavationPlans)
                if (Exploration.Read(cell) != CellKnowledge.Unknown && !Exploration.IsWorkAllowed(cell))
                { excavationPermission[0] = cell; Exploration.TrySetWorkAccess(excavationPermission, true, out _); }
            Construction.Ground.RefreshExcavationPlans();
            long liquidRevision = liquids?.Revision ?? -1;
            if (exploredLiquidRevision != liquidRevision || exploredGridRevision != Grid.Revision)
            {
                exploredLiquidRevision = liquidRevision; exploredGridRevision = Grid.Revision;
                Exploration.RefreshVisibleDetails();
            }
        }

        private void RefreshExplorationObserver(string id, CellCoord cell)
        {
            int radius = Environment.Query.TryGetValue(explorationDefinition.LightChannel, cell, out float light) &&
                light >= explorationDefinition.LightThreshold ? explorationDefinition.LightRadius : explorationDefinition.DarkRadius;
            if (!Construction.Workforce.TryReadTraversalPolicy(id, out var policy))
                throw new InvalidOperationException("Missing local observer mobility: " + id);
            // Stair travel can put the logical body column across an opaque floor. Keep its
            // observing point below that occluder until the logical step emerges above it.
            int eyeHeight = 0;
            while (eyeHeight + 1 < policy.StandingHeightCells && cell.Y + eyeHeight + 1 < Grid.Height &&
                Grid.HasLineOfSight(cell, new CellCoord(cell.X, cell.Y + eyeHeight + 1))) eyeHeight++;
            Exploration.UpdateObserver(id, cell, radius, eyeHeight);
        }

        private sealed class WorldSurveyWork : IResidentSurveyWork
        {
            private readonly GridWorld world;
            internal WorldSurveyWork(GridWorld world) { this.world = world; TraversalAllowed = CanTraverse; }
            public Predicate<CellCoord> TraversalAllowed { get; }
            public bool HasAvailableWork(string resident) => world.Exploration.HasSurveyWork;
            public bool CanTraverse(CellCoord cell) => world.Exploration.Read(cell) != CellKnowledge.Unknown;
            public bool TryBegin(string resident, CellCoord origin, Predicate<CellCoord> canReach, out CellCoord destination)
            {
                bool result = world.Exploration.TryClaimSurvey(resident, origin, canReach, out var assignment, world.Grid.Revision + world.Navigation.Revision + world.Environment.Revision,
                    canOpenDoor: edge => CanOpenDoor(resident, edge));
                destination = result ? assignment.Destination : default;
                return result;
            }
            public bool TryReadDestination(string resident, out CellCoord destination)
            {
                bool result = world.Exploration.TryGetSurveyAssignment(resident, out var assignment);
                destination = result ? assignment.Destination : default;
                return result;
            }
            public bool TryContinue(string resident, CellCoord origin, Predicate<CellCoord> canReach, out CellCoord destination)
            {
                // Survey interaction occurs only after the ordinary mover has reached the known doorstep.
                for (int side = 0; side < 2; side++)
                {
                    var edge = new BoundaryCoord(origin.X + side, origin.Y, BoundaryAxis.Vertical);
                    if (world.Exploration.CanInspectSurveyDoor(resident, origin, edge) && CanOpenDoor(resident, edge))
                        world.doorPassages.TryOpen(edge);
                }
                world.RefreshExplorationObserver(resident, origin);
                bool result = world.Exploration.TryAdvanceSurvey(resident, origin, canReach, out var assignment, canOpenDoor: edge => CanOpenDoor(resident, edge));
                destination = result ? assignment.Destination : default;
                return result;
            }
            private bool CanOpenDoor(string resident, BoundaryCoord edge) =>
                world.Exploration.TryReadRememberedBoundary(edge, out var memory) && memory.Boundary.Kind == BoundaryKind.ClosedDoor &&
                world.Construction.Workforce.TryReadTraversalPolicy(resident, out var policy) && policy.CanOpenDoors &&
                world.Grid.GetBoundary(edge).Kind == BoundaryKind.ClosedDoor && policy.CanPass(world.Grid.GetBoundary(edge));
            public void Release(string resident) => world.Exploration.ReleaseSurvey(resident);
        }

        private sealed class ExplorationTraversal : ITraversalCellAccess
        {
            private readonly GridWorld world;
            internal ExplorationTraversal(GridWorld world) => this.world = world;
            public long Revision => world.Exploration.AccessRevision;
            public bool Allows(string residentId, CellCoord cell, TraversalAccessScope scope)
            {
                if (!world.Residents.TryReadAllegiance(residentId, out var side) || side != CharacterAllegiance.Ally) return true;
                if (!world.Exploration.Initialized) return true;
                return scope == TraversalAccessScope.GeneralWork ? world.Exploration.IsWorkAllowed(cell) :
                    world.Exploration.Read(cell) != CellKnowledge.Unknown;
            }
        }

        private sealed class ObservedCellDetails : IRevisionedObservedCellDetails
        {
            private readonly GridWorld world;
            private readonly Dictionary<string, RememberedFacility> geometry = new(StringComparer.Ordinal);
            private long revision = -1;
            internal ObservedCellDetails(GridWorld world) => this.world = world;
            public long LiquidRevision => world.liquids?.Revision ?? -1;
            public long FacilityRevision => world.Grid.PlacementRevision;
            public ObservedLiquid ReadLiquid(CellCoord cell)
            {
                float depth = world.liquids?.DepthAt(cell) ?? 0;
                return depth == 0 ? default : new ObservedLiquid(world.liquids.FluidAt(cell), depth);
            }
            public void CollectFacilities(CellCoord cell, List<RememberedFacility> destination)
            {
                if (revision != world.Grid.PlacementRevision) { geometry.Clear(); revision = world.Grid.PlacementRevision; }
                var occupants = world.Grid.GetPlacements(cell);
                for (int slot = 0; slot < occupants.Count; slot++)
                {
                    var placement = occupants[slot];
                    if (!geometry.TryGetValue(placement.Id, out var memory))
                    {
                        if (!world.Facilities.TryGetSnapshot(placement.Id, out var facility)) continue;
                        var occupied = new CellCoord[placement.Footprint.Count];
                        for (int i = 0; i < occupied.Length; i++) occupied[i] = placement.GetCell(i);
                        memory = new RememberedFacility(placement.Id, facility.Definition.Id, facility.Cell, facility.Rotation, occupied);
                        geometry.Add(placement.Id, memory);
                    }
                    destination.Add(memory);
                }
            }
        }
    }
}
