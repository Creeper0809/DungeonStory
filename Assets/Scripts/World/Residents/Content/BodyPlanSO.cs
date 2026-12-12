using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Body Plan")]
    public sealed class BodyPlanSO : ScriptableObject
    {
        [Serializable]
        private struct CapacityRule
        {
            public BodyCapacitySO capacity;
            public double baseline;
        }

        [Serializable]
        private struct BurdenBinding
        {
            public BodySlotSO slot;
            public NeedBurdenSO rule;
        }

        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField, Min(.01f)] private double massKilograms = 60;
        [Tooltip("FemaleMale generation only: 0 produces males, 1 produces females; intermediate values allow both.")]
        [SerializeField, Range(0, 1)] private float femaleShare = .5f;
        [SerializeField] private BodySexGeneration sexGeneration;
        [SerializeField] private BodyPregnancySO pregnancy;
        [SerializeField] private BodySlotSO[] slots = Array.Empty<BodySlotSO>();
        [SerializeField] private CapacityRule[] capacities = Array.Empty<CapacityRule>();
        [SerializeField] private BurdenBinding[] burdens = Array.Empty<BurdenBinding>();

        [Serializable] private struct ImplantBinding
        {
            public BodyImplantSO implant;
            public BodySlotSO[] slots;
        }

        [Serializable] private struct NativeTissue
        {
            public BodySlotSO slot;
            public BodyImplantSO implant;
        }
        [SerializeField] private BodyBiologySO biology;
        [SerializeField] private NativeTissue[] nativeTissues = Array.Empty<NativeTissue>();
        [SerializeField] private BodyPhysiologySO physiology;
        [SerializeField] private BodyAgingSO aging;
        [SerializeField] private BodyWoundMendingSO woundMending;
        [SerializeField] private BodyHealthProfileSO healthProfile;
        public bool SupportsPathogen(BodyPathogenSO pathogen) => healthProfile && healthProfile.ContainsPathogen(pathogen);
        [SerializeField] private WoundIllnessSO[] woundIllnesses = Array.Empty<WoundIllnessSO>();
        [SerializeField] private ImplantBinding[] implants = Array.Empty<ImplantBinding>();

        public bool SupportsImplant(BodyImplantSO definition) =>
            definition && implants != null && Array.Exists(implants, binding => binding.implant == definition);

        internal bool Declares(BodyCapacitySO capacity) => Array.Exists(capacities, rule => rule.capacity == capacity);
        public string Id => WorldContentKey.Require(id, name);
        public bool ContainsSlot(BodySlotSO slot) => slot && slots != null && Array.Exists(slots, candidate => candidate == slot);

        internal BodyPlan Compile(Dictionary<string, BodyPartSO> partIds,
            Dictionary<string, BodyCapacitySO> capacityIds, Dictionary<string, NeedBurdenSO> burdenIds,
            Predicate<CharacterPerformanceSO> registeredPerformance = null, Predicate<EnvironmentChannelSO> registeredGas = null, Predicate<WorldItemSO> registeredItem = null)
        {
            if (slots == null || slots.Length == 0 || capacities == null)
                throw new ArgumentException($"Missing body slots or capacity list on {name}.");
            var columns = new Dictionary<BodyCapacitySO, int>();
            var keys = new string[capacities.Length];
            var baselines = new double[capacities.Length];
            for (int i = 0; i < capacities.Length; i++)
            {
                var capacity = capacities[i].capacity;
                if (!capacity || !columns.TryAdd(capacity, i))
                    throw new ArgumentException($"Missing or duplicate capacity on {name} at index {i}.");
                RegisterIdentity(capacityIds, capacity.Id, capacity);
                keys[i] = capacity.Id;
                baselines[i] = capacities[i].baseline;
            }

            var indices = new Dictionary<BodySlotSO, int>();
            for (int i = 0; i < slots.Length; i++)
            {
                if (!slots[i] || !indices.TryAdd(slots[i], i))
                    throw new ArgumentException($"Missing or duplicate body slot on {name} at index {i}.");
            }
            var slotIds = new string[slots.Length];
            var labels = new string[slots.Length];
            var parents = new int[slots.Length];
            var health = new double[slots.Length];
            var splintSupports = new double[slots.Length];
            var contributions = new double[slots.Length][];
            for (int i = 0; i < slots.Length; i++)
            {
                var slot = slots[i];
                if (!slot.Part) throw new ArgumentException($"Missing body part on {name}/{slot.name}.");
                RegisterIdentity(partIds, slot.Part.Id, slot.Part);
                slotIds[i] = slot.Id;
                labels[i] = slot.Label;
                parents[i] = -1;
                if (slot.Parent && !indices.TryGetValue(slot.Parent, out parents[i]))
                    throw new ArgumentException($"Parent {slot.Parent.name} of {name}/{slot.Id} belongs to a different body.");
                health[i] = slot.Part.MaxHealth;
                splintSupports[i] = slot.Part.SplintSupport;
                contributions[i] = slot.Part.CompileContributions(columns, name);
            }
            if (woundIllnesses == null || implants == null) throw new ArgumentException("Missing health rule list on " + name);
            var illnessRules = Array.ConvertAll(woundIllnesses, rule => rule
                ? rule.Compile(columns, registeredPerformance, registeredGas, registeredItem)
                : throw new ArgumentException("Missing illness on " + name));
            var implantRules = Array.ConvertAll(implants, binding =>
            {
                if (!binding.implant || binding.slots == null || binding.slots.Length == 0)
                    throw new ArgumentException("Missing implant or compatible slots on " + name);
                var allowed = Array.ConvertAll(binding.slots, slot => slot && indices.ContainsKey(slot)
                    ? slot.Id : throw new ArgumentException("Missing or foreign implant slot on " + name));
                return binding.implant.Compile(allowed, columns);
            });
            var attachments = new List<BodyAttachmentBinding>();
            foreach (var slot in slots) attachments.AddRange(slot.CompileAttachments());
            return new BodyPlan(Id, slotIds, labels, parents, health, keys, baselines, contributions,
                CompileBurdens(indices, burdenIds), physiology ? physiology.Compile(columns, name) : null,
                aging ? aging.Compile(columns) : null, illnessRules, implantRules,
                woundMending ? woundMending.Compile(registeredPerformance) : null, pregnancy ? pregnancy.Compile() : null, femaleShare, attachments.ToArray(),
                healthProfile ? healthProfile.Compile(columns, woundIllnesses, registeredItem) : null,
                biology ? biology.Compile() : null, CompileNativeTissues(indices), splintSupports, sexGeneration, massKilograms);
        }

        private NativeTissueBinding[] CompileNativeTissues(Dictionary<BodySlotSO, int> indices)
        {
            if (nativeTissues == null) throw new ArgumentException("Missing native tissue list on " + name);
            return Array.ConvertAll(nativeTissues, tissue =>
            {
                if (!tissue.slot || !indices.ContainsKey(tissue.slot) || !tissue.implant || !SupportsImplant(tissue.implant))
                    throw new ArgumentException("Native tissue must reference a registered slot and implant on " + name);
                return new NativeTissueBinding(tissue.slot.Id, tissue.implant.Id);
            });
        }

        private BodyBurdenRule[] CompileBurdens(Dictionary<BodySlotSO, int> slotsByAsset,
            Dictionary<string, NeedBurdenSO> burdenIds)
        {
            if (burdens == null) throw new ArgumentException($"Missing need burden list on {name}.");
            var compiled = new BodyBurdenRule[burdens.Length];
            var bound = new HashSet<(int, NeedBurdenSO)>();
            for (int i = 0; i < burdens.Length; i++)
            {
                var binding = burdens[i];
                if (!binding.slot || !slotsByAsset.TryGetValue(binding.slot, out int slot))
                    throw new ArgumentException($"Need burden {i} on {name} targets a missing or foreign body slot.");
                if (!binding.rule || !binding.rule.Need)
                    throw new ArgumentException($"Missing burden rule or need definition on {name}/{binding.slot.Id} at index {i}.");
                RegisterIdentity(burdenIds, binding.rule.Id, binding.rule);
                if (!bound.Add((slot, binding.rule)))
                    throw new ArgumentException($"Repeated burden {binding.rule.Id} on {name}/{binding.slot.Id}.");
                compiled[i] = binding.rule.Compile(slot);
            }
            return compiled;
        }

        private void RegisterIdentity<T>(Dictionary<string, T> definitions, string key, T definition) where T : ScriptableObject
        {
            if (definitions.TryGetValue(key, out var existing) && existing != definition)
                throw new ArgumentException($"Conflicting {typeof(T).Name} ID {key} on {name}: {existing.name} and {definition.name}.");
            definitions[key] = definition;
        }
    }
}
