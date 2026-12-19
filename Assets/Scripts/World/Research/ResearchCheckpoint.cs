using System;
using System.Collections.Generic;

namespace DungeonStory.World.Research
{
    [Serializable]
    public sealed class ResearchCheckpoint
    {
        [Serializable] public sealed class Progress
        {
            public string project, worker, station, materialStation;
            public double work;
            public long queueSequence;
            public bool queued, materialSubmitted;
        }
        [Serializable] public sealed class Completion
        {
            public string project, worker, station;
        }
        [Serializable] public sealed class UnlockGrant
        {
            public string source, project;
        }
        public int formatVersion;
        public string[] legacyProjects;
        public UnlockGrant[] grants;
        public Progress[] progress;
        public Completion[] completed;

        internal static ResearchCheckpoint Capture(ResearchLedger research)
        {
            var rows = new List<Progress>();
            foreach (var project in research.Pending) Add(project);
            foreach (var definition in research.Projects)
            {
                var project = research.Require(definition.Id);
                if (!project.Completed && !project.Queued && (project.Work > 0 || project.QueueSequence > 0 || project.MaterialSubmitted)) Add(project);
            }
            var log = new Completion[research.CompletionLog.Count];
            for (int i = 0; i < log.Length; i++)
            {
                var entry = research.CompletionLog[i];
                log[i] = new Completion { project = entry.ProjectId, worker = entry.ResearcherId, station = entry.StationId };
            }
            var unlocks = new List<UnlockGrant>();
            foreach (var grant in research.UnlockSources) unlocks.Add(new UnlockGrant { source = grant.Key, project = grant.Value });
            var legacy = new List<string>();
            foreach (var definition in research.Projects)
                if (definition.UsesLegacyConditions) legacy.Add(definition.Id);
            return new ResearchCheckpoint { formatVersion = 1, legacyProjects = legacy.ToArray(), progress = rows.ToArray(), completed = log, grants = unlocks.ToArray() };

            void Add(ResearchProject project) => rows.Add(new Progress { project = project.Definition.Id,
                work = project.Work, materialSubmitted = project.MaterialSubmitted, materialStation = project.MaterialStation,
                queueSequence = project.QueueSequence, queued = project.Queued, worker = project.Worker, station = project.Station });
        }

        internal ResearchDefinition[] SelectDefinitions(IReadOnlyList<ResearchDefinition> definitions, ResearchProgressionDefinition progression)
        {
            if (formatVersion < 0 || formatVersion > 1 || progress == null || completed == null ||
                formatVersion == 0 && legacyProjects != null && legacyProjects.Length != 0 ||
                formatVersion == 1 && legacyProjects == null)
                throw new ArgumentException("Invalid research checkpoint format.");
            var history = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in completed) if (row?.project != null) history.Add(row.project);
            foreach (var row in progress)
                if (row?.project != null && (row.queued || row.work > 0 || row.materialSubmitted || row.queueSequence > 0)) history.Add(row.project);
            var upgrades = new HashSet<string>(StringComparer.Ordinal);
            if (progression != null)
                foreach (var stage in progression.Stages) if (stage.EntryProject != null) upgrades.Add(stage.EntryProject);
            var selected = new HashSet<string>(StringComparer.Ordinal);
            if (formatVersion == 1)
                foreach (string id in legacyProjects)
                    if (id == null || !selected.Add(id) || !history.Contains(id) || !upgrades.Contains(id))
                        throw new ArgumentException("Invalid legacy research selection: " + id);
            var result = new ResearchDefinition[definitions.Count];
            for (int i = 0; i < definitions.Count; i++)
            {
                var definition = definitions[i];
                bool legacy = formatVersion == 0
                    ? upgrades.Contains(definition.Id) && history.Contains(definition.Id) && definition.LegacyDefinition != null
                    : selected.Remove(definition.Id);
                result[i] = legacy ? definition.UseLegacyConditions() : definition;
            }
            if (selected.Count != 0) throw new ArgumentException("Unknown legacy research selection.");
            return result;
        }

        internal void Apply(ResearchLedger research, Predicate<string> benchExists)
        {
            if (progress == null || completed == null) throw new ArgumentException("Missing research records.");
            // A missing grants field is the pre-grant save format and means no external permission.
            if (grants != null)
                foreach (var grant in grants)
                {
                    if (grant == null) throw new ArgumentException("Missing research unlock grant.");
                    research.RestoreUnlock(grant.source, grant.project);
                }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in completed)
            {
                if (row == null || !seen.Add(row.project) || string.IsNullOrWhiteSpace(row.worker) || string.IsNullOrWhiteSpace(row.station))
                    throw new ArgumentException("Invalid research completion record.");
                var project = research.Require(row.project);
                if (!research.PrerequisitesMet(project)) throw new ArgumentException("Invalid research completion order: " + row.project);
                research.Finish(project, row.worker, row.station);
            }
            foreach (var row in progress)
            {
                if (row == null || !seen.Add(row.project)) throw new ArgumentException("Duplicate or missing research progress.");
                var project = research.Require(row.project);
                if (row.queueSequence < 0) throw new ArgumentException("Invalid research queue sequence.");
                research.RestoreProgress(project, row.work, row.queued, row.materialSubmitted);
                project.QueueSequence = row.queueSequence == 0 && row.queued ? 1 : row.queueSequence;
                research.RestorePreparation(row.project, row.materialStation, row.station);
                if (string.IsNullOrEmpty(row.worker) && string.IsNullOrEmpty(row.station)) continue;
                if (!row.queued || string.IsNullOrWhiteSpace(row.worker) || !benchExists(row.station) ||
                    project.Definition.Materials.Count > 0 && !project.MaterialSubmitted)
                    throw new ArgumentException("Invalid saved research claim: " + row.project);
                research.Claim(project, row.worker, row.station);
            }
        }
    }
}
