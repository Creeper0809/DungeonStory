using System;
using DungeonStory.World.Medicine;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Effects/Splint")]
    public sealed class SplintEffectSO : SurgeryEffectSO
    {
        [SerializeField] private bool remove;
        [SerializeField] private WorldItemSO splint;

        internal override MedicalEffect Compile(Func<WorldItemSO, string> requireItem,
            Predicate<BodyImplantSO> supports, out string material, Func<WorldItemSO, string> requireIndividual = null)
        {
            if (!remove && !splint) throw new ArgumentException("Missing splint material on " + name);
            material = remove ? null : requireItem(splint);
            return new SplintEffect(remove);
        }
    }
}
