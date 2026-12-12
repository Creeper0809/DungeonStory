using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Trait Conditions/Hour Range")]
    public sealed class TraitHourRangeConditionSO : ResidentTraitConditionSO
    {
        [SerializeField, Range(0, 23)] private int startHour = 20;
        [SerializeField, Range(0, 23)] private int endHour = 5;

        internal override bool IsLive => true;
        internal override string Describe() => $"{startHour:00}시~{endHour:00}시";

        internal override ResidentTraitLiveCondition CompileLive(in ResidentTraitCompileContext context)
        {
            if (startHour < 0 || startHour > 23 || endHour < 0 || endHour > 23)
                throw new ArgumentException($"Trait condition '{name}' needs hours in [0, 23].");
            int start = startHour;
            int end = endHour;
            if (start <= end)
                return (in ResidentTraitLiveContext live) => live.DayHour >= start && live.DayHour <= end;
            return (in ResidentTraitLiveContext live) => live.DayHour >= 0 && (live.DayHour >= start || live.DayHour <= end);
        }
    }
}
