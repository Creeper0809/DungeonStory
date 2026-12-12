#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridAreaDefenseTrial
    {
        private const int WorkshopExit = 24, Entrance = 32;
        private static readonly int[] Lanes = { 17, 19, 21 };

        [Serializable] internal sealed class Facility
        {
            public string instanceId, definitionId;
            public int x, y, shots, hits, shotsWith200, hitsWith200, shotsDuringWork, hitsDuringWork, hitsDuringWorkWith200;
            public double firstShotGameSeconds = -1;
            internal Facility(string definition, int x, int y)
            {
                definitionId = definition; instanceId = "crowd-site-" + definition; this.x = x; this.y = y;
            }
        }

        internal readonly Facility[] Facilities = { new Facility("room-guard", WorkshopExit, Lanes[0]),
            new Facility("entry-trap", WorkshopExit, Lanes[1]), new Facility("shock-plate", Entrance - 3, Lanes[2]),
            new Facility("room-discharge-trap", WorkshopExit + 1, Lanes[0]) };

        internal bool IsApproachLane(int x, int y) => x > WorkshopExit && Array.IndexOf(Lanes, y) >= 0;

        internal void AppendFloors(List<BoundaryEdit> layout, int width)
        {
            var floor = new CellBoundary(BoundaryKind.Floor);
            foreach (int y in Lanes)
                for (int x = WorkshopExit; x < width; x++)
                    layout.Add(new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Horizontal), floor));
            // These open doors are traversable and retain their room partition. The third lane has no room sensor.
            for (int lane = 0; lane < 2; lane++)
            {
                int y = Lanes[lane];
                for (int x = WorkshopExit; x < Entrance; x++)
                    layout.Add(new BoundaryEdit(new BoundaryCoord(x, y + 1, BoundaryAxis.Horizontal), floor));
                layout.Add(new BoundaryEdit(new BoundaryCoord(Entrance, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.OpenDoor)));
            }
        }

        internal void PlaceOrders(GridWorld world)
        {
            foreach (var facility in Facilities)
                if (!world.Construction.TryStart(facility.instanceId, facility.definitionId, new CellCoord(facility.x, facility.y), 0, out string error))
                    throw new InvalidOperationException("Area defense construction rejected for " + facility.instanceId + ": " + error);
        }

        internal void OpenWorkshop(GridWorld world)
        {
            var gates = new BoundaryEdit[Lanes.Length];
            for (int i = 0; i < gates.Length; i++)
                gates[i] = new BoundaryEdit(new BoundaryCoord(WorkshopExit, Lanes[i], BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.OpenDoor));
            if (!world.TryChangeBoundaries(gates, out _, out var failure))
                throw new InvalidOperationException("Could not open the area defense workshop: " + failure);
            for (int i = 0; i < 2; i++)
            {
                int y = Lanes[i];
                if (!world.Rooms.TryGetRoom(new CellCoord(WorkshopExit, y), out var host) || host.IsExterior ||
                    !world.Rooms.TryGetRoom(new CellCoord(Entrance - 1, y), out var inside) || inside.Id != host.Id ||
                    !world.Rooms.TryGetRoom(new CellCoord(Entrance, y), out var outside) || outside.Id == host.Id)
                    throw new InvalidOperationException("The defense room must have a traversable entrance from a distinct approach at y=" + y);
            }
        }

        internal void Admit(GridWorld world, int first, int count)
        {
            for (int i = first; i < first + count; i++)
            {
                var entry = GetEntry(i, out string kind);
                if (!world.Defense.TryEnter(kind, entry, new CellCoord(WorkshopExit + 1, entry.Y)))
                    throw new InvalidOperationException($"Could not admit area defense invader {i} ({kind}) on lane {entry.Y}.");
            }
        }

        internal static CellCoord GetEntry(int i, out string kind)
        {
            // Each rank has one actor per approach with the same authored movement speed.
            int rank = i / Lanes.Length;
            kind = rank % 2 == 0 ? "invader:scout" : "invader:brute";
            return new CellCoord(72 + rank, Lanes[i % Lanes.Length]);
        }

        internal void ObserveFire(GridWorld world, double game, bool fullWave, bool working)
        {
            foreach (var facility in Facilities)
            {
                if (!world.Defense.TryReadFacilityActivityForQa(facility.instanceId, out int shots, out int hits))
                    throw new InvalidOperationException("Missing commissioned defense " + facility.instanceId);
                int fired = shots - facility.shots, struck = hits - facility.hits;
                if (fired > 0 && facility.firstShotGameSeconds < 0) facility.firstShotGameSeconds = game;
                if (fullWave) { facility.shotsWith200 += fired; facility.hitsWith200 += struck; }
                if (working) { facility.shotsDuringWork += fired; facility.hitsDuringWork += struck; }
                if (fullWave && working) facility.hitsDuringWorkWith200 += struck;
                facility.shots = shots;
                facility.hits = hits;
            }
        }

        internal void Validate(GridWorld world, List<string> errors, bool paced)
        {
            foreach (var facility in Facilities)
            {
                if (!world.Facilities.TryGetSnapshot(facility.instanceId, out var built) || built.Definition.Id != facility.definitionId)
                    errors.Add("Residents did not commission " + facility.instanceId);
                if (paced)
                {
                    if (facility.shots <= 0 || facility.hits <= 0 || facility.hitsDuringWork <= 0)
                        errors.Add("No hit during concurrent resident hauling and building for " + facility.instanceId);
                    continue;
                }
                if (facility.shotsWith200 <= 0 || facility.hitsWith200 <= 0)
                    errors.Add("No hit with all 200 invaders present for " + facility.instanceId);
                if (facility.hitsDuringWorkWith200 <= 0)
                    errors.Add("No hit with active building, hauling and 200 invaders for " + facility.instanceId);
            }
        }
    }
}
#endif
