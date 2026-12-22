using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public readonly struct BodyAttachmentBinding
    {
        public string Slot { get; }
        public string Kind { get; }
        public double MinimumAge { get; }
        public BodyAttachmentBinding(string slot, string kind, double minimumAge = 0)
        {
            if (string.IsNullOrWhiteSpace(slot) || string.IsNullOrWhiteSpace(kind) || !double.IsFinite(minimumAge) || minimumAge < 0) throw new ArgumentException("Invalid body attachment binding.");
            Slot = slot; Kind = kind; MinimumAge = minimumAge;
        }
    }
    public readonly struct BodyAttachmentPoint
    {
        public string Slot { get; }
        public double Function { get; }
        public BodyAttachmentPoint(string slot, double function)
        {
            if (string.IsNullOrWhiteSpace(slot) || !double.IsFinite(function) || function < 0) throw new ArgumentException("Invalid body attachment point.");
            Slot = slot; Function = function;
        }
    }
    public interface IBodyAttachments
    {
        long AttachmentRevision(string actor);
        void CollectCompatibleAttachments(string actor, string kind, double minimumFunction, List<BodyAttachmentPoint> points);
        bool CanUseAttachment(string actor, string slot, double minimumFunction);
        bool HasAttachment(string actor, string slot, string kind);
        string ReadBodyPlan(string actor);
    }
    public interface IBodyProtection
    {
        // Called only for the selected, valid body part by the common hit command.
        double ResolveInjury(string actor, string slot, double incomingFraction);
    }
    public enum BodyDamageKind { Slash, Pierce, Blunt }
    public interface IBodyHeatProtection : IBodyProtection
    {
        double ResolveBurn(string actor, string slot, double incomingDamage);
    }
    public readonly struct BodyDamage
    {
        public double ProtectionScale { get; }
        public double ArmorWear { get; }
        public double Amount { get; }
        public double Penetration { get; }
        public BodyDamageKind Kind { get; }
        public bool Nonlethal { get; }
        public BodyDamage(double amount, double penetration, BodyDamageKind kind, bool nonlethal = false, double armorWear = 1, double protectionScale = 1)
        {
            if (!double.IsFinite(amount) || amount < 0 || !double.IsFinite(penetration) || penetration < 0 || !double.IsFinite(armorWear) || armorWear < 0 || !Enum.IsDefined(typeof(BodyDamageKind), kind)) throw new ArgumentException("Invalid body damage.");
            Amount = amount; Penetration = penetration; Kind = kind; Nonlethal = nonlethal; ArmorWear = armorWear;
            if (!double.IsFinite(protectionScale) || protectionScale < 0) throw new ArgumentException("Invalid protection scale.");
            ProtectionScale = protectionScale;
        }
    }
    public interface IBodyDamageProtection : IBodyProtection
    {
        double ResolveDamage(string actor, string slot, BodyDamage damage, double tissueMaximum);
    }
    public sealed partial class ResidentBodySystem : IBodyAttachments
    {
        private ResidentBody AttachmentBody(string actor) => population.TryFindIdentity(actor, out var identity) ? identity.Body : null;
        public long AttachmentRevision(string actor) => AttachmentBody(actor)?.AttachmentRevision ?? -1;
        public long InjuryRevision(string actor) => AttachmentBody(actor)?.InjuryRevision ?? -1;
        // A reroll keeps the slot's species and uses the first sample of its new origin seed.
        public CharacterSex PreviewStartingSex(string actor, int seed) =>
            (AttachmentBody(actor)?.Plan ?? throw new ArgumentException("Missing body for " + actor))
                .GenerateSex(new Random(seed).NextDouble());

        public string ReadBodyPlan(string actor) => AttachmentBody(actor)?.Plan.Id;
        public void CollectCompatibleAttachments(string actor, string kind, double minimumFunction, List<BodyAttachmentPoint> points)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            points.Clear(); var body = AttachmentBody(actor);
            if (body == null || kind == null || !double.IsFinite(minimumFunction) || minimumFunction < 0) return;
            foreach (var binding in body.Plan.Attachments)
                if (binding.Kind == kind && body.CurrentYears >= binding.MinimumAge && body.AttachmentFunction(binding.Slot, out double value) && value >= minimumFunction)
                    points.Add(new BodyAttachmentPoint(binding.Slot, value));
        }
        public bool CanUseAttachment(string actor, string slot, double minimumFunction) =>
            double.IsFinite(minimumFunction) && minimumFunction >= 0 && AttachmentBody(actor) is { } body &&
            body.AttachmentFunction(slot, out double value) && value >= minimumFunction;
        public bool HasAttachment(string actor, string slot, string kind)
        {
            var body = AttachmentBody(actor); if (body == null) return false;
            foreach (var binding in body.Plan.Attachments) if (binding.Slot == slot && binding.Kind == kind && body.CurrentYears >= binding.MinimumAge) return true;
            return false;
        }
    }
    internal sealed partial class ResidentBody
    {
        internal bool AttachmentFunction(string slot, out double value)
        {
            value = 1; int current = Plan.FindSlot(slot);
            if (current < 0) return false;
            while (current >= 0)
            {
                double remaining = effectiveHealth == null ? Health(current) : effectiveHealth[current];
                if (remaining < 0) return false;
                value = Math.Min(value, remaining / Plan.Maximum(current));
                current = Plan.Parent(current);
            }
            return true;
        }
    }
}
