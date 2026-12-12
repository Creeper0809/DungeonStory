using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class BodyPregnancyStressSO : ScriptableObject
    {
        internal abstract BodyPregnancyStress Compile(Dictionary<BodyCapacitySO, int> columns,
            HashSet<WoundIllnessSO> illnesses, HashSet<BodySubstanceSO> substances);
    }
}
