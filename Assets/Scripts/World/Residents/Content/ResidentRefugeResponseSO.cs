using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Responses/Seek Refuge")]
    public sealed class ResidentRefugeResponseSO : ResidentEmergencyResponseSO
    {
        [SerializeField] private bool waitForOriginClear = true;
        internal override ResidentExecutor CreateExecutor() => new EvacuationTree(waitForOriginClear);
    }
}
