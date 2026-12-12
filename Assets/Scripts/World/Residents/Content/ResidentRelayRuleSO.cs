using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Journal/Relay Rule")]
    public sealed class ResidentRelayRuleSO : ScriptableObject
    {
        [SerializeField, Min(.01f)] private float lifetimeSeconds = 180;
        [Tooltip("Zero keeps the claim with direct witnesses.")]
        [SerializeField, Min(0)] private int maxHops = 3;
        [SerializeField, Min(1)] private int selectionWeight = 1;
        internal float LifetimeSeconds => lifetimeSeconds;
        internal int MaxHops => maxHops;
        internal int SelectionWeight => selectionWeight;
    }
}
