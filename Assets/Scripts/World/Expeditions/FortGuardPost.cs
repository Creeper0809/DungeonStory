using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Expeditions
{
    public sealed class FortGuardPost
    {
        public string EntryId { get; }
        public IReadOnlyList<CellCoord> Patrol { get; }
        public int Sight { get; }
        public double StepSeconds { get; }
        public double DwellSeconds { get; }
        public CellCoord? RestCell { get; }
        public FortGuardPost(string entryId, CellCoord[] patrol, int sight, double stepSeconds, double dwellSeconds, CellCoord? restCell = null)
        {
            if (string.IsNullOrWhiteSpace(entryId) || patrol == null || patrol.Length == 1 || sight < 1 ||
                !FortDefinition.Positive(stepSeconds) || !FortDefinition.Positive(dwellSeconds)) throw new ArgumentException("Invalid guard post: " + entryId);
            EntryId = entryId; Patrol = Array.AsReadOnly((CellCoord[])patrol.Clone()); Sight = sight;
            StepSeconds = stepSeconds; DwellSeconds = dwellSeconds; RestCell = restCell;
        }
    }
}
