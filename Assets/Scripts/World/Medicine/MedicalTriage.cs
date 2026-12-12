using System;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Medicine
{
    public static class MedicalTriage
    {
        public static int ComparePatients(BodyVitals first, string firstId, BodyVitals second, string secondId)
        {
            int rank = first.IsConscious.CompareTo(second.IsConscious);
            if (rank == 0) rank = second.BloodLoss.CompareTo(first.BloodLoss);
            if (rank == 0) rank = first.Consciousness.CompareTo(second.Consciousness);
            return rank != 0 ? rank : string.CompareOrdinal(firstId, secondId);
        }
    }

    public readonly struct BedsideIntakePriority : IComparable<BedsideIntakePriority>
    {
        private readonly string patient;
        public string Item { get; }
        private readonly double urgency;

        public BedsideIntakePriority(string patient, string item, double urgency)
        { this.patient = patient; Item = item; this.urgency = urgency; }

        public int CompareTo(BedsideIntakePriority other)
        {
            int rank = other.urgency.CompareTo(urgency);
            if (rank != 0) return rank;
            rank = string.CompareOrdinal(patient, other.patient);
            return rank != 0 ? rank : string.CompareOrdinal(Item, other.Item);
        }
    }
}
