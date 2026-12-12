using DungeonStory.World.Campaign;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Campaign/Raid Pacing")]
    public sealed class RaidPacingSO : ScriptableObject
    {
        [SerializeField,Range(.01f,1)] private double strainThreshold=.15;
        [SerializeField,Range(.01f,1)] private double recoveryThreshold=.4;
        [SerializeField,Range(.01f,1)] private double reducedFraction=.5;
        [SerializeField,Min(1)] private double intervalMultiplier=1.5;
        [SerializeField,Min(.01f)] private double recheckInterval=5;
        [SerializeField,Min(.01f)] private double recoverySeconds=60;
        [SerializeField,Min(.01f)] private double recoveryCooldown=600;
        [SerializeField,Min(.01f)] private double invadersPerReadyResident=2;
        internal RaidPacingDefinition Compile()=>new(strainThreshold,recoveryThreshold,reducedFraction,
            intervalMultiplier,recheckInterval,recoverySeconds,recoveryCooldown,invadersPerReadyResident);
    }
}
