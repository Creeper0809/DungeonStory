using System;
using System.Collections.Generic;
using DungeonStory.World.Research;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Research/Stage")]
    public sealed class ResearchStageSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        [SerializeField] private ResearchStageSO previous;
        [SerializeField] private ResearchProjectSO entryProject;
        [SerializeField] private ResearchProjectSO[] projects = Array.Empty<ResearchProjectSO>();
        public string Id => WorldContentKey.Require(id, name);
        internal ResearchStageDefinition Compile(HashSet<ResearchStageSO> stages, HashSet<ResearchProjectSO> registered)
        {
            string Project(ResearchProjectSO project) => project && registered.Contains(project) ? project.Id :
                throw new ArgumentException("Unregistered research stage project on " + name);
            if (previous && !stages.Contains(previous)) throw new ArgumentException("Unregistered previous stage on " + name);
            return new ResearchStageDefinition(Id, label, previous ? previous.Id : null, entryProject ? Project(entryProject) : null,
                Array.ConvertAll(projects ?? throw new ArgumentException("Missing stage projects on " + name), Project));
        }
    }
}
