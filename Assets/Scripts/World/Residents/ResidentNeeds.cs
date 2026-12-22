using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    internal readonly struct ResidentNeedRange
    {
        internal readonly string Id, ProgressionPerformance;
        internal readonly double Minimum, Maximum, Initial, DrainPerSecond, DrainWhileWorking;

        private readonly double comfortLimit, comfortMood;
        internal double ComfortAt(double value) => value >= comfortLimit ? comfortMood : 0;

        internal ResidentNeedRange(in ResidentNeedRange original, double factor)
        {
            this = original;
            if (!double.IsFinite(factor) || factor <= 0) throw new ArgumentOutOfRangeException(nameof(factor));
            DrainPerSecond = original.DrainPerSecond * factor;
            DrainWhileWorking = original.DrainWhileWorking * factor;
            if (!double.IsFinite(DrainPerSecond) || !double.IsFinite(DrainWhileWorking))
                throw new ArgumentOutOfRangeException(nameof(factor));
        }

        internal ResidentNeedRange(string id, double minimum, double maximum, double initial, double perSecond, double workPerSecond,
            double comfortAtOrAbove, double comfortMood, string progressionPerformance)
        {
            if (!double.IsFinite(minimum) || !double.IsFinite(maximum) || minimum >= maximum ||
                !(initial >= minimum && initial <= maximum) || !double.IsFinite(perSecond) || !double.IsFinite(perSecond + workPerSecond) ||
                !(comfortAtOrAbove >= 0 && comfortAtOrAbove <= 1 && comfortMood >= 0 && comfortMood <= 1))
                throw new ArgumentException("Invalid resident need range or progression: " + id);
            comfortLimit = minimum + comfortAtOrAbove * (maximum - minimum);
            this.comfortMood = comfortMood;
            Id = id;
            ProgressionPerformance = progressionPerformance;
            Minimum = minimum;
            Maximum = maximum;
            Initial = initial;
            DrainPerSecond = perSecond; DrainWhileWorking = perSecond + workPerSecond;
        }
    }

    // All actors share the compiled ranges. Only current values belong to an individual.
    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(Advance))]
    internal sealed class ResidentNeeds
    {
        private readonly ResidentRoutine routine;
        private readonly string actorId;
        private readonly BindResidentPerformance performance;
        private readonly Func<string, ResidentTraitLiveContext> readLiveContext;
        private readonly double[] values;
        private AptitudeBonuses fatigueRule;
        private int fatigueSlot = -1;
        private double aptitudeWork, fatigueSavings;
        private readonly Func<HygieneReading> readHygiene;
        internal HygieneReading Hygiene => readHygiene?.Invoke() ?? default;
        private readonly Func<double?>[] progression;
        private readonly Dictionary<string, Func<double?>> readers = new(StringComparer.Ordinal);
        internal ResidentTraits Traits { get; }
        internal double Comfort { get; private set; }

        internal void CopyMoodContributions(List<MoodContribution> target)
        {
            var ranges = Traits.Ranges;
            for (int i = 0; i < values.Length; i++)
            {
                double amount = ranges[i].ComfortAt(values[i]);
                if (amount != 0) target.Add(new MoodContribution("충족", amount, needId: ranges[i].Id));
            }
        }

        internal ResidentNeeds(ResidentRoutine routine, ResidentTraits traits, string actorId, BindResidentPerformance performance,
            Func<string, ResidentTraitLiveContext> readLiveContext = null, Func<HygieneReading> readHygiene = null)
        {
            this.readHygiene = readHygiene;
            this.routine = routine;
            this.actorId = actorId;
            this.performance = performance;
            this.readLiveContext = readLiveContext;
            Traits = traits;
            var ranges = routine.Needs;
            values = new double[ranges.Length];
            progression = new Func<double?>[ranges.Length];
            for (int i = 0; i < ranges.Length; i++)
            {
                values[i] = ranges[i].Initial;
                // A visiting body may be bound after its profile has been restored.
                Comfort += ranges[i].ComfortAt(values[i]);
            }
        }

        private bool visitorExposureBound;
        private Action<double> visitorExposure;
        internal void AdvanceVisitorExposure(double elapsed, BindActorExposure bind)
        {
            if (!visitorExposureBound)
            {
                visitorExposure = bind?.Invoke(actorId, ResolveNeedSlot, DeficitFraction);
                visitorExposureBound = true;
            }
            visitorExposure?.Invoke(elapsed);
        }

        private int ResolveNeedSlot(string name) => routine.TryFindNeed(name, out int slot) ? slot : -1;

        internal double Read(int index) => values[index];

        internal double PerformanceFactor(string formulaId, double whenInapplicable)
        {
            return formulaId == null ? 1 : Reader(formulaId)() ?? whenInapplicable;
        }

        private Func<double?> Reader(string formulaId)
        {
            if (readers.TryGetValue(formulaId, out var existing)) return existing;
            var read = performance?.Invoke(actorId, formulaId)
                ?? throw new InvalidOperationException("Missing resident performance provider for " + formulaId);
            readers.Add(formulaId, read);
            return read;
        }

        internal double SatisfactionFraction(int index)
        {
            ref readonly var range = ref routine.Needs[index];
            return (values[index] - range.Minimum) / (range.Maximum - range.Minimum);
        }

        internal double DeficitFraction(int index) => 1 - SatisfactionFraction(index);

        internal ResidentTraitLiveContext ReadLiveContext() =>
            Traits.HasLiveEffects && readLiveContext != null ? readLiveContext(actorId) : default;

        internal void CreditAptitudeWork(double units, AptitudeBonuses aptitude, double weight)
        {
            if (fatigueRule != aptitude)
            {
                if (!routine.TryFindNeed(aptitude.FatigueNeedId, out int slot))
                    throw new InvalidOperationException("Unknown aptitude fatigue need: " + aptitude.FatigueNeedId);
                fatigueSlot = slot;
                fatigueRule = aptitude;
            }
            aptitudeWork += units;
            fatigueSavings += units * weight * (1 - aptitude.FatigueMultiplier);
        }

        internal void Advance(double seconds, bool working)
        {
            // Cap the interval, retaining the weighted share of every contribution.
            // Deliveries cannot bank a discount for later travel or rest.
            double discount = aptitudeWork > seconds ? seconds * (fatigueSavings / aptitudeWork) : fatigueSavings;
            aptitudeWork = fatigueSavings = 0;
            var ranges = Traits.Ranges;
            bool liveProgress = Traits.HasLiveNeedProgress;
            ResidentTraitLiveContext liveContext = liveProgress ? ReadLiveContext() : default;
            double comfort = 0;
            for (int i = 0; i < values.Length; i++)
            {
                ref readonly var range = ref ranges[i];
                double rate = DrainRate(i, working, liveProgress, in liveContext);
                double elapsed = i == fatigueSlot && rate > 0 ? seconds - discount : seconds;
                values[i] = Math.Clamp(values[i] - elapsed * rate, range.Minimum, range.Maximum);
                comfort += range.ComfortAt(values[i]);
            }
            Comfort = comfort;
        }

        internal void Relieve(int index, double fraction)
        {
            ref readonly var range = ref routine.Needs[index];
            SetValue(index, Math.Min(range.Maximum, values[index] + ReliefFraction(index, fraction) * (range.Maximum - range.Minimum)));
        }

        private double DrainRate(int index, bool working, bool liveProgress, in ResidentTraitLiveContext liveContext)
        {
            ref readonly var range = ref Traits.Ranges[index];
            double rate = working ? range.DrainWhileWorking : range.DrainPerSecond;
            if (liveProgress && rate != 0) rate *= Traits.LiveNeedProgressScale(index, in liveContext);
            // Passive physiological costs continue below an action's capacity threshold.
            if (rate != 0 && range.ProgressionPerformance != null)
            {
                var read = progression[index] ??= Reader(range.ProgressionPerformance);
                rate *= read() ?? 1;
            }
            return rate;
        }

        internal double ReliefFraction(int index, double fraction) => fraction *
            (Traits.HasLiveNeedRelief ? Traits.Relief(index, ReadLiveContext()) : Traits.Relief(index));

        internal double FieldDrain(int index, double seconds)
        {
            var context = ReadLiveContext();
            ref readonly var range = ref routine.Needs[index];
            return seconds * Math.Max(0, DrainRate(index, true, Traits.HasLiveNeedProgress, in context)) /
                (range.Maximum - range.Minimum);
        }

        internal int FieldServingCount(int index, double servingRelief, double secondsAway)
        {
            double relief = ReliefFraction(index, servingRelief);
            if (!(relief > 0) || !double.IsFinite(relief)) return 0;
            double current = SatisfactionFraction(index);
            double deficit = .45 + FieldDrain(index, secondsAway) - current;
            if (!(deficit > 0) || !double.IsFinite(deficit)) return 0;
            // A serving starts at <= .5. Account for relief clipped by the maximum,
            // including the first serving when the worker is already below that band.
            double first = Math.Min(relief, 1 - Math.Min(current, .5));
            double count = deficit <= first ? 1 : 1 + Math.Ceiling((deficit - first) / Math.Min(relief, .5));
            return count <= int.MaxValue ? (int)count : 0;
        }

        internal void Expend(int index, double fraction)
        {
            ref readonly var range = ref routine.Needs[index];
            SetValue(index, Math.Max(range.Minimum, values[index] - fraction * (range.Maximum - range.Minimum)));
        }

        private void SetValue(int index, double value)
        {
            ref readonly var range = ref routine.Needs[index];
            Comfort += range.ComfortAt(value) - range.ComfortAt(values[index]);
            values[index] = value;
        }

        internal SavedResidentNeed[] Capture()
        {
            var rows = new SavedResidentNeed[values.Length];
            var ranges = routine.Needs;
            for (int i = 0; i < rows.Length; i++)
                rows[i] = new SavedResidentNeed { id = ranges[i].Id, value = values[i] };
            return rows;
        }

        internal void Restore(SavedResidentNeed[] rows, bool legacyDeficits)
        {
            if (rows == null) throw new ArgumentException("Missing resident needs.");
            var ranges = routine.Needs;
            var seen = new bool[values.Length];
            foreach (var row in rows)
            {
                if (row == null || !routine.TryFindNeed(row.id, out int index) || seen[index] ||
                    !(row.value >= ranges[index].Minimum && row.value <= ranges[index].Maximum))
                    throw new ArgumentException("Unknown, repeated, or out-of-range resident need: " + row?.id);
                seen[index] = true;
                ref readonly var range = ref ranges[index];
                SetValue(index, legacyDeficits ? range.Minimum + (range.Maximum - row.value) : row.value);
            }
        }
    }
}
