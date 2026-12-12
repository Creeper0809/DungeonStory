using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public readonly struct BodyCapacityScale
    {
        internal readonly string Capacity;
        internal readonly double Factor;
        public BodyCapacityScale(string capacity, double factor)
        {
            if (string.IsNullOrWhiteSpace(capacity) || !double.IsFinite(factor) || factor < 1)
                throw new ArgumentException("Invalid implant capacity gain.");
            Capacity = capacity; Factor = factor;
        }
    }

    public readonly struct BodyExposureSymptom
    {
        internal readonly string Capacity;
        internal readonly double Severe, Stop;
        public BodyExposureSymptom(string capacity, double severeFactor, double stopFactor)
        {
            if (string.IsNullOrWhiteSpace(capacity) || !double.IsFinite(severeFactor) || !double.IsFinite(stopFactor) ||
                severeFactor <= 0 || severeFactor > 1 || stopFactor <= 0 || stopFactor > severeFactor)
                throw new ArgumentException("Invalid implant exposure symptom.");
            Capacity = capacity; Severe = severeFactor; Stop = stopFactor;
        }
    }

    public sealed class BodyExposureProfile
    {
        internal readonly string Id, Label;
        internal readonly double Recovery, Warning, WarningReset, Severe, Stop, Unlock, MaximumBoost;
        internal readonly BodyExposureSymptom[] Symptoms;
        public BodyExposureProfile(string id, string label, double recoveryPerSecond, double warning, double warningReset,
            double severe, double stop, double unlock, double maximumBoost, BodyExposureSymptom[] symptoms)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label) || !double.IsFinite(recoveryPerSecond) || recoveryPerSecond <= 0 ||
                !double.IsFinite(stop) || !(stop > severe && severe > warning && warning > warningReset && warningReset >= unlock && unlock >= 0) ||
                !double.IsFinite(maximumBoost) || maximumBoost < 1 || symptoms == null || symptoms.Length == 0)
                throw new ArgumentException("Invalid implant exposure profile: " + id);
            Id = id; Label = label; Recovery = recoveryPerSecond; Warning = warning; WarningReset = warningReset;
            Severe = severe; Stop = stop; Unlock = unlock; MaximumBoost = maximumBoost;
            Symptoms = (BodyExposureSymptom[])symptoms.Clone();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var symptom in Symptoms)
                if (symptom.Capacity == null || !seen.Add(symptom.Capacity)) throw new ArgumentException("Duplicate or empty exposure capacity: " + id);
        }
        internal bool Equivalent(BodyExposureProfile other)
        {
            if (Id != other.Id || Label != other.Label || Recovery != other.Recovery || Warning != other.Warning || WarningReset != other.WarningReset ||
                Severe != other.Severe || Stop != other.Stop || Unlock != other.Unlock || MaximumBoost != other.MaximumBoost || Symptoms.Length != other.Symptoms.Length) return false;
            foreach (var symptom in Symptoms)
            {
                int i = Array.FindIndex(other.Symptoms, s => s.Capacity == symptom.Capacity);
                if (i < 0 || symptom.Severe != other.Symptoms[i].Severe || symptom.Stop != other.Symptoms[i].Stop) return false;
            }
            return true;
        }
        internal double SymptomFactor(BodyExposureSymptom symptom, double burden)
        {
            if (burden <= Warning) return 1;
            if (burden <= Severe) return 1 + (symptom.Severe - 1) * (burden - Warning) / (Severe - Warning);
            return symptom.Severe + (symptom.Stop - symptom.Severe) * Math.Min(1, (burden - Severe) / (Stop - Severe));
        }
    }

    public sealed class ImplantActivationRule
    {
        internal readonly double MinimumFunction, Rate;
        internal readonly BodyExposureProfile Profile;
        internal readonly BodyCapacityScale[] Effects;
        public ImplantActivationRule(double minimumHostFunction, double burdenPerSecond, BodyExposureProfile profile, BodyCapacityScale[] effects)
        {
            if (!double.IsFinite(minimumHostFunction) || minimumHostFunction <= 0 || minimumHostFunction > 1 ||
                !double.IsFinite(burdenPerSecond) || burdenPerSecond <= 0 || profile == null || effects == null || effects.Length == 0)
                throw new ArgumentException("Invalid implant activation.");
            MinimumFunction = minimumHostFunction; Rate = burdenPerSecond; Profile = profile;
            Effects = (BodyCapacityScale[])effects.Clone();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var effect in Effects)
                if (effect.Capacity == null || !seen.Add(effect.Capacity))
                    throw new ArgumentException("Invalid or repeated implant activation capacity.");
        }
        internal void Validate(BodyPlan plan)
        {
            foreach (var effect in Effects)
                if (plan.FindCapacity(effect.Capacity) < 0) throw new ArgumentException("Unknown implant capacity: " + effect.Capacity);
            foreach (var symptom in Profile.Symptoms)
                if (plan.FindCapacity(symptom.Capacity) < 0) throw new ArgumentException("Unknown exposure capacity: " + symptom.Capacity);
        }
    }
}
