using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Environmental Emission")]
    public sealed class FacilityEmissionSO : FacilityFeatureSO
    {
        [SerializeField] private EnvironmentChannelSO channel;
        [SerializeField] private Vector2Int localCell;
        [SerializeField] private float strength = 1;
        [SerializeField, Min(0)] private int radius;
        [SerializeField] private FacilityEmissionTrigger trigger;
        internal override void Apply(FacilityFeatures f, ContentRelations relations)
        {
            string key = relations.Channel(channel, strength, radius);
            f.Emissions.Add(new FacilityEmission(key, strength, radius, trigger, new Spatial.CellCoord(localCell.x, localCell.y)));
        }
    }
}
