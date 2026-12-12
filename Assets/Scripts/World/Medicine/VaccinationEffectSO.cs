using System;
using DungeonStory.World.Medicine;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Effects/Vaccination")]
    public sealed class VaccinationEffectSO : SurgeryEffectSO
    {
        [SerializeField] private BodyVaccineSO vaccine;
        [SerializeField] private WorldItemSO medicalSupply;
        internal override MedicalEffect Compile(Func<WorldItemSO, string> requireItem, Predicate<BodyImplantSO> supports, out string material, Func<WorldItemSO, string> requireIndividual = null)
        {
            if (!vaccine || !medicalSupply) throw new ArgumentException("Missing vaccine or medical supply on " + name);
            material = requireItem(medicalSupply);
            return new VaccinationEffect(vaccine.Id);
        }
    }
}
