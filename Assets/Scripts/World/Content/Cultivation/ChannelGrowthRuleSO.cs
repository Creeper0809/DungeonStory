using System;
using DungeonStory.World.Cultivation;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Cultivation/Channel Growth Rule")]
    public sealed class ChannelGrowthRuleSO : CropGrowthRuleSO
    {
        [Serializable] private struct Point { public double value, scale; }
        [SerializeField] private EnvironmentChannelSO channel;
        [SerializeField] private CropGrowthEffect effect;
        [SerializeField] private Point[] points = Array.Empty<Point>();
        internal override CropGrowthRule Compile(Func<EnvironmentChannelSO, string> requireChannel)
        {
            if (channel == null || points == null) throw new ArgumentException("Missing growth channel or curve on " + name);
            return new ChannelGrowthRule(requireChannel(channel), Array.ConvertAll(points, point => (point.value, point.scale)), effect);
        }
    }
}
