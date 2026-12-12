using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Illness Triggers/Contact Exposure")]
    public sealed class ContactIllnessTriggerSO : IllnessTriggerSO
    {
        [SerializeField, Min(0)] private double incubationSeconds = 60;
        [SerializeField, Min(.01f)] private double recoveryWork = 600;
        internal override WoundIllnessRule Bind(string id, string label, string capacity, double factor,
            string recoveryFormula, Predicate<EnvironmentChannelSO> registeredGas) =>
            WoundIllnessRule.FromContact(id, label, capacity, incubationSeconds, recoveryWork, factor, recoveryFormula);
    }
}
