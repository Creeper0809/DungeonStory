using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Survey")]
    public sealed class ResidentSurveySO : ResidentExecutorSO
    {
        internal override ResidentExecutor Compile(ResidentActionContent content) => ResidentSurveyExecutor.Instance;
    }
}
