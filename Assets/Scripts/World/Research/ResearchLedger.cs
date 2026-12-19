using System;
using System.Collections.Generic;

namespace DungeonStory.World.Research
{
    // One project per dungeon. A station claim can change hands without moving its progress.
    public sealed class ResearchLedger
    {
        private readonly Func<bool> canEdit;
        private readonly IResearchMaterials materials;
        private readonly IResearchMaterialDelivery delivery;
        private readonly Func<string, ResearchDefinition, bool> supports;
        private readonly Func<ResearchDefinition, string> findStation;
        private readonly ResearchProgressionDefinition progression;
        private readonly bool facilityUpgrades;
        private readonly Func<string, ResearchDefinition, bool> supportsUpgrade;
        private readonly Func<ResearchDefinition, string> findUpgradeStation;
        private readonly Dictionary<string, ResearchProject> projects = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<ResearchProject>> facilityGrants = new(StringComparer.Ordinal);
        private readonly Dictionary<(string, string), List<ResearchProject>> recipeGrants = new();
        private readonly List<ResearchCompletion> completions = new();
        private readonly Dictionary<string, string> unlockSources = new(StringComparer.Ordinal);
        private readonly HashSet<string> grantedProjects = new(StringComparer.Ordinal);
        internal IEnumerable<KeyValuePair<string, string>> UnlockSources => unlockSources;
        internal readonly List<ResearchProject> Pending = new();
        private IReadOnlyList<string> queueView;
        public IReadOnlyList<string> Queue => queueView ??= Pending.ConvertAll(p => p.Definition.Id).AsReadOnly();
        internal readonly Dictionary<string, ResearchProject> Workers = new(StringComparer.Ordinal);
        internal readonly HashSet<string> Stations = new(StringComparer.Ordinal);
        public IReadOnlyList<ResearchDefinition> Projects { get; }
        public IReadOnlyList<ResearchCompletion> CompletionLog { get; }
        public int Revision { get; private set; }
        public int KnowledgeRevision { get; private set; }

        internal ResearchLedger(IReadOnlyList<ResearchDefinition> definitions, Func<bool> canEdit, IResearchMaterials materials,
            ResearchProgressionDefinition progression = null, IResearchMaterialDelivery delivery = null,
            Func<string, ResearchDefinition, bool> supports = null, Func<ResearchDefinition, string> findStation = null,
            bool facilityUpgrades = false, Func<string, ResearchDefinition, bool> supportsUpgrade = null, Func<ResearchDefinition, string> findUpgradeStation = null)
        {
            this.canEdit = canEdit;
            this.materials = materials;
            this.progression = progression; this.delivery = delivery; this.supports = supports; this.findStation = findStation;
            this.facilityUpgrades = facilityUpgrades; this.supportsUpgrade = supportsUpgrade; this.findUpgradeStation = findUpgradeStation;
            var catalog = new List<ResearchDefinition>(definitions);
            Projects = catalog.AsReadOnly();
            CompletionLog = completions.AsReadOnly();
            foreach (var definition in catalog)
            {
                if (definition == null) throw new ArgumentException("Missing research definition.");
                var project = new ResearchProject(definition);
                projects.Add(definition.Id, project);
                foreach (var target in definition.Facilities)
                { if (!facilityGrants.TryGetValue(target, out var grants)) facilityGrants.Add(target, grants = new()); grants.Add(project); }
                foreach (var target in definition.Recipes)
                { var key = (target.FacilityDefinition, target.RecipeKey); if (!recipeGrants.TryGetValue(key, out var grants)) recipeGrants.Add(key, grants = new()); grants.Add(project); }
            }
            var visiting = new HashSet<string>();
            var verified = new HashSet<string>();
            foreach (var definition in catalog) Visit(definition);
            void Visit(ResearchDefinition definition)
            {
                if (verified.Contains(definition.Id)) return;
                if (!visiting.Add(definition.Id)) throw new ArgumentException("Cyclic research prerequisite: " + definition.Id);
                foreach (var id in definition.Prerequisites)
                {
                    if (!projects.TryGetValue(id, out var parent)) throw new ArgumentException("Unknown prerequisite: " + id);
                    Visit(parent.Definition);
                }
                if (definition.RequiredStageProject != null)
                {
                    if (!projects.TryGetValue(definition.RequiredStageProject, out var gate)) throw new ArgumentException("Unknown research stage entry.");
                    Visit(gate.Definition);
                }
                visiting.Remove(definition.Id);
                verified.Add(definition.Id);
            }
        }

