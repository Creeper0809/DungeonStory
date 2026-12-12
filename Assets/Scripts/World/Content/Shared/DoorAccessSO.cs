using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Door Access")]
    public sealed class DoorAccessSO : ScriptableObject
    {
        [Tooltip("Stable access bits shared by doors and actor profiles. All required door bits must be granted.")]
        [SerializeField] private uint requiredAccess;
        public uint RequiredAccess => requiredAccess;
    }
}
