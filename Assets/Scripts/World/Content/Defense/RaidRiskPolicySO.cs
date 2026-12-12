using DungeonStory.World.Industry;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Defense/Personal risk policy")]
    public sealed class RaidRiskPolicySO : ScriptableObject
    {
        [SerializeField,Min(0)] private double observationRange=8;
        [SerializeField,Min(.01f)] private double memorySeconds=120;
        [SerializeField,Min(0)] private double weight=1;
        [SerializeField,Min(0)] private int trapCentiseconds=1000,blockadeCentiseconds=200;
        public RaidRiskPolicyDefinition Compile()=>new(observationRange,memorySeconds,weight,trapCentiseconds,blockadeCentiseconds);
    }
}
