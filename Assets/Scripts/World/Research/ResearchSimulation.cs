using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Research
{
    public readonly struct ResearchBench
    {
        public string Id { get; }
        public double WorkRate { get; }
        public IReadOnlyList<string> Tags { get; }
        public ResearchBench(string id, double workRate, IReadOnlyList<string> tags = null)
        { Id = id; WorkRate = workRate; Tags = tags ?? Array.Empty<string>(); }
    }

    public sealed class ResearchSimulation : IResidentStationWork, IResidentResumableStationWork
    {
        private readonly Func<bool> canEdit;
        private readonly IResearchMaterials materials;
        private readonly IResearchMaterialDelivery delivery;
        private readonly Func<bool> hasUpgradeDefinitions;
        private readonly Func<string, ResearchDefinition, bool> supportsUpgrade;
        private ResearchProgressionDefinition progression;
        private readonly Func<int> benchCount;
        private readonly Func<int, ResearchBench> readBench;
        private readonly Func<string, string, double> rate;
        private readonly Action<string, string, double> credit;
        private readonly Action<string, string> record;
        private readonly Action<string, double> reportOperatingWork;
        private string formula;
        private ResearchDefinition[] configuredDefinitions = Array.Empty<ResearchDefinition>();
        public ResearchLedger Research { get; private set; }

        public ResearchSimulation(Func<bool> canEdit, Func<int> benchCount, Func<int, ResearchBench> readBench,
            Func<string, string, double> rate, Action<string, string, double> credit, Action<string, string> record,
            Action<string, double> reportOperatingWork = null, IResearchMaterials materials = null, IResearchMaterialDelivery delivery = null,
            Func<bool> hasUpgradeDefinitions = null, Func<string, ResearchDefinition, bool> supportsUpgrade = null)
        {
            this.canEdit = canEdit;
            this.materials = materials; this.delivery = delivery;
            this.hasUpgradeDefinitions = hasUpgradeDefinitions; this.supportsUpgrade = supportsUpgrade;
            this.benchCount = benchCount;
            this.readBench = readBench;
            this.rate = rate;
            this.credit = credit;
            this.record = record;
            this.reportOperatingWork = reportOperatingWork;
            Research = new ResearchLedger(Array.Empty<ResearchDefinition>(), canEdit, materials);
        }

        public void Configure(IReadOnlyList<ResearchDefinition> definitions, string workRateFormula, ResearchProgressionDefinition progression = null)
        {
            if (Research.Projects.Count != 0) throw new InvalidOperationException("Research is already configured.");
            this.progression = progression;
            var bound = progression == null ? definitions : progression.Bind(definitions);
            configuredDefinitions = new ResearchDefinition[bound.Count];
            for (int i = 0; i < bound.Count; i++) configuredDefinitions[i] = bound[i];
            Research = CreateLedger(configuredDefinitions);
            formula = workRateFormula;
        }
        public void CopyDefinitionsTo(ResearchSimulation target) => target.Configure(configuredDefinitions, formula, progression);
        private ResearchLedger CreateLedger(IReadOnlyList<ResearchDefinition> definitions) =>
            new(definitions, canEdit, materials, progression, delivery,
                (id, definition) => TryBench(id, out var bench) && definition.Accepts(bench.Tags), FindStation,
                hasUpgradeDefinitions?.Invoke() == true, supportsUpgrade, FindUpgradeStation);
        private string FindUpgradeStation(ResearchDefinition definition)
        {
            string found = null;
            for (int i = 0, count = benchCount(); i < count; i++)
            {
                var bench = readBench(i);
                if (supportsUpgrade?.Invoke(bench.Id, definition) != true || !definition.Accepts(bench.Tags)) continue;
                if (found != null) return null;
                found = bench.Id;
            }
            return found;
        }
        private string FindStation(ResearchDefinition definition)
        {
            for (int i = 0, count = benchCount(); i < count; i++)
            { var bench = readBench(i); if (definition.Accepts(bench.Tags)) return bench.Id; }
            return null;
        }
        private bool SupportsWork(ResearchProject project, ResearchBench bench) =>
            project.Definition.Accepts(bench.Tags) && Research.MatchesUpgradeTarget(project, bench.Id);
        private bool CanWork(ResearchProject project, ResearchBench bench, bool submit = false) =>
            project.Worker == null && SupportsWork(project, bench) && Research.MaterialsReady(project, bench.Id, submit);
        public bool TryGrantUnlock(string source, string researchId, out string reason) => Research.TryGrantUnlock(source, researchId, out reason);
        public bool IsFacilityUnlocked(string id) => Research.AllowsFacility(id);
        public bool IsRecipeUnlocked(string facility, string recipe) => Research.AllowsRecipe(facility, recipe);

        private bool TryBench(string id, out ResearchBench bench)
        {
            int count = benchCount();
            for (int i = 0; i < count; i++)
            {
                bench = readBench(i);
                if (bench.Id == id) return true;
            }
            bench = default;
            return false;
        }

        private static readonly IReadOnlyList<(string kind, StationDutyOptions options)> duties =
            Array.AsReadOnly(new[] { (ResidentWorkKinds.Research, new StationDutyOptions(false, true, "Researching")) });
        IReadOnlyList<(string kind, StationDutyOptions options)> IResidentStationWork.Duties => duties;

        private bool CanClaimBench(ResearchBench bench) =>
            bench.WorkRate > 0 && !Research.Stations.Contains(bench.Id);

        bool IResidentStationWork.HasStationWork
        {
            get
            {
                if (Research.Pending.Count <= Research.Workers.Count) return false;
                for (int i = 0, count = benchCount(); i < count; i++)
                {
                    var bench = readBench(i);
                    if (CanClaimBench(bench)) foreach (var project in Research.Pending) if (CanWork(project, bench)) return true;
                }
                return false;
            }
        }

        bool IResidentStationWork.TryClaimStation(string resident, string workId, Func<string, bool> canReach)
        {
            if (workId != ResidentWorkKinds.Research || string.IsNullOrWhiteSpace(resident) || canReach == null) return false;
            if (Research.Workers.TryGetValue(resident, out var previous)) return Research.SupportsWorkAt(previous, previous.Station) && canReach(previous.Station);
            if (Research.Pending.Count <= Research.Workers.Count) return false;
            foreach (var project in Research.Pending)
            {
                if (project.Worker != null) continue;
                for (int i = 0, count = benchCount(); i < count; i++)
                {
                    var bench = readBench(i);
                    if (!CanClaimBench(bench) || !CanWork(project, bench) || !canReach(bench.Id) ||
                        !CanWork(project, bench, submit: true)) continue;
                    Research.Claim(project, resident, bench.Id);
                    return true;
                }
            }
            return false;
        }

        public bool OccupiesStation(string id)
        {
            if (Research.Stations.Contains(id)) return true;
            foreach (var project in Research.Pending) if (project.MaterialStation == id) return true;
            return false;
        }
        public void StationUnavailable(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Missing unavailable research station.");
            Research.StationUnavailable(id);
        }
        public bool HoldsAssignment(string resident, string station) =>
            resident != null && Research.Workers.TryGetValue(resident, out var project) && (station == null || project.Station == station);
        bool IResidentStationWork.TryGetCommittedWorkKind(string resident, out string kind)
        {
            kind = HoldsAssignment(resident, null) ? ResidentWorkKinds.Research : null;
            return kind != null;
        }
        bool IResidentStationWork.TryGetAssignedStation(string resident, out string station)
        {
            station = Research.Workers.TryGetValue(resident, out var project) ? project.Station : null;
            return station != null;
        }
        void IResidentStationWork.ReleaseStationClaim(string resident)
        {
            if (Research.Workers.TryGetValue(resident, out var project)) Research.Release(project);
        }
        void IResidentStationWork.ReportPresence(string resident, string station, CellCoord? stand) =>
            Research.ReportPresence(resident, station, stand.HasValue);
        void IResidentStationWork.ReportUnreachable(string resident, string station)
        {
            if (Research.Workers.TryGetValue(resident, out var project) && project.Station == station) Research.Release(project);
        }

        bool IResidentResumableStationWork.TryCaptureWork(string resident, out ResidentStationWorkToken token)
        {
            token = default;
            if (resident == null || !Research.Workers.TryGetValue(resident, out var project)) return false;
            token = new ResidentStationWorkToken(ResidentWorkKinds.Research, project.Station, project.WorkKey);
            return true;
        }
        private ResearchProject FindWork(in ResidentStationWorkToken token)
        {
            if (token.Kind != ResidentWorkKinds.Research || token.Station == null || token.Work == null) return null;
            foreach (var project in Research.Pending)
                if (project.WorkKey == token.Work) return project;
            return null;
        }
        bool IResidentResumableStationWork.HasWork(string resident, in ResidentStationWorkToken token) => FindWork(token) != null;
        bool IResidentResumableStationWork.TryResumeWork(string resident, in ResidentStationWorkToken token, Func<string, bool> canReach)
        {
            var project = FindWork(token);
            if (string.IsNullOrWhiteSpace(resident) || canReach == null || project == null) return false;
            if (Research.Workers.TryGetValue(resident, out var assigned))
                return assigned == project && project.Station == token.Station && Research.SupportsWorkAt(project, token.Station) && canReach(token.Station);
            if (project.Worker != null || !TryBench(token.Station, out var bench) || !CanClaimBench(bench) || !canReach(token.Station)) return false;
            foreach (var candidate in Research.Pending)
            {
                if (!CanWork(candidate, bench)) continue;
                if (candidate != project) return false;
                if (!Research.MaterialsReady(project, token.Station, submit: true)) return false;
                Research.Claim(project, resident, token.Station);
                return true;
            }
            return false;
        }

        public void Advance(double seconds)
        {
            if (Research.Workers.Count == 0) return;
            for (int i = 0; i < Research.Pending.Count; i++)
            {
                var project = Research.Pending[i];
                if (project.Worker == null) continue;
                if (!TryBench(project.Station, out var bench) || !SupportsWork(project, bench)) { Research.Release(project); continue; }
                if (!project.Present || !(bench.WorkRate > 0)) continue;
                string worker = project.Worker;
                double effectiveRate = bench.WorkRate * rate(worker, formula);
                double accepted = Research.Contribute(project, seconds * effectiveRate);
                if (!(accepted > 0)) continue;
                reportOperatingWork?.Invoke(bench.Id, accepted / effectiveRate);
                credit(worker, formula, accepted);
                if (project.Work < project.Definition.RequiredWork) continue;
                Research.Finish(project, worker, bench.Id);
                i--;
                record(worker, project.Definition.Label);
            }
        }

        public ResearchCheckpoint Capture() => ResearchCheckpoint.Capture(Research);
        public void Restore(ResearchCheckpoint saved, SavedResident[] residents, Predicate<string> assignedElsewhere)
        {
            if (saved == null) throw new ArgumentException("Missing research checkpoint.");
            var restored = RestoreLedger(saved);
            SavedResident.ValidateStationAssignments(restored.Workers.Keys, residents, ResidentWorkKinds.Research,
                id => assignedElsewhere(id));
            restored.BindMaterialRequests();
            Research = restored;
        }
        private ResearchLedger RestoreLedger(ResearchCheckpoint saved)
        {
            var restored = CreateLedger(saved.SelectDefinitions(configuredDefinitions, progression));
            saved.Apply(restored, id => TryBench(id, out _));
            foreach (var project in restored.Pending)
                if (project.Station != null && !restored.SupportsWorkAt(project, project.Station))
                    throw new ArgumentException("Saved research station has an incompatible role.");
            return restored;
        }
        // Facility stock is restored before haul reservations. Recreate the same destinations first.
        public void RestoreMaterialRequests(ResearchCheckpoint saved)
        {
            if (saved == null) throw new ArgumentException("Missing research checkpoint.");
            RestoreLedger(saved).BindMaterialRequests();
        }
    }
}
