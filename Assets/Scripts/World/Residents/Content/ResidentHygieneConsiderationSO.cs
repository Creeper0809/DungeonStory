using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Considerations/Body cleanliness")]
    public sealed class ResidentHygieneConsiderationSO : ResidentConsiderationSO
    {
        [SerializeField] private bool hands;
        internal override bool CanShareEvaluation => true;
        internal override ResidentConsideration Compile(Dictionary<ResidentNeedSO, int> slots) => new HygieneConsideration(hands);
    }
}
