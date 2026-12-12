using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Play Rules/Tag")]
    public sealed class ResidentTagPlaySO : ResidentPlayRulesSO
    {
        internal static ResidentPlayRound CreateRound(ResidentAgent visitor, ResidentAgent host, double seconds) =>
            new ResidentTagRound(visitor, host, seconds);
        internal override CreateResidentPlayRound Factory => CreateRound;
    }
}
