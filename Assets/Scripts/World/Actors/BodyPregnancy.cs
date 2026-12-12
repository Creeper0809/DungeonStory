using System;
using DungeonStory.World.Simulation;

namespace DungeonStory.World.Residents
{
    public sealed class BodyPregnancyRule
    {
        internal readonly string Group;
        internal readonly CharacterSex CarryingSex;
        internal readonly double Adult, Limit, Seconds, Chance;
        private readonly double[] factors;
        internal double Factor(int phase) => factors[Math.Min(2, phase)];

        public BodyPregnancyRule(string group, double adult, double limit, double seconds, double chance,
            double early, double middle, double late, CharacterSex carryingSex = CharacterSex.Female)
        {
            if (string.IsNullOrWhiteSpace(group) || !(adult >= 0 && limit > adult && seconds > 0 && chance >= 0 && chance <= 1) ||
                !double.IsFinite(limit) || !double.IsFinite(seconds))
                throw new ArgumentException("Invalid reproductive profile.");
            if (carryingSex != CharacterSex.Female && carryingSex != CharacterSex.Male)
                throw new ArgumentException("Invalid carrying sex.", nameof(carryingSex));
            CarryingSex = carryingSex;
            Group = group; Adult = adult; Limit = limit; Seconds = seconds; Chance = chance;
            factors = new[] { early, middle, late };
            foreach (double factor in factors)
                if (!(factor > 0 && factor <= 1)) throw new ArgumentException("Invalid pregnancy walking factor.");
        }
    }

    public readonly struct PregnancySnapshot
    {
        public string Id { get; }
        public string Stage { get; }
        public double Progress { get; }
        public double FetalHealth { get; }
        public bool UrgentDelivery { get; }
        internal PregnancySnapshot(BodyGestation pregnancy)
        {
            Id = pregnancy.Id;
            Stage = pregnancy.Phase switch { 0 => "초기", 1 => "중기", 2 => "후기", _ => "만삭" };
            Progress = pregnancy.Progress; FetalHealth = pregnancy.FetalHealth;
            UrgentDelivery = pregnancy.NeedsDelivery && !pregnancy.AtTerm;
        }
    }

    internal sealed partial class ResidentBody
    {
        private BodyGestation gestation;
        internal bool PregnancyAdvancing => gestation != null && (!gestation.AtTerm || gestation.HasClinicalWork);
        internal PregnancySnapshot Pregnancy => gestation == null ? default : new(gestation);
        internal bool Pregnant => gestation != null;
        internal bool Contracepted { get; private set; }
        internal bool AtTerm => gestation?.AtTerm == true;
        internal bool ReadyForDelivery => gestation?.NeedsDelivery == true;
        internal string OtherParent => gestation?.Partner;
        internal bool CanContracept => !Contracepted && Plan.Pregnancy != null && CurrentYears >= Plan.Pregnancy.Adult;
        internal bool TryContracept()
        {
            if (!CanContracept) return false;
            Contracepted = true;
            return true;
        }

        internal void CompleteDelivery()
        {
            if (!ReadyForDelivery) throw new InvalidOperationException("Delivery requires a full-term or viable urgent pregnancy.");
            gestation = null;
            CapacityRevision++;
        }

        internal bool ReproductivelyEligible => !Contracepted && Plan.Pregnancy != null && !IsDowned && !Pregnant &&
            CurrentYears >= Plan.Pregnancy.Adult && CurrentYears < Plan.Pregnancy.Limit;

        internal void BeginPregnancy(string partner)
        {
            gestation = new BodyGestation(Plan, partner);
            CapacityRevision++;
        }

        internal void AdvancePregnancy(double seconds, Action<string, string> record)
        {
            bool phaseChanged = gestation.Advance(this, seconds, record);
            if (gestation.FetalHealth <= 0)
            {
                gestation = null; CapacityRevision++;
                record?.Invoke(Id, "임신 중단 · 유산"); return;
            }
            if (phaseChanged) { CapacityRevision++; record?.Invoke(Id, "임신 · " + Pregnancy.Stage); }
        }

        private void RestorePregnancy(SavedBody saved, CharacterSex sex)
        {
            if (saved.contracepted && (Plan.Pregnancy == null || !CharacterSexValues.CanReproduce(sex))) throw new ArgumentException("Incompatible saved contraception for " + Id);
            Contracepted = saved.contracepted;
            if (saved.hasPregnancy && saved.pregnancy == null) throw new ArgumentException("Missing pregnancy state for " + Id);
            if (!saved.hasPregnancy && HasPregnancyContent(saved.pregnancy)) throw new ArgumentException("Unexpected pregnancy state for " + Id);
            var source = saved.hasPregnancy ? saved.pregnancy : null;
            if (source == null && string.IsNullOrEmpty(saved.coParent) && saved.gestation == 0) return;
            if (source != null && (!string.IsNullOrEmpty(saved.coParent) || saved.gestation != 0)) throw new ArgumentException("Duplicate pregnancy authorities for " + Id);
            string partner = source?.partner ?? saved.coParent;
            if (Plan.Pregnancy == null || sex != Plan.Pregnancy.CarryingSex || string.IsNullOrWhiteSpace(partner) ||
                partner == Id || source == null && !(saved.gestation >= 0 && saved.gestation <= 1))
                throw new ArgumentException("Invalid saved pregnancy for " + Id);
            source ??= new SavedGestation { id = Guid.NewGuid().ToString("N"), partner = partner, progress = saved.gestation, fetalHealth = 1 };
            gestation = new BodyGestation(Plan, partner, source.id); gestation.Restore(source);
            CapacityRevision++;
        }

