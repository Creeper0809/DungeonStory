using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    internal sealed partial class ResidentBody
    {
        private sealed class Graft
        {
            internal readonly string Tissue, Donor, Biology;
            internal readonly double PermanentLoss;
            internal double Rejection;
            internal Graft(TissueMaterial material)
            { Tissue = material.Identity; Donor = material.Donor; Biology = material.Biology; PermanentLoss = material.PermanentLoss; }
        }
        private Graft[] grafts;
        private double TissueMaximum(int slot) => Plan.Maximum(slot) * (1 - (grafts?[slot]?.PermanentLoss ?? 0));
        private bool MechanicalReplacement(int slot) => implants?[slot]?.Replacement == true && implants[slot].Graft == null;
        internal bool HasGraftWork
        {
            get
            {
                if (grafts != null)
                    for (int i = 0; i < grafts.Length; i++)
                        if (grafts[i] != null && (grafts[i].Rejection > 0 || grafts[i].Donor != Id && implants[i].Graft.Accumulation > 0)) return true;
                return false;
            }
        }
        internal bool CanExtractTissue(int slot)
        {
            if (slot < 0 || Health(slot) < 0) return false;
            var definition = implants?[slot] ?? Plan.NativeTissue(slot);
            if (definition?.Graft == null) return false;
            for (int child = 0; child < Plan.PartCount; child++)
                if (Plan.Parent(child) == slot) return false;
            return grafts?[slot] != null || implants?[slot] == null && Plan.NativeTissue(slot) != null;
        }
        internal TissueMaterial ReadExtractedTissue(int slot)
        {
            if (!CanExtractTissue(slot)) throw new InvalidOperationException("This attachment is not an extractable organ.");
            var graft = grafts?[slot];
            var definition = implants?[slot] ?? Plan.NativeTissue(slot);
            ReadLoss(slot, out _, out _, out double permanent);
            string slotId = Plan.SlotId(slot);
            return new TissueMaterial(graft?.Tissue ?? "native:" + Id.Length + ":" + Id + ":" + slotId, definition.Id,
                graft?.Donor ?? Id, graft?.Biology ?? Plan.Biology, Read(slot).Health / Plan.Maximum(slot),
                Math.Min(1, (graft?.PermanentLoss ?? 0) + permanent / Plan.Maximum(slot)));
        }
        internal bool CanImplantTissue(int slot, TissueMaterial material)
        {
            if (string.IsNullOrWhiteSpace(material.Identity) || material.Health <= 0 ||
                !CanInstall(slot, material.Implant, out var rule, biological: true) ||
                rule.Graft?.Fits(Plan.Biology) != true || !rule.Graft.Fits(material.Biology)) return false;
            if (grafts != null)
                foreach (var graft in grafts) if (graft?.Tissue == material.Identity) return false;
            return true;
        }

        internal bool ImplantTissue(int slot, TissueMaterial material)
        {
            if (!CanImplantTissue(slot, material)) return false;
            CanInstall(slot, material.Implant, out var rule, biological: true);
            BeginChange();
            health[slot] = Plan.Maximum(slot) * material.Health;
            ClearDressing(slot);
            ClearSplint(slot);
            (implants ??= new BodyImplantRule[Plan.PartCount])[slot] = rule;
            (grafts ??= new Graft[Plan.PartCount])[slot] = new Graft(material);
            InjuryRevision++;
            RefreshSlot(slot); return true;
        }
        private void RemoveSeveredGrafts()
        {
            if (grafts == null) return;
            bool any = false;
            for (int slot = 0; slot < grafts.Length; slot++)
            { if (Health(slot) < 0) grafts[slot] = null; any |= grafts[slot] != null; }
            if (!any) grafts = null;
        }
        internal void AdvanceGrafts(double seconds, Action<string, string> record)
        {
            for (int slot = 0; slot < grafts.Length; slot++)
            {
                var graft = grafts[slot]; if (graft == null) continue;
                var rule = implants[slot].Graft;
                double immune = graft.Donor == Id ? 0 : ImmuneResponse;
                double rate = rule.Accumulation * immune - rule.Recovery * Math.Max(0, 1 - immune);
                double before = graft.Rejection;
                graft.Rejection = Math.Clamp(before + rate * seconds, 0, 1);
                double harm = AccumulatingBurden.Integrate(before, rate, seconds, rule.Onset) * rule.Damage;
                if (harm > 0 && Health(slot) > 0)
                {
                    // Clinical deterioration is not a new impact that interrupts every surgical work step.
                    health[slot] = Math.Max(0, Health(slot) - harm * Plan.Maximum(slot));
                    RefreshSlot(slot);
                }
                if (before < rule.Onset && graft.Rejection >= rule.Onset) record?.Invoke(Id, Plan.Label(slot) + " 이식 거부반응");
                else if (before >= rule.Onset && graft.Rejection < rule.Onset) record?.Invoke(Id, Plan.Label(slot) + " 거부반응 완화");
            }
        }
        internal void CollectGrafts(List<BodyGraftSnapshot> destination)
        {
            if (grafts == null) return;
            for (int slot = 0; slot < grafts.Length; slot++)
                if (grafts[slot] != null) destination.Add(new BodyGraftSnapshot(Plan.SlotId(slot), ReadExtractedTissue(slot), grafts[slot].Rejection, implants[slot].Graft.Onset));
        }
        private SavedBodyGraft[] CaptureGrafts()
        {
            if (grafts == null) return null;
            var rows = new List<SavedBodyGraft>();
            for (int slot = 0; slot < grafts.Length; slot++)
                if (grafts[slot] != null)
                {
                    var graft = grafts[slot]; rows.Add(new SavedBodyGraft { slot = Plan.SlotId(slot), tissue = graft.Tissue,
                        donor = graft.Donor, biology = graft.Biology, permanentLoss = graft.PermanentLoss, rejection = graft.Rejection });
                }
            return rows.ToArray();
        }
        private void RestoreGrafts(SavedBodyGraft[] rows)
        {
            var identities = new HashSet<string>(StringComparer.Ordinal);
            if (rows != null)
                foreach (var row in rows)
                {
                    int slot = Plan.FindSlot(row?.slot);
                    var definition = slot < 0 ? null : implants?[slot];
                    if (definition?.Graft == null || Health(slot) < 0 || grafts?[slot] != null || !identities.Add(row.tissue) ||
                        !(row.rejection >= 0 && row.rejection <= 1) || !definition.Graft.Fits(row.biology) || !definition.Graft.Fits(Plan.Biology))
                        throw new ArgumentException("Invalid implanted tissue: " + row?.slot);
                    var material = new TissueMaterial(row.tissue, definition.Id, row.donor, row.biology, Health(slot) / Plan.Maximum(slot), row.permanentLoss);
                    (grafts ??= new Graft[Plan.PartCount])[slot] = new Graft(material) { Rejection = row.rejection };
                }
            if (implants != null)
                for (int slot = 0; slot < implants.Length; slot++)
                    if (implants[slot]?.Graft != null && grafts?[slot] == null) throw new ArgumentException("Missing biological tissue identity: " + Plan.SlotId(slot));
        }

        internal ResidentBody PrepareAnatomyCopy(CharacterSex sex)
        {
            var copy = new ResidentBody(Plan, walking < 0 ? null : Plan.CapacityId(walking), Id);
            copy.InitializeAge(ageClock); copy.Restore(Capture(), sex); return copy;
        }
        internal readonly struct AnatomyState
        {
            private readonly double[] health, capacities, effectiveHealth;
            private readonly TissueExposure[] exposures;
            private readonly BodyImplantRule[] implants;
            private readonly Graft[] grafts;
            private readonly List<ClosedWound> wounds;
            private readonly HashSet<int> dressings;
            private readonly HashSet<int> splints;
            private readonly List<Illness> illnesses;
            private readonly double blood, consciousness;
            private readonly bool down, unconscious;
            private readonly long injury, capacity, attachment;
            internal AnatomyState(ResidentBody body)
            {
                health = body.health; capacities = body.capacities; effectiveHealth = body.effectiveHealth; exposures = body.exposures;
                implants = body.implants; grafts = body.grafts; wounds = body.closedWounds; illnesses = body.illnesses;
                dressings = body.dressedWounds;
                splints = body.splintedParts;
                blood = body.bloodLoss; consciousness = body.consciousness; down = body.downed; unconscious = body.unconscious;
                injury = body.InjuryRevision; capacity = body.CapacityRevision; attachment = body.AttachmentRevision;
            }
            internal void Apply(ResidentBody body)
            {
                body.health = health; body.capacities = capacities; body.effectiveHealth = effectiveHealth; body.exposures = exposures;
                body.implants = implants; body.grafts = grafts; body.closedWounds = wounds; body.illnesses = illnesses;
                body.dressedWounds = dressings;
                body.splintedParts = splints;
                body.bloodLoss = blood; body.consciousness = consciousness; body.downed = down; body.unconscious = unconscious;
                body.InjuryRevision = injury; body.CapacityRevision = capacity; body.AttachmentRevision = attachment;
            }
        }
        internal void AdoptAnatomy(AnatomyState state)
        {
            long revision = CapacityRevision, attachment = AttachmentRevision;
            state.Apply(this);
            CapacityRevision = revision + 1; AttachmentRevision = attachment + 1;
        }
    }

    // A one-shot capability prepared at the stage boundary. Inventory invokes the body commit only after
    // validating its own held materials and output space, then publishes its notifications after settlement.
    public sealed class BodyTissueChange
    {
        private readonly ActorPopulation actors;
        private readonly WorldActor actor;
        private readonly string slot;
        private readonly bool implant;
        private readonly long capacityRevision, injuryRevision;
        private readonly double physiologySeconds;
        private bool attempted;
        public TissueMaterial Material { get; }
        private BodyTissueChange(ActorPopulation actors, WorldActor actor, string slot, bool implant, TissueMaterial material)
        {
            this.actors = actors; this.actor = actor; this.slot = slot; this.implant = implant; Material = material;
            capacityRevision = actor.Body.CapacityRevision; injuryRevision = actor.Body.InjuryRevision;
            physiologySeconds = actors.Bodies.PhysiologySeconds;
        }
        internal static bool TryPrepare(ActorPopulation actors, WorldActor actor, string slotId, TissueMaterial? input, out BodyTissueChange change)
        {
            change = null; var body = actor.Body; int slot = body.Plan.FindSlot(slotId);
            if (input.HasValue ? !body.CanImplantTissue(slot, input.Value) : !body.CanExtractTissue(slot)) return false;
            var material = input ?? body.ReadExtractedTissue(slot);
            change = new BodyTissueChange(actors, actor, slotId, input.HasValue, material); return true;
        }
        public bool TryCommit(Func<Func<bool>, bool> exchange)
        {
            if (exchange == null) throw new ArgumentNullException(nameof(exchange));
            if (attempted) return false;
            attempted = true;
            var body = actor.Body;
            if (!actors.TryFindParticipant(actor.Id, out var current) || current != actor ||
                body.CapacityRevision != capacityRevision || body.InjuryRevision != injuryRevision ||
                actors.Bodies.PhysiologySeconds != physiologySeconds) return false;
            ResidentBody.AnatomyState original = default;
            var records = new List<string>();
            bool wasDown = body.IsDowned, applied = false, exchanging = true;
            bool Apply()
            {
                if (!exchanging) return false;
                if (applied) throw new InvalidOperationException("A tissue stage cannot commit twice.");
                if (!actors.TryFindParticipant(actor.Id, out var participant) || participant != actor ||
                    body.CapacityRevision != capacityRevision || body.InjuryRevision != injuryRevision ||
                    actors.Bodies.PhysiologySeconds != physiologySeconds) return false;
                // Preserve same-instant clinical changes that do not alter capacity, such as incubation or wound dressing.
                var candidate = body.PrepareAnatomyCopy(actor.Sex);
                int index = body.Plan.FindSlot(slot);
                if (implant ? !candidate.ImplantTissue(index, Material) : !candidate.TrySever(index, (_, text) => records.Add(text))) return false;
                records.Add(body.Plan.Label(index) + (implant ? " 장기 이식" : " 장기 적출"));
                original = new ResidentBody.AnatomyState(body);
                body.AdoptAnatomy(new ResidentBody.AnatomyState(candidate)); applied = true; return true;
            }
            try
            {
                bool committed = exchange(Apply);
                if (committed != applied) throw new InvalidOperationException("Tissue exchange violated its commit contract.");
                if (!committed) return false;
            }
            catch { if (applied) original.Apply(body); throw; }
            finally { exchanging = false; }
            body.CheckGestationSupport();
            actors.Bodies.TrackRecovery(body);
            if (!wasDown && body.IsDowned)
                try { body.OnCollapse?.Invoke(actor.Id); }
                catch (Exception error) { actors.ReportObserverError(error); }
            var recorder = actors.Bodies.RecordHealthEvent;
            if (recorder != null)
                foreach (string text in records)
                    foreach (Action<string, string> handler in recorder.GetInvocationList())
                        try { handler(actor.Id, text); }
                        catch (Exception error) { actors.ReportObserverError(error); }
            return true;
        }
    }
}
