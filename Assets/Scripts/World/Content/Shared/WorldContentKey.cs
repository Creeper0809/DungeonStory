using System;

namespace DungeonStory.World.Content
{
    public static class WorldContentKey
    {
        public static string Require(string id, string owner)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Trim() != id || id[0] == '#')
                throw new ArgumentException($"Invalid stable ID on {owner}.");
            return id;
        }
    }
}
