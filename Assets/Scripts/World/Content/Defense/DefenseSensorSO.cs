using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Defense/Areas/Circle")]
    public sealed class DefenseSensorSO : DefenseAreaSO
    {
        [SerializeField, Min(1)] private int rangeCells = 4;
#if UNITY_EDITOR
        // Older seeker assets held the target choice. Read only during the editor migration.
        [SerializeField, HideInInspector] private int priority;
        public int LegacyTargetPriority => priority;
#endif
        internal override DefenseArea Compile() => DefenseArea.Circle(rangeCells);
    }
}
