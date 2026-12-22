using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEngine;

namespace DungeonStory.World.Quests.Integration
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Rewards/Rune Circuit")]
    public sealed class QuestRuneRewardSO : QuestRewardSO
    {
        [SerializeField] private RuneDefinitionSO rune;
        [SerializeField, Min(1)] private int count = 1;
        [SerializeField] private CircuitPatternSO pattern;
        [SerializeField, Min(0)] private int reengraveCharges, corruptCharges;

        internal override IEnumerable<(string suffix, IQuestRewardDefinition reward)> Bind(QuestCompilation context)
        {
            if (TargetSlot || string.IsNullOrWhiteSpace(Key) || Key.Trim() != Key || (rune && count <= 0) ||
                reengraveCharges < 0 || corruptCharges < 0 || (!rune && !pattern && reengraveCharges == 0 && corruptCharges == 0))
                throw new ArgumentException("Invalid global workshop reward on " + name);

            var receiver = context.Rewards;
            if (rune)
            {
                string id = rune.Id;
                int units = count;
                yield return ("/rune", new OwnerReward((QuestBinding binding, out string reason) =>
                    receiver.TryGrantRune(id, units, out reason), usesTarget: false));
            }
            if (pattern)
            {
                string id = pattern.Id, key = Key;
                yield return ("/pattern", new OwnerReward((QuestBinding binding, out string reason) =>
                    receiver.TryGrantPattern(id, FormattableString.Invariant($"quest/{binding.InstanceKey.Length}/{binding.InstanceKey}/{key}"),
                        out reason), usesTarget: false));
            }
            if (reengraveCharges > 0 || corruptCharges > 0)
            {
                int rerolls = reengraveCharges, corruptions = corruptCharges;
                yield return ("/charges", new OwnerReward((QuestBinding binding, out string reason) =>
                    receiver.TryGrantEngravingCharges(rerolls, corruptions, out reason), usesTarget: false));
            }
        }
    }
}
