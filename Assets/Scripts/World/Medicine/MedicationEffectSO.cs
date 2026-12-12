using System;
using DungeonStory.World.Medicine;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Effects/Medication")]
    public sealed class MedicationEffectSO : SurgeryEffectSO
    {
        [SerializeField] private BodyMedicationSO medication;
        internal override MedicalEffect Compile(Func<WorldItemSO, string> requireItem, Predicate<BodyImplantSO> supports, out string material, Func<WorldItemSO, string> requireIndividual = null)
        {
            if (!medication || !medication.Item) throw new ArgumentException("Missing medication or its material on " + name);
            material = requireItem(medication.Item);
            return new MedicationEffect(medication.Id);
        }
    }
}
