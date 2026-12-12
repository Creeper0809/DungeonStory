using System;
using System.Collections.Generic;
using DungeonStory.World.Research;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Research/Catalog")]
    public sealed class ResearchCatalogSO : ScriptableObject
    {
        [SerializeField] private ResearchProjectSO[] projects = Array.Empty<ResearchProjectSO>();
        [SerializeField] private CharacterPerformanceSO workRateFormula;
        [SerializeField] private ResearchProgressionSO progression;
        public ResearchProgressionDefinition CompileProgression() => progression ? progression.Compile(new HashSet<ResearchProjectSO>(projects)) : null;
        public string RequireWorkRate(Predicate<CharacterPerformanceSO> registered)
        {
            if (!workRateFormula || !workRateFormula.IsWorkSpeed || !registered(workRateFormula))
                throw new ArgumentException("Research needs a registered work speed formula without a skill selector on " + name);
            return workRateFormula.Id;
        }

        public string RequireProject(ResearchProjectSO project) => project && projects != null && Array.IndexOf(projects, project) >= 0 ? project.Id :
            throw new ArgumentException("Unregistered crop research on " + name + ": " + project);

        public ResearchDefinition[] Compile(FacilityBlueprintSO[] facilities, Func<WorldItemSO, string> requireItem = null, Func<WorldTagSO, string> requireTag = null)
        {
            if (projects == null || facilities == null) throw new ArgumentException("Missing research content on " + name);
            var registered = new HashSet<ResearchProjectSO>();
            foreach (var project in projects)
                if (!project || !registered.Add(project)) throw new ArgumentException("Missing or repeated research project on " + name);
            var blueprints = new HashSet<FacilityBlueprintSO>(facilities);
            return Array.ConvertAll(projects, project => project.Compile(registered, blueprints, requireItem, requireTag));
        }
    }
}
