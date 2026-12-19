using System;
using System.Collections.Generic;

namespace DungeonStory.World.Research
{
    public readonly struct ResearchRecipeTarget
    {
        public string FacilityDefinition { get; }
        public string RecipeKey { get; }
        public ResearchRecipeTarget(string facilityDefinition, string recipeKey)
        {
            if (string.IsNullOrWhiteSpace(facilityDefinition) || string.IsNullOrWhiteSpace(recipeKey))
                throw new ArgumentException("A recipe unlock requires a facility and recipe.");
            FacilityDefinition = facilityDefinition;
            RecipeKey = recipeKey;
        }
    }

    public readonly struct ResearchMaterialRequirement
    {
        public string Item { get; }
        public string Label { get; }
        public int Units { get; }
        internal string MissingReason { get; }
        public ResearchMaterialRequirement(string item, string label, int units)
        {
            if (string.IsNullOrWhiteSpace(item) || string.IsNullOrWhiteSpace(label) || units <= 0)
                throw new ArgumentException("Invalid research material requirement.");
            Item = item;
            Label = label;
            Units = units;
            MissingReason = $"연구 표본이 필요합니다: {label} {units}개";
        }
    }

    public interface IResearchMaterials
    {
        bool CanSubmit(IReadOnlyList<ResearchMaterialRequirement> requirements, out ResearchMaterialRequirement missing);
        bool TrySubmit(IReadOnlyList<ResearchMaterialRequirement> requirements, out ResearchMaterialRequirement missing);
    }

    public enum ResearchMaterialSubmission { OnQueue, AtStation }
    public interface IResearchMaterialDelivery
    {
        bool CanPrepare(string owner, string station, IReadOnlyList<ResearchMaterialRequirement> requirements, out string reason);
        void Require(string owner, string station, IReadOnlyList<ResearchMaterialRequirement> requirements);
        void Release(string owner, string station);
        bool CanSubmit(string station, IReadOnlyList<ResearchMaterialRequirement> requirements, out ResearchMaterialRequirement missing);
        bool TrySubmit(string owner, string station, IReadOnlyList<ResearchMaterialRequirement> requirements, out ResearchMaterialRequirement missing);
    }

    public sealed class ResearchDefinition
    {
        public IReadOnlyList<ResearchMaterialRequirement> Materials { get; }
        public string Id { get; }
        public string Label { get; }
        public double RequiredWork { get; }
        public IReadOnlyList<string> Prerequisites { get; }
        public IReadOnlyList<string> Facilities { get; }
        public IReadOnlyList<ResearchRecipeTarget> Recipes { get; }
        public IReadOnlyList<string> StationTags { get; }
        public ResearchMaterialSubmission Submission { get; }
        public string RequiredStageProject { get; }
        public ResearchDefinition LegacyDefinition { get; }
        internal bool UsesLegacyConditions { get; private set; }

        public ResearchDefinition(string id, string label, double requiredWork, string[] prerequisites,
            string[] facilities, ResearchRecipeTarget[] recipes, ResearchMaterialRequirement? material = null)
            : this(id, label, requiredWork, prerequisites, facilities, recipes,
                material.HasValue ? new[] { material.Value } : Array.Empty<ResearchMaterialRequirement>()) { }

