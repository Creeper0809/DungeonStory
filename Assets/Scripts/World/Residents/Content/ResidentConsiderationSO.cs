using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class ResidentConsiderationSO : ScriptableObject
    {
        // Opt in only when repeated evaluations in one decision context have identical results and no effects.
        internal virtual bool CanShareEvaluation => false;
        internal abstract ResidentConsideration Compile(Dictionary<ResidentNeedSO, int> slots);
    }
}