        private bool StageAvailable(ResearchProject project) => project.Definition.RequiredStageProject == null || projects[project.Definition.RequiredStageProject].Completed;
        private bool HasGrant(List<ResearchProject> grants)
        { foreach (var project in grants) if (StageAvailable(project) && (project.Completed || grantedProjects.Contains(project.Definition.Id))) return true; return false; }
        internal bool AllowsFacility(string id) => !facilityGrants.TryGetValue(id, out var grants) || HasGrant(grants);
        public bool HasKnowledge(string id) => id != null && projects.TryGetValue(id,out var project) && StageAvailable(project) && (project.Completed || grantedProjects.Contains(id));
        internal bool AllowsRecipe(string facility, string recipe) =>
            !recipeGrants.TryGetValue((facility, recipe), out var grants) || HasGrant(grants);
        private ResearchStageDefinition currentStage;
        private int stageRevision = -1;
        public ResearchStageDefinition FindStage(string id)
        {
            if (progression != null)
                foreach (var stage in progression.Stages)
                    if (stage.Id == id) return stage;
            return null;
        }

        public ResearchStageDefinition CurrentStage
        {
            get
            {
                if (stageRevision == KnowledgeRevision) return currentStage;
                ResearchStageDefinition current = null;
                if (progression != null) foreach (var stage in progression.Stages)
                { if (stage.EntryProject != null && !projects[stage.EntryProject].Completed) break; current = stage; }
                stageRevision = KnowledgeRevision; currentStage = current; return current;
            }
        }

        public ResearchStageDefinition FindUpgradeStage(string projectId)
        {
            if (projectId == null || progression == null) return null;
            for (int i = 0; i < progression.Stages.Count; i++)
                if (progression.Stages[i].EntryProject == projectId) return progression.Stages[i];
            return null;
        }

        public bool IsUpgrade(string id) => facilityUpgrades && FindUpgradeStage(id) != null;
        public ResearchStageDefinition NextUpgrade
        {
            get
            {
                if (!facilityUpgrades || progression == null) return null;
                var current = CurrentStage;
                for (int i = 1; i < progression.Stages.Count; i++)
                    if (progression.Stages[i].Previous == current?.Id) return progression.Stages[i];
                return null;
            }
        }
        public bool CanUpgradeAt(string id, string station, out string reason)
        {
            if (!IsUpgrade(id) || NextUpgrade?.EntryProject != id)
            { reason = "현재 레벨에서 선택할 수 없는 업그레이드입니다."; return false; }
            if (station == null || supportsUpgrade?.Invoke(station, projects[id].Definition) != true)
            { reason = "업그레이드할 수 있는 건물을 선택하세요."; return false; }
            return CanQueueCore(id, station, out reason);
        }
        public bool TryUpgradeAt(string id, string station, out string reason) =>
            CanUpgradeAt(id, station, out reason) && QueueAt(id, station, true, out reason);
        public bool TryCancelUpgrade(string id, string station, out string reason)
        {
            if (!canEdit()) { reason = "월드가 처리 중입니다."; return false; }
            if (!IsUpgrade(id) || !projects.TryGetValue(id, out var project) || !project.Queued ||
                station == null || project.MaterialStation != station)
            { reason = "이 건물에서 진행 중인 업그레이드가 없습니다."; return false; }
            Dequeue(project); reason = null; return true;
        }
        internal bool SupportsWorkAt(ResearchProject project, string station) =>
            supports?.Invoke(station, project.Definition) == true && MatchesUpgradeTarget(project, station);

        internal bool MatchesUpgradeTarget(ResearchProject project, string station) =>
            !IsUpgrade(project.Definition.Id) || project.MaterialStation == station && supportsUpgrade?.Invoke(station, project.Definition) == true;

