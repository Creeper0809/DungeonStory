using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
namespace DungeonStory.World.Industry
{
    public readonly struct InvaderEnvironmentSource
    {
        public string Channel { get; }
        public string RequiredEquipment { get; }
        public float Value { get; }
        public int Radius { get; }
        public InvaderEnvironmentSource(string channel,float value,int radius,string requiredEquipment)
        {
            if(string.IsNullOrWhiteSpace(channel) || string.IsNullOrWhiteSpace(requiredEquipment) || !float.IsFinite(value) || value<0 || radius<0)
                throw new ArgumentException("Invalid invader environment source.");
            Channel=channel;Value=value;Radius=radius;RequiredEquipment=requiredEquipment;
        }
    }
    public sealed partial class DefenseSystem
    {
        // Derived from live role membership, health and actual equipped items. The
        // environment owns light propagation; no second light field is maintained.
        public void AppendEnvironmentSources(List<EnvironmentSource> output,Func<string,string,bool> hasEquipped)
        {
            if(output==null || hasEquipped==null)throw new ArgumentNullException(output==null?nameof(output):nameof(hasEquipped));
            foreach(var actor in incoming)
            {
                if(!actor.Active || actor.ArrivalOffset!=0 || characters.IsDowned(actor.CharacterId))continue;
                for(int i=0;i<actor.Kind.EnvironmentSources.Count;i++)
                {
                    var source=actor.Kind.EnvironmentSources[i];
                    if(!hasEquipped(actor.CharacterId,source.RequiredEquipment))continue;
                    output.Add(new EnvironmentSource(actor.Cell,source.Channel,source.Value,source.Radius,"invader-source:"+actor.CharacterId+":"+i));
                }
            }
        }
    }
}
