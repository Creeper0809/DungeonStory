using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public enum BodySexGeneration { FemaleMale, Asexual }
    // Compiled once per world catalog. Save keys and authored relationships do not depend on list order.
    public sealed class BodyPlan
    {
        internal readonly string Id;
        internal double MassKilograms { get; }
        private readonly double femaleShare;
        private readonly BodySexGeneration sexGeneration;
        internal CharacterSex GenerateSex(double sample) => sexGeneration == BodySexGeneration.Asexual
            ? CharacterSex.Asexual : sample < femaleShare ? CharacterSex.Female : CharacterSex.Male;
        internal bool CanGenerateSex(CharacterSex sex) => sexGeneration == BodySexGeneration.Asexual
            ? sex == CharacterSex.Asexual
            : sex == CharacterSex.Female && femaleShare > 0 || sex == CharacterSex.Male && femaleShare < 1;
        private readonly Dictionary<string, int> slots, capacities;
        private readonly string[] slotIds, labels, capacityIds;
        private readonly int[] parents;
        private readonly double[] maxHealth, baselines;
        private readonly double[][] weights;
        private readonly double[] splintSupports;
        internal double SplintSupport(int slot) => splintSupports?[slot] ?? 0;
        private readonly int[][] contributingSlots, affectedCapacities;
        private readonly int[] parentFirst;
        private readonly double[] healthyCapacities;
        internal ReadOnlySpan<int> ParentFirst => parentFirst;
        internal double HealthyCapacity(int c) => healthyCapacities[c];
        internal double[] CopyHealthyCapacities() => (double[])healthyCapacities.Clone();
        private readonly BodyBurdenRule[] burdens;
        internal int BurdenCount => burdens.Length;
        internal BodyBurdenRule Burden(int index) => burdens[index];

        internal int[] BindNeeds(Func<string, int> resolve)
        {
            if (burdens.Length == 0) return Array.Empty<int>();
            var indices = new int[burdens.Length];
            for (int i = 0; i < indices.Length; i++)
                if ((indices[i] = resolve(burdens[i].NeedId)) < 0)
                    throw new ArgumentException("Unregistered need for body rule: " + burdens[i].Id);
            return indices;
        }

        internal BodyPhysiologyRule Physiology { get; }
        internal bool UsesImmersion { get; }
        internal BodyPregnancyRule Pregnancy { get; }
        internal BodyAgingRule Aging { get; }
        internal BodyWoundMendingRule Mending { get; }
        internal BodyHealthProfile Health { get; }
        internal readonly WoundIllnessRule[] Illnesses;
        private readonly Dictionary<string, WoundIllnessRule> illnessIndex = new(StringComparer.Ordinal);
        internal WoundIllnessRule Illness(string id) => id != null && illnessIndex.TryGetValue(id, out var value) ? value : null;
        internal readonly BodyImplantRule[] Implants;
        internal string Biology { get; }
        private readonly Dictionary<int, BodyImplantRule> nativeTissues = new();
        internal BodyImplantRule NativeTissue(int slot) => nativeTissues.TryGetValue(slot, out var rule) ? rule : null;
        internal double CapacityBaseline(int column) => baselines[column];
        internal readonly int[] VitalColumns;
        internal readonly double MeanMaximum;
        private readonly int[] hitOrder;
        internal ReadOnlySpan<int> HitOrder => hitOrder;
        private readonly BodyAttachmentBinding[] attachments;
        internal ReadOnlySpan<BodyAttachmentBinding> Attachments => attachments;

        internal int PartCount => slotIds.Length;
        internal int CapacityCount => capacityIds.Length;
        internal string SlotId(int i) => slotIds[i];
        internal string Label(int i) => labels[i];
        internal string CapacityId(int i) => capacityIds[i];
        internal int Parent(int i) => parents[i];
        internal double Maximum(int i) => maxHealth[i];
        internal double Weight(int i, int capacity) => weights[i][capacity];
        internal ReadOnlySpan<int> ContributingSlots(int capacity) => contributingSlots[capacity];
        internal ReadOnlySpan<int> AffectedCapacities(int slot) => affectedCapacities[slot];
        internal int FindSlot(string id) => id != null && slots.TryGetValue(id, out var slot) ? slot : -1;
        internal int FindCapacity(string id) => id != null && capacities.TryGetValue(id, out var capacity) ? capacity : -1;

        public BodyPlan(string id, string[] slotIds, string[] labels, int[] parents, double[] maxHealth,
            string[] capacityIds, double[] baselines, double[][] contributions, BodyBurdenRule[] burdens = null,
            BodyPhysiologyRule physiology = null, BodyAgingRule aging = null, WoundIllnessRule[] illnesses = null,
            BodyImplantRule[] implants = null, BodyWoundMendingRule mending = null, BodyPregnancyRule pregnancy = null, double femaleShare = .5,
            BodyAttachmentBinding[] attachments = null, BodyHealthProfile healthProfile = null,
            string biology = null, NativeTissueBinding[] nativeTissues = null, double[] splintSupports = null,
            BodySexGeneration sexGeneration = BodySexGeneration.FemaleMale, double massKilograms = 60)
        {
            if (string.IsNullOrWhiteSpace(id) || slotIds == null || slotIds.Length == 0 ||
                labels?.Length != slotIds.Length || parents?.Length != slotIds.Length ||
                maxHealth?.Length != slotIds.Length || contributions?.Length != slotIds.Length ||
                capacityIds == null || baselines?.Length != capacityIds.Length)
                throw new ArgumentException("Incomplete body plan: " + id);
            if (!(femaleShare >= 0 && femaleShare <= 1)) throw new ArgumentOutOfRangeException(nameof(femaleShare));
            if (!Enum.IsDefined(typeof(BodySexGeneration), sexGeneration)) throw new ArgumentOutOfRangeException(nameof(sexGeneration));
            this.femaleShare = femaleShare;
            this.sexGeneration = sexGeneration;
            if (!double.IsFinite(massKilograms) || massKilograms <= 0) throw new ArgumentOutOfRangeException(nameof(massKilograms));
            MassKilograms = massKilograms;
            Id = id;
            this.burdens = burdens == null ? Array.Empty<BodyBurdenRule>() : (BodyBurdenRule[])burdens.Clone();
            var keys = new HashSet<(int, string)>();
            foreach (var rule in this.burdens)
                if (rule == null || rule.Slot >= slotIds.Length || !keys.Add((rule.Slot, rule.Id)))
                    throw new ArgumentException("Invalid or repeated body rule on " + id);
            Array.Sort(this.burdens, (a, b) => a.Slot != b.Slot ? a.Slot.CompareTo(b.Slot) : string.CompareOrdinal(a.Id, b.Id));
            this.slotIds = (string[])slotIds.Clone();
            this.labels = (string[])labels.Clone();
            this.parents = (int[])parents.Clone();
            this.maxHealth = (double[])maxHealth.Clone();
            if (splintSupports != null)
            {
                if (splintSupports.Length != slotIds.Length) throw new ArgumentException("Splint support layout does not match body: " + id);
                this.splintSupports = (double[])splintSupports.Clone();
                foreach (double support in this.splintSupports)
                    if (!double.IsFinite(support) || support < 0 || support > 1) throw new ArgumentException("Invalid splint support on body: " + id);
            }
            this.capacityIds = (string[])capacityIds.Clone();
            this.baselines = (double[])baselines.Clone();
            slots = Index(slotIds);
            this.attachments = attachments == null ? Array.Empty<BodyAttachmentBinding>() : (BodyAttachmentBinding[])attachments.Clone();
            var attachmentKeys = new HashSet<(string, string)>();
            foreach (var binding in this.attachments)
                if (!slots.ContainsKey(binding.Slot) || !attachmentKeys.Add((binding.Slot, binding.Kind))) throw new ArgumentException("Invalid body attachment on " + id);
            capacities = Index(capacityIds);
            weights = new double[PartCount][];
            for (int i = 0; i < PartCount; i++)
            {
                if (string.IsNullOrWhiteSpace(labels[i]) || !(maxHealth[i] > 0) || !double.IsFinite(maxHealth[i]) ||
                    parents[i] < -1 || parents[i] >= PartCount || contributions[i]?.Length != CapacityCount)
                    throw new ArgumentException("Invalid body slot: " + id + "/" + slotIds[i]);
                weights[i] = (double[])contributions[i].Clone();
                foreach (double weight in weights[i])
                    if (!(weight >= 0) || !double.IsFinite(weight)) throw new ArgumentException("Invalid capacity weight: " + slotIds[i]);
            }
            // Compile both directions once; retain the authored fold order while skipping zero weights.
            affectedCapacities = new int[PartCount][];
            var slotsByCapacity = new List<int>[CapacityCount];
            for (int slot = 0; slot < PartCount; slot++)
            {
                int count = 0;
                for (int c = 0; c < CapacityCount; c++)
                    if (weights[slot][c] > 0) count++;
                var columns = count == 0 ? Array.Empty<int>() : new int[count];
                int next = 0;
                for (int c = 0; c < CapacityCount; c++)
                    if (weights[slot][c] > 0)
                    {
                        columns[next++] = c;
                        (slotsByCapacity[c] ??= new List<int>()).Add(slot);
                    }
                affectedCapacities[slot] = columns;
            }
            contributingSlots = new int[CapacityCount][];
            for (int c = 0; c < CapacityCount; c++)
                contributingSlots[c] = slotsByCapacity[c]?.ToArray() ?? Array.Empty<int>();
            parentFirst = SortByAttachment();
            healthyCapacities = new double[CapacityCount];
            for (int c = 0; c < CapacityCount; c++)
            {
                if (!(baselines[c] > 0) || !double.IsFinite(baselines[c])) throw new ArgumentException("Invalid baseline: " + capacityIds[c]);
                healthyCapacities[c] = ComputeCapacity(c, null);
            }
            if (aging != null && aging.CapacityCount != CapacityCount)
                throw new ArgumentException("Age rule has a different capacity layout on " + id);
            if (pregnancy != null && aging == null) throw new ArgumentException("Reproduction requires a biological age rule on " + id);
            Pregnancy = pregnancy;
            Aging = aging;
            Mending = mending;
            Illnesses = WoundIllnessRule.Bind(this, illnesses);
            foreach (var illness in Illnesses) illnessIndex.Add(illness.Id, illness);
            Health = healthProfile;
            foreach (var illness in Illnesses)
                if (illness.Contact && Health?.Pathogen(illness.Id) == null)
                    throw new ArgumentException("Contact illness requires a registered pathogen on " + id + ": " + illness.Id);
            UsesImmersion = Array.Exists(Illnesses, rule => rule.BreathingHeight.HasValue);
            Implants = BodyImplantRule.Bind(this, implants);
            if (biology != null && string.IsNullOrWhiteSpace(biology)) throw new ArgumentException("Invalid biology on " + id);
            Biology = biology;
            if (nativeTissues != null)
                foreach (var binding in nativeTissues)
                {
                    int slot = FindSlot(binding.Slot);
                    var rule = Array.Find(Implants, candidate => candidate.Id == binding.Implant);
                    if (slot < 0 || rule?.Graft == null || !rule.Fits(binding.Slot) || !rule.Graft.Fits(biology) ||
                        !this.nativeTissues.TryAdd(slot, rule)) throw new ArgumentException("Invalid native tissue on " + id + "/" + binding.Slot);
                    for (int child = 0; child < PartCount; child++)
                        if (Parent(child) == slot) throw new ArgumentException("An individual organ must be an anatomical leaf: " + binding.Slot);
                }
            Physiology = physiology;
            Health?.Validate(this);
            if (physiology != null)
            {
                VitalColumns = physiology.Bind(this);
                hitOrder = new int[PartCount];
                for (int i = 0; i < PartCount; i++)
                {
                    hitOrder[i] = i;
                    MeanMaximum += maxHealth[i] / PartCount;
                }
                Array.Sort(hitOrder, (a, b) => string.CompareOrdinal(slotIds[a], slotIds[b]));
            }
        }

        private static Dictionary<string, int> Index(string[] ids)
        {
            var result = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < ids.Length; i++)
                if (string.IsNullOrWhiteSpace(ids[i]) || !result.TryAdd(ids[i], i))
                    throw new ArgumentException("Missing or duplicate body key: " + ids[i]);
            return result;
        }

        private int[] SortByAttachment()
        {
            var children = new List<int>[PartCount];
            var sorted = new int[PartCount];
            int count = 0;
            for (int i = 0; i < PartCount; i++)
            {
                int parent = parents[i];
                if (parent < 0) sorted[count++] = i;
                else (children[parent] ??= new List<int>()).Add(i);
            }
            for (int i = 0; i < count; i++)
                if (children[sorted[i]] != null)
                    foreach (int child in children[sorted[i]]) sorted[count++] = child;
            if (count != PartCount) throw new ArgumentException("Cyclic body attachments: " + Id);
            return sorted;
        }

        internal double ComputeCapacity(int c, double[] health)
        {
            double total = 0;
            foreach (int i in contributingSlots[c])
                total += weights[i][c] * (health == null ? 1 : Math.Max(0, health[i]) / maxHealth[i]);
            return Math.Min(1, total / baselines[c]);
        }
    }
}
