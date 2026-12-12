using System;

namespace DungeonStory.World.Travel
{
    public sealed class JourneyOriginDefinition
    {
        public string PartyDefinition { get; }
        public string Site { get; }
        public JourneyOriginDefinition(string partyDefinition, string site)
        {
            if (string.IsNullOrWhiteSpace(partyDefinition) || string.IsNullOrWhiteSpace(site)) throw new ArgumentException("A registered party and origin site are required.");
            PartyDefinition = partyDefinition; Site = site;
        }
    }
}
