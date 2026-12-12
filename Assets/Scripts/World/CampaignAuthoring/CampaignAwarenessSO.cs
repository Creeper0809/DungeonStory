using DungeonStory.World.Campaign;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Campaign/Awareness")]
    public sealed class CampaignAwarenessSO : ScriptableObject
    {
        [SerializeField, Min(0)] private double maximum = 100;
        [SerializeField, Min(0)] private double returnReportGain = 5;
        [SerializeField, Min(0)] private double decayPerSecond;
        internal CampaignAwarenessDefinition Compile() => new(maximum, returnReportGain, decayPerSecond);
    }
}
