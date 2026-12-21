using System;
using System.Collections.Generic;
using DungeonStory.World.Combat;

namespace DungeonStory.World.Industry
{
    public enum TrapPayloadDisposition { Consume, Recover, Reusable }

    public sealed class TrapPayloadDefinition
    {
        public string Id { get; }
        public string ItemId { get; }
        public bool IsFluid { get; }
        public int UnitMassGrams { get; }
        public bool RequiresIdentity { get; }
        public IReadOnlyList<string> Features { get; }
        public TrapPayloadDisposition Disposition { get; }
        public IReadOnlyList<TrapEffectDefinition> Effects { get; }
        public WeaponMaterialSpec Material { get; }
        public TrapPayloadDefinition(string id, string itemId, bool isFluid, int unitMassGrams, string[] features,
            TrapPayloadDisposition disposition, TrapEffectDefinition[] effects, WeaponMaterialSpec material = null, bool requiresIdentity = false)
        {
            TrapDefinitionRules.RequireId(id); TrapDefinitionRules.RequireId(itemId);
            if (unitMassGrams <= 0 || !Enum.IsDefined(typeof(TrapPayloadDisposition), disposition) ||
                isFluid && disposition != TrapPayloadDisposition.Consume || effects == null || effects.Length == 0)
                throw new ArgumentException("Invalid trap payload: " + id);
            foreach (var effect in effects) if (effect == null) throw new ArgumentException("Missing payload effect: " + id);
            Id = id; ItemId = itemId; IsFluid = isFluid; UnitMassGrams = unitMassGrams;
            Features = TrapDefinitionRules.Keys(features); Disposition = disposition;
            Effects = Array.AsReadOnly((TrapEffectDefinition[])effects.Clone()); Material = material; RequiresIdentity = requiresIdentity;
        }
    }

    public sealed class TrapSlotDefinition
    {
        public string Id { get; }
        public IReadOnlyList<string> CompatibleFeatures { get; }
        public int MaximumUnits { get; }
        public bool Required { get; }
        public TrapSlotDefinition(string id, string[] compatibleFeatures, int maximumUnits, bool required)
        {
            TrapDefinitionRules.RequireId(id); if (maximumUnits <= 0) throw new ArgumentOutOfRangeException(nameof(maximumUnits));
            Id = id; CompatibleFeatures = TrapDefinitionRules.Keys(compatibleFeatures); MaximumUnits = maximumUnits; Required = required;
        }
        internal bool Allows(TrapPayloadDefinition payload)
        { foreach (var feature in CompatibleFeatures) foreach (var candidate in payload.Features) if (feature == candidate) return true; return false; }
    }

    public readonly struct TrapLoadoutSelection
    {
        public string SlotId { get; }
        public TrapPayloadDefinition Payload { get; }
        public int Units { get; }
        public TrapLoadoutSelection(string slotId, TrapPayloadDefinition payload, int units)
        { TrapDefinitionRules.RequireId(slotId); if (payload == null || units <= 0) throw new ArgumentException("Invalid trap selection."); SlotId = slotId; Payload = payload; Units = units; }
    }

    public sealed class TrapLoadoutDefinition
    {
        public IReadOnlyList<TrapLoadoutSelection> Selections { get; }
        public DefenseArea Area { get; }
        public DefenseTrigger Trigger { get; }
        public DefenseTarget Target { get; }
        public DefenseEligibility Eligibility { get; }
        public TrapLoadoutDefinition(TrapLoadoutSelection[] selections, DefenseArea area, DefenseTrigger trigger, DefenseTarget target, DefenseEligibility eligibility)
        {
            if (selections == null || area == null || trigger == null || target == null || eligibility == null) throw new ArgumentException("Missing trap loadout policy.");
            Selections = Array.AsReadOnly((TrapLoadoutSelection[])selections.Clone()); Area = area; Trigger = trigger; Target = target; Eligibility = eligibility;
        }
    }

    public sealed class TrapTuningPreview
    {
        public bool Valid => Reason == null;
        public string Reason { get; }
        public long MassGrams { get; }
        public double Output { get; }
        public IReadOnlyList<TrapEffectPreview> Effects { get; }
        internal TrapTuningPreview(string reason, long mass = 0, double output = 0, TrapEffectPreview[] effects = null)
        { Reason = reason; MassGrams = mass; Output = output; Effects = Array.AsReadOnly(effects ?? Array.Empty<TrapEffectPreview>()); }
    }

