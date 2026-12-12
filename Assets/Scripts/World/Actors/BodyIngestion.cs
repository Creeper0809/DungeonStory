using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    internal sealed partial class ResidentBody
    {
        // Zero is the legacy/uninitialized representation. Once used, the nonzero PRNG state is saved even without symptoms.
        private uint ingestionRandomState;
        private void RestoreIngestionRandom(long state)
        {
            if (state < 0 || state > uint.MaxValue) throw new ArgumentException("Invalid ingestion random state on " + Id);
            ingestionRandomState = (uint)state;
        }
        private double NextIngestionSample()
        {
            uint state = ingestionRandomState;
            if (state == 0)
            {
                state = 2166136261;
                foreach (char c in Id) state = unchecked((state ^ c) * 16777619);
                if (state == 0) state = 1;
            }
            state ^= state << 13; state ^= state >> 17; state ^= state << 5;
            ingestionRandomState = state;
            return state / 4294967296d;
        }
        internal void AbsorbIngestion(string item, int units, Action<string,string> record)
        {
            AbsorbMedication(item, units, record);
            foreach (var rule in Plan.Illnesses)
            {
                if (rule.IngestedItem != item || Match(rule, -1) != null) continue;
                double chance = 1 - Math.Pow(1 - rule.IngestionProbability, units);
                if (NextIngestionSample() >= chance) continue;
                var state = new Illness { Rule = rule, Slot = -1 };
                (illnesses ??= new List<Illness>()).Add(state);
                if (rule.Incubation == 0) Activate(state, record);
            }
        }
    }
    public sealed partial class ResidentBodySystem
    {
        internal bool TryExposeToIngestion(string actor, string item, int units)
        {
            if (string.IsNullOrWhiteSpace(item) || units <= 0) return false;
            var body = AttachmentBody(actor);
            if (body == null) return false;
            body.AbsorbIngestion(item, units, RecordHealthEvent);
            TrackRecovery(body);
            return true;
        }
    }
    public sealed partial class ActorPopulation
    {
        // Called once inside the successful consumption transaction, using the actual consumed item and quantity.
        public bool TryExposeToIngestion(string actorId, string itemId, int units = 1) =>
            TryFindParticipant(actorId, out _) && Bodies.TryExposeToIngestion(actorId, itemId, units);
    }
}
