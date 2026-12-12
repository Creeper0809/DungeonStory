using System;
using System.Collections.Generic;
using DungeonStory.World.Research;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Research/Progression")]
    public sealed class ResearchProgressionSO : ScriptableObject
    {
        [SerializeField] private ResearchStageSO start;
        [SerializeField] private ResearchStageSO[] stages = Array.Empty<ResearchStageSO>();
        internal ResearchProgressionDefinition Compile(HashSet<ResearchProjectSO> projects)
        {
            var registered = new HashSet<ResearchStageSO>();
            foreach (var stage in stages ?? throw new ArgumentException("Missing research stages on " + name))
                if (!stage || !registered.Add(stage)) throw new ArgumentException("Missing or duplicate research stage on " + name);
            if (!start || !registered.Contains(start)) throw new ArgumentException("Unregistered starting stage on " + name);
            return new ResearchProgressionDefinition(start.Id, Array.ConvertAll(stages, stage => stage.Compile(registered, projects)));
        }
    }
}
