using DungeonStory.World.Liquids;
using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Surface Precipitation")]
    public sealed class SurfacePrecipitationSO : ScriptableObject
    {
        [SerializeField] private WorldItemSO liquid;
        [SerializeField, Min(0)] private float rainUnitsPerSecond = .05f;
        [SerializeField, Min(0)] private float snowUnitsPerSecond = .05f;
        [SerializeField] private float meltTemperature;
        [SerializeField, Min(0)] private float meltUnitsPerSecond = .1f;
        [SerializeField, Min(.01f)] private float snowThicknessRatio = 5;
        [SerializeField] private bool freezingEnabled;
        [SerializeField] private float freezeTemperature;
        [SerializeField,Min(0)] private double freezeUnitsPerSecond=.1;
        [SerializeField,Min(.01f)] private double maximumSurfaceIceUnits=50;
        [SerializeField, Min(0)] private double naturalDrainageUnitsPerSecond;
        internal SurfacePrecipitationDefinition Compile(Converter<WorldItemSO, string> resolve) => new(
            liquid ? resolve(liquid) : throw new ArgumentException("Missing precipitation liquid on " + name),
            rainUnitsPerSecond, snowUnitsPerSecond, meltTemperature, meltUnitsPerSecond, snowThicknessRatio,
            freezingEnabled,freezeTemperature,freezeUnitsPerSecond,maximumSurfaceIceUnits,naturalDrainageUnitsPerSecond);
    }
}
