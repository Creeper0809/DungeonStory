namespace DungeonStory.World.Content
{
    // The progression owns the next stage, work and materials. This feature grants
    // the physical facility permission to execute that existing progression job.
    [UnityEngine.CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Stage Upgrade")]
    public sealed class FacilityUpgradeSO : FacilityFeatureSO
    {
        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            features.RequireSingle(this);
            features.SupportsStageUpgrade = true;
        }
    }
}
