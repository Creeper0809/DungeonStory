using System;
using DungeonStory.World.Medicine;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Effects/Relieve Implant Exposure")]
    public sealed class RelieveImplantExposureEffectSO : SurgeryEffectSO
    {
        [SerializeField] private BodyImplantSO implant;
        [SerializeField] private WorldItemSO medicine;
        [SerializeField, Min(.01f)] private double minimum = 20;
        [SerializeField, Min(.01f)] private double amount = 20;
        internal override MedicalEffect Compile(Func<WorldItemSO, string> requireItem, Predicate<BodyImplantSO> supports,
            out string material, Func<WorldItemSO, string> requireIndividual = null)
        {
            if (!implant || !supports(implant) || string.IsNullOrWhiteSpace(implant.ExposureProfileId))
                throw new ArgumentException("Missing registered active implant on " + name);
            material = requireItem(medicine);
            return new RelieveImplantExposureEffect(implant.ExposureProfileId, minimum, amount);
        }
    }
}
