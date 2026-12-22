using System;
using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Defense/Trap Frame")]
    public sealed class TrapFrameSO : ScriptableObject
    {
        [Serializable]
        private sealed class Slot
        {
            [SerializeField] private string id;
            [SerializeField] private WorldTagSO[] compatibleFeatures = Array.Empty<WorldTagSO>();
            [SerializeField, Min(1)] private int maximumUnits = 1;
            [SerializeField] private bool required = true;
            [SerializeField] private TrapPayloadSO defaultPayload;
            [SerializeField, Min(1)] private int defaultUnits = 1;
            internal TrapSlotDefinition Compile(Predicate<WorldTagSO> registered) => new TrapSlotDefinition(id,
                Array.ConvertAll(compatibleFeatures ?? throw new ArgumentException("Missing slot feature list."), tag => tag != null && registered(tag)
                    ? tag.Key : throw new ArgumentException("Missing or unregistered trap slot feature: " + id)), maximumUnits, required);
            internal TrapLoadoutSelection? Selection(Func<TrapPayloadSO, TrapPayloadDefinition> payload)
                => defaultPayload == null ? null : new TrapLoadoutSelection(id, payload(defaultPayload), defaultUnits);
        }
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private Slot[] slots = Array.Empty<Slot>();
        [SerializeField] private TrapEffectSO[] fixedEffects = Array.Empty<TrapEffectSO>();
        [SerializeField, Min(1)] private int maximumMassGrams = 10000;
        [Tooltip("Dimensionless mechanical output budget; effect definitions supply their per-unit costs.")]
        [SerializeField, Min(.01f)] private double maximumOutput = 100, rearmSeconds = 1;
        [SerializeField] private bool requiresPower;
        [SerializeField, Min(1)] private int magazineShots = 1;
        [SerializeField] private DefenseAreaSO area;
        [SerializeField] private DefenseTriggerSO trigger;
        [SerializeField] private DefenseTargetSO target;
        [SerializeField] private DefenseEligibilitySO eligibility;
        [Tooltip("Additional policies the player may select. The default policy is always included.")]
        [SerializeField] private DefenseAreaSO[] allowedAreas = Array.Empty<DefenseAreaSO>();
        [SerializeField] private DefenseTriggerSO[] allowedTriggers = Array.Empty<DefenseTriggerSO>();
        [SerializeField] private DefenseTargetSO[] allowedTargets = Array.Empty<DefenseTargetSO>();
        [SerializeField] private DefenseEligibilitySO[] allowedEligibility = Array.Empty<DefenseEligibilitySO>();
        [SerializeField] private TrapPayloadSO[] allowedPayloads = Array.Empty<TrapPayloadSO>();
        public string Id => WorldContentKey.Require(id, name);
        private static TDefinition[] Options<TAsset, TDefinition>(TAsset defaultAsset, TAsset[] options, Func<TAsset, TDefinition> compile)
            where TAsset : UnityEngine.Object
        {
            if (options == null) throw new ArgumentException("Missing trap frame policy options.");
            var assets = new System.Collections.Generic.HashSet<TAsset> { defaultAsset };
            var results = new System.Collections.Generic.List<TDefinition> { compile(defaultAsset) };
            foreach (var option in options)
            {
                if (option == null) throw new ArgumentException("Missing trap frame policy option.");
                if (assets.Add(option)) results.Add(compile(option));
            }
            return results.ToArray();
        }
        public TrapFrameDefinition Compile(Func<TrapPayloadSO, TrapPayloadDefinition> payload, Predicate<WorldTagSO> registeredTag)
        {
            if (slots == null || payload == null || registeredTag == null || area == null || trigger == null || target == null || eligibility == null)
                throw new ArgumentException("Missing trap frame relation: " + name);
            var compiledPayloads = new System.Collections.Generic.Dictionary<TrapPayloadSO, TrapPayloadDefinition>();
            TrapPayloadDefinition ResolvePayload(TrapPayloadSO asset)
            {
                if (asset == null) throw new ArgumentException("Missing trap payload relation: " + name);
                if (!compiledPayloads.TryGetValue(asset, out var compiled))
                { compiled = payload(asset) ?? throw new ArgumentException("Trap payload resolver returned no definition: " + asset.name); compiledPayloads.Add(asset, compiled); }
                return compiled;
            }
            var definitions = new TrapSlotDefinition[slots.Length]; var selections = new System.Collections.Generic.List<TrapLoadoutSelection>();
            for (int i = 0; i < slots.Length; i++)
            {
                var slot = slots[i] ?? throw new ArgumentException("Missing trap frame slot: " + name);
                definitions[i] = slot.Compile(registeredTag); var selection = slot.Selection(ResolvePayload); if (selection.HasValue) selections.Add(selection.Value);
            }
            var areas = Options(area, allowedAreas, value => value.Compile());
            var triggers = Options(trigger, allowedTriggers, value => value.Compile());
            var targets = Options(target, allowedTargets, value => value.Compile());
            var eligibilities = Options(eligibility, allowedEligibility, value => value.Compile());
            return new TrapFrameDefinition(Id, definitions, maximumMassGrams, maximumOutput, rearmSeconds, requiresPower,
                new TrapLoadoutDefinition(selections.ToArray(), areas[0], triggers[0], targets[0], eligibilities[0]), areas, triggers, targets, eligibilities, Array.ConvertAll(allowedPayloads ?? throw new ArgumentException("Missing allowed trap payloads."), asset => asset != null ? ResolvePayload(asset) : throw new ArgumentException("Missing allowed trap payload.")),
                Array.ConvertAll(fixedEffects ?? throw new ArgumentException("Missing fixed trap effects."), effect => effect ? effect.Compile() : throw new ArgumentException("Missing fixed effect on " + name)),
                magazineShots);
        }
    }
}
