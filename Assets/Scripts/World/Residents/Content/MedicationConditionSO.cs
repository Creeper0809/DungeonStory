using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class MedicationConditionSO : ScriptableObject
    {
        internal abstract BodyMedicationCondition Compile();
    }
}
