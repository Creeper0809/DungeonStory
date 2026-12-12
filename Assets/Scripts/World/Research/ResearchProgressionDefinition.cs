using System;
using System.Collections.Generic;

namespace DungeonStory.World.Research
{
    public sealed class ResearchStageDefinition
    {
        public string Id { get; }
        public string Label { get; }
        public string Previous { get; }
        public string EntryProject { get; }
        public IReadOnlyList<string> Projects { get; }
        public ResearchStageDefinition(string id, string label, string previous, string entryProject, string[] projects)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label) || projects == null ||
                (previous == null) != (entryProject == null)) throw new ArgumentException("Invalid research stage: " + id);
            Id = id; Label = label; Previous = previous; EntryProject = entryProject;
            var unique = new HashSet<string>(StringComparer.Ordinal);
            foreach (string project in projects)
                if (string.IsNullOrWhiteSpace(project) || !unique.Add(project)) throw new ArgumentException("Invalid stage project: " + id);
            Projects = Array.AsReadOnly((string[])projects.Clone());
        }
    }

    public sealed class ResearchProgressionDefinition
    {
        public IReadOnlyList<ResearchStageDefinition> Stages { get; }
        public ResearchProgressionDefinition(string start, ResearchStageDefinition[] stages)
        {
            if (stages == null || stages.Length == 0) throw new ArgumentException("Missing research stages.");
            var byId = new Dictionary<string, ResearchStageDefinition>(StringComparer.Ordinal);
            var next = new Dictionary<string, ResearchStageDefinition>(StringComparer.Ordinal);
            var entries = new HashSet<string>(StringComparer.Ordinal);
            foreach (var stage in stages)
            {
                if (stage == null || !byId.TryAdd(stage.Id, stage)) throw new ArgumentException("Duplicate research stage.");
                if (stage.Previous != null && (!next.TryAdd(stage.Previous, stage) || !entries.Add(stage.EntryProject)))
                    throw new ArgumentException("Ambiguous research stage successor: " + stage.Id);
            }
            if (start == null || !byId.TryGetValue(start, out var current) || current.Previous != null)
                throw new ArgumentException("Invalid starting research stage.");
            var ordered = new List<ResearchStageDefinition>();
            while (current != null)
            {
                if (ordered.Count >= stages.Length) throw new ArgumentException("Cyclic research stages.");
                ordered.Add(current); next.TryGetValue(current.Id, out current);
            }
            if (ordered.Count != stages.Length) throw new ArgumentException("Disconnected research stages.");
            Stages = ordered.AsReadOnly();
        }
        public ResearchDefinition[] Bind(IReadOnlyList<ResearchDefinition> projects)
        {
            var known = new Dictionary<string, ResearchDefinition>(StringComparer.Ordinal);
            foreach (var project in projects) known.Add(project.Id, project);
            var gates = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var stage in Stages)
            {
                if (stage.EntryProject != null && !known.ContainsKey(stage.EntryProject)) throw new ArgumentException("Unknown stage entry: " + stage.EntryProject);
                foreach (string id in stage.Projects)
                    if (!known.ContainsKey(id) || !gates.TryAdd(id, stage.EntryProject)) throw new ArgumentException("Unknown or repeated stage research: " + id);
            }
            var result = new ResearchDefinition[projects.Count];
            for (int i = 0; i < result.Length; i++) result[i] = gates.TryGetValue(projects[i].Id, out var gate)
                ? projects[i].WithStage(gate) : projects[i];
            foreach (var stage in Stages)
                if (stage.EntryProject != null)
                {
                    ResearchDefinition entry = null;
                    foreach (var project in result) if (project.Id == stage.EntryProject) entry = project;
                    ResearchStageDefinition previous = null;
                    foreach (var candidate in Stages) if (candidate.Id == stage.Previous) previous = candidate;
                    if (previous == null || !gates.ContainsKey(stage.EntryProject) || entry.RequiredStageProject != previous.EntryProject)
                        throw new ArgumentException("Stage entry must be available in the preceding stage: " + stage.Id);
                }
            return result;
        }
    }
}
