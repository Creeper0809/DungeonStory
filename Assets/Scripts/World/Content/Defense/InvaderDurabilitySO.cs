using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Defense/Invader Durability")]
    public sealed class InvaderDurabilitySO : ScriptableObject
    {
        [SerializeField, Min(1), Tooltip("Immutable scale used only to migrate legacy saves. Character anatomy owns current injuries and readiness.")]
        private int hitPoints = 1;
        internal int LegacyHitPoints => hitPoints;
    }
}
