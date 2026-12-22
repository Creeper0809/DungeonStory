using DungeonStory.World.Simulation;
using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public sealed partial class SavedResident
    {
        public double aptitudeMood;
    }

    public readonly struct MoodContribution
    {
        public string Label { get; }
        public string NeedId { get; }
        public double Amount { get; }
        public int Stacks { get; }
        internal MoodContribution(string label, double amount, int stacks = 1, string needId = null)
        { Label = label; Amount = amount; Stacks = stacks; NeedId = needId; }
    }

    internal sealed class DistressRule
    {
        internal readonly string Id, Label, WaitingPhase;
        internal readonly ResidentActivity Recovery;
        internal readonly ResidentConsideration Signal;
        internal readonly int ReuseSignalFrom;
        internal readonly double Unmet, Severe, Recovered, Interval, Duration, Loss;
        internal readonly int Limit;
        internal readonly ResidentBreakdownDefinition[] Episodes;

        internal DistressRule(string id, string label, ResidentConsideration signal, int reuseSignalFrom, ResidentActivity recovery,
            double unmet, double severe, double recovered, double interval, double duration, double loss, int limit, ResidentBreakdownDefinition[] episodes = null)
        {
            if (signal == null || !double.IsFinite(recovered) || !double.IsFinite(severe) ||
                !(recovered < unmet && unmet <= severe) || !double.IsFinite(interval) || interval < .1 ||
                !double.IsFinite(duration) || duration < .1 || !(loss >= 0 && loss <= 1) || limit < 1)
                throw new ArgumentException("Invalid sustained need: " + id);
            Id = id; Label = label; WaitingPhase = recovery == null ? null : "Waiting for " + recovery.Id; Signal = signal; Recovery = recovery; Unmet = unmet; Severe = severe;
            Recovered = recovered; Interval = interval; Duration = duration; Loss = loss; Limit = limit;
            ReuseSignalFrom = reuseSignalFrom;
            Episodes = episodes ?? Array.Empty<ResidentBreakdownDefinition>();
        }
    }

    // Only the resident's elapsed deprivation and live mood effects are durable.
    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(Advance), nameof(RefreshValue))]
    internal sealed class ResidentMood
    {
        private struct Exposure
        {
            internal double Elapsed;
            internal List<double> Remaining;
        }
        private readonly ResidentRoutine routine;
        private readonly Exposure[] exposure;
        private readonly ResidentNeeds needs;
        private double eventLoss;
        private readonly MoodImpressions impressions;
        // Keep points in the same units as the aptitude definition and the save.
        private double aptitudeMood, aptitudeDecayPerSecond;
        private double AptitudeBonus => aptitudeMood / 100;

        internal void CreditAptitude(double units, AptitudeBonuses aptitude, double weight)
        {
            if (aptitude == null) throw new ArgumentNullException(nameof(aptitude));
            if (!double.IsFinite(units) || units < 0) throw new ArgumentOutOfRangeException(nameof(units));
            if (!(weight >= 0 && weight <= 1)) throw new ArgumentOutOfRangeException(nameof(weight));
            if (units == 0 || weight == 0) return;
            needs.CreditAptitudeWork(units, aptitude, weight);
            aptitudeMood = Math.Min(aptitude.MaxMood, aptitudeMood + units * weight * aptitude.MoodPerUnit);
            aptitudeDecayPerSecond = aptitude.MoodDecayPerSecond;
        }

        internal void AdvanceEffects(double seconds)
        {
            impressions.Advance(seconds);
            if (aptitudeMood > 0) aptitudeMood = Math.Max(0, aptitudeMood - seconds * aptitudeDecayPerSecond);
        }

        private double sharedRestRemaining;
        private double uncomfortableRestRemaining;
        internal double UncomfortableRestPenalty => uncomfortableRestRemaining > 0 ? routine.Romance.Discomfort : 0;
        internal void MarkUncomfortableRest() => uncomfortableRestRemaining = routine.Romance.DiscomfortDuration;
        internal double SharedRestBonus => sharedRestRemaining > 0 ? routine.SharedRestMoodGain : 0;
        internal void CreditSharedRest() => sharedRestRemaining = routine.SharedRestDuration;
        private void ReadTraitMood(out double baseOffset, out double distressScale)
        {
            var traits = needs.Traits;
            if (traits.HasLiveMood)
            {
                var live = needs.ReadLiveContext();
                baseOffset = traits.BaseMoodOffset(in live);
                distressScale = traits.DistressLossScale(in live);
            }
            else
            {
                baseOffset = traits.BaseMoodOffset();
                distressScale = traits.DistressLossScale();
            }
        }

        private double HygieneMood
        {
            get { var state=needs.Hygiene; return state.Enabled && routine.Hygiene!=null ? routine.Hygiene.Mood(state.Body) : 0; }
        }
        internal double Value
        {
            get
            {
                ReadTraitMood(out double baseOffset, out double distressScale);
                return Math.Clamp(routine.BaseMood + baseOffset + needs.Comfort + HygieneMood + SharedRestBonus + AptitudeBonus +
                    impressions.Value - UncomfortableRestPenalty - eventLoss * distressScale, 0, 1);
            }
        }
        internal int EffectCount { get; private set; }
        internal string StrongestCause { get; private set; }
        internal DistressRule Fixation { get; private set; }
        internal ResidentBreakdownEpisode Episode { get; set; }
        internal bool AcceptsRoutineCommands() => Fixation == null;

        internal void CopyContributions(List<MoodContribution> target)
        {
            ReadTraitMood(out double baseOffset, out double distressScale);
            target.Add(new MoodContribution("기본 기분", routine.BaseMood));
            if (baseOffset != 0) target.Add(new MoodContribution("특성 기본 기분", baseOffset));
            needs.CopyMoodContributions(target);
            double hygiene = HygieneMood;
            if(hygiene!=0) target.Add(new MoodContribution(needs.Hygiene.BodyLabel,hygiene));
            if (SharedRestBonus != 0) target.Add(new MoodContribution("연인과 함께 잠", SharedRestBonus));
            if (aptitudeMood > 0) target.Add(new MoodContribution("적성에 맞는 일", AptitudeBonus));
            if (UncomfortableRestPenalty != 0) target.Add(new MoodContribution("불편한 동침", -UncomfortableRestPenalty));
            for (int i = 0; i < exposure.Length; i++)
            {
                int count = exposure[i].Remaining?.Count ?? 0;
                double loss = count * routine.Distress[i].Loss * distressScale;
                if (count > 0 && loss != 0) target.Add(new MoodContribution(routine.Distress[i].Label, -loss, count));
            }
            impressions.CopyContributions(target);
        }

        internal ResidentMood(ResidentRoutine routine, ResidentNeeds needs, MoodImpressions impressions)
        {
            this.routine = routine;
            exposure = new Exposure[routine.Distress.Length];
            this.needs = needs;
            this.impressions = impressions;
        }

        internal void Advance(in ResidentDecisionContext context, double seconds, ref uint random, double[] samples)
        {
            if (uncomfortableRestRemaining > 0) uncomfortableRestRemaining = Math.Max(0, uncomfortableRestRemaining - seconds);
            if (sharedRestRemaining > 0) sharedRestRemaining = Math.Max(0, sharedRestRemaining - seconds);
            if (exposure.Length == 0) return;
            DistressRule candidate = null;
            bool changed = false;
            // Remaining time is stored in authored seconds. A change in capacity takes effect on the next step.
            double durationFactor = routine.NegativeMoodDuration == null ? 1 : -1;
            if (durationFactor < 0 && EffectCount > 0) durationFactor = needs.PerformanceFactor(routine.NegativeMoodDuration, 0);
            // Already incurred effects continue to age even if the resident can no longer receive a new one.
            double age = durationFactor > 0 ? seconds / durationFactor : seconds;
            for (int i = 0; i < exposure.Length; i++)
            {
                var rule = routine.Distress[i];
                ref var state = ref exposure[i];
                var remaining = state.Remaining;
                if (remaining != null)
                    for (int j = remaining.Count - 1; j >= 0; j--)
                    {
                        double next = remaining[j] - age;
                        if (next <= 0) { remaining.RemoveAt(j); changed = true; }
                        else remaining[j] = next;
                    }
                // The source rule ran earlier in this loop for the same resident and work step.
                double need;
                if (rule.ReuseSignalFrom >= 0) need = samples[rule.ReuseSignalFrom];
                else
                {
                    need = rule.Signal.Evaluate(in context);
                    samples[i] = need;
                }
                if (Fixation == rule && (rule.Episodes.Length == 0 ? need <= rule.Recovered : Episode?.Completed == true))
                { Fixation = null; Episode = null; }
                if (need <= rule.Unmet) { state.Elapsed = 0; continue; }
                state.Elapsed += seconds;
                if (state.Elapsed + 1e-9 < rule.Interval) continue;
                state.Elapsed = Math.Max(0, state.Elapsed - rule.Interval);
                if (durationFactor < 0) durationFactor = needs.PerformanceFactor(routine.NegativeMoodDuration, 0);
                if (durationFactor > 0 && rule.Loss > 0)
                {
                    state.Remaining ??= new List<double>();
                    if (state.Remaining.Count < rule.Limit) { state.Remaining.Add(rule.Duration); changed = true; }
                }
                if (candidate == null && rule.Recovery != null && need > rule.Severe) candidate = rule;
            }
            if (changed) RefreshValue();
            if (Fixation != null || candidate == null) return;
            double breakdownScale = needs.Traits.HasLiveMood
                ? needs.Traits.BreakdownChanceScale(needs.ReadLiveContext())
                : needs.Traits.BreakdownChanceScale();
            double chance = Math.Clamp(routine.BreakdownChance(Value) * breakdownScale, 0, 1);
            if (chance > 0 && SimulationRandom.NextUnit(ref random) < chance) Fixation = candidate;
        }


        private void RefreshValue()
        {
            double total = 0, strongest = 0;
            EffectCount = 0; StrongestCause = null;
            for (int i = 0; i < exposure.Length; i++)
            {
                int stacks = exposure[i].Remaining?.Count ?? 0;
                if (routine.Distress[i].Loss > 0) EffectCount += stacks;
                double cost = stacks * routine.Distress[i].Loss;
                total += cost;
                if (cost > strongest) { strongest = cost; StrongestCause = routine.Distress[i].Label; }
            }
            eventLoss = total;
        }

        internal void Capture(SavedResident row)
        {
            row.aptitudeMood = aptitudeMood;
            row.sharedRestRemaining = sharedRestRemaining;
            row.uncomfortableRestRemaining = uncomfortableRestRemaining;
            row.fixationCause = Fixation?.Id;
            row.breakdown = Episode?.Capture();
            var saved = new List<SavedDistress>();
            for (int i = 0; i < exposure.Length; i++)
            {
                var state = exposure[i];
                if (state.Elapsed <= 0 && !(state.Remaining?.Count > 0)) continue;
                saved.Add(new SavedDistress { cause = routine.Distress[i].Id, elapsed = state.Elapsed,
                    remaining = state.Remaining?.ToArray() ?? Array.Empty<double>() });
            }
            if (saved.Count > 0) row.distress = saved.ToArray();
        }

        internal void Restore(SavedResident row, AptitudeBonuses aptitude)
        {
            if (!double.IsFinite(row.aptitudeMood) || row.aptitudeMood < 0 || row.aptitudeMood > (aptitude?.MaxMood ?? 0))
                throw new ArgumentException("Invalid saved aptitude mood for " + row.id);
            if (!double.IsFinite(row.sharedRestRemaining) || row.sharedRestRemaining < 0) throw new ArgumentException("Invalid saved shared rest duration.");
            if (!double.IsFinite(row.uncomfortableRestRemaining) || row.uncomfortableRestRemaining < 0) throw new ArgumentException("Invalid saved discomfort.");
            aptitudeMood = row.aptitudeMood;
            aptitudeDecayPerSecond = aptitude?.MoodDecayPerSecond ?? 0;
            uncomfortableRestRemaining = Math.Min(routine.Romance.DiscomfortDuration, row.uncomfortableRestRemaining);
            sharedRestRemaining = Math.Min(routine.SharedRestDuration, row.sharedRestRemaining);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var saved in row.distress ?? Array.Empty<SavedDistress>())
            {
                int i = saved == null ? -1 : routine.FindDistress(saved.cause);
                if (i < 0 || !seen.Add(saved.cause)) throw new ArgumentException("Unknown or duplicate mood cause.");
                var rule = routine.Distress[i];
                if (!(saved.elapsed >= 0 && saved.elapsed < rule.Interval) || saved.remaining == null ||
                    saved.remaining.Length > rule.Limit || Array.Exists(saved.remaining, t => !(t > 0 && t <= rule.Duration)))
                    throw new ArgumentException("Invalid mood event: " + rule.Id);
                exposure[i] = new Exposure { Elapsed = saved.elapsed, Remaining = new List<double>(saved.remaining) };
            }
            if (!string.IsNullOrEmpty(row.fixationCause))
            {
                int index = routine.FindDistress(row.fixationCause);
                Fixation = index < 0 ? null : routine.Distress[index];
                if (Fixation?.Recovery == null || row.disabled) throw new ArgumentException("Invalid saved fixation.");
            }
            if (row.breakdown?.HasState == true)
            {
                if (Fixation == null) throw new ArgumentException("Breakdown episode has no cause.");
                Episode = ResidentBreakdownEpisode.Restore(Fixation, row.breakdown);
            }
            RefreshValue();
        }
    }

    public sealed partial class ResidentSystem
    {
        // The caller owns the buffer; entries contain values, never live mutable state.
        public bool TryReadMoodBreakdown(string actor, List<MoodContribution> target, out double value)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            target.Clear(); value = 0;
            if (actor == null || !agents.TryGetValue(actor, out var resident)) return false;
            resident.Mood.CopyContributions(target); value = resident.Mood.Value;
            return true;
        }
    }
}
