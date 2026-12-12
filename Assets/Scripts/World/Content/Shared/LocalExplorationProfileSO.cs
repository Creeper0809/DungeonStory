using DungeonStory.World.Exploration;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Local Exploration")]
    public sealed class LocalExplorationProfileSO : ScriptableObject
    {
        [SerializeField, Range(1, 32)] private int darkRadius = 3;
        [SerializeField, Range(1, 32)] private int lightRadius = 9;
        [SerializeField, Range(0, 100)] private float lightThreshold = 20;
        [SerializeField, Range(.1f, 100)] private float visibilityThreshold = 1;
        [SerializeField] private EnvironmentChannelSO lightChannel;
        [SerializeField] private bool autoAllowSurface = true;
        [SerializeField, Min(1)] private int discoveryMinimumCells = 3;
        public ExplorationDefinition Compile() => new(darkRadius, lightRadius, lightThreshold,
            lightChannel ? lightChannel.Id : throw new System.ArgumentException("Exploration requires a lighting channel."), autoAllowSurface, discoveryMinimumCells, visibilityThreshold);
    }
}
