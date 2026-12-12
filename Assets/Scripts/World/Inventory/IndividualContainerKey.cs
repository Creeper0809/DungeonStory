using System;

namespace DungeonStory.World.Inventory
{
    public static class IndividualContainerKey
    {
        public static bool TryReadCharacter(string container, out string actor)
        {
            const string prefix = "character:";
            actor = container != null && container.StartsWith(prefix, StringComparison.Ordinal) ? container.Substring(prefix.Length) : null;
            return !string.IsNullOrWhiteSpace(actor);
        }
        public static bool TryReadFacility(string container, out string facility)
        {
            const string prefix = "facility:";
            facility = container != null && container.StartsWith(prefix, StringComparison.Ordinal) ? container.Substring(prefix.Length) : null;
            return !string.IsNullOrWhiteSpace(facility);
        }
        private static string Key(string prefix, string id) => !string.IsNullOrWhiteSpace(id)
            ? prefix + id : throw new ArgumentException("A physical owner needs an identity.");
        public static string Character(string id) => Key("character:", id);
        public static string Facility(string id) => Key("facility:", id);
    }
}
