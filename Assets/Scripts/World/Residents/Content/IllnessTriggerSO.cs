using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class IllnessTriggerSO : ScriptableObject
    {
        internal virtual void ValidateItems(Predicate<WorldItemSO> registeredItem) { }
        internal abstract WoundIllnessRule Bind(string id, string label, string capacity, double factor,
            string recoveryFormula, Predicate<EnvironmentChannelSO> registeredGas);
    }
}