        public bool TryGrantUnlock(string source, string researchId, out string reason)
        {
            if (!canEdit()) reason = "월드가 처리 중입니다.";
            else if (string.IsNullOrWhiteSpace(source)) reason = "해금 권한의 출처가 필요합니다.";
            else if (researchId == null || !projects.ContainsKey(researchId)) reason = "등록되지 않은 연구입니다.";
            else if (unlockSources.TryGetValue(source, out var previous))
            {
                reason = previous == researchId ? null : "동일한 출처가 다른 연구 해금에 사용되었습니다.";
                return previous == researchId;
            }
            else
            {
                RestoreUnlock(source, researchId);
                reason = null;
                return true;
            }
            return false;
        }

        internal void RestoreUnlock(string source, string researchId)
        {
            if (string.IsNullOrWhiteSpace(source) || researchId == null || !projects.ContainsKey(researchId) || unlockSources.ContainsKey(source))
                throw new ArgumentException("Invalid research unlock grant: " + source);
            unlockSources.Add(source, researchId);
            grantedProjects.Add(researchId);
            KnowledgeRevision++; Revision++;
        }

        public bool TryRead(string id, out ResearchView view)
        {
            view = default;
            if (id == null || !projects.TryGetValue(id, out var project)) return false;
            view = new ResearchView(project);
            return true;
        }

        public bool CanQueue(string id, out string reason) => CanQueueAt(id, null, out reason);
        public bool SupportsStation(string id, string station) => !IsUpgrade(id) && id != null && projects.TryGetValue(id, out var project) && supports?.Invoke(station, project.Definition) == true;
        public bool CanQueueAt(string id, string station, out string reason)
        {
            if (IsUpgrade(id)) { reason = "해당 건물을 선택하고 업그레이드를 누르세요."; return false; }
            return CanQueueCore(id, station, out reason);
        }
        private bool CanQueueCore(string id, string station, out string reason)
        {
            if (!canEdit()) reason = "월드가 처리 중입니다.";
            else if (id == null || !projects.TryGetValue(id, out var project)) reason = "등록되지 않은 연구입니다.";
            else if (project.Completed || project.Queued) reason = "이미 완료했거나 대기 중인 연구입니다.";
            else if (project.QueueSequence == long.MaxValue) reason = "연구 대기열 세대 한도에 도달했습니다.";
            else if (!StageAvailable(project))
            {
                var required = FindUpgradeStage(project.Definition.RequiredStageProject);
                reason = required != null ? $"{required.Label}에 도달해야 합니다." : "선행 연구를 완료하세요.";
            }
            else if (!PrerequisitesMet(project)) reason = "선행 연구를 먼저 완료해야 합니다.";
            else if (station != null && supports?.Invoke(station, project.Definition) != true) reason = "이 연구를 수행할 수 있는 연구대가 아닙니다.";
            else if (!project.MaterialSubmitted && project.Definition.Materials.Count > 0 && project.Definition.Submission == ResearchMaterialSubmission.AtStation)
            {
                station ??= findStation?.Invoke(project.Definition);
                if (station == null || delivery == null) reason = "재료를 받을 연구대를 선택해야 합니다.";
                else return delivery.CanPrepare(project.NextMaterialOwner, station, project.Definition.Materials, out reason);
            }
            else if (!project.MaterialSubmitted && project.Definition.Materials.Count > 0)
                return CanSubmitMaterials(project.Definition.Materials, out reason);
            else
            {
                reason = null;
                return true;
            }
            return false;
        }

        public bool TryQueue(string id, out string reason) => TryQueueAt(id, null, out reason);
        public bool TryQueueAt(string id, string station, out string reason)
        {
            if (!CanQueueAt(id, station, out reason)) return false;
            return QueueAt(id, station, false, out reason);
        }
        private bool QueueAt(string id, string station, bool upgrade, out string reason)
        {
            var project = projects[id];
            if (project.QueueSequence == long.MaxValue)
            {
                reason = "연구 대기열 세대 한도에 도달했습니다.";
                return false;
            }
            if (!project.MaterialSubmitted && project.Definition.Materials.Count > 0 && project.Definition.Submission == ResearchMaterialSubmission.OnQueue)
            {
                if (materials == null)
                {
                    reason = "연구 표본을 제출할 수 없습니다.";
                    return false;
                }
                if (!materials.TrySubmit(project.Definition.Materials, out var missing))
                {
                    reason = missing.MissingReason;
                    return false;
                }
                project.MaterialSubmitted = true;
            }
            string materialStation = !project.MaterialSubmitted && project.Definition.Materials.Count > 0 && project.Definition.Submission == ResearchMaterialSubmission.AtStation
                ? station ?? findStation(project.Definition) : null;
            Enqueue(project);
            if (upgrade) project.MaterialStation = station;
            if (!project.MaterialSubmitted && project.Definition.Materials.Count > 0 && project.Definition.Submission == ResearchMaterialSubmission.AtStation)
            {
                project.MaterialStation = materialStation;
                delivery.Require(project.MaterialOwner, materialStation, project.Definition.Materials);
            }
            reason = null; return true;
        }

