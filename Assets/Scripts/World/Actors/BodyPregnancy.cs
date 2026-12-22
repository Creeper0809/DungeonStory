using System;
using DungeonStory.World.Simulation;

namespace DungeonStory.World.Residents
{
    public sealed class BodyPregnancyRule
    {
        internal readonly string Group;
        internal readonly CharacterSex CarryingSex;
        internal readonly double Adult, Limit, Seconds, Chance, FetalLossPerTerm;
        private readonly double[] factors;
        internal double Factor(int phase) => factors[Math.Min(2, phase)];

        public BodyPregnancyRule(string group, double adult, double limit, double seconds, double chance,
            double early, double middle, double late, CharacterSex carryingSex = CharacterSex.Female, double fetalLossPerTerm = 1.5)
        {
            if (string.IsNullOrWhiteSpace(group) || !(adult >= 0 && limit > adult && seconds > 0 && chance >= 0 && chance <= 1) ||
                !double.IsFinite(limit) || !double.IsFinite(seconds))
                throw new ArgumentException("Invalid reproductive profile.");
            if (carryingSex != CharacterSex.Female && carryingSex != CharacterSex.Male)
                throw new ArgumentException("Invalid carrying sex.", nameof(carryingSex));
            if (!double.IsFinite(fetalLossPerTerm) || fetalLossPerTerm < 0)
                throw new ArgumentOutOfRangeException(nameof(fetalLossPerTerm));
            FetalLossPerTerm = fetalLossPerTerm;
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
        public string OtherParent { get; }
        public int Phase { get; }
        public double DurationSeconds { get; }
        public double Progress { get; }
        public double FetalHealth { get; }
        public bool UrgentDelivery { get; }
        internal PregnancySnapshot(BodyGestation pregnancy)
        {
            Id = pregnancy.Id;
            OtherParent = pregnancy.Partner;
            Phase = pregnancy.Phase;
            DurationSeconds = pregnancy.DurationSeconds;
            Stage = pregnancy.Phase switch { 0 => "초기", 1 => "중기", 2 => "후기", _ => "만삭" };
            Progress = pregnancy.Progress; FetalHealth = pregnancy.FetalHealth;
            UrgentDelivery = pregnancy.NeedsDelivery && !pregnancy.AtTerm;
        }
    }

    internal sealed partial class ResidentBody
    {
        private BodyGestation gestation;
        internal Action<string, string, string> OnPregnancyLost;
        internal bool PregnancyAdvancing => gestation != null && (!gestation.AtTerm || gestation.HasClinicalWork || GestationHealth < 1);
        internal double GestationHealth => Plan.GestationSlot < 0 ? 1 :
            Math.Max(0, Health(Plan.GestationSlot)) / Plan.Maximum(Plan.GestationSlot);
        internal PregnancySnapshot Pregnancy => gestation == null ? default : new(gestation);
        internal bool Pregnant => gestation != null;
        internal bool Contracepted { get; private set; }
        internal bool AtTerm => gestation?.AtTerm == true;
        internal bool ReadyForDelivery => gestation?.NeedsDelivery == true && GestationHealth > 0;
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

        internal double Fertility
        {
            get
            {
                if (Contracepted || Plan.Pregnancy == null || IsDowned || Pregnant ||
                    CurrentYears < Plan.Pregnancy.Adult || CurrentYears >= Plan.Pregnancy.Limit) return 0;
                double factor = 1;
                for (int i = 0; i < Plan.ConceptionGroupCount; i++)
                {
                    double best = 0;
                    foreach (int slot in Plan.ConceptionGroup(i))
                        if (AttachmentFunction(Plan.SlotId(slot), out double value)) best = Math.Max(best, value);
                    factor *= best;
                }
                return factor;
            }
        }

        // A torn or missing organ ends the pregnancy at the health commit, even at term.
        internal void CheckGestationSupport()
        {
            if (gestation != null && GestationHealth <= 0) LosePregnancy();
        }

        private void LosePregnancy()
        {
            string pregnancyId = gestation.Id, other = gestation.Partner;
            gestation = null;
            CapacityRevision++;
            OnPregnancyLost?.Invoke(Id, pregnancyId, other);
        }

        internal void BeginPregnancy(string partner)
        {
            gestation = new BodyGestation(Plan, partner);
            CapacityRevision++;
        }

        internal void AdvancePregnancy(double seconds, Action<string, string> record)
        {
            // An older save may still carry a pregnancy after the organ was lost.
            CheckGestationSupport();
            if (gestation == null) return;
            bool phaseChanged = gestation.Advance(this, seconds, record);
            if (gestation.FetalHealth <= 0) { LosePregnancy(); return; }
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
        public event Action<string, string, string> PregnancyLost;

        private void RecordPregnancyLoss(string id, string pregnancyId, string other)
        {
            RecordHealthEvent?.Invoke(id, "임신 중단 · 유산");
            PregnancyLost?.Invoke(id, pregnancyId, other);
        }

        // Species and reproductive roles are public. Fertility, contraception and health are private.
        private ResidentBody CompatibleCarrier(string first, string second, out ResidentBody other)
        {
            other = null;
            if (string.IsNullOrEmpty(first) || string.IsNullOrEmpty(second) || first == second) return null;
            if (!population.TryFind(first, out var a) || !population.TryFind(second, out var b) ||
                !CharacterSexValues.CanReproduce(a.Sex) || !CharacterSexValues.CanReproduce(b.Sex) ||
                a.Body?.Plan.Pregnancy == null || b.Body?.Plan.Pregnancy == null ||
                a.Body.Plan.Pregnancy.Group != b.Body.Plan.Pregnancy.Group) return null;
            bool firstCarries = a.Sex == a.Body.Plan.Pregnancy.CarryingSex;
            bool secondCarries = b.Sex == b.Body.Plan.Pregnancy.CarryingSex;
            if (firstCarries == secondCarries) return null;
            other = firstCarries ? b.Body : a.Body;
            return firstCarries ? a.Body : b.Body;
        }

        public bool IsCompatibleOtherParent(string carrier, string candidate) =>
            !string.IsNullOrEmpty(carrier) && CompatibleCarrier(carrier, candidate, out _)?.Id == carrier;

        private ResidentBody EligibleCarrier(string first, string second, out double chance)
        {
            chance = 0;
            var carrier = CompatibleCarrier(first, second, out var other);
            if (carrier == null) return null;
            double fertility = carrier.Fertility * other.Fertility;
            if (fertility <= 0) return null;
            chance = carrier.Plan.Pregnancy.Chance * fertility;
            return carrier;
        }

        public bool CanConceiveTogether(string first, string second) => EligibleCarrier(first, second, out _) != null;

        internal bool TryBeginPregnancy(string first, string second, ref uint random)
        {
            var carrier = EligibleCarrier(first, second, out double chance);
            if (carrier == null || SimulationRandom.NextUnit(ref random) >= chance) return false;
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
