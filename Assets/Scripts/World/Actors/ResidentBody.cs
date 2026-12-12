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
        internal double Capacity(int index)
        {
            double value = capacities == null ? Plan.HealthyCapacity(index) : capacities[index];
            value *= substances?.Factor(index) ?? 1;
            value *= augmentations?.Factor(index) ?? 1;
            if (gestation != null && index == walking) value *= Plan.Pregnancy.Factor(gestation.Phase);
            return Plan.Aging == null ? value : value * AgeMultiplier(index);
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
    }

    [Serializable] public sealed class SavedBodyPart
    {
        public string slot;
        public double health;
        public bool missing;
    }
}
