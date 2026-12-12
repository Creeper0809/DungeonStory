using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Seats")]
    public sealed class FacilitySeatsSO : FacilityFeatureSO
    {
        [SerializeField, Min(1)] private int count = 1;
        [Tooltip("Optional local service cell for each seat. Empty uses the lower contour of the rotated footprint. Repeated cells distribute seats horizontally within that cell.")]
        [SerializeField] private Vector2Int[] seatCells = Array.Empty<Vector2Int>();
        [SerializeField] private WorldTagSO serviceTag;
        [SerializeField] private WorldTagSO[] mealTags = Array.Empty<WorldTagSO>();
        [Tooltip("Allow rescue workers to reserve these places for patients.")]
        [SerializeField] private bool medicalBed;
        internal override void Apply(FacilityFeatures f, ContentRelations relations)
        {
            f.RequireSingle(this);
            if (count < 1) throw new ArgumentException($"Invalid seat count on {name}.");
            f.Seats = count;
            if (seatCells == null) throw new ArgumentException("Missing seat cell list on " + name);
            f.SeatCells = seatCells.Length == 0 ? null : Array.ConvertAll(seatCells,
                cell => new DungeonStory.World.Spatial.CellCoord(cell.x, cell.y));
            f.IsMedicalBed = medicalBed;
            f.ServiceTag = serviceTag ? relations.Tag(serviceTag) : null;
            f.MealTags = Array.ConvertAll(mealTags ?? throw new ArgumentException("Missing meal tags on " + name), relations.Tag);
        }
    }
}
