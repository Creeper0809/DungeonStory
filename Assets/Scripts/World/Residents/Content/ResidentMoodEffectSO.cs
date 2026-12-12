using DungeonStory.World.Residents;
using DungeonStory.World.Content;
using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Rewards/Mood effect definition")]
    public sealed class ResidentMoodEffectSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string displayName;
        [SerializeField, Range(-1, 1)] private double amount = .1;
        [SerializeField, Min(.01f)] private double seconds = 120;
        public MoodEffectDefinition Compile() => new(WorldContentKey.Require(id, name), amount, seconds,
            string.IsNullOrWhiteSpace(displayName) ? name : displayName);
    }
}