        // JsonUtility may instantiate an empty inline object in saves that predate this field.
        internal static bool HasPregnancyContent(SavedGestation saved) => saved != null &&
            (!string.IsNullOrEmpty(saved.id) || !string.IsNullOrEmpty(saved.partner) || saved.progress != 0 || saved.fetalHealth != 0 || saved.complications?.Length > 0);

        internal bool CanStabilizePregnancy => gestation?.CanStabilize == true;
        internal bool TryStabilizePregnancy(double relief, Action<string,string> record)
        {
            if (!double.IsFinite(relief) || relief <= 0 || relief > 1 || !CanStabilizePregnancy) return false;
            gestation.Stabilize(relief); record?.Invoke(Id, "임신 합병증 안정 처치"); return true;
        }
        internal void CollectPregnancyComplications(System.Collections.Generic.List<PregnancyComplicationSnapshot> destination) => gestation?.Collect(destination);
    }

    public sealed partial class ActorPopulation
    {
        public bool CanContracept(string id) => TryFind(id, out var patient) && CharacterSexValues.CanReproduce(patient.Sex) && patient.Body?.CanContracept == true;
        public bool TryContracept(string id) => TryFind(id, out var patient) && CharacterSexValues.CanReproduce(patient.Sex) && patient.Body?.TryContracept() == true;
        public bool CanDeliver(string id) => welcomeNewborn != null && TryFind(id, out var patient) &&
            patient.Body?.ReadyForDelivery == true && HasIdentity(patient.Body.OtherParent);
        public bool CanStabilizePregnancy(string id) => TryFindParticipant(id, out var patient) && patient.Body?.CanStabilizePregnancy == true;
        public bool TryStabilizePregnancy(string id, double relief)
        {
            if (!TryFindParticipant(id, out var patient) || patient.Body?.TryStabilizePregnancy(relief, Bodies.RecordHealthEvent) != true) return false;
            Bodies.TrackRecovery(patient.Body); return true;
        }

        public bool TryDeliver(string id)
        {
            if (!CanDeliver(id)) return false;
            var parent = actors[id];
            string child = "child:" + Guid.NewGuid().ToString("N");
            if (!Create(child, parent.Cell, parent.Body.Plan.Id, null, null, out var newborn, newborn: true, origin: parent.Appearance.Species == null ? null : new CharacterOriginProfile(generation.Next(), Array.Empty<InitialProficiency>(), species: parent.Appearance.Species))) return false;
            if (!welcomeNewborn(child, id, parent.Body.OtherParent))
            {
                Bodies.UntrackRecovery(newborn.Body);
                RemoveLocalActor(child);
                return false;
            }
            parent.Body.CompleteDelivery();
            return true;
        }
    }

    public sealed partial class ResidentBodySystem
    {
        private ResidentBody EligibleCarrier(string first, string second)
        {
            if (string.IsNullOrEmpty(first) || string.IsNullOrEmpty(second) || first == second) return null;
            if (!population.TryFind(first, out var a) || !population.TryFind(second, out var b) ||
                !CharacterSexValues.CanReproduce(a.Sex) || !CharacterSexValues.CanReproduce(b.Sex) ||
                a.Body?.ReproductivelyEligible != true || b.Body?.ReproductivelyEligible != true ||
                a.Body.Plan.Pregnancy.Group != b.Body.Plan.Pregnancy.Group) return null;
            bool firstCarries = a.Sex == a.Body.Plan.Pregnancy.CarryingSex;
            bool secondCarries = b.Sex == b.Body.Plan.Pregnancy.CarryingSex;
            return firstCarries == secondCarries ? null : firstCarries ? a.Body : b.Body;
        }

        public bool CanConceiveTogether(string first, string second) => EligibleCarrier(first, second) != null;

        internal bool TryBeginPregnancy(string first, string second, ref uint random)
        {
            var carrier = EligibleCarrier(first, second);
            if (carrier == null || SimulationRandom.NextUnit(ref random) >= carrier.Plan.Pregnancy.Chance) return false;
            carrier.BeginPregnancy(first == carrier.Id ? second : first);
            TrackRecovery(carrier);
            RecordHealthEvent?.Invoke(carrier.Id, "임신 · 초기");
            return true;
        }

        public bool IsContracepted(string id) => AttachmentBody(id)?.Contracepted == true;

        public bool TryReadPregnancy(string id, out PregnancySnapshot snapshot)
        {
            var body = AttachmentBody(id);
            snapshot = body?.Pregnancy ?? default;
            return body?.Pregnant == true;
        }
        public void CollectPregnancyComplications(string id, System.Collections.Generic.List<PregnancyComplicationSnapshot> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            AttachmentBody(id)?.CollectPregnancyComplications(destination);
        }
    }
}
