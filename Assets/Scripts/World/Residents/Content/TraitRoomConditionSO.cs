using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Trait Conditions/Room Enclosure")]
    public sealed class TraitRoomConditionSO : ResidentTraitConditionSO
    {
        [SerializeField] private bool requireIndoor = true;

        internal override bool IsLive => true;
        internal override string Describe() => requireIndoor ? "실내" : "실외";

        internal override ResidentTraitLiveCondition CompileLive(in ResidentTraitCompileContext context)
        {
            bool indoor = requireIndoor;
            return (in ResidentTraitLiveContext live) =>
                live.HasCell && live.IsEnclosedRoom != null && (indoor ? live.IsIndoor : !live.IsIndoor);
        }
    }
}