        public ResearchDefinition(string id, string label, double requiredWork, string[] prerequisites,
            string[] facilities, ResearchRecipeTarget[] recipes, IReadOnlyList<ResearchMaterialRequirement> materials,
            string[] stationTags = null, ResearchMaterialSubmission submission = ResearchMaterialSubmission.OnQueue, string requiredStageProject = null, ResearchDefinition legacyDefinition = null)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label) ||
                !double.IsFinite(requiredWork) || requiredWork <= 0)
                throw new ArgumentException("Invalid research definition: " + id);
            if (materials == null) throw new ArgumentNullException(nameof(materials));
            var copiedMaterials = new ResearchMaterialRequirement[materials.Count];
            var materialIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < copiedMaterials.Length; i++)
            {
                var requirement = materials[i];
                if (string.IsNullOrWhiteSpace(requirement.Item) || string.IsNullOrWhiteSpace(requirement.Label) ||
                    requirement.Units <= 0 || !materialIds.Add(requirement.Item))
                    throw new ArgumentException("Invalid or duplicate research material on " + id);
                copiedMaterials[i] = requirement;
            }
            Materials = Array.AsReadOnly(copiedMaterials);
            Id = id;
            Label = label;
            RequiredWork = requiredWork;
            Prerequisites = CopyKeys(prerequisites);
            Facilities = CopyKeys(facilities);
            if (recipes == null) throw new ArgumentNullException(nameof(recipes));
            foreach (var target in recipes)
                if (target.RecipeKey == null) throw new ArgumentException("Missing recipe on " + id);
            Recipes = Array.AsReadOnly((ResearchRecipeTarget[])recipes.Clone());
            StationTags = CopyKeys(stationTags ?? Array.Empty<string>());
            if (!Enum.IsDefined(typeof(ResearchMaterialSubmission), submission) || requiredStageProject != null && string.IsNullOrWhiteSpace(requiredStageProject))
                throw new ArgumentException("Invalid research submission or stage.");
            Submission = submission; RequiredStageProject = requiredStageProject;
            if (legacyDefinition != null && (legacyDefinition.Id != id || legacyDefinition.LegacyDefinition != null))
                throw new ArgumentException("Invalid legacy research definition: " + id);
            LegacyDefinition = legacyDefinition;
        }

        internal ResearchDefinition WithStage(string project) => new ResearchDefinition(Id, Label, RequiredWork, Copy(Prerequisites), Copy(Facilities),
            Copy(Recipes), Materials, Copy(StationTags), Submission, project, LegacyDefinition?.WithStage(project)) { UsesLegacyConditions = UsesLegacyConditions };
        internal ResearchDefinition UseLegacyConditions()
        {
            var legacy = LegacyDefinition ?? throw new ArgumentException("Missing legacy conditions: " + Id);
            return new ResearchDefinition(Id, Label, legacy.RequiredWork, Copy(legacy.Prerequisites), Copy(Facilities),
                Copy(Recipes), legacy.Materials, Copy(StationTags), Submission, RequiredStageProject) { UsesLegacyConditions = true };
        }
        private static T[] Copy<T>(IReadOnlyList<T> values) { var result = new T[values.Count]; for (int i = 0; i < result.Length; i++) result[i] = values[i]; return result; }
        public bool Accepts(IReadOnlyList<string> tags)
        {
            for (int i = 0; i < StationTags.Count; i++)
            {
                bool found = false;
                if (tags != null)
                    for (int j = 0; j < tags.Count; j++)
                        if (tags[j] == StationTags[i]) { found = true; break; }
                if (!found) return false;
            }
            return true;
        }

        private static IReadOnlyList<string> CopyKeys(string[] keys)
        {
            if (keys == null) throw new ArgumentNullException(nameof(keys));
            var unique = new HashSet<string>(StringComparer.Ordinal);
            foreach (var key in keys)
                if (string.IsNullOrWhiteSpace(key) || !unique.Add(key))
                    throw new ArgumentException("Missing or duplicate research reference: " + key);
            return Array.AsReadOnly((string[])keys.Clone());
        }
    }

    public readonly struct ResearchView
    {
        public double Work { get; }
        public double RequiredWork { get; }
        public bool MaterialSubmitted { get; }
        public bool IsCompleted { get; }
        public bool IsQueued { get; }
        public bool IsActive { get; }
        public string ResearcherId { get; }
        public string StationId { get; }
        public string MaterialStationId { get; }
        internal ResearchView(ResearchProject project)
        {
            MaterialSubmitted = project.MaterialSubmitted;
            Work = project.Work;
            RequiredWork = project.Definition.RequiredWork;
            IsCompleted = project.Completed;
            IsQueued = project.Queued;
            IsActive = project.Present;
            ResearcherId = project.Worker;
            StationId = project.Station;
            MaterialStationId = project.MaterialStation;
        }
    }

    public readonly struct ResearchCompletion
    {
        public string ProjectId { get; }
        public string ResearcherId { get; }
        public string StationId { get; }
        internal ResearchCompletion(string projectId, string researcherId, string stationId)
        { ProjectId = projectId; ResearcherId = researcherId; StationId = stationId; }
    }

    internal sealed class ResearchProject
    {
        internal readonly ResearchDefinition Definition;
        internal double Work;
        private long queueSequence;
        internal long QueueSequence
        {
            get => queueSequence;
            set
            {
                if (queueSequence == value && WorkKey != null) return;
                queueSequence = value;
                WorkKey = Key(value);
                MaterialOwner = "research:" + WorkKey;
                NextMaterialOwner = value == long.MaxValue ? null : "research:" + Key(value + 1);
            }
        }
        internal string WorkKey { get; private set; }
        private string Key(long generation) => Definition.Id.Length + ":" + Definition.Id + ":" + generation.ToString(System.Globalization.CultureInfo.InvariantCulture);
        internal string MaterialOwner { get; private set; }
        internal string NextMaterialOwner { get; private set; }
        internal bool Queued, Present, Completed, MaterialSubmitted;
        internal string Worker, Station;
        internal string MaterialStation;
        internal ResearchProject(ResearchDefinition definition) { Definition = definition; QueueSequence = 0; }
    }
}
