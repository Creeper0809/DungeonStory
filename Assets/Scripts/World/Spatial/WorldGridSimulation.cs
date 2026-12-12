using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;

namespace DungeonStory.World.Spatial
{
    // Owns a fresh grid and its dependent simulations. GridWorld keeps this command handle private.
    public sealed class WorldGridSimulation
    {
        public Grid Grid { get; }
        public RoomMap Rooms { get; }
        public EnvironmentSimulation Environment { get; }
        public NavigationService Navigation { get; }
        private readonly GasField gasField;
        private ITraversalMedium fluidMedium;
        public void BindFluidMedium(ITraversalMedium medium)
        {
            Environment.RequireIdle();
            if (medium == null) throw new ArgumentNullException(nameof(medium));
            if (fluidMedium != null && !ReferenceEquals(fluidMedium, medium)) throw new InvalidOperationException("World fluid medium is already bound.");
            Navigation.BindMedium(medium);
            gasField.BindFluidMedium(medium);
            fluidMedium = medium;
        }

        public WorldGridSimulation(int width, int height, CellData initialCell, IReadOnlyList<GasDefinition> gases)
            : this(new Grid(width, height, initialCell), gases) { }

        public WorldGridSimulation(int width, int height, CellData[] cells, IReadOnlyList<BoundaryEdit> edges,
            IReadOnlyList<PlacementRequest> placements, IReadOnlyList<GasDefinition> gases)
            : this(Grid.FromGeometry(width, height, cells, edges, placements), gases) { }

        public static (Grid Grid, NavigationService Navigation) CreateGeometryQueries(int width, int height, CellData[] cells,
            IReadOnlyList<BoundaryEdit> edges, IReadOnlyList<TraversalLink> links)
        {
            var grid = Grid.FromGeometry(width, height, cells, edges, Array.Empty<PlacementRequest>());
            var navigation = new NavigationService(grid, null);
            foreach (var link in links)
                if (!navigation.TryAddLink(link, out var reason)) throw new ArgumentException("Invalid geometry link: " + reason);
            return (grid, navigation);
        }

        public static WorldGridSimulation FromCheckpoint(int width, int height, CellData[] cells, IReadOnlyList<BoundaryEdit> edges,
            IReadOnlyList<PlacementRequest> placements, IReadOnlyList<GasDefinition> gases, EnvironmentCheckpoint[] records,
            IReadOnlyList<EnvironmentModuleFactory> moduleFactories = null, IReadOnlyList<GasDefinition> sceneGases = null)
        {
            if (records == null) throw new ArgumentNullException(nameof(records));
            var candidate = new WorldGridSimulation(Grid.FromGeometry(width, height, cells, edges, placements), gases, sceneGases);
            if (moduleFactories != null)
                foreach (var create in moduleFactories)
                    candidate.RegisterEnvironmentModule(create);
            candidate.Environment.RestoreCheckpoint(records);
            return candidate;
        }

        private WorldGridSimulation(Grid grid, IReadOnlyList<GasDefinition> gases, IReadOnlyList<GasDefinition> sceneGases = null)
        {
            Grid = grid;
            Rooms = new RoomMap(grid);
            Environment = new EnvironmentSimulation(Rooms);
            Environment.Register(new RoomTemperatureSystem(grid, Rooms));
            gasField = new GasField(grid, gases, sceneGases);
            Environment.Register(gasField);
            Environment.Register(new LightingField(grid, Rooms));
            Navigation = new NavigationService(grid, Environment.Query);
        }

        public bool TryPlace(PlacementRequest request, out GridChange change, out GridFailure failure)
        {
            Environment.RequireIdle();
            return Grid.TryApplyPlacement(request, out change, out failure);
        }
        public bool CanExcavate(CellCoord cell) => Grid.CanExcavate(cell, out _);
        public bool TryExcavate(CellCoord cell, out GridChange change, out GridFailure failure)
        {
            Environment.RequireIdle();
            if (!Grid.TryExcavate(cell, out change, out failure)) return false;
            var rooms = Rooms.Apply(change);
            Environment.TopologyChanged(change, rooms);
            return true;
        }
        public bool TryRemove(string id, out GridChange change, out GridFailure failure)
        {
            Environment.RequireIdle();
            return Grid.TryRemovePlacement(id, out change, out failure);
        }

        public bool TrySetBoundaryOpen(BoundaryCoord edge,bool open,Predicate<BoundaryCoord> bodyOccupied,
            out GridChange change,out GridFailure failure)
        {
            if(bodyOccupied==null)throw new ArgumentNullException(nameof(bodyOccupied));
            change=default;failure=GridFailure.None;
            if(!Grid.ContainsBoundary(edge)){failure=GridFailure.OutOfBounds;return false;}
            var boundary=Grid.GetBoundary(edge);
            if(!boundary.CanOpen){failure=GridFailure.InvalidRequest;return false;}
            if(!open && boundary.Kind==BoundaryKind.OpenDoor && bodyOccupied(edge))
            {failure=GridFailure.Occupied;return false;}
            return TryChangeBoundaries(new[]{new BoundaryEdit(edge,boundary.WithDoorOpen(open))},out change,out failure);
        }

        public bool TryChangeBoundaries(IReadOnlyList<BoundaryEdit> edits, out GridChange change, out GridFailure failure)
        {
            Environment.RequireIdle();
            if (!Grid.TryChangeBoundaries(edits, out change, out failure)) return false;
            var roomChange = (change.Impact & BoundaryImpact.Rooms) != 0 ? Rooms.Apply(change) : RoomChange.Empty;
            if (change.Impact != BoundaryImpact.None) Environment.TopologyChanged(change, roomChange);
            return true;
        }

        public bool TryAddTraversalLink(TraversalLink link, out GridFailure failure) => Navigation.TryAddLink(link, out failure);
        public bool TryRemoveTraversalLink(string id, out GridFailure failure) => Navigation.TryRemoveLink(id, out failure);
        public void RegisterEnvironmentModule(IEnvironmentModule module) => Environment.Register(module);
        public void RegisterEnvironmentModule(EnvironmentModuleFactory create)
        {
            if (create == null) throw new ArgumentNullException(nameof(create));
            Environment.Register(create(new EnvironmentModuleContext(Grid, Rooms, Environment.Query)));
        }
        public void AdvanceEnvironment(double delta, EnvironmentStepInputs inputs) => Environment.Advance(delta, inputs);
        public EnvironmentCheckpoint[] CaptureEnvironment() => Environment.CaptureCheckpoint();
    }
}