    public sealed class TrapFrameDefinition
    {
        public IReadOnlyList<TrapEffectDefinition> FixedEffects { get; }
        public string Id { get; }
        public IReadOnlyList<TrapSlotDefinition> Slots { get; }
        public long MaximumMassGrams { get; }
        public double MaximumOutput { get; }
        public double RearmSeconds { get; }
        public bool RequiresPower { get; }
        public int MagazineShots { get; }
        public TrapLoadoutDefinition DefaultLoadout { get; }
        public IReadOnlyList<TrapPayloadDefinition> AllowedPayloads { get; }
        public IReadOnlyList<DefenseArea> AllowedAreas { get; }
        public IReadOnlyList<DefenseTrigger> AllowedTriggers { get; }
        public IReadOnlyList<DefenseTarget> AllowedTargets { get; }
        public IReadOnlyList<DefenseEligibility> AllowedEligibility { get; }
        public TrapFrameDefinition(string id, TrapSlotDefinition[] slots, long maximumMassGrams, double maximumOutput,
            double rearmSeconds, bool requiresPower, TrapLoadoutDefinition defaultLoadout,
            DefenseArea[] allowedAreas = null, DefenseTrigger[] allowedTriggers = null, DefenseTarget[] allowedTargets = null, DefenseEligibility[] allowedEligibility = null, TrapPayloadDefinition[] allowedPayloads = null, TrapEffectDefinition[] fixedEffects = null,
            int magazineShots = 1)
        {
            if (magazineShots < 1) throw new ArgumentOutOfRangeException(nameof(magazineShots));
            MagazineShots = magazineShots;
            TrapDefinitionRules.RequireId(id); TrapDefinitionRules.RequirePositive(maximumOutput, nameof(maximumOutput));
            if (slots == null || slots.Length == 0 && (fixedEffects == null || fixedEffects.Length == 0) || maximumMassGrams < 0 || !double.IsFinite(rearmSeconds) || rearmSeconds <= 0 || defaultLoadout == null)
                throw new ArgumentException("Invalid trap frame: " + id);
            fixedEffects ??= Array.Empty<TrapEffectDefinition>();
            foreach (var effect in fixedEffects) if (effect == null) throw new ArgumentException("Missing fixed trap effect: " + id);
            FixedEffects = Array.AsReadOnly((TrapEffectDefinition[])fixedEffects.Clone());
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var slot in slots) if (slot == null || !keys.Add(slot.Id)) throw new ArgumentException("Missing or duplicate frame slot: " + id);
            Id = id; Slots = Array.AsReadOnly((TrapSlotDefinition[])slots.Clone()); MaximumMassGrams = maximumMassGrams;
            MaximumOutput = maximumOutput; RearmSeconds = rearmSeconds; RequiresPower = requiresPower; DefaultLoadout = defaultLoadout;
            AllowedAreas = Policies(allowedAreas, defaultLoadout.Area); AllowedTriggers = Policies(allowedTriggers, defaultLoadout.Trigger);
            AllowedTargets = Policies(allowedTargets, defaultLoadout.Target); AllowedEligibility = Policies(allowedEligibility, defaultLoadout.Eligibility);
            var payloads = new Dictionary<string, TrapPayloadDefinition>(StringComparer.Ordinal);
            foreach (var row in defaultLoadout.Selections) AddPayload(row.Payload);
            if (allowedPayloads != null) foreach (var payload in allowedPayloads) AddPayload(payload);
            AllowedPayloads = new List<TrapPayloadDefinition>(payloads.Values).AsReadOnly();
            void AddPayload(TrapPayloadDefinition payload)
            {
                if (payload == null) throw new ArgumentException("Missing allowed trap payload.");
                if (payloads.TryGetValue(payload.Id, out var existing) && !ReferenceEquals(existing, payload))
                    throw new ArgumentException("Conflicting trap payload: " + payload.Id);
                payloads[payload.Id] = payload;
            }
            var preview = Preview(defaultLoadout); if (!preview.Valid) throw new ArgumentException("Invalid default loadout on " + id + ": " + preview.Reason);
        }
        private static IReadOnlyList<T> Policies<T>(T[] supplied, T defaultPolicy) where T : class
        {
            var values = supplied == null ? new[] { defaultPolicy } : (T[])supplied.Clone();
            foreach (var value in values) if (value == null) throw new ArgumentException("Missing frame policy option.");
            if (!Contains(values, defaultPolicy)) throw new ArgumentException("Default frame policy is not permitted.");
            return Array.AsReadOnly(values);
        }
        private static bool Contains<T>(IReadOnlyList<T> values, T candidate) where T : class
        { foreach (var value in values) if (ReferenceEquals(value, candidate)) return true; return false; }
        public TrapTuningPreview Preview(TrapLoadoutDefinition loadout)
        {
            if (loadout == null) return new TrapTuningPreview("Missing loadout.");
            if (!Contains(AllowedAreas, loadout.Area) || !Contains(AllowedTriggers, loadout.Trigger) ||
                !Contains(AllowedTargets, loadout.Target) || !Contains(AllowedEligibility, loadout.Eligibility))
                return new TrapTuningPreview("Policy is not permitted by this frame.");
            if (loadout.Target.UsesEntrant && !loadout.Trigger.UsesCrossings) return new TrapTuningPreview("Activating target requires an entry trigger.");
            var selected = new HashSet<string>(StringComparer.Ordinal); var effects = new List<TrapEffectPreview>();
            long mass = 0; double output = 0;
            foreach (var effect in FixedEffects)
            {
                var value = effect.Preview(1, null);
                output += effect.OutputCostPerUnit;
                if (!double.IsFinite(output) || output > MaximumOutput) return new TrapTuningPreview("Frame output limit exceeded.");
                effects.Add(value);
            }
            foreach (var row in loadout.Selections)
            {
                if (row.Payload == null || row.Units <= 0 || row.SlotId == null || !selected.Add(row.SlotId)) return new TrapTuningPreview("Missing or duplicate slot selection.");
                TrapSlotDefinition slot = null; foreach (var candidate in Slots) if (candidate.Id == row.SlotId) { slot = candidate; break; }
                if (slot == null || row.Units > slot.MaximumUnits || !Contains(AllowedPayloads, row.Payload) || !slot.Allows(row.Payload)) return new TrapTuningPreview("Incompatible payload or slot limit: " + row.SlotId);
                long added = (long)row.Units * row.Payload.UnitMassGrams;
                if (added > MaximumMassGrams - mass) return new TrapTuningPreview("Frame mass limit exceeded.");
                mass += added;
                foreach (var effect in row.Payload.Effects)
                {
                    if(effect.RequiresRearm)return new TrapTuningPreview("Rearming mechanical effects belong to the fixed frame, not removable payloads.");
                    var value = effect.Preview(row.Units, row.Payload.Material);
                    if (!ReferenceEquals(value.Definition, effect) || !double.IsFinite(value.Amount) || value.Amount < 0 ||
                        !double.IsFinite(value.Penetration) || value.Penetration < 0 || !double.IsFinite(value.Duration) || value.Duration < 0)
                        return new TrapTuningPreview("Invalid calculated payload effect: " + row.Payload.Id);
                    output += effect.OutputCostPerUnit * row.Units;
                    if (!double.IsFinite(output) || output > MaximumOutput) return new TrapTuningPreview("Frame output limit exceeded.");
                    effects.Add(value);
                }
            }
            foreach (var slot in Slots) if (slot.Required && !selected.Contains(slot.Id)) return new TrapTuningPreview("Required slot missing: " + slot.Id);
            if (effects.Count == 0) return new TrapTuningPreview("Trap loadout has no effects.");
            return new TrapTuningPreview(null, mass, output, effects.ToArray());
        }
    }

    internal static class TrapDefinitionRules
    {
        internal static void RequireId(string id) { if (string.IsNullOrWhiteSpace(id) || id.Trim() != id) throw new ArgumentException("Invalid trap definition relation."); }
        internal static void RequirePositive(double value, string name) { if (!double.IsFinite(value) || value <= 0) throw new ArgumentOutOfRangeException(name); }
        internal static IReadOnlyList<string> Keys(string[] values)
        {
            if (values == null || values.Length == 0) throw new ArgumentException("Missing trap compatibility features.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var value in values) { RequireId(value); if (!seen.Add(value)) throw new ArgumentException("Duplicate trap compatibility feature: " + value); }
            return Array.AsReadOnly((string[])values.Clone());
        }
    }
}
