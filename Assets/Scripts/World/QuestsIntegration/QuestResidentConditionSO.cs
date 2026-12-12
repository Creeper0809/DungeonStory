using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Conditions/Bound resident exists")]
    public sealed class QuestResidentConditionSO : QuestConditionSO
    {
        internal override QuestTargetKind? TargetKind => QuestTargetKind.Resident;
        private enum Relation { Issuer, Target }
        [SerializeField] private Relation relation;
        internal override IQuestConditionDefinition CompileCore(QuestCompilation context)
        {
            bool issuer = !TargetSlot && relation == Relation.Issuer;
            if (!System.Enum.IsDefined(typeof(Relation), relation)) throw new System.ArgumentException("Invalid resident relation.");
            return new ValueCondition(binding => context.HasResident(issuer ? binding.IssuerKey : binding.TargetKey), usesTarget: !issuer);
        }
    }
}
