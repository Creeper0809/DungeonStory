using System;
using DungeonStory.World.Medicine;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Effects/Fit Implant")]
    public sealed class FitImplantEffectSO : SurgeryEffectSO
    {
        [SerializeField] private BodyImplantSO implant;
        [SerializeField] private WorldItemSO component;
        internal override MedicalEffect Compile(Func<WorldItemSO, string> requireItem, Predicate<BodyImplantSO> supports, out string material, Func<WorldItemSO, string> requireIndividual = null)
        {
            if (!implant || !supports(implant)) throw new ArgumentException("Implant has no compatible registered body: " + name);
            material = requireItem(component);
            return new FitImplantEffect(implant.Id);
        }
    }
}
