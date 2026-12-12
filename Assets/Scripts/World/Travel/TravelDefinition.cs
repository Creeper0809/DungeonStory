using System;

namespace DungeonStory.World.Travel
{
    public sealed class TravelProfile
    {
        public string Id { get; }
        public bool CanAssist => canAssist;
        public double Speed { get; }
        private readonly bool canAssist;
        private readonly double escortBurden;
        public TravelProfile(string id, double speed, bool canAssist = false, double escortBurden = .25)
        {
            TravelValidation.Text(id, nameof(id)); TravelValidation.Positive(speed, nameof(speed));
            Id = id; Speed = speed;
            if (!double.IsFinite(escortBurden) || escortBurden < 0) throw new ArgumentOutOfRangeException(nameof(escortBurden));
            this.canAssist = canAssist; this.escortBurden = escortBurden;
        }
        internal double Pace(double slowestMobile, int mobile, int assisted) => mobile == 0 || assisted > 0 && !canAssist
            ? 0 : slowestMobile * Speed / (1 + escortBurden * assisted / mobile);
    }

    public sealed class TravelPartyDefinition
    {
        public string Id { get; }
        public string Label { get; }
        public string Faction { get; }
        public TravelProfile Profile { get; }
        public bool PlayerControlled { get; }
        public int PersonalCapacity { get; }
        public TravelPartyDefinition(string id, string label, string faction, TravelProfile profile, bool playerControlled = false, int personalCapacity = 25)
        {
            TravelValidation.Text(id, nameof(id)); TravelValidation.Text(label, nameof(label));
            TravelValidation.Text(faction, nameof(faction));
            if (personalCapacity <= 0) throw new ArgumentOutOfRangeException(nameof(personalCapacity));
            Id = id; Label = label; Faction = faction; Profile = profile ?? throw new ArgumentNullException(nameof(profile));
            PlayerControlled = playerControlled;
            PersonalCapacity = personalCapacity;
        }
    }

    internal static class TravelValidation
    {
        internal static void Text(string value, string name)
        { if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Missing travel " + name); }
        internal static void Positive(double value, string name)
        { if (!double.IsFinite(value) || value <= 0) throw new ArgumentOutOfRangeException(name); }
    }
}
