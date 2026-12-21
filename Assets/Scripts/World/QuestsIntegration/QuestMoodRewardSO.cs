using System;
using System.Collections.Generic;
using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Rewards/Issuer mood")]
    public sealed class QuestMoodRewardSO : QuestRewardSO
    {
        internal override QuestTargetKind? TargetKind => QuestTargetKind.Resident;
        [SerializeField] private ResidentMoodEffectSO effect;
        internal override IEnumerable<(string suffix, IQuestRewardDefinition reward)> Bind(QuestCompilation context)
        {
            if (!effect) throw new ArgumentException("Missing mood effect.");
            var definition = effect.Compile();
            bool scoped = TargetSlot;
            yield return ("", new OwnerReward((QuestBinding binding, out string reason) => context.Rewards.TryApplyMood(scoped ? binding.TargetKey : binding.IssuerKey, "quest/" + binding.InstanceKey + "/" + definition.Id, definition, out reason), binding => scoped ? context.RequireResidentTarget(binding) : context.RequireIssuer(binding), usesTarget: scoped));
        }
    }
}
