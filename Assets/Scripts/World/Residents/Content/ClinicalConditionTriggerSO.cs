using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Illness Triggers/Clinical Condition")]
    public sealed class ClinicalConditionTriggerSO : IllnessTriggerSO
    {
        [SerializeField, Min(.01f)] private double recoveryWork = 600;
        [SerializeField, Tooltip("만성 질환은 자연 회복하지 않습니다. 회복 작업량을 사용하지 않습니다.")]
        private bool chronic;
        [SerializeField, Tooltip("만성 질환의 영향을 지정한 신체 부위의 기여도에만 적용합니다.")]
        private bool local;
        internal override WoundIllnessRule Bind(string id, string label, string capacity, double factor,
            string recoveryFormula, Predicate<EnvironmentChannelSO> registeredGas) =>
            WoundIllnessRule.FromCondition(id, label, capacity, recoveryWork, factor, recoveryFormula, chronic, local);
    }
}
