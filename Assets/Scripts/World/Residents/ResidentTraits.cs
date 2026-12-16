using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    internal enum RomanticPartners { DifferentSex = 1, SameSex = 2, Either = 3 }

    public static class ResidentTasks
    {
        public const string Plunder = "task:plunder";
        public const string Resupply = "task:resupply";
    }

    internal readonly struct ResidentTraitLiveContext
    {
        internal readonly int DayHour;
        internal readonly bool HasCell;
        internal readonly CellCoord Cell;
        internal readonly EnvironmentQuery Fields;
        internal readonly Func<CellCoord, CellCoord, bool> IsEnclosedRoom;

        internal ResidentTraitLiveContext(int dayHour, CellCoord? cell, EnvironmentQuery fields, Func<CellCoord, CellCoord, bool> isEnclosedRoom)
        {
            DayHour = dayHour;
            HasCell = cell.HasValue;
            Cell = cell.GetValueOrDefault();
            Fields = fields;
            IsEnclosedRoom = isEnclosedRoom;
        }

        internal bool IsIndoor => HasCell && IsEnclosedRoom != null && IsEnclosedRoom(Cell, Cell);
    }

    internal delegate bool ResidentTraitLiveCondition(in ResidentTraitLiveContext context);

    public sealed class ResidentTraitDefinition
    {
        private readonly ResidentTraitEffect[] effects;
        public string Id { get; }
        public string Label { get; }
        public string Description { get; }
        public double PowerValue { get; }

        internal ResidentTraitDefinition(string id, string label, string description, ResidentTraitEffect[] effects,
            double powerValue = 0)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label) || effects == null ||
                effects.Length == 0 || Array.Exists(effects, effect => effect == null))
                throw new ArgumentException("Incomplete resident trait: " + id);
            if (!double.IsFinite(powerValue))
                throw new ArgumentOutOfRangeException(nameof(powerValue), "Trait power value must be finite: " + id);
            Id = id; Label = label; Description = description ?? string.Empty;
            PowerValue = powerValue;
            this.effects = (ResidentTraitEffect[])effects.Clone();
        }

        internal void Apply(ResidentTraitModifiers modifiers)
        {
            foreach (var effect in effects) effect.Apply(modifiers);
        }
    }

    internal abstract class ResidentTraitEffect
    {
        internal virtual bool SupportsLiveCondition => true;
        internal abstract void Apply(ResidentTraitModifiers modifiers);
        internal virtual void ApplyLive(ResidentTraitLiveDelta delta) =>
            throw new InvalidOperationException("Trait effect cannot be evaluated dynamically: " + GetType().Name);
    }

    // Precompiled once per conditional group when trait membership changes; evaluated with zero allocation.
    internal sealed class ResidentTraitLiveDelta
    {
        private readonly int needCount;
        private readonly int taskCount;
        private double[] needProgressScales;
        private double[] needReliefScales;
        private double[] workScales;
        private Dictionary<string, double> performanceScales;
        private Dictionary<string, double> personalityBiases;

        internal double BaseMoodOffset { get; private set; }
        internal double DistressLossScale { get; private set; } = 1;
        internal double BreakdownChanceScale { get; private set; } = 1;

        internal bool HasNeedProgress => needProgressScales != null;
        internal bool HasNeedRelief => needReliefScales != null;
        internal bool HasWork => workScales != null;
        internal bool HasPerformance => performanceScales != null;
        internal bool HasMood => BaseMoodOffset != 0 || DistressLossScale != 1 || BreakdownChanceScale != 1;
        internal bool HasPersonality => personalityBiases != null;

        internal ResidentTraitLiveDelta(int needCount, int taskCount)
        {
            this.needCount = needCount;
            this.taskCount = taskCount;
        }

        internal void ScaleProgress(int slot, double factor)
        {
            if (needProgressScales == null)
            {
                needProgressScales = new double[needCount];
                Array.Fill(needProgressScales, 1d);
            }
            double product = needProgressScales[slot] * factor;
            if (!double.IsFinite(product) || product <= 0) throw new ArgumentOutOfRangeException(nameof(factor));
            needProgressScales[slot] = product;
        }

        internal void ScaleRelief(int slot, double factor)
        {
            if (needReliefScales == null)
            {
                needReliefScales = new double[needCount];
                Array.Fill(needReliefScales, 1d);
            }
            double product = needReliefScales[slot] * factor;
            if (!double.IsFinite(product) || product <= 0) throw new ArgumentOutOfRangeException(nameof(factor));
            needReliefScales[slot] = product;
        }

        internal void ScaleWork(int slot, double factor)
        {
            if (workScales == null)
            {
                workScales = new double[taskCount];
                Array.Fill(workScales, 1d);
            }
            double product = workScales[slot] * factor;
            if (!double.IsFinite(product) || product <= 0) throw new ArgumentOutOfRangeException(nameof(factor));
            workScales[slot] = product;
        }

        internal void ScalePerformance(string formulaId, double factor)
        {
            if (string.IsNullOrWhiteSpace(formulaId)) throw new ArgumentException("Missing performance formula id.", nameof(formulaId));
            if (!double.IsFinite(factor) || factor <= 0) throw new ArgumentOutOfRangeException(nameof(factor));
            performanceScales ??= new Dictionary<string, double>(StringComparer.Ordinal);
            double current = performanceScales.TryGetValue(formulaId, out double existing) ? existing : 1;
            double product = current * factor;
            if (!double.IsFinite(product) || product <= 0) throw new ArgumentOutOfRangeException(nameof(factor));
            performanceScales[formulaId] = product;
        }

        internal void AddBaseMood(double offset)
        {
            if (!double.IsFinite(offset)) throw new ArgumentOutOfRangeException(nameof(offset));
            double sum = BaseMoodOffset + offset;
            if (!double.IsFinite(sum)) throw new ArgumentOutOfRangeException(nameof(offset));
            BaseMoodOffset = sum;
        }

        internal void ScaleDistressLoss(double factor)
        {
            if (!double.IsFinite(factor) || factor < 0) throw new ArgumentOutOfRangeException(nameof(factor));
            double product = DistressLossScale * factor;
            if (!double.IsFinite(product) || product < 0) throw new ArgumentOutOfRangeException(nameof(factor));
            DistressLossScale = product;
        }

        internal void ScaleBreakdownChance(double factor)
        {
            if (!double.IsFinite(factor) || factor < 0) throw new ArgumentOutOfRangeException(nameof(factor));
            double product = BreakdownChanceScale * factor;
            if (!double.IsFinite(product) || product < 0) throw new ArgumentOutOfRangeException(nameof(factor));
            BreakdownChanceScale = product;
        }

        internal void AddPersonalityBias(string axisId, double delta)
        {
            if (string.IsNullOrWhiteSpace(axisId)) throw new ArgumentException("Missing personality axis id.", nameof(axisId));
            if (!double.IsFinite(delta)) throw new ArgumentOutOfRangeException(nameof(delta));
            personalityBiases ??= new Dictionary<string, double>(StringComparer.Ordinal);
            double current = personalityBiases.TryGetValue(axisId, out double existing) ? existing : 0;
            double sum = current + delta;
            if (!double.IsFinite(sum)) throw new ArgumentOutOfRangeException(nameof(delta));
            personalityBiases[axisId] = sum;
        }

        internal double NeedProgressScale(int slot) => needProgressScales != null ? needProgressScales[slot] : 1;
        internal double NeedReliefScale(int slot) => needReliefScales != null ? needReliefScales[slot] : 1;
        internal double WorkScale(int slot) => workScales != null && slot >= 0 ? workScales[slot] : 1;
        internal double PerformanceScale(string formulaId) =>
            performanceScales != null && performanceScales.TryGetValue(formulaId, out double factor) ? factor : 1;
        internal double PersonalityBias(string axisId) =>
            personalityBiases != null && personalityBiases.TryGetValue(axisId, out double delta) ? delta : 0;
        internal Dictionary<string, double> PersonalityBiases => personalityBiases;
    }

    internal readonly struct ResidentTraitLiveGroup
    {
        internal readonly ResidentTraitLiveCondition Condition;
        internal readonly ResidentTraitLiveDelta Delta;
        internal ResidentTraitLiveGroup(ResidentTraitLiveCondition condition, ResidentTraitLiveDelta delta)
        { Condition = condition; Delta = delta; }
    }

    // Built only when membership changes. The simulation reads ordinary rates on each tick.
    internal sealed class ResidentTraitModifiers
    {
        private readonly ResidentNeedRange[] ranges;
        private readonly double[] relief;
        private readonly double[] work;
        private readonly HashSet<string> ownedTraitIds;
        private Dictionary<string, double> performanceScales;
        private Dictionary<string, double> personalityBiases;
        private List<ResidentTraitLiveGroup> liveGroups;

        internal ReadOnlySpan<ResidentNeedRange> Ranges => ranges;
        internal double Relief(int slot) => relief[slot];
        internal double WorkRate(int slot) => slot < 0 ? 1 : work[slot];
        internal CharacterAllegiance Allegiance { get; }
        internal bool HasTrait(string traitId) => traitId != null && ownedTraitIds.Contains(traitId);

        internal bool FlirtsOutsidePartnership { get; private set; }
        internal void EnableUncommittedFlirting() => FlirtsOutsidePartnership = true;
        private RomanticPartners? romanticPartners;
        internal RomanticPartners RomanticPreference => romanticPartners ?? RomanticPartners.DifferentSex;
        internal void DefineRomanticPartners(RomanticPartners preference)
        {
            if (romanticPartners.HasValue && romanticPartners.Value != preference)
                throw new ArgumentOutOfRangeException(nameof(preference), "Conflicting romance preferences on one resident.");
            romanticPartners = preference;
        }

        internal double BaseMoodOffset { get; private set; }
        internal double DistressLossScale { get; private set; } = 1;
        internal double BreakdownChanceScale { get; private set; } = 1;

        internal bool HasLiveEffects => liveGroups != null && liveGroups.Count > 0;
        internal bool HasLiveNeedProgress { get; private set; }
        internal bool HasLiveNeedRelief { get; private set; }
        internal bool HasLiveWork { get; private set; }
        internal bool HasLivePerformance { get; private set; }
        internal bool HasLiveMood { get; private set; }
        internal bool HasLivePersonality { get; private set; }

        internal ResidentTraitModifiers(ResidentRoutine routine, CharacterAllegiance side, IReadOnlyList<ResidentTraitDefinition> owned)
        {
            Allegiance = side;
            work = new double[routine.TaskCount];
            Array.Fill(work, 1d);
            ranges = routine.Needs.ToArray();
            relief = new double[ranges.Length];
            Array.Fill(relief, 1d);
            ownedTraitIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < owned.Count; i++) ownedTraitIds.Add(owned[i].Id);
        }

        internal void ScaleWork(int slot, double factor)
        {
            double product = work[slot] * factor;
            if (!double.IsFinite(product) || product <= 0) throw new ArgumentOutOfRangeException(nameof(factor));
            work[slot] = product;
        }

        internal void ScaleProgress(int slot, double factor) =>
            ranges[slot] = new ResidentNeedRange(in ranges[slot], factor);

        internal void ScaleRelief(int slot, double factor)
        {
            double product = relief[slot] * factor;
            if (!double.IsFinite(product) || product <= 0) throw new ArgumentOutOfRangeException(nameof(factor));
            relief[slot] = product;
        }

        internal void ScalePerformance(string formulaId, double factor)
        {
            if (string.IsNullOrWhiteSpace(formulaId)) throw new ArgumentException("Missing performance formula id.", nameof(formulaId));
            if (!double.IsFinite(factor) || factor <= 0) throw new ArgumentOutOfRangeException(nameof(factor));
            performanceScales ??= new Dictionary<string, double>(StringComparer.Ordinal);
            double current = performanceScales.TryGetValue(formulaId, out double existing) ? existing : 1;
            double product = current * factor;
            if (!double.IsFinite(product) || product <= 0) throw new ArgumentOutOfRangeException(nameof(factor));
            performanceScales[formulaId] = product;
        }

        internal void AddBaseMood(double offset)
        {
            if (!double.IsFinite(offset)) throw new ArgumentOutOfRangeException(nameof(offset));
            double sum = BaseMoodOffset + offset;
            if (!double.IsFinite(sum)) throw new ArgumentOutOfRangeException(nameof(offset));
            BaseMoodOffset = sum;
        }

        internal void ScaleDistressLoss(double factor)
        {
            if (!double.IsFinite(factor) || factor < 0) throw new ArgumentOutOfRangeException(nameof(factor));
            double product = DistressLossScale * factor;
            if (!double.IsFinite(product) || product < 0) throw new ArgumentOutOfRangeException(nameof(factor));
            DistressLossScale = product;
        }

        internal void ScaleBreakdownChance(double factor)
        {
            if (!double.IsFinite(factor) || factor < 0) throw new ArgumentOutOfRangeException(nameof(factor));
            double product = BreakdownChanceScale * factor;
            if (!double.IsFinite(product) || product < 0) throw new ArgumentOutOfRangeException(nameof(factor));
            BreakdownChanceScale = product;
        }

        internal void AddPersonalityBias(string axisId, double delta)
        {
            if (string.IsNullOrWhiteSpace(axisId)) throw new ArgumentException("Missing personality axis id.", nameof(axisId));
            if (!double.IsFinite(delta)) throw new ArgumentOutOfRangeException(nameof(delta));
            personalityBiases ??= new Dictionary<string, double>(StringComparer.Ordinal);
            double current = personalityBiases.TryGetValue(axisId, out double existing) ? existing : 0;
            double sum = current + delta;
            if (!double.IsFinite(sum)) throw new ArgumentOutOfRangeException(nameof(delta));
            personalityBiases[axisId] = sum;
        }

        internal void AddLiveGroup(ResidentTraitLiveCondition condition, ResidentTraitEffect[] effects)
        {
            var delta = new ResidentTraitLiveDelta(ranges.Length, work.Length);
            for (int i = 0; i < effects.Length; i++) effects[i].ApplyLive(delta);
            liveGroups ??= new List<ResidentTraitLiveGroup>();
            liveGroups.Add(new ResidentTraitLiveGroup(condition, delta));
            if (delta.HasNeedProgress) HasLiveNeedProgress = true;
            if (delta.HasNeedRelief) HasLiveNeedRelief = true;
            if (delta.HasWork) HasLiveWork = true;
            if (delta.HasPerformance) HasLivePerformance = true;
            if (delta.HasMood) HasLiveMood = true;
            if (delta.HasPersonality) HasLivePersonality = true;
        }

        internal double LiveNeedProgressScale(int slot, in ResidentTraitLiveContext context)
        {
            if (!HasLiveNeedProgress) return 1;
            double scale = 1;
            for (int i = 0; i < liveGroups.Count; i++)
            {
                var group = liveGroups[i];
                if (group.Delta.HasNeedProgress && group.Condition(in context))
                    scale *= group.Delta.NeedProgressScale(slot);
            }
            return scale;
        }

        internal double Relief(int slot, in ResidentTraitLiveContext context)
        {
            double value = relief[slot];
            if (!HasLiveNeedRelief) return value;
            for (int i = 0; i < liveGroups.Count; i++)
            {
                var group = liveGroups[i];
                if (group.Delta.HasNeedRelief && group.Condition(in context))
                    value *= group.Delta.NeedReliefScale(slot);
            }
            return value;
        }

        internal double WorkRate(int slot, in ResidentTraitLiveContext context)
        {
            if (slot < 0) return 1;
            double value = work[slot];
            if (!HasLiveWork) return value;
            for (int i = 0; i < liveGroups.Count; i++)
            {
                var group = liveGroups[i];
                if (group.Delta.HasWork && group.Condition(in context))
                    value *= group.Delta.WorkScale(slot);
            }
            return value;
        }

        internal double PerformanceScale(string formulaId) =>
            formulaId != null && performanceScales != null && performanceScales.TryGetValue(formulaId, out double factor) ? factor : 1;

        internal double PerformanceScale(string formulaId, in ResidentTraitLiveContext context)
        {
            if (formulaId == null) return 1;
            double value = PerformanceScale(formulaId);
            if (!HasLivePerformance) return value;
            for (int i = 0; i < liveGroups.Count; i++)
            {
                var group = liveGroups[i];
                if (group.Delta.HasPerformance && group.Condition(in context))
                    value *= group.Delta.PerformanceScale(formulaId);
            }
            return value;
        }

        internal double ReadBaseMoodOffset(in ResidentTraitLiveContext context)
        {
            double value = BaseMoodOffset;
            if (!HasLiveMood) return value;
            for (int i = 0; i < liveGroups.Count; i++)
            {
                var group = liveGroups[i];
                if (group.Delta.BaseMoodOffset != 0 && group.Condition(in context))
                    value += group.Delta.BaseMoodOffset;
            }
            return value;
        }

        internal double ReadDistressLossScale(in ResidentTraitLiveContext context)
        {
            double value = DistressLossScale;
            if (!HasLiveMood) return value;
            for (int i = 0; i < liveGroups.Count; i++)
            {
                var group = liveGroups[i];
                if (group.Delta.DistressLossScale != 1 && group.Condition(in context))
                    value *= group.Delta.DistressLossScale;
            }
            return value;
        }

        internal double ReadBreakdownChanceScale(in ResidentTraitLiveContext context)
        {
            double value = BreakdownChanceScale;
            if (!HasLiveMood) return value;
            for (int i = 0; i < liveGroups.Count; i++)
            {
                var group = liveGroups[i];
                if (group.Delta.BreakdownChanceScale != 1 && group.Condition(in context))
                    value *= group.Delta.BreakdownChanceScale;
            }
            return value;
        }

        internal double ReadPersonalityAxis(string axisId, in ResidentTraitLiveContext context)
        {
            if (string.IsNullOrWhiteSpace(axisId)) return 0;
            double value = personalityBiases != null && personalityBiases.TryGetValue(axisId, out double bias) ? bias : 0;
            if (HasLivePersonality)
            {
                for (int i = 0; i < liveGroups.Count; i++)
                {
                    var group = liveGroups[i];
                    if (group.Delta.HasPersonality && group.Condition(in context))
                        value += group.Delta.PersonalityBias(axisId);
                }
            }
            return Math.Clamp(value, -1, 1);
        }

        internal void CopyPersonalityAxes(IDictionary<string, double> target, in ResidentTraitLiveContext context)
        {
            if (personalityBiases != null)
            {
                foreach (var pair in personalityBiases) target[pair.Key] = pair.Value;
            }
            if (HasLivePersonality)
            {
                for (int i = 0; i < liveGroups.Count; i++)
                {
                    var group = liveGroups[i];
                    var biases = group.Delta.PersonalityBiases;
                    if (biases == null || !group.Condition(in context)) continue;
                    foreach (var pair in biases)
                    {
                        double current = target.TryGetValue(pair.Key, out double existing) ? existing : 0;
                        target[pair.Key] = current + pair.Value;
                    }
                }
            }
            if (target.Count == 0) return;
            var keys = new List<string>(target.Keys);
            for (int i = 0; i < keys.Count; i++)
            {
                string key = keys[i];
                double clamped = Math.Clamp(target[key], -1, 1);
                if (clamped == 0) target.Remove(key);
                else target[key] = clamped;
            }
        }
    }

    // A group grants at most one of its options on first enrollment; existing members keep their choice.
    internal sealed class StartingTraitGroup
    {
        private readonly (ResidentTraitDefinition trait, int weight)[] options;
        private readonly int total;
        internal StartingTraitGroup(int noTraitWeight, (ResidentTraitDefinition trait, int weight)[] options)
        {
            this.options = options;
            total = noTraitWeight;
            foreach (var option in options) total = checked(total + option.weight);
        }

        internal ResidentTraitDefinition Choose(IReadOnlyList<ResidentTraitDefinition> owned, Random random)
        {
            foreach (var option in options)
                for (int i = 0; i < owned.Count; i++)
                    if (owned[i] == option.trait) return null;
            int draw = random.Next(total);
            foreach (var option in options)
            {
                if (draw < option.weight) return option.trait;
                draw -= option.weight;
            }
            return null;
        }
    }

    internal sealed class ResidentTraits
    {
        private readonly ResidentRoutine routine;
        private ResidentTraitModifiers modifiers;
        internal long Revision { get; private set; }
        internal bool FlirtsOutsidePartnership => modifiers?.FlirtsOutsidePartnership == true;
        internal IReadOnlyList<ResidentTraitDefinition> Owned { get; private set; } = Array.Empty<ResidentTraitDefinition>();
        internal ReadOnlySpan<ResidentNeedRange> Ranges => modifiers == null ? routine.Needs : modifiers.Ranges;
        internal bool HasLiveEffects => modifiers?.HasLiveEffects == true;
        internal bool HasLiveNeedProgress => modifiers?.HasLiveNeedProgress == true;
        internal bool HasLiveNeedRelief => modifiers?.HasLiveNeedRelief == true;
        internal bool HasLiveWork => modifiers?.HasLiveWork == true;
        internal bool HasLivePerformance => modifiers?.HasLivePerformance == true;
        internal bool HasLiveMood => modifiers?.HasLiveMood == true;
        internal bool HasLivePersonality => modifiers?.HasLivePersonality == true;
        internal double LiveNeedProgressScale(int slot, in ResidentTraitLiveContext context) =>
            modifiers?.LiveNeedProgressScale(slot, in context) ?? 1;
        internal double Relief(int slot) => modifiers?.Relief(slot) ?? 1;
        internal double Relief(int slot, in ResidentTraitLiveContext context) => modifiers?.Relief(slot, in context) ?? 1;
        internal double WorkRate(int slot) => modifiers?.WorkRate(slot) ?? 1;
        internal double WorkRate(int slot, in ResidentTraitLiveContext context) => modifiers?.WorkRate(slot, in context) ?? 1;
        internal double PerformanceScale(string formulaId) => modifiers?.PerformanceScale(formulaId) ?? 1;
        internal double PerformanceScale(string formulaId, in ResidentTraitLiveContext context) =>
            modifiers?.PerformanceScale(formulaId, in context) ?? 1;
        internal double BaseMoodOffset() => modifiers?.BaseMoodOffset ?? 0;
        internal double BaseMoodOffset(in ResidentTraitLiveContext context) => modifiers?.ReadBaseMoodOffset(in context) ?? 0;
        internal double DistressLossScale() => modifiers?.DistressLossScale ?? 1;
        internal double DistressLossScale(in ResidentTraitLiveContext context) => modifiers?.ReadDistressLossScale(in context) ?? 1;
        internal double BreakdownChanceScale() => modifiers?.BreakdownChanceScale ?? 1;
        internal double BreakdownChanceScale(in ResidentTraitLiveContext context) => modifiers?.ReadBreakdownChanceScale(in context) ?? 1;
        internal double ReadPersonalityAxis(string axisId, in ResidentTraitLiveContext context) =>
            modifiers?.ReadPersonalityAxis(axisId, in context) ?? 0;
        internal void CopyPersonalityAxes(IDictionary<string, double> target, in ResidentTraitLiveContext context) =>
            modifiers?.CopyPersonalityAxes(target, in context);
        internal RomanticPartners RomanticPreference => modifiers?.RomanticPreference ?? RomanticPartners.DifferentSex;

        internal ResidentTraits(ResidentRoutine routine) => this.routine = routine;

        internal bool TryPrepareSettlement(Random random, out Action apply)
        {
            apply = null;
            List<ResidentTraitDefinition> next = null;
            foreach (var group in routine.StartingTraits)
            {
                var picked = group.Choose(Owned, random);
                if (picked != null) (next ??= new List<ResidentTraitDefinition>(Owned)).Add(picked);
            }
            if (next == null && Owned.Count == 0) return true;
            try
            {
                var owned = next == null ? Owned : Freeze(next);
                var compiled = Compile(owned, CharacterAllegiance.Ally);
                apply = () => { Owned = owned; modifiers = compiled; Revision++; };
                return true;
            }
            catch (ArgumentOutOfRangeException) { return false; }
        }

        internal bool Change(ResidentTraitDefinition trait, bool gain, CharacterAllegiance side)
        {
            var next = new List<ResidentTraitDefinition>(Owned);
            if (gain)
            {
                if (next.Contains(trait)) return false;
                next.Add(trait);
            }
            else if (!next.Remove(trait)) return false;
            try { Replace(next, side); }
            catch (ArgumentOutOfRangeException) { return false; }
            return true;
        }

        private void Replace(List<ResidentTraitDefinition> next, CharacterAllegiance side)
        {
            // Canonical order keeps stacking independent of acquisition and save order.
            var owned = Freeze(next);
            var compiled = Compile(owned, side);
            Owned = owned;
            modifiers = compiled;
            Revision++;
        }

        private static IReadOnlyList<ResidentTraitDefinition> Freeze(List<ResidentTraitDefinition> next)
        {
            next.Sort((a, b) => StringComparer.Ordinal.Compare(a.Id, b.Id));
            return new SnapshotList<ResidentTraitDefinition, ResidentTraitDefinition>(next, trait => trait);
        }
        private ResidentTraitModifiers Compile(IReadOnlyList<ResidentTraitDefinition> traits, CharacterAllegiance side)
        {
            if (traits.Count == 0) return null;
            var compiled = new ResidentTraitModifiers(routine, side, traits);
            for (int i = 0; i < traits.Count; i++) traits[i].Apply(compiled);
            return compiled;
        }

        internal string[] Capture()
        {
            int count = 0;
            for (int i = 0; i < Owned.Count; i++)
                if (!Owned[i].Id.StartsWith(ResidentAcquiredTraits.TraitIdPrefix, StringComparison.Ordinal)) count++;
            var ids = new string[count];
            int cursor = 0;
            for (int i = 0; i < Owned.Count; i++)
                if (!Owned[i].Id.StartsWith(ResidentAcquiredTraits.TraitIdPrefix, StringComparison.Ordinal))
                    ids[cursor++] = Owned[i].Id;
            return ids;
        }

        internal void Restore(string[] ids, CharacterAllegiance side)
        {
            if (ids == null) throw new ArgumentException("Missing resident trait list.");
            var next = new List<ResidentTraitDefinition>(ids.Length);
            foreach (string id in ids)
            {
                var definition = routine.FindTrait(id);
                if (definition == null || next.Contains(definition))
                    throw new ArgumentException("Unknown or repeated resident trait: " + id);
                next.Add(definition);
            }
            Replace(next, side);
        }
    }
}
