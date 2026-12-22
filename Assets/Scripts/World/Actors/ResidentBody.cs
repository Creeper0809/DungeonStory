using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public readonly struct BodyPartSnapshot
    {
        public string Id { get; }
        public string Label { get; }
        public string ParentId { get; }
        public double Health { get; }
        public double MaxHealth { get; }
        public bool Missing { get; }
        public double AcuteLoss { get; }
        public double LastingLoss { get; }
        public double PermanentLoss { get; }
        public bool Closed { get; }
        public bool Dressed { get; }
        public bool Splinted { get; }
        public double RecoveryTarget { get; }
        public string ImplantId { get; }
        public string ImplantLabel { get; }

        internal BodyPartSnapshot(BodyPlan plan, int slot, double health, double acute, double lasting, double permanent, BodyImplantRule implant, double? mendingTarget, bool dressed, bool splinted)
        {
            Dressed = dressed;
            Splinted = splinted;
            Closed = mendingTarget.HasValue;
            RecoveryTarget = Closed ? Math.Max(0, mendingTarget.Value - acute - lasting) : 0;
            ImplantId = implant?.Id;
            ImplantLabel = implant?.Label;
            Id = plan.SlotId(slot);
            Label = plan.Label(slot);
            int parent = plan.Parent(slot);
            ParentId = parent < 0 ? null : plan.SlotId(parent);
            MaxHealth = plan.Maximum(slot);
            Missing = health < 0;
            Health = Math.Max(0, health - acute - lasting);
            AcuteLoss = acute;
            LastingLoss = lasting;
            PermanentLoss = permanent;
        }
    }

    internal sealed partial class ResidentBody
    {
        internal long CapacityRevision { get; private set; }
        internal long AttachmentRevision { get; private set; }
        private const double Absent = -1;
        internal readonly BodyPlan Plan;
        internal readonly string Id;
        internal long InjuryRevision { get; private set; }
        private readonly int walking;
        private double[] health, capacities;
        internal double Walking => walking < 0 ? 0 : Capacity(walking);
        internal bool IsWounded
        {
            get
            {
                if (bloodLoss > 0) return true;
                var current = effectiveHealth ?? health;
                if (current == null) return false;
                for (int slot = 0; slot < current.Length; slot++)
                    if (current[slot] < Plan.Maximum(slot)) return true;
                return false;
            }
        }
        internal bool HasIndividualCondition
        {
            get
            {
                if (Pregnant || Contracepted || bloodLoss > 0 || downed || IllnessCount != 0 || implants != null || closedWounds != null || dressedWounds != null || splintedParts != null || HasCombatRecovery || HasHealthState || augmentations?.HasState == true) return true;
                if (health != null)
                    for (int i = 0; i < health.Length; i++)
                        if (health[i] != Plan.Maximum(i)) return true;
                if (exposures != null)
                    foreach (var exposure in exposures)
                        if (exposure.HasState) return true;
                return false;
            }
        }
        internal double Capacity(int index, BodyCapacityTrace trace = null)
        {
            double value = trace == null
                ? (capacities == null ? Plan.HealthyCapacity(index) : capacities[index])
                : ComputePartCapacity(index, trace: trace);
            double factor = substances?.Factor(index) ?? 1;
            value *= trace == null ? factor : trace.Modify("약물", factor);
            factor = augmentations?.Factor(index) ?? 1;
            value *= trace == null ? factor : trace.Modify("증강", factor);
            if (gestation != null && index == walking)
            {
                factor = Plan.Pregnancy.Factor(gestation.Phase);
                value *= trace == null ? factor : trace.Modify("임신", factor);
            }
            if (Plan.Aging == null) return value;
            factor = AgeMultiplier(index);
            return value * (trace == null ? factor : trace.Modify("노화", factor));
        }
        private double Health(int slot) => health == null ? Plan.Maximum(slot) : health[slot];
        internal double PregnancyRiskCapacity(int index)
        {
            double value = ComputePartCapacity(index, pregnancyRisk: true) * (substances?.Factor(index) ?? 1) * (augmentations?.Factor(index) ?? 1);
            return Plan.Aging == null ? value : value * AgeMultiplier(index);
        }
        internal BodyPartSnapshot Read(int slot)
        {
            ReadLoss(slot, out double acute, out double lasting, out double permanent);
            return new BodyPartSnapshot(Plan, slot, Health(slot), acute, lasting, permanent + (grafts?[slot]?.PermanentLoss ?? 0) * Plan.Maximum(slot), implants?[slot], MendingTarget(slot), dressedWounds?.Contains(slot) == true, splintedParts?.Contains(slot) == true);
        }

        internal ResidentBody(BodyPlan plan, string walkingId, string id)
        {
            Id = id;
            Plan = plan;
            walking = plan.FindCapacity(walkingId);
            UpdateVitals();
        }

        // Healthy individuals share all initial data. Only an actual change needs private storage.
        private void BeginChange()
        {
            if (health != null) return;
            health = new double[Plan.PartCount];
            for (int i = 0; i < health.Length; i++) health[i] = Plan.Maximum(i);
            capacities = Plan.CopyHealthyCapacities();
        }

        internal bool TryChangeHealth(int slot, double amount, bool treating, double bloodScale = 1)
        {
            if (slot < 0 || !double.IsFinite(amount) || amount <= 0 || !double.IsFinite(bloodScale) || bloodScale < 0 || bloodScale > 1) return false;
            double current = Health(slot);
            if (current < 0) return false;
            double next = treating ? Math.Min(TissueMaximum(slot), current + amount) : Math.Max(0, current - amount);
            double repaired = treating ? TreatExposure(slot, amount - (next - current)) : 0;
            if (current == next && repaired == 0) return false;
            BeginChange();
            bool reopened = false;
            if (!treating)
            {
                InjuryRevision++;
                reopened = ReopenWound(slot);
                LoseBlood((current - next) / Plan.Maximum(slot) * bloodScale);
            }
            health[slot] = next;
            if (treating) TrimMending(slot);
            if (Plan.Illnesses.Length != 0 && !MechanicalReplacement(slot)) UpdateWoundIllness(slot, current, next, reopened);
            RefreshSlot(slot);
            return true;
        }

        internal void CapHealth(double ratio)
        {
            if (ratio == 1) return;
            for (int i = 0; i < Plan.PartCount; i++)
            {
                double current = effectiveHealth == null ? Health(i) : effectiveHealth[i];
                double cap = Plan.Maximum(i) * ratio;
                if (current <= cap) continue;
                BeginChange();
                ReopenWound(i);
                health[i] -= current - cap;
                RefreshSlot(i);
            }
        }

        internal bool TrySever(int slot, Action<string,string> record)
        {
            if (slot < 0 || Health(slot) == Absent) return false;
            BeginChange();
            CapacityRevision++;
            InjuryRevision++;
            AttachmentRevision++;
            var affected = new bool[Plan.CapacityCount];
            LoseBlood(Math.Max(0, Health(slot)) / Plan.Maximum(slot));
            foreach (int i in Plan.ParentFirst)
            {
                int parent = Plan.Parent(i);
                if (health[i] == Absent || (i != slot && (parent < 0 || health[parent] != Absent))) continue;
                ReopenWound(i);
                health[i] = Absent;
                ClearExposure(i);
                for (int c = 0; c < affected.Length; c++) affected[c] |= Plan.Weight(i, c) > 0;
            }
            RemoveSeveredImplants();
            RemoveSeveredGrafts();
            for (int c = 0; c < affected.Length; c++)
                if (affected[c]) capacities[c] = ComputePartCapacity(c);
            RecheckIncubations();
            for (int i = IllnessCount - 1; i >= 0; i--)
                if (illnesses[i].Rule.Local && Health(illnesses[i].Slot) < 0) ResolveIllness(i, record);
            CheckGestationSupport();
            UpdateVitals();
            return true;
        }

        internal SavedBody Capture()
        {
            var changes = new List<SavedBodyPart>();
            if (health != null)
                for (int i = 0; i < health.Length; i++)
                {
                    if (health[i] == Plan.Maximum(i)) continue;
                    changes.Add(new SavedBodyPart { slot = Plan.SlotId(i), health = Math.Max(0, health[i]), missing = health[i] == Absent });
                }
            return new SavedBody { planId = Plan.Id, parts = changes.ToArray(), burdens = CaptureExposure(),
                mending = CaptureMending(), dressings = CaptureDressings(), splints = CaptureSplints(), illnesses = CaptureIllnesses(), ingestionRandomState = ingestionRandomState, implants = CaptureImplants(), hasAge = Plan.Aging != null, ageYears = CurrentYears, hasPregnancy = Pregnant, pregnancy = gestation?.Capture(), contracepted = Contracepted,
                injuryRevision = InjuryRevision, bloodLoss = bloodLoss, incapacity = unconscious ? 2 : downed ? 1 : 0, combat = CaptureCombat(),
                substances = substances?.Capture(), immunity = immunity?.Capture(), grafts = CaptureGrafts(), medicationHistory = CaptureMedicationHistory(), implantExposures = augmentations?.Capture() };
        }

        internal void Restore(SavedBody saved, CharacterSex sex)
        {
            saved = saved.WithCurrentReproductiveSlots(Plan, sex);
            RestoreIngestionRandom(saved.ingestionRandomState);
            RestoreCombat(saved.combat);
            RestoreAge(saved.hasAge, saved.ageYears);
            RestorePregnancy(saved, sex);
            RestoreHealth(saved);
            if (saved.injuryRevision < 0) throw new ArgumentException("Invalid trauma revision on " + Plan.Id);
            InjuryRevision = saved.injuryRevision;
            if (saved.parts == null) throw new ArgumentException("Missing body part records: " + Plan.Id);
            if (saved.parts.Length == 0 && (saved.burdens == null || saved.burdens.Length == 0))
            {
                RestoreImplants(saved.implants);
                RestoreGrafts(saved.grafts);
                RestoreMending(saved.mending);
                RestoreDressings(saved.dressings);
                RestoreSplints(saved.splints);
                RestoreIllnesses(saved.illnesses);
                RestoreVitals(saved, evaluate: false);
                RestoreAugmentations(saved);
                return;
            }
            BeginChange();
            var seen = new bool[health.Length];
            foreach (var part in saved.parts)
            {
                int i = Plan.FindSlot(part?.slot);
                if (i < 0 || seen[i] || !(part.health >= 0 && part.health <= Plan.Maximum(i)) || part.missing && part.health != 0)
                    throw new ArgumentException("Invalid body part record: " + part?.slot);
                health[i] = part.missing ? Absent : part.health;
                seen[i] = true;
            }
            foreach (int i in Plan.ParentFirst)
            {
                int parent = Plan.Parent(i);
                if (parent < 0 || health[parent] != Absent) continue;
                if (seen[i] && health[i] != Absent) throw new ArgumentException("Living part under a severed attachment: " + Plan.SlotId(i));
                health[i] = Absent;
            }
            RestoreExposure(saved.burdens);
            for (int c = 0; c < capacities.Length; c++) capacities[c] = Plan.ComputeCapacity(c, effectiveHealth ?? health);
            RestoreImplants(saved.implants);
            RestoreGrafts(saved.grafts);
            RestoreMending(saved.mending);
            RestoreDressings(saved.dressings);
            RestoreSplints(saved.splints);
            RestoreIllnesses(saved.illnesses);
            RestoreVitals(saved, evaluate: false);
            RestoreAugmentations(saved);
        }
    }

    [Serializable] public sealed class SavedBody
    {
        public string displayName;
        public string planId;
        public CharacterSex sex;
        public SavedCharacterAppearance appearance;
        public SavedBodyPart[] parts;
        public SavedTissueExposure[] burdens;
        public SavedWoundMending[] mending;
        public string[] dressings;
        public string[] splints;
        public SavedIllness[] illnesses;
        public long ingestionRandomState;
        public SavedBodyImplant[] implants;
        public string coParent;
        public double gestation;
        public SavedGestation pregnancy;
        public bool hasPregnancy;
        public bool contracepted;
        public bool hasAge;
        public double ageYears;
        public long injuryRevision;
        public double bloodLoss;
        public int incapacity;
        public SavedCombatVitals combat;
        public SavedBodySubstance[] substances;
        public SavedMedicationAdministration[] medicationHistory;
        public SavedBodyImmunity[] immunity;
        public SavedBodyGraft[] grafts;
        public SavedImplantExposure[] implantExposures;

        // The first v125 anatomy stored each side separately. Convert only those sparse
        // saves and never edit the caller's checkpoint, which may be re-used on a failed load.
        internal SavedBody WithCurrentReproductiveSlots(BodyPlan plan, CharacterSex restoredSex)
        {
            if (plan.Id != "body:human" || parts == null) return this;
            static bool Paired(string id) => id is "testis:left" or "testis:right";
            static bool Retired(string id) => id is "ovary:left" or "ovary:right" or "prostate";
            static bool Old(string id) => Paired(id) || Retired(id);
            if (!Array.Exists(parts, row => Old(row?.slot)) &&
                (illnesses == null || !Array.Exists(illnesses, row => Old(row?.slot)))) return this;

            if (plan.FindSlot("ovary:left") >= 0 || plan.FindSlot("testis:left") >= 0) return this;
            var result = (SavedBody)MemberwiseClone();
            var kept = new List<SavedBodyPart>();
            var previous = new Dictionary<string, SavedBodyPart>(StringComparer.Ordinal);
            bool Allowed(string id) => restoredSex == CharacterSex.Female
                ? id is "ovary:left" or "ovary:right"
                : restoredSex == CharacterSex.Male && (Paired(id) || id == "prostate");
            foreach (var part in parts)
            {
                if (!Old(part?.slot)) { kept.Add(part); continue; }
                double max = part.slot == "prostate" ? 14 : 10;
                if (!Allowed(part.slot) || !previous.TryAdd(part.slot, part) ||
                    !(part.health >= 0 && part.health <= max) || part.missing && part.health != 0)
                    throw new ArgumentException("Invalid former body part: " + part.slot);
            }

            bool hadLeft = previous.TryGetValue("testis:left", out var left);
            bool hadRight = previous.TryGetValue("testis:right", out var right);
            double merged = ((left?.health ?? 10) + (right?.health ?? 10)) * .5;
            if (hadLeft || hadRight)
                kept.Add(new SavedBodyPart { slot = "testis", health = merged, missing = left?.missing == true && right?.missing == true });
            result.parts = kept.ToArray();
            if (dressings != null)
            {
                var rows = new HashSet<string>(StringComparer.Ordinal);
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (string id in dressings)
                {
                    if (!seen.Add(id) || Old(id) && (!previous.TryGetValue(id, out var old) || old.missing))
                        throw new ArgumentException("Invalid former dressing: " + id);
                    if (!Retired(id)) rows.Add(Paired(id) ? "testis" : id);
                }
                result.dressings = new string[rows.Count];
                rows.CopyTo(result.dressings);
            }
            if (mending != null)
            {
                var rows = new List<SavedWoundMending>();
                var seen = new HashSet<string>();
                double repair = 0;
                foreach (var wound in mending)
                {
                    if (!Old(wound?.slot)) { rows.Add(wound); continue; }
                    if (!seen.Add(wound.slot) || !previous.TryGetValue(wound.slot, out var old) || old.missing ||
                        !(wound.targetHealth >= old.health && wound.targetHealth <= (wound.slot == "prostate" ? 14 : 10)))
                        throw new ArgumentException("Invalid former wound: " + wound.slot);
                    if (Paired(wound.slot)) repair += (wound.targetHealth - old.health) * .5;
                }
                if (repair > 0) rows.Add(new SavedWoundMending { slot = "testis", targetHealth = Math.Min(10, merged + repair) });
                result.mending = rows.ToArray();
            }
            if (illnesses != null)
            {
                var rows = new List<SavedIllness>();
                foreach (var illness in illnesses)
                {
                    if (!Old(illness?.slot)) { rows.Add(illness); continue; }
                    var rule = Array.Find(plan.Illnesses, r => r.Id == illness.id);
                    if (!Allowed(illness.slot) || rule == null || rule.Local || rule.Contact || rule.Environmental ||
                        rule.Condition || rule.IngestedItem != null || rule.Chronic || !(illness.progress >= 0) ||
                        (illness.active ? illness.progress >= rule.Recovery : illness.progress > rule.Incubation))
                        throw new ArgumentException("Invalid former wound illness: " + illness.id);
                    // Active systemic infections survive the loss of their original wound.
                    bool pair = Paired(illness.slot);
                    if (!illness.active && (!pair || merged > 10 * (1 - rule.Threshold))) continue;
                    rows.Add(new SavedIllness { id = illness.id, slot = pair ? "testis" : "torso",
                        active = illness.active, progress = illness.progress });
                }
                result.illnesses = rows.ToArray();
            }
            return result;
        }
    }

    [Serializable] public sealed class SavedBodyPart
    {
        public string slot;
        public double health;
        public bool missing;
    }
}
