using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Journal/Witness Rule")]
    public sealed class ResidentWitnessRuleSO : ScriptableObject
    {
        [Tooltip("Participants know the claim directly. Enable to include nearby residents able to see the event.")]
        [SerializeField] private bool includeLocalWitnesses;
        [SerializeField, Min(0)] private int witnessRadius = 4;
        internal bool IncludeLocalWitnesses => includeLocalWitnesses;
        internal int WitnessRadius => witnessRadius;
    }
}
