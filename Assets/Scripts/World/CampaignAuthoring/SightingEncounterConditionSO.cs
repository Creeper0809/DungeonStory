using DungeonStory.World.Encounters;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Encounters/Sighting Condition")]
    public sealed class SightingEncounterConditionSO : EncounterConditionSO
    {
        [SerializeField] private bool observerMustSee;
        [SerializeField] private bool mustBeSeen;
        internal override EncounterCondition Compile() => new SightingEncounterCondition(observerMustSee, mustBeSeen);
    }
}
