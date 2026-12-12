using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Residents/Actions/Water Play")]
    public sealed class ResidentWaterPlaySO : ResidentExecutorSO
    {
        [SerializeField] private EnvironmentChannelSO temperature;
        [SerializeField] private WorldItemSO[] allowedLiquids = Array.Empty<WorldItemSO>();
        [SerializeField] private float minimumTemperature=12,maximumTemperature=35;
        [SerializeField,Min(1)] private int searchRadius=8;
        [SerializeField,Min(1)] private float seconds=20;
        [SerializeField] private ResidentNeedSO need;
        [SerializeField,Range(.01f,1)] private float relief=.35f;
        internal override ResidentExecutor Compile(ResidentActionContent content)
        {
            if(!temperature || !need || !content.NeedSlots.TryGetValue(need,out int slot))throw new ArgumentException("Missing water play temperature/need on "+name);
            if (allowedLiquids == null) throw new ArgumentException("Missing allowed water-play liquids on " + name);
            var ids = new string[allowedLiquids.Length]; var unique = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < ids.Length; i++)
            {
                var liquid = allowedLiquids[i];
                if (!liquid || content.HasItem?.Invoke(liquid) != true || !unique.Add(liquid.Id))
                    throw new ArgumentException("Missing, unregistered or duplicate water-play liquid on " + name);
                ids[i] = liquid.Id;
            }
            return new ResidentWaterPlayExecutor(temperature.Id,minimumTemperature,maximumTemperature,searchRadius,seconds,slot,relief,ids);
        }
    }
}
