using System;
using DungeonStory.World.Combat;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Combat/Status condition")]
    public sealed class CombatStatusConditionSO : CombatConditionSO
    {
        [SerializeField] private CombatStatusSO status;
        [SerializeField] private double minimum, maximum=double.MaxValue;
        public override CombatCondition Compile(Func<CombatStatusSO,string> resolveStatus, Func<WorldTagSO,string> resolveTag, Func<EnvironmentChannelSO,string> resolveChannel)
        {
            if(resolveStatus==null)throw new ArgumentNullException(nameof(resolveStatus));
            if(status==null)throw new ArgumentException("Missing condition status on "+name);
            return CombatCondition.Status(resolveStatus(status),minimum,maximum);
        }
    }
}
