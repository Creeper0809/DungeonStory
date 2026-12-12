using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Wound Recovery")]
    public sealed class BodyWoundMendingSO : ScriptableObject
    {
        [SerializeField] private CharacterPerformanceSO patientRecovery;
        [SerializeField, Min(.001f)] private double healthPerSecond = .4;

        internal BodyWoundMendingRule Compile(Predicate<CharacterPerformanceSO> registered)
        {
            if (!patientRecovery || registered == null || !registered(patientRecovery) || patientRecovery.RequiresSkillContext)
                throw new ArgumentException("Missing or unsuitable wound recovery formula on " + name);
            return new BodyWoundMendingRule(healthPerSecond, patientRecovery.Id);
        }
    }
}
