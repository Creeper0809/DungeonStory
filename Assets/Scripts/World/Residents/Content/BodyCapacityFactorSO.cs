using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Body Capacity Factor")]
    public sealed class BodyCapacityFactorSO : CharacterPerformanceSO
    {
        public void RequireApplicableContribution(BodyPlanSO plan)
        {
            if (!HasApplicableContribution(plan))
                throw new System.ArgumentException($"Nutrition has no applicable capacity on {plan.name}.");
        }
    }
}
