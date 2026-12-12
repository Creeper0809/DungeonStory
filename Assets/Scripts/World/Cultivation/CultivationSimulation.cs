using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Cultivation
{
    public sealed class CultivationSimulation : IResidentStationWork, IResidentStationCandidates, IResidentResumableStationWork
    {
        private readonly ICultivationResources resources;
        private readonly ICultivationConditions conditions;
        private readonly Func<bool> canEdit;
        private readonly Predicate<string> hasKnowledge;
        private readonly Func<string, string, double> rate;
        private readonly Action<string, string, double> credit;
        private readonly Action<string, string, string, CellCoord> record;
        private readonly List<CultivationPlot> plots = new();
        private readonly LinkedList<CultivationPlot> candidates = new();
        private readonly Dictionary<string, CultivationPlot> addresses = new(StringComparer.Ordinal);
        private readonly Dictionary<string, CultivationPlot> workers = new(StringComparer.Ordinal);
        private readonly Dictionary<string, CultivationSiteDefinition> definitions = new(StringComparer.Ordinal);
        private IReadOnlyList<CultivationSiteDefinition> definitionViews = Array.Empty<CultivationSiteDefinition>();
        private readonly List<InventoryStack> targets = new();
        private double growthDebt;
        private long visualRevision;
        private static readonly IReadOnlyList<(string, StationDutyOptions)> duties = Array.AsReadOnly(new[]
        { (ResidentWorkKinds.Cultivation, new StationDutyOptions(false, true, "Tending crops")) });
        public ICultivation Commands { get; }

        public CultivationSimulation(ICultivationResources resources, ICultivationConditions conditions, Func<bool> canEdit,
            Func<string, string, double> rate, Action<string, string, double> credit, Action<string, string, string, CellCoord> record, Predicate<string> hasKnowledge = null)
        {
            this.resources = resources ?? throw new ArgumentNullException(nameof(resources));
            this.conditions = conditions ?? throw new ArgumentNullException(nameof(conditions));
            this.canEdit = canEdit ?? throw new ArgumentNullException(nameof(canEdit));
            this.rate = rate ?? throw new ArgumentNullException(nameof(rate));
            this.credit = credit ?? throw new ArgumentNullException(nameof(credit));
            this.record = record ?? throw new ArgumentNullException(nameof(record));
            this.hasKnowledge = hasKnowledge;
            Commands = new CommandPort(this);
        }
        public void Configure(IReadOnlyList<CultivationSiteDefinition> sites)
        {
            if (definitions.Count != 0 || plots.Count != 0) throw new InvalidOperationException("Cultivation is already configured.");
            var copy = new CultivationSiteDefinition[sites.Count]; var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < copy.Length; i++)
            {
                copy[i] = sites[i] ?? throw new ArgumentException("Missing cultivation definition.");
                if (!ids.Add(copy[i].FacilityDefinition)) throw new ArgumentException("Repeated cultivation facility definition.");
            }
            foreach (var site in copy) definitions.Add(site.FacilityDefinition, site);
            definitionViews = Array.AsReadOnly(copy);
        }
        public void CopyDefinitionsTo(CultivationSimulation target) => target.Configure(definitionViews);
        public void Install(string facility, string definition)
        {
            if (!definitions.TryGetValue(definition, out var site)) return;
            foreach (var p in plots) if (p.Facility == facility) throw new ArgumentException("Repeated cultivation facility.");
            var installed = new CultivationPlot[site.Slots.Count];
            int index = 0;
            foreach (var slot in site.Slots)
            {
                if (!resources.TryLocate(facility, definition, slot.Offset, out var location)) throw new ArgumentException("Crop slot is outside its installed facility.");
                installed[index++] = new CultivationPlot(facility, site, slot) { Location = location };
            }
            foreach (var plot in installed)
            {
                plots.Add(plot);
                for (int i = 1; i < plot.Addresses.Length; i++) addresses.Add(plot.Addresses[i], plot);
            }
            visualRevision++;
        }
        public void Remove(string facility)
        {
            for (int i = plots.Count - 1; i >= 0; i--)
            {
                var p = plots[i]; if (p.Facility != facility) continue;
                Unassign(p); p.Release();
                if (p.Candidate?.List != null) candidates.Remove(p.Candidate);
                for (int j = 1; j < p.Addresses.Length; j++) addresses.Remove(p.Addresses[j]);
                plots.RemoveAt(i);
                visualRevision++;
            }
        }
        private CultivationPlot Find(string facility, string slot)
        { foreach (var p in plots) if (p.Facility == facility && p.Slot.Key == slot) return p; return null; }
        private bool Unlocked(CropDefinition crop) => crop == null || crop.RequiredResearch == null || hasKnowledge?.Invoke(crop.RequiredResearch) == true;
        private bool CanGrow(string crop, out string reason)
        {
            reason = null;
            if (string.IsNullOrEmpty(crop)) return true;
            foreach (var site in definitionViews)
                foreach (var slot in site.Slots)
                    foreach (var definition in slot.Crops)
                        if (definition.Id == crop)
                        {
                            if (Unlocked(definition)) return true;
                            reason = definition.ResearchLabel + " 연구가 필요합니다."; return false;
                        }
            reason = "등록되지 않은 작물입니다."; return false;
        }
        private bool Select(string facility, string slot, string crop, out string reason, bool repeat)
        {
            var p = Find(facility, slot);
            var selected = crop == null ? null : p?.Slot.Find(crop);
            if (!canEdit() || p == null || crop != null && selected == null) { reason = "이 재배 칸에서 키울 수 있는 작물을 선택하세요."; return false; }
            if (!CanGrow(crop, out reason)) return false;
            if (!UpdateTargets(facility, p, selected)) { reason = "시설이 씨앗·물의 비축 목표를 받을 수 없습니다."; return false; }
            ApplyPlan(p, selected, repeat); visualRevision++; reason = null; return true;
        }
        private bool SelectMany(string facility, IReadOnlyList<string> slots, string crop, out string reason, bool repeat)
        {
            if (!canEdit() || slots == null || slots.Count == 0)
            { reason = "계획을 바꿀 재배 칸을 선택하세요."; return false; }
            if (!CanGrow(crop, out reason)) return false;
            var changes = new Dictionary<CultivationPlot, CropDefinition>();
            for (int i = 0; i < slots.Count; i++)
            {
                var p = Find(facility, slots[i]);
                var selected = crop == null ? null : p?.Slot.Find(crop);
                if (p == null || changes.ContainsKey(p) || crop != null && selected == null)
                { reason = "선택한 모든 칸에서 키울 수 있는 작물을 선택하세요."; return false; }
                changes.Add(p, selected);
            }
            if (!UpdateTargets(facility, changes: changes))
            { reason = "시설이 씨앗·물의 비축 목표를 받을 수 없습니다."; return false; }
            foreach (var row in changes) ApplyPlan(row.Key, row.Value, repeat);
            visualRevision++; reason = null; return true;
        }
        private void ApplyPlan(CultivationPlot p, CropDefinition selected, bool repeat)
        {
            if (p.Selected != selected && p.Crop == null) { Unassign(p); p.Release(); p.Job = CultivationJob.None; p.Work = 0; }
            p.Selected = selected; p.Once = !repeat; p.Reconcile(); RefreshCandidate(p);
        }
        private bool UpdateTargets(string facility, CultivationPlot changing = null, CropDefinition selected = null,
            IReadOnlyDictionary<CultivationPlot, CropDefinition> changes = null)
        {
            targets.Clear();
            // Zero previous crop requirements as well: changing the plan never transforms physical seeds.
            foreach (var other in plots)
            {
                if (other.Facility != facility) continue;
                foreach (var allowed in other.Slot.Crops)
                {
                    foreach (var row in allowed.Seeds) MergeTarget(row.Item, 0);
                    if (!other.Site.UsesPipeWater) MergeTarget(allowed.WaterItem, 0);
                }
            }
            foreach (var other in plots)
            {
                if (other.Facility != facility) continue;
                var next = changes != null && changes.TryGetValue(other, out var planned) ? planned : other == changing ? selected : other.Selected;
                if (next != null) foreach (var row in next.Seeds) MergeTarget(row.Item, row.Count);
                if (!other.Site.UsesPipeWater)
                {
                    if (next != null) MergeTarget(next.WaterItem, next.WaterUnits);
                    if (other.Crop != null && other.Crop.WaterItem != next?.WaterItem) MergeTarget(other.Crop.WaterItem, other.Crop.WaterUnits);
                }
            }
            return resources.TrySetTargets(facility, targets);
        }
        private void MergeTarget(string item, int units)
        {
            for (int i = 0; i < targets.Count; i++) if (targets[i].Item == item)
            { targets[i] = new InventoryStack(item, checked(targets[i].Count + units)); return; }
            targets.Add(new InventoryStack(item, units));
        }
        private void Unassign(CultivationPlot p)
        { if (p.Worker != null) workers.Remove(p.Worker); }
        private void Reindex(CultivationPlot p, string previous)
        { if (previous != null && p.Worker != previous) workers.Remove(previous); }
        private void RefreshCandidate(CultivationPlot p)
        {
            bool ready = p.Worker == null && p.Job != CultivationJob.None && (p.Job != CultivationJob.Sow || Unlocked(p.Selected)) && !(p.Site.AutomaticWatering && p.Job == CultivationJob.Water);
            if (ready)
            {
                p.Candidate ??= new LinkedListNode<CultivationPlot>(p);
                if (p.Candidate.List == null) candidates.AddLast(p.Candidate);
            }
            else if (p.Candidate?.List != null) candidates.Remove(p.Candidate);
        }

        public bool TryReadApproach(string address, out WorkplaceApproach approach)
        {
            approach = default;
            if (address == null || !addresses.TryGetValue(address, out var p) || p.Address != address ||
                !resources.TryLocate(p.Facility, p.Site.FacilityDefinition, p.Slot.Offset, out var location)) return false;
            approach = new WorkplaceApproach(address, location.Revision, location.Origin, location.Shape); return true;
        }
        public bool IsCurrent(WorkplaceApproach approach) => TryReadApproach(approach.Id, out var current) &&
            current.Revision == approach.Revision && current.Origin == approach.Origin;
        public bool HoldsAssignment(string resident, string station) => resident != null && workers.TryGetValue(resident, out var p) &&
            (station == null || p.Address == station);
        IReadOnlyList<(string kind, StationDutyOptions options)> IResidentStationWork.Duties => duties;
        public bool HasStationWork => candidates.Count > 0;
        public bool TryGetCommittedWorkKind(string resident, out string kind)
        { kind = workers.ContainsKey(resident) ? ResidentWorkKinds.Cultivation : null; return kind != null; }
        public bool TryClaimStation(string resident, string kind, Func<string, bool> canReach)
        {
            if (kind != ResidentWorkKinds.Cultivation) return false;
            if (workers.TryGetValue(resident, out var previous)) return canReach(previous.Address);
            for (var node = candidates.First; node != null;)
            {
                var next = node.Next;
                if (Claim(resident, node.Value, canReach)) return true;
                node = next;
            }
            return false;
        }
        public bool TryReadCandidateStations(string resident, string kind, List<string> stations)
        {
            if (stations == null) throw new ArgumentNullException(nameof(stations));
            stations.Clear();
            if (kind != ResidentWorkKinds.Cultivation) return false;
            if (string.IsNullOrWhiteSpace(resident)) return true;
            if (workers.TryGetValue(resident, out var assigned))
            { stations.Add(assigned.Address); return true; }
            for (var node = candidates.First; node != null; node = node.Next)
                if (node.Value.Status(resources) == CultivationStatus.AwaitingWorker)
                    stations.Add(node.Value.Address);
            return true;
        }
        private bool Claim(string resident, CultivationPlot p, Func<string, bool> canReach)
        {
            p.Reconcile();
            if (p.Job == CultivationJob.Sow && !Unlocked(p.Selected)) return false;
            if (p.Worker != null || p.Job == CultivationJob.None || p.Site.AutomaticWatering && p.Job == CultivationJob.Water ||
                !p.Reserve(resources)) return false;
            if (!canReach(p.Address)) { p.Release(); return false; }
            p.Worker = resident; p.Present = false; workers.Add(resident, p); RefreshCandidate(p); return true;
        }
        public bool CanClaimSpecifiedStation(string resident, string kind, string station, Func<string, bool> canReach) =>
            kind == ResidentWorkKinds.Cultivation && addresses.TryGetValue(station, out var p) && p.Address == station &&
            (p.Worker == null || p.Worker == resident) && (p.Job != CultivationJob.Sow || Unlocked(p.Selected)) && canReach(station);
        public bool TryClaimSpecifiedStation(string resident, string kind, string station, Func<string, bool> canReach) =>
            kind == ResidentWorkKinds.Cultivation && addresses.TryGetValue(station, out var p) && p.Address == station &&
            (workers.TryGetValue(resident, out var previous) ? previous == p && canReach(station) : Claim(resident, p, canReach));
        public void ReleaseStationClaim(string resident)
        { if (workers.TryGetValue(resident, out var p)) { workers.Remove(resident); p.Release(); RefreshCandidate(p); } }
        public bool TryGetAssignedStation(string resident, out string station)
        { station = workers.TryGetValue(resident, out var p) ? p.Address : null; return station != null; }
        public void ReportPresence(string resident, string station, CellCoord? stand)
        { if (workers.TryGetValue(resident, out var p) && p.Address == station) p.Present = stand.HasValue; }
        public void ReportUnreachable(string resident, string station)
        { if (HoldsAssignment(resident, station)) ReleaseStationClaim(resident); }

        bool IResidentResumableStationWork.TryCaptureWork(string resident, out ResidentStationWorkToken token)
        {
            token = default;
            if (resident == null || !workers.TryGetValue(resident, out var plot)) return false;
            token = new ResidentStationWorkToken(ResidentWorkKinds.Cultivation, plot.Address, plot.WorkKey);
            return true;
        }
        private CultivationPlot FindWork(in ResidentStationWorkToken token)
        {
            if (token.Kind != ResidentWorkKinds.Cultivation || token.Station == null ||
                !addresses.TryGetValue(token.Station, out var plot) || plot.Job == CultivationJob.None || plot.Job != plot.NeededJob ||
                plot.Address != token.Station || plot.WorkKey != token.Work) return null;
            return plot;
        }
        bool IResidentResumableStationWork.HasWork(string resident, in ResidentStationWorkToken token) => FindWork(token) != null;
        bool IResidentResumableStationWork.TryResumeWork(string resident, in ResidentStationWorkToken token, Func<string, bool> canReach)
        {
            var plot = FindWork(token);
            if (string.IsNullOrWhiteSpace(resident) || canReach == null || plot == null) return false;
            if (workers.TryGetValue(resident, out var assigned)) return assigned == plot && canReach(plot.Address);
            return Claim(resident, plot, canReach);
        }

        public void Advance(double seconds)
        {
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            if (plots.Count == 0) return;
            growthDebt += seconds;
            double growthSeconds = Math.Floor(growthDebt);
            growthDebt -= growthSeconds;
            foreach (var p in plots)
            {
                string previous = p.Worker;
                var previousCrop = p.Crop; int previousStage = p.Stage;
                if (growthSeconds > 0) p.AdvanceGrowth(growthSeconds, conditions);
                if (p.Crop != previousCrop || p.Stage != previousStage) visualRevision++;
                if (p.Crop != previousCrop && !UpdateTargets(p.Facility)) throw new InvalidOperationException("Cannot update expired crop supply targets.");
                Reindex(p, previous);
                RefreshCandidate(p);
                if (p.Site.AutomaticWatering && p.Job == CultivationJob.Water)
                { if (p.Reserve(resources)) p.Finish(); RefreshCandidate(p); continue; }
                if (p.Worker == null) continue;
                if (!p.InputsValid) { ReleaseStationClaim(p.Worker); continue; }
                if (!p.Present) continue;
                var crop = p.WorkingCrop;
                double speed = crop.WorkFormula == null ? 1 : rate(p.Worker, crop.WorkFormula);
                if (!double.IsFinite(speed) || speed < 0) throw new InvalidOperationException("Invalid crop work rate.");
                double accepted = Math.Min(Math.Max(0, p.RequiredWork - p.Work), speed * seconds);
                p.Work += accepted;
                if (accepted > 0 && crop.WorkFormula != null) credit(p.Worker, crop.WorkFormula, accepted);
                if (p.Work < p.RequiredWork) continue;
                string worker = p.Worker, job = p.Job.ToString();
                bool visualChange = p.Job != CultivationJob.Water;
                if (!p.Finish()) { ReleaseStationClaim(worker); continue; }
                if (visualChange) visualRevision++;
                if (!UpdateTargets(p.Facility)) throw new InvalidOperationException("Cannot update completed crop supply targets.");
                workers.Remove(worker); RefreshCandidate(p); record(worker, job, crop.Label, p.Location.Origin);
            }
        }

        public CultivationCheckpoint Capture()
        {
            var rows = new List<SavedCultivationPlot>();
            foreach (var p in plots)
            {
                if (p.Worker != null && !p.InputsValid) ReleaseStationClaim(p.Worker);
                if (p.Selected == null && p.Crop == null && p.Harvests == 0 && p.Moisture == 0 && p.WorkSequence == 0) continue;
                rows.Add(new SavedCultivationPlot { facility = p.Facility, slot = p.Slot.Key, selected = p.Selected?.Id,
                    crop = p.Crop?.Id, stage = p.Crop != null && p.Stage < p.Crop.Stages.Count ? p.Crop.Stages[p.Stage].Key : null,
                    growth = p.Growth, moisture = p.Moisture, ripeAge = p.RipeAge, harvests = p.Harvests,
                    work = p.Work, workSequence = p.WorkSequence, job = p.Job, worker = p.Worker, once = p.Once,
                    damage = Math.Clamp((int)Math.Round(p.Damage * 1000), 0, 999) });
            }
            return new CultivationCheckpoint { plots = rows.ToArray() };
        }
        public void Restore(CultivationCheckpoint saved, SavedResident[] residents = null, Predicate<string> assignedElsewhere = null)
        {
            if (saved?.plots == null) throw new ArgumentException("Missing cultivation checkpoint.");
            foreach (var p in plots)
                if (p.Selected != null || p.Crop != null || p.Worker != null || p.Harvests != 0)
                    throw new InvalidOperationException("Cultivation restore requires newly installed plots.");
            var staged = new List<CultivationPlot>(); var seen = new HashSet<CultivationPlot>();
            var claimed = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                foreach (var row in saved.plots)
                {
                    var original = row == null ? null : Find(row.facility, row.slot);
                    if (original == null || !seen.Add(original)) throw new ArgumentException("Unknown or repeated saved crop slot.");
                    var p = new CultivationPlot(original.Facility, original.Site, original.Slot) { Location = original.Location };
                    string selected = string.IsNullOrEmpty(row.selected) ? null : row.selected;
                    string crop = string.IsNullOrEmpty(row.crop) ? null : row.crop;
                    string stage = string.IsNullOrEmpty(row.stage) ? null : row.stage;
                    string worker = string.IsNullOrEmpty(row.worker) ? null : row.worker;
                    p.Selected = selected == null ? null : p.Slot.Find(selected);
                    p.Crop = crop == null ? null : p.Slot.Find(crop);
                    if (selected != null && p.Selected == null || crop != null && p.Crop == null ||
                        !double.IsFinite(row.growth) || row.growth < 0 || !double.IsFinite(row.moisture) || row.moisture < 0 || row.moisture > 1 ||
                        !double.IsFinite(row.ripeAge) || row.ripeAge < 0 || row.harvests < 0 || row.workSequence < 0 || !double.IsFinite(row.work) || row.work < 0 ||
                        row.damage < 0 || row.damage >= 1000 || p.Crop == null && row.damage != 0)
                        throw new ArgumentException("Invalid saved crop state.");
                    p.Stage = p.Crop == null ? 0 : stage == null ? p.Crop.Stages.Count : p.Crop.StageIndex(stage);
                    if (p.Stage < 0 || p.Crop == null && (stage != null || row.growth != 0 || row.ripeAge != 0) ||
                        p.Crop != null && (p.Stage == p.Crop.Stages.Count ? row.growth != 0 || row.ripeAge >= p.Crop.RipeSeconds :
                            row.growth >= p.Crop.Stages[p.Stage].Seconds || row.ripeAge != 0)) throw new ArgumentException("Invalid saved crop stage.");
                    p.Growth = row.growth; p.Moisture = row.moisture; p.Damage = row.damage / 1000d; p.RipeAge = row.ripeAge; p.Harvests = row.harvests;
                    p.Job = row.job;
                    if (p.Job != p.NeededJob || p.Job == CultivationJob.None && row.work != 0 ||
                        p.Job != CultivationJob.None && row.work > p.RequiredWork) throw new ArgumentException("Invalid saved crop job.");
                    p.Work = row.work; p.WorkSequence = row.workSequence;
                    p.Once = row.once;
                    staged.Add(p); // Includes every reserved transaction in the rollback below.
                    if (worker != null)
                    {
                        if (!claimed.Add(worker) || p.Job == CultivationJob.Sow && !Unlocked(p.Selected) || p.Job == CultivationJob.None || p.Site.AutomaticWatering && p.Job == CultivationJob.Water ||
                            assignedElsewhere?.Invoke(worker) == true || !p.Reserve(resources))
                            throw new ArgumentException("Invalid or unavailable saved crop assignment: " + worker);
                        p.Worker = worker;
                    }
                }
                if (residents != null) SavedResident.ValidateStationAssignments(claimed, residents, ResidentWorkKinds.Cultivation,
                    id => assignedElsewhere?.Invoke(id) == true);
            }
            catch { foreach (var p in staged) p.Release(); throw; }
            foreach (var p in staged)
            {
                var original = Find(p.Facility, p.Slot.Key); int index = plots.IndexOf(original); plots[index] = p;
                for (int i = 1; i < p.Addresses.Length; i++) addresses[p.Addresses[i]] = p;
                if (p.Worker != null) workers.Add(p.Worker, p);
                RefreshCandidate(p);
            }
            if (staged.Count > 0) visualRevision++;
        }

        private sealed class CommandPort : ICultivation
        {
            private readonly CultivationSimulation owner;
            internal CommandPort(CultivationSimulation owner) => this.owner = owner;
            public IReadOnlyList<CultivationSiteDefinition> Definitions => owner.definitionViews;
            public long VisualRevision => owner.visualRevision;
            public bool CanGrow(string crop, out string reason) => owner.CanGrow(crop, out reason);
            public bool TrySelectCrop(string facility, string slot, string crop, out string reason, bool repeat = true) => owner.Select(facility, slot, crop, out reason, repeat);
            public bool TrySelectCrops(string facility, IReadOnlyList<string> slots, string crop, out string reason, bool repeat = true) => owner.SelectMany(facility, slots, crop, out reason, repeat);
            public bool TryClearPlant(string facility, string slot, out string reason)
            {
                var p = owner.Find(facility, slot);
                if (!owner.canEdit() || p == null) { reason = "재배 칸을 찾을 수 없습니다."; return false; }
                owner.Unassign(p); p.Clear(); owner.RefreshCandidate(p); owner.visualRevision++;
                if (!owner.UpdateTargets(facility)) throw new InvalidOperationException("Cannot update cleared crop supply targets.");
                reason = null; return true;
            }
            public bool TryRead(string facility, string slot, out CultivationPlotView plot)
            { var p = owner.Find(facility, slot); plot = p == null ? default : new CultivationPlotView(p, p.Status(owner.resources)); return p != null; }
        }
    }
}
