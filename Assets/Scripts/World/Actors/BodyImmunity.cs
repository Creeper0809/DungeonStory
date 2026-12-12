using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public readonly struct BodyImmunitySnapshot
    {
        public string Pathogen { get; }
        public string Label { get; }
        public double Protection { get; }
        public double VaccineProgress { get; }
        public double Exposure { get; }
        internal BodyImmunitySnapshot(string pathogen, string label, double protection, double progress, double exposure)
        { Pathogen = pathogen; Label = label; Protection = protection; VaccineProgress = progress; Exposure = exposure; }
    }
    [Serializable] public sealed class SavedBodyImmunity
    {
        public string pathogen, vaccine;
        public double protection, exposure, vaccineWork, vaccineStart;
    }
    // Antigen-specific memory never increases the body's general immune aggression.
    internal sealed class BodyImmunity
    {
        private sealed class Memory
        {
            internal readonly BodyPathogenRule Rule;
            internal BodyVaccineRule Vaccine;
            internal double Protection, Exposure, VaccineWork, VaccineStart;
            internal Memory(BodyPathogenRule rule) { Rule = rule; }
        }
        private readonly BodyHealthProfile profile;
        private readonly List<Memory> memories = new();
        internal BodyImmunity(BodyHealthProfile profile) { this.profile = profile; }
        internal bool Active => memories.Count != 0;
        internal bool HasWork
        {
            get
            {
                foreach (var state in memories)
                    if (state.Vaccine != null || state.Exposure > 0 && state.Rule.DoseClearance > 0 || state.Protection > 0 && state.Rule.MemoryDecay > 0) return true;
                return false;
            }
        }
        private Memory Find(string pathogen)
        { foreach (var memory in memories) if (memory.Rule.Illness == pathogen) return memory; return null; }
        private Memory Require(string pathogen)
        {
            var state = Find(pathogen);
            if (state != null) return state;
            var rule = profile?.Pathogen(pathogen) ?? throw new ArgumentException("Unregistered pathogen: " + pathogen);
            memories.Add(state = new Memory(rule)); return state;
        }
        internal bool CanVaccinate(BodyVaccineRule vaccine)
        {
            var state = Find(vaccine.Pathogen);
            return state == null || state.Vaccine == null && state.Protection + 1e-6 < vaccine.Protection;
        }
        internal void Vaccinate(BodyVaccineRule vaccine)
        {
            var state = Require(vaccine.Pathogen);
            state.Vaccine = vaccine; state.VaccineStart = state.Protection; state.VaccineWork = 0;
        }
        internal bool Expose(string pathogen, double dose, double immuneResponse)
        {
            var state = Require(pathogen);
            // Low immune response both slows recovery and increases effective exposure; memory remains specific.
            state.Exposure += dose * (1 - state.Protection) / Math.Max(.05, immuneResponse);
            if (state.Exposure < state.Rule.InfectiousDose) return false;
            state.Exposure = 0; return true;
        }
        internal void Recovered(string pathogen)
        { var state = Require(pathogen); state.Exposure = 0; state.Protection = Math.Max(state.Protection, state.Rule.MemoryGain); }
        internal void Advance(double seconds, double immuneResponse, string actor, Action<string,string> record)
        {
            for (int i = memories.Count - 1; i >= 0; i--)
            {
                var state = memories[i];
                state.Exposure = Math.Max(0, state.Exposure - state.Rule.DoseClearance * immuneResponse * seconds);
                if (state.Vaccine != null)
                {
                    var vaccine = state.Vaccine;
                    double untilFormation = immuneResponse > 0 ? (vaccine.FormationSeconds - state.VaccineWork) / immuneResponse : double.PositiveInfinity;
                    state.VaccineWork = Math.Min(vaccine.FormationSeconds, state.VaccineWork + seconds * immuneResponse);
                    state.Protection = Math.Max(state.Protection, state.VaccineStart + (vaccine.Protection - state.VaccineStart) * state.VaccineWork / vaccine.FormationSeconds);
                    if (state.VaccineWork >= vaccine.FormationSeconds)
                    {
                        state.Vaccine = null; state.VaccineWork = 0; state.VaccineStart = 0;
                        record?.Invoke(actor, vaccine.Label + " 면역 형성");
                        state.Protection = Math.Max(0, state.Protection - state.Rule.MemoryDecay * Math.Max(0, seconds - untilFormation));
                    }
                }
                else state.Protection = Math.Max(0, state.Protection - state.Rule.MemoryDecay * seconds);
                if (state.Vaccine == null && state.Protection == 0 && state.Exposure == 0) memories.RemoveAt(i);
            }
        }
        internal void Collect(BodyPlan plan, List<BodyImmunitySnapshot> destination)
        {
            foreach (var state in memories) destination.Add(new BodyImmunitySnapshot(state.Rule.Illness, plan.Illness(state.Rule.Illness).Label, state.Protection,
                state.Vaccine == null ? 1 : state.VaccineWork / state.Vaccine.FormationSeconds, state.Exposure));
        }
        internal SavedBodyImmunity[] Capture()
        {
            if (!Active) return null;
            var rows = new SavedBodyImmunity[memories.Count];
            for (int i = 0; i < rows.Length; i++)
            {
                var state = memories[i]; rows[i] = new SavedBodyImmunity { pathogen = state.Rule.Illness, vaccine = state.Vaccine?.Id,
                    protection = state.Protection, exposure = state.Exposure, vaccineWork = state.VaccineWork, vaccineStart = state.VaccineStart };
            }
            return rows;
        }
        internal void Restore(SavedBodyImmunity[] rows)
        {
            if (rows == null) return;
            foreach (var row in rows)
            {
                var rule = profile?.Pathogen(row?.pathogen);
                bool hasVaccine = !string.IsNullOrEmpty(row?.vaccine);
                var vaccine = hasVaccine ? profile?.Vaccine(row.vaccine) : null;
                if (rule == null || Find(row.pathogen) != null || !(row.protection >= 0 && row.protection <= 1) ||
                    !(row.exposure >= 0 && row.exposure < rule.InfectiousDose) || !double.IsFinite(row.vaccineWork) ||
                    hasVaccine && (vaccine == null || vaccine.Pathogen != row.pathogen) ||
                    vaccine == null && (row.vaccineWork != 0 || row.vaccineStart != 0) ||
                    vaccine != null && (!(row.vaccineWork >= 0 && row.vaccineWork < vaccine.FormationSeconds) || !(row.vaccineStart >= 0 && row.vaccineStart < vaccine.Protection)))
                    throw new ArgumentException("Invalid saved immunity: " + row?.pathogen);
                memories.Add(new Memory(rule) { Protection = row.protection, Exposure = row.exposure, Vaccine = vaccine, VaccineWork = row.vaccineWork, VaccineStart = row.vaccineStart });
            }
        }
    }
}
