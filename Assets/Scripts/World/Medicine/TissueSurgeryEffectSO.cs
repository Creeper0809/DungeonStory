using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Effects/Tissue Surgery")]
    public sealed class TissueSurgeryEffectSO : SurgeryEffectSO
    {
        [SerializeField] private BodyImplantSO tissue;
        [SerializeField] private WorldItemSO preservedOrgan;
        [SerializeField] private bool extraction;
        internal override Medicine.MedicalEffect Compile(Func<WorldItemSO, string> requireItem, Predicate<BodyImplantSO> supports, out string material, Func<WorldItemSO, string> requireIndividual = null)
        {
            material = null;
            if (!tissue || !supports(tissue) || !preservedOrgan || requireIndividual == null)
                throw new ArgumentException("Tissue surgery requires a registered implant and an individual organ item: " + name);
            return new Medicine.TissueSurgeryEffect(requireIndividual(preservedOrgan), tissue.Id, extraction);
        }
    }
}
