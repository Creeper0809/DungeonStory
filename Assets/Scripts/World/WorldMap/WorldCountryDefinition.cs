using System;

namespace DungeonStory.World.WorldMap
{
    public sealed class WorldCountryDefinition
    {
        public string Id { get; }
        public string Label { get; }
        public string FactionId { get; }
        public uint TintRGB { get; }
        public WorldCountryDefinition(string id, string label, string factionId, uint tintRGB)
        {
            HexValidation.Text(id, nameof(id)); HexValidation.Text(label, nameof(label));
            HexValidation.Text(factionId, nameof(factionId));
            if (tintRGB > 0xffffff) throw new ArgumentOutOfRangeException(nameof(tintRGB));
            Id = id; Label = label; FactionId = factionId; TintRGB = tintRGB;
        }
    }
}
