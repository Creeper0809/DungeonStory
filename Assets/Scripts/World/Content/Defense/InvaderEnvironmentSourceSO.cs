using System;
using DungeonStory.World.Industry;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Defense/Invader environment source")]
    public sealed class InvaderEnvironmentSourceSO : ScriptableObject
    {
        [SerializeField] private EnvironmentChannelSO channel;
        [SerializeField] private WorldItemSO requiredEquipment;
        [SerializeField,Min(0)] private float value=80;
        [SerializeField,Min(0)] private int radius=4;
        public InvaderEnvironmentSource Compile(Func<WorldItemSO,string> item,Func<EnvironmentChannelSO,string> registeredChannel)
        {
            if(!channel || !requiredEquipment || item==null || registeredChannel==null)throw new ArgumentException("Missing invader environment source relation on "+name);
            return new InvaderEnvironmentSource(registeredChannel(channel),value,radius,item(requiredEquipment));
        }
    }
}
