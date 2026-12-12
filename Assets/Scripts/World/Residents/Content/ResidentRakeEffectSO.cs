using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Trait Effects/Uncommitted Flirting")]
    public sealed class ResidentRakeEffectSO : ResidentTraitEffectSO
    {
        internal override ResidentTraitEffect Compile(in ResidentTraitCompileContext context) =>
            new UncommittedFlirting();

        internal override string Describe() => "연인이 있어도 다른 사람에게 구애할 수 있고, 연인이 아닌 사람과 한 침대를 써도 불쾌감을 느끼지 않습니다.";

        private sealed class UncommittedFlirting : ResidentTraitEffect
        {
            internal override bool SupportsLiveCondition => false;
            internal override void Apply(ResidentTraitModifiers modifiers) => modifiers.EnableUncommittedFlirting();
        }
    }
}
