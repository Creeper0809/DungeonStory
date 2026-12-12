using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Play Rules/Pretend Shop")]
    public sealed class ResidentShopPlaySO : ResidentPlayRulesSO
    {
        internal override CreateResidentPlayRound Factory => (buyer, seller, seconds) =>
            new ResidentShopRound(buyer, seller, seconds);
    }
}
