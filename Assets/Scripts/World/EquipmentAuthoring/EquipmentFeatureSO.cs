using DungeonStory.World.Equipment;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class EquipmentFeatureSO : ScriptableObject
    {
        internal virtual void ValidateGasReferences(System.Predicate<EnvironmentChannelSO> registeredGas) { }
        public abstract EquipmentFeature Compile();
    }
}
