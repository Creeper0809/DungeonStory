using System;
using DungeonStory.World.Runtime;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Work Performance Formula")]
    public sealed class WorkPerformanceFormulaSO : CharacterPerformanceSO
    {

        public CharacterPerformance WorkRule(CharacterPerformance formula, bool legacyPilot)
        {
            if ((!legacyPilot && !IsWorkSpeed) || formula.Primary == null || formula.Primary == formula.Secondary || formula.RequiresContext)
                throw new ArgumentException("Invalid proficiency or input list on " + name);
            return formula;
        }
    }
}
