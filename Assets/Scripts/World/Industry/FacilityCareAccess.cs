using System.Collections.Generic;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public readonly struct MedicalBed
    {
        public string Id { get; }
        public CellCoord Cell { get; }

        internal MedicalBed(FacilityNode node)
        {
            Id = node.Id;
            Cell = node.Definition.WorldCell(node.Cell, node.Rotation, node.Definition.Shape.GetOffset(0));
        }
    }

    public sealed class FacilityCareAccess
    {
        private readonly FacilitySystem facilities;
        internal FacilityCareAccess(FacilitySystem facilities) => this.facilities = facilities;

        public IReadOnlyList<string> ItemIds => facilities.ItemIds;
        public bool MatchesItem(string item, string filter) => facilities.MatchesItem(item, filter);
        public bool TryBookMedicalBed(string id, string patient, bool restoring) => facilities.TryBookMedicalBed(id, patient, restoring);
        public bool ReleaseMedicalBed(string id, string patient) => facilities.ReleaseMedicalBed(id, patient);

        public bool TryReadMedicalBed(string id, out MedicalBed? bed)
        {
            bed = facilities.TryGet(id, out var node) && node.Operational && node.Definition.IsMedicalBed ? new MedicalBed(node) : (MedicalBed?)null;
            return bed.HasValue;
        }

        private static bool HasVacancy(FacilityNode node) =>
            node.Operational && node.Definition.IsMedicalBed && node.OccupiedSeats < node.Definition.Seats;

        public bool HasVacantMedicalBed()
        {
            foreach (var node in facilities.Nodes)
                if (HasVacancy(node)) return true;
            return false;
        }

        public bool TryFindMedicalBed(CellCoord patient, NavigationService navigation, TraversalPolicy policy, out MedicalBed? bed)
        {
            bed = null;
            long shortest = long.MaxValue;
            foreach (var node in facilities.Nodes)
            {
                if (!HasVacancy(node)) continue;
                var candidate = new MedicalBed(node);
                var route = navigation.FindPath(patient, candidate.Cell, policy);
                if (route.Status != PathStatus.Success || route.Cost >= shortest) continue;
                shortest = route.Cost;
                bed = candidate;
            }
            return bed.HasValue;
        }
    }
}
