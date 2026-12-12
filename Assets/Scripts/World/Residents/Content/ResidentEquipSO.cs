using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Actions/Equip")]
    public sealed class ResidentEquipSO : ResidentExecutorSO
    {
        internal override ResidentExecutor Compile(ResidentActionContent content) => new ResidentEquipmentExecutor();
    }
}
