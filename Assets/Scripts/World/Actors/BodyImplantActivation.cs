using System;

namespace DungeonStory.World.Residents
{
    internal sealed partial class ResidentBody
    {
        private BodyAugmentations augmentations;
        internal bool HasAugmentationWork => augmentations?.HasWork == true;
        private bool HostAllowsActivation(int slot, BodyImplantRule rule) =>
            rule?.Activation != null && !unconscious &&
            (effectiveHealth == null ? Health(slot) : effectiveHealth[slot]) / Plan.Maximum(slot) >= rule.Activation.MinimumFunction;

        internal bool TryReadImplantActivation(int slot, out ImplantActivationSnapshot snapshot)
        {
            snapshot = default;
            var rule = slot < 0 ? null : implants?[slot];
            if (rule?.Activation == null || augmentations == null) return false;
            bool active = augmentations.Active(slot);
            bool hostReady = HostAllowsActivation(slot, rule), locked = augmentations.Locked(rule);
            var reason = !active && locked ? ImplantSuppressionReason.BurdenLimit :
                !active && !hostReady ? ImplantSuppressionReason.HostCondition : augmentations.Reason(slot);
            snapshot = new ImplantActivationSnapshot(rule, active, !active && hostReady && !locked, reason, augmentations.ExposureFor(rule));
            return true;
        }
        internal int ImplantExposureCount => augmentations?.ExposureCount ?? 0;
        internal bool TryReadImplantExposure(int index, out BodyExposureSnapshot snapshot)
        { snapshot = default; return augmentations != null && augmentations.TryReadExposure(index, out snapshot); }

        internal bool TryChangeImplantActivation(int slot, bool active, Action<string, string> record)
        {
            if (!TryReadImplantActivation(slot, out var current) || current.Active == active || active && !current.CanOpen) return false;
            augmentations.Change(slot, active); CapacityRevision++; UpdateVitals();
            record?.Invoke(Id, current.ImplantLabel + (active ? " · 개방" : " · 억제"));
            return true;
        }
        internal bool CanRelieveImplantExposure(string profile, double minimum, double amount) => augmentations?.CanRelieve(profile, minimum, amount) == true;
        internal bool TryRelieveImplantExposure(string profile, double minimum, double amount, Action<string, string> record)
        {
            if (!CanRelieveImplantExposure(profile, minimum, amount)) return false;
            string label = augmentations.Relieve(profile, amount);
            CapacityRevision++; UpdateVitals(); record?.Invoke(Id, label + " · 안정 처치"); return true;
        }
        internal bool CanRemoveImplant(int slot, string implant) => slot >= 0 && implants?[slot] is BodyImplantRule rule &&
            rule.Id == implant && !rule.Replacement && rule.Graft == null && augmentations?.Active(slot) != true;
        internal bool TryRemoveImplant(int slot, string implant, Action<string, string> record)
        {
            if (!CanRemoveImplant(slot, implant)) return false;
            string label = implants[slot].Label;
            implants[slot] = null;
            bool any = false; foreach (var item in implants) any |= item != null;
            if (!any) implants = null;
            // Does not recreate tissue or return an item. Exposure and all existing wounds remain.
            ReconcileAugmentations(); RefreshSlot(slot); record?.Invoke(Id, label + " · 제거"); return true;
        }
        private bool ReconcileAugmentations()
        {
            if (augmentations?.Reconcile(implants, effectiveHealth ?? health, !unconscious) != true) return false;
            CapacityRevision++; return true;
        }
        internal void AdvanceAugmentations(double seconds, Action<string, string> record)
        {
            ReconcileAugmentations();
            if (augmentations?.Advance(seconds, Id, record) == true) { CapacityRevision++; UpdateVitals(); }
        }
        private void RestoreAugmentations(SavedBody saved)
        {
            bool needed = saved.implantExposures?.Length > 0;
            if (implants != null) foreach (var implant in implants) needed |= implant?.Activation != null;
            if (!needed)
            {
                if (saved.implants != null) foreach (var row in saved.implants)
                    if (row.active || row.suppressionReason != 0) throw new ArgumentException("Activation state has no activated implant.");
                UpdateVitals();
                return;
            }
            augmentations = new BodyAugmentations(Plan);
            if (implants != null)
                for (int slot = 0; slot < implants.Length; slot++)
                    if (implants[slot]?.Activation != null) augmentations.Installed(slot, implants[slot]);
            augmentations.Restore(saved.implantExposures, saved.implants);
            for (int slot = 0; slot < Plan.PartCount; slot++)
                if (augmentations.Active(slot) && !HostAllowsActivation(slot, implants[slot]))
                    throw new ArgumentException("Saved implant is active on an ineligible host: " + Plan.SlotId(slot));
            CapacityRevision++; UpdateVitals();
            if (saved.implants != null) foreach (var row in saved.implants)
                if (row.active && !augmentations.Active(Plan.FindSlot(row.slot)))
                    throw new ArgumentException("Saved activation conflicts with restored physiology: " + row.slot);
        }
    }

    public sealed partial class ResidentBodySystem
    {
        public bool TryReadImplantActivation(string actor, string slot, out ImplantActivationSnapshot snapshot)
        {
            snapshot = default; var body = Observe(actor);
            return body != null && body.TryReadImplantActivation(body.Plan.FindSlot(slot), out snapshot);
        }
        public int ImplantExposureCount(string actor) => Observe(actor)?.ImplantExposureCount ?? 0;
        public bool TryReadImplantExposure(string actor, int index, out BodyExposureSnapshot snapshot)
        { snapshot = default; var body = Observe(actor); return body != null && body.TryReadImplantExposure(index, out snapshot); }
        public bool TryChangeImplantActivation(string actor, string slot, bool active)
        {
            var body = Observe(actor);
            if (body == null || !body.TryChangeImplantActivation(body.Plan.FindSlot(slot), active, RecordHealthEvent)) return false;
            TrackRecovery(body); return true;
        }
    }
    public sealed partial class ActorPopulation
    {
        public bool CanRelieveImplantExposure(string actor, string profile, double minimum, double amount) =>
            TryFindParticipant(actor, out var target) && target.Body?.CanRelieveImplantExposure(profile, minimum, amount) == true;
        public bool TryRelieveImplantExposure(string actor, string profile, double minimum, double amount)
        {
            if (!TryFindParticipant(actor, out var target) || target.Body?.TryRelieveImplantExposure(profile, minimum, amount, Bodies.RecordHealthEvent) != true) return false;
            Bodies.TrackRecovery(target.Body); return true;
        }
        public bool CanRemoveImplant(string actor, string slot, string implant) =>
            TryFindParticipant(actor, out var target) && target.Body?.CanRemoveImplant(target.Body.Plan.FindSlot(slot), implant) == true;
        public bool TryRemoveImplant(string actor, string slot, string implant)
        {
            if (!TryFindParticipant(actor, out var target) || target.Body?.TryRemoveImplant(target.Body.Plan.FindSlot(slot), implant, Bodies.RecordHealthEvent) != true) return false;
            Bodies.TrackRecovery(target.Body); return true;
        }
    }
}