        internal bool MaterialsReady(ResearchProject project, string station, bool submit)
        {
            if (IsUpgrade(project.Definition.Id) && project.MaterialStation != station) return false;
            if (project.MaterialSubmitted || project.Definition.Materials.Count == 0) return true;
            if (project.Definition.Submission != ResearchMaterialSubmission.AtStation || project.MaterialStation != station || delivery == null) return false;
            if (!submit) return delivery.CanSubmit(station, project.Definition.Materials, out _);
            if (!delivery.TrySubmit(project.MaterialOwner, station, project.Definition.Materials, out _)) return false;
            project.MaterialSubmitted = true; delivery.Release(project.MaterialOwner, station);
            if (!IsUpgrade(project.Definition.Id)) project.MaterialStation = null;
            Revision++; return true;
        }
        internal void RestorePreparation(string id, string station, string workingStation = null)
        {
            var project = Require(id);
            if (string.IsNullOrEmpty(station)) station = null;
            if (IsUpgrade(id) && project.Queued)
            {
                // Older submitted upgrades did not retain their source after releasing a worker.
                station ??= string.IsNullOrEmpty(workingStation) ? findUpgradeStation?.Invoke(project.Definition) : workingStation;
                if (station == null || NextUpgrade?.EntryProject != id || supportsUpgrade?.Invoke(station, project.Definition) != true)
                    throw new ArgumentException("Saved upgrade has no unique compatible building: " + id);
                if (!project.MaterialSubmitted && project.Definition.Materials.Count > 0 &&
                    project.Definition.Submission == ResearchMaterialSubmission.AtStation &&
                    (delivery == null || !delivery.CanPrepare(project.MaterialOwner, station, project.Definition.Materials, out _)))
                    throw new ArgumentException("Invalid saved upgrade material station: " + id);
                project.MaterialStation = station;
                return;
            }
            bool requiresStation = project.Queued && !project.MaterialSubmitted && project.Definition.Materials.Count > 0 && project.Definition.Submission == ResearchMaterialSubmission.AtStation;
            if (station == null && !requiresStation) return;
            if (!project.Queued || project.MaterialSubmitted || project.Definition.Materials.Count == 0 || project.Definition.Submission != ResearchMaterialSubmission.AtStation || supports?.Invoke(station, project.Definition) != true ||
                delivery == null || !delivery.CanPrepare(project.MaterialOwner, station, project.Definition.Materials, out _)) throw new ArgumentException("Invalid saved research material station: " + id);
            project.MaterialStation = station;
        }

        internal void BindMaterialRequests()
        {
            foreach (var project in Pending)
                if (project.MaterialStation != null && !project.MaterialSubmitted && project.Definition.Materials.Count > 0 &&
                    project.Definition.Submission == ResearchMaterialSubmission.AtStation)
                    delivery.Require(project.MaterialOwner, project.MaterialStation, project.Definition.Materials);
        }
        internal void StationUnavailable(string station)
        {
            for (int i = 0; i < Pending.Count; i++)
            {
                var project = Pending[i];
                if (project.MaterialStation == station && !(IsUpgrade(project.Definition.Id) && project.MaterialSubmitted)) { Dequeue(project); i--; }
                else if (project.Station == station) Release(project);
            }
        }

        private bool CanSubmitMaterials(IReadOnlyList<ResearchMaterialRequirement> requirements, out string reason)
        {
            if (materials == null) { reason = "연구 표본을 제출할 수 없습니다."; return false; }
            if (!materials.CanSubmit(requirements, out var missing)) { reason = missing.MissingReason; return false; }
            reason = null; return true;
        }

