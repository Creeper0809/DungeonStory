using System.Collections.Generic;
namespace DungeonStory.World.Spatial
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    internal static class PlacementRules
    {
        public static GridFailure EvaluatePlacement(Grid grid, PlacementRequest request)
        {
            if (grid == null || request.Footprint == null || string.IsNullOrWhiteSpace(request.Id)) return GridFailure.InvalidRequest;
            if (grid.TryGetPlacement(request.Id, out _)) return GridFailure.DuplicateId;
            Footprint shape = request.Footprint;
            if (request.Origin.X < 0 || request.Origin.Y < 0
                || (long)request.Origin.X + shape.MaxX >= grid.Width
                || (long)request.Origin.Y + shape.MaxY >= grid.Height) return GridFailure.OutOfBounds;
            var proposed = new PlacementRecord(request);
            for (int i = 0; i < shape.Count; i++)
            {
                CellCoord cell = proposed.GetCell(i);
                grid.TryGetCell(cell, out var data);
                if (data.Area == CellArea.Blocked || data.Terrain == TerrainKind.DeepWater) return GridFailure.NotBuildable;
                if(shape.BlocksMovement && grid.GetBoundary(new BoundaryCoord(cell.X,cell.Y,BoundaryAxis.Horizontal)).CanOpen ||
                    (shape.BlocksMovement || shape.ProvidesSupport) && grid.GetBoundary(new BoundaryCoord(cell.X,cell.Y+1,BoundaryAxis.Horizontal)).CanOpen)
                    return GridFailure.Occupied;
                foreach (var existing in grid.GetPlacements(cell))
                    if (shape.Layer != OccupancyLayer.Utility && existing.Footprint.Layer == shape.Layer) return GridFailure.Occupied;
            }
            for (int i = 0; i < shape.Count; i++)
                if (!CellHasSupport(grid, proposed, proposed.GetCell(i), shape.Support, null, null))
                    return GridFailure.Unsupported;
            return GridFailure.None;
        }

        public static GridFailure EvaluateRemoval(Grid grid, string id)
        {
            if (grid == null || string.IsNullOrWhiteSpace(id)) return GridFailure.InvalidRequest;
            if (!grid.TryGetPlacement(id, out var removed)) return GridFailure.NotFound;
            if (removed.Footprint.ProvidesSupport)
                for (int i = 0; i < removed.Footprint.Count; i++)
                {
                    var cell = removed.GetCell(i);
                    if (!OccupantsKeepSupport(grid, new CellCoord(cell.X, cell.Y + 1), SupportRequirement.Floor, id, null))
                        return GridFailure.WouldRemoveSupport;
                }
            return GridFailure.None;
        }

        internal static bool CanChangeBoundaries(Grid grid, IReadOnlyList<BoundaryDelta> deltas,
            IReadOnlyDictionary<BoundaryCoord, CellBoundary> replacements)
        {
            for (int i = 0; i < deltas.Count; i++)
            {
                var delta = deltas[i];
                if (!delta.Before.SupportsAttachment || delta.After.SupportsAttachment) continue;
                var edge = delta.Edge;
                bool wall = edge.Axis == BoundaryAxis.Vertical;
                var before = wall ? new CellCoord(edge.X - 1, edge.Y) : new CellCoord(edge.X, edge.Y - 1);
                var after = new CellCoord(edge.X, edge.Y);
                if (!OccupantsKeepSupport(grid, before, wall ? SupportRequirement.Wall : SupportRequirement.Ceiling, null, replacements)
                    || !OccupantsKeepSupport(grid, after, wall ? SupportRequirement.Wall : SupportRequirement.Floor, null, replacements))
                    return false;
            }
            return true;
        }

        private static bool OccupantsKeepSupport(Grid grid, CellCoord cell, SupportRequirement affected, string excluded,
            IReadOnlyDictionary<BoundaryCoord, CellBoundary> replacements)
        {
            if (!grid.Contains(cell)) return true;
            var occupants = grid.GetPlacements(cell);
            for (int i = 0; i < occupants.Count; i++)
            {
                var item = occupants[i];
                if (item.Id != excluded && !CellHasSupport(grid, item, cell, item.Footprint.Support & affected, excluded, replacements))
                    return false;
            }
            return true;
        }

        private static bool CellHasSupport(Grid grid, PlacementRecord placement, CellCoord cell, SupportRequirement required,
            string excluded, IReadOnlyDictionary<BoundaryCoord, CellBoundary> replacements)
        {
            var shape = placement.Footprint;
            int dx = cell.X - placement.Origin.X, dy = cell.Y - placement.Origin.Y;
            if ((required & SupportRequirement.Floor) != 0
                && !shape.ContainsOffset(new CellCoord(dx, dy - 1))
                && !Boundary(grid, new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Horizontal), replacements).SupportsAttachment
                && !SupportsFromBelow(grid, cell, excluded)) return false;
            if ((required & SupportRequirement.Ceiling) != 0
                && !shape.ContainsOffset(new CellCoord(dx, dy + 1))
                && !Boundary(grid, new BoundaryCoord(cell.X, cell.Y + 1, BoundaryAxis.Horizontal), replacements).SupportsAttachment)
                return false;
            return (required & SupportRequirement.Wall) == 0
                || Boundary(grid, new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Vertical), replacements).SupportsAttachment
                || Boundary(grid, new BoundaryCoord(cell.X + 1, cell.Y, BoundaryAxis.Vertical), replacements).SupportsAttachment;
        }

        private static bool SupportsFromBelow(Grid grid, CellCoord cell, string excluded)
        {
            if (grid.HasNaturalSupport(cell)) return true;
            if (cell.Y == 0) return false; // Foundation is an explicit boundary, not an invisible fallback.
            foreach (var item in grid.GetPlacements(new CellCoord(cell.X, cell.Y - 1)))
                if (item.Id != excluded && item.Footprint.ProvidesSupport) return true;
            return false;
        }

        private static CellBoundary Boundary(Grid grid, BoundaryCoord edge, IReadOnlyDictionary<BoundaryCoord, CellBoundary> replacements)
            => replacements != null && replacements.TryGetValue(edge, out var value) ? value : grid.GetBoundary(edge);
    }
}
