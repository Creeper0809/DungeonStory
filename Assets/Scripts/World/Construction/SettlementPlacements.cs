using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    // A committed placement changes the site, supply and spatial indexes together.
    public sealed class SettlementPlacements
    {
        private readonly WorldGridSimulation simulation;
        private readonly ConstructionSystem construction;
        private readonly FacilitySimulation facilities;
        private readonly Predicate<string> occupied;
        private readonly Action<Exception> reportError;

        public SettlementPlacements(WorldGridSimulation simulation, ConstructionSystem construction,
            FacilitySimulation facilities, Predicate<string> occupied, Action<Exception> reportError)
        {
            this.simulation = simulation;
            this.construction = construction;
            this.facilities = facilities;
            this.occupied = occupied;
            this.reportError = reportError;
        }

        private Action<GridChange> observers;
        private Delegate[] subscribers = Array.Empty<Delegate>();
        private Queue<GridChange> pendingChanges;
        public bool IsNotifying { get; private set; }

        public event Action<GridChange> Changed
        {
            add { observers += value; subscribers = observers?.GetInvocationList() ?? Array.Empty<Delegate>(); }
            remove { observers -= value; subscribers = observers?.GetInvocationList() ?? Array.Empty<Delegate>(); }
        }
        public bool TryPlace(PlacementRequest request, out GridChange change, out GridFailure failure)
        {
            if (!TryPlaceFootprint(request, out change, out failure)) return false;
            Publish(change);
            return true;
        }
        public bool TryPlaceFootprint(PlacementRequest request, out GridChange change, out GridFailure failure)
        {
            if (construction.OwnsSiteId(request.Id)) { change = default; failure = GridFailure.DuplicateId; return false; }
            return simulation.TryPlace(request, out change, out failure);
        }
        public bool TryRemove(string id, out GridChange change, out GridFailure failure)
        {
            if (construction.HasActiveSite(id))
            {
                bool spatial = construction.TryGetSite(id, out var site) && site.Kind == ConstructionProjectKind.Build && site.Definition is FacilityDefinition;
                if (!construction.CancelPlacement(id, out change, out failure)) return false;
                if (spatial) Publish(change);
                return true;
            }
            else
            {
                if (facilities.Facilities.TryGetSnapshot(id, out var node) && node.Ruined)
                { change = default; failure = GridFailure.FacilityInUse; return false; }
                if (!construction.CanRemoveSupply(id)) { change = default; failure = GridFailure.FacilityInUse; return false; }
                if (!RemoveRegisteredPlacement(id, out change, out failure)) return false;
            }
            Publish(change);
            return true;
        }
        public bool RemoveRegisteredPlacement(string id, out GridChange change, out GridFailure failure)
        {
            if (HasActiveUse(id) || !facilities.CanRemove(id)) { change = default; failure = GridFailure.FacilityInUse; return false; }
            if (!simulation.TryRemove(id, out change, out failure)) return false;
            if (facilities.HasRestockRequests(id))
                construction.Workforce.CancelRestockingAt(id);
            facilities.Removed(id);
            construction.ForgetSupply(id);
            return true;
        }
        public bool HasActiveUse(string id) => occupied(id) || construction.Shipments.UsesSource(id);
        public bool TryChangeBoundary(BoundaryCoord edge, CellBoundary value, out GridChange change, out GridFailure failure)
            => TryChangeBoundaries(new[] { new BoundaryEdit(edge, value) }, out change, out failure);
        public bool TryChangeBoundaries(IReadOnlyList<BoundaryEdit> edits, out GridChange change, out GridFailure failure)
        {
            change = default;
            try { return simulation.TryChangeBoundaries(edits, out change, out failure); }
            finally
            {
                // Grid sets the delta at commit. A later module failure must still reach observers.
                if (change.Boundaries?.Count > 0)
                {
                    construction.Boundaries.SpatialChanged(change.Boundaries);
                    Publish(change);
                }
            }
        }

        // A subscriber may issue another command. Finish delivering the current revision first.
        public void Publish(GridChange change)
        {
            if (subscribers.Length == 0) return;
            if (IsNotifying)
            {
                (pendingChanges ??= new Queue<GridChange>()).Enqueue(change);
                return;
            }
            IsNotifying = true;
            try
            {
                do
                {
                    foreach (Action<GridChange> observer in subscribers)
                    {
                        try { observer(change); }
                        catch (Exception ex) { reportError(ex); }
                    }
                } while (pendingChanges != null && pendingChanges.TryDequeue(out change));
            }
            finally { IsNotifying = false; }
        }

    }
}
