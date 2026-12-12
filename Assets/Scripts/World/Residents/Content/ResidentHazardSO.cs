using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class ResidentHazardSO : ScriptableObject
    {
        [SerializeField] private ResidentEmergencyResponseSO response;
        internal ResidentEmergencyResponseSO Response => response;
        internal abstract ResidentHazard Compile(Func<EnvironmentChannelSO, EnvironmentChannelDefinition> findChannel);
    }
}
