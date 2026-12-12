using System;
using System.Globalization;
using DungeonStory.World.Environment;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Trait Conditions/Environment Range")]
    public sealed class TraitEnvironmentRangeConditionSO : ResidentTraitConditionSO
    {
        [SerializeField] private EnvironmentChannelSO channel;
        [SerializeField] private float minimum;
        [SerializeField] private float maximum = 100f;

        internal override bool IsLive => true;
        internal override string Describe()
        {
            string label = channel ? channel.name : "미지정 환경";
            return $"{label} {minimum.ToString("G", CultureInfo.InvariantCulture)}~{maximum.ToString("G", CultureInfo.InvariantCulture)}";
        }

        internal override ResidentTraitLiveCondition CompileLive(in ResidentTraitCompileContext context)
        {
            var definition = channel && context.FindChannel != null ? context.FindChannel(channel) : null;
            if (definition == null || definition.Scope == EnvironmentChannelScope.Input)
                throw new ArgumentException($"Trait condition '{name}' needs a registered readable environment channel ({channel?.name}).");
            if (!float.IsFinite(minimum) || !float.IsFinite(maximum) || minimum > maximum)
                throw new ArgumentException($"Trait condition '{name}' needs a valid finite range [minimum, maximum].");
            string channelId = channel.Id;
            float min = minimum;
            float max = maximum;
            return (in ResidentTraitLiveContext live) =>
                live.HasCell && live.Fields != null &&
                live.Fields.TryGetValue(channelId, live.Cell, out float value) &&
                value >= min && value <= max;
        }
    }
}
