using System;

namespace DungeonStory.World.PatronJourneys
{
    public sealed class PatronRouteDefinition
    {
        public string Id { get; }
        public string Label { get; }
        public string HomeSite { get; }
        public string Origin { get; }
        public string PartyDefinition { get; }
        public double Interval { get; }
        public int PartySize { get; }
        public int Wallet { get; }
        public int MaxItems { get; }
        public int MaxActiveParties { get; }
        public double AdmissionWaitSeconds { get; }
        public PatronRouteDefinition(string id, string label, string homeSite, string origin, string partyDefinition,
            double interval, int partySize, int wallet, int maxItems, int maxActiveParties, double admissionWaitSeconds)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(homeSite) ||
                string.IsNullOrWhiteSpace(origin) || string.IsNullOrWhiteSpace(partyDefinition) || !double.IsFinite(interval) || interval <= 0 ||
                partySize < 1 || wallet < 0 || maxItems < 1 || maxActiveParties < 1 || !double.IsFinite(admissionWaitSeconds) || admissionWaitSeconds <= 0)
                throw new ArgumentException("Invalid patron route: " + id);
            Id = id; Label = label; HomeSite = homeSite; Origin = origin; PartyDefinition = partyDefinition;
            Interval = interval; PartySize = partySize; Wallet = wallet; MaxItems = maxItems;
            MaxActiveParties = maxActiveParties; AdmissionWaitSeconds = admissionWaitSeconds;
        }
    }
}