        public bool TryRemove(string id)
        {
            if (!canEdit() || IsUpgrade(id) || id == null || !projects.TryGetValue(id, out var project) || !project.Queued) return false;
            Dequeue(project);
            return true;
        }

        public bool TryMove(string id, int index)
        {
            if (!canEdit() || index < 0 || index >= Pending.Count || IsUpgrade(id) || id == null ||
                !projects.TryGetValue(id, out var project) || !project.Queued) return false;
            int previous = Pending.IndexOf(project);
            for (int i = Math.Min(previous, index); i <= Math.Max(previous, index); i++)
                if (IsUpgrade(Pending[i].Definition.Id)) return false;
            Pending.Remove(project);
            Pending.Insert(index, project);
            queueView = null;
            Revision++;
            return true;
        }

        internal bool PrerequisitesMet(ResearchProject project)
        {
            if (!StageAvailable(project)) return false;
            foreach (string id in project.Definition.Prerequisites)
                if (!projects[id].Completed) return false;
            return true;
        }
        internal ResearchProject Require(string id) =>
            id != null && projects.TryGetValue(id, out var project) ? project :
                throw new ArgumentException("Unknown saved research: " + id);

        internal void Enqueue(ResearchProject project)
        {
            project.QueueSequence = checked(project.QueueSequence + 1);
            project.Queued = true;
            Pending.Add(project);
            queueView = null;
            Revision++;
        }
        internal void Claim(ResearchProject project, string worker, string station)
        {
            if (Workers.ContainsKey(worker) || Stations.Contains(station) || project.Worker != null)
                throw new ArgumentException("Conflicting research assignment: " + worker);
            Workers.Add(worker, project);
            Stations.Add(station);
            project.Worker = worker;
            project.Station = station;
            Revision++;
        }
        internal void Release(ResearchProject project)
        {
            if (project.Worker == null) return;
            Workers.Remove(project.Worker);
            Stations.Remove(project.Station);
            project.Worker = project.Station = null;
            project.Present = false;
            Revision++;
        }
        private void Dequeue(ResearchProject project)
        {
            Release(project);
            if (project.MaterialStation != null)
            {
                if (!project.MaterialSubmitted && project.Definition.Materials.Count > 0 && project.Definition.Submission == ResearchMaterialSubmission.AtStation)
                    delivery?.Release(project.MaterialOwner, project.MaterialStation);
                project.MaterialStation = null;
            }
            project.Queued = false;
            Pending.Remove(project);
            queueView = null;
            Revision++;
        }
        internal void Finish(ResearchProject project, string worker, string station)
        {
            if (project.Queued) Dequeue(project);
            project.Work = project.Definition.RequiredWork;
            project.Completed = true;
            project.MaterialSubmitted = project.Definition.Materials.Count > 0;
            completions.Add(new ResearchCompletion(project.Definition.Id, worker, station));
            KnowledgeRevision++; Revision++;
        }
        internal void ReportPresence(string worker, string station, bool present)
        {
            if (!Workers.TryGetValue(worker, out var project) || project.Station != station || project.Present == present) return;
            project.Present = present;
            Revision++;
        }

        internal double Contribute(ResearchProject project, double offered)
        {
            if (!project.Present) return 0;
            double accepted = Math.Min(project.Definition.RequiredWork - project.Work, offered);
            if (!(accepted > 0)) return 0;
            project.Work += accepted;
            Revision++;
            return accepted;
        }

        internal void RestoreProgress(ResearchProject project, double work, bool queued, bool materialSubmitted)
        {
            if (!(work >= 0 && work < project.Definition.RequiredWork) || !PrerequisitesMet(project))
                throw new ArgumentException("Invalid research progress: " + project.Definition.Id);
            if ((materialSubmitted && project.Definition.Materials.Count == 0) ||
                (project.Definition.Materials.Count > 0 && !materialSubmitted && (work > 0 || queued && project.Definition.Submission != ResearchMaterialSubmission.AtStation)))
                throw new ArgumentException("Invalid research material submission: " + project.Definition.Id);
            project.MaterialSubmitted = materialSubmitted;
            project.Work = work;
            if (queued) Enqueue(project);
        }
    }
}
