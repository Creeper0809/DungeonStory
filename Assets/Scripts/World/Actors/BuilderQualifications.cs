using System;
using System.Collections.Generic;

namespace DungeonStory.World.Construction
{
    public sealed class BuilderQualifications
    {
        public static readonly BuilderQualifications None = new BuilderQualifications();
        private readonly HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
        public IReadOnlyList<string> Ids { get; }
        public BuilderQualifications(IReadOnlyList<string> ids = null)
        {
            int count = ids?.Count ?? 0;
            var copy = new List<string>(count);
            for (int i = 0; i < count; i++)
            {
                string id = ids[i];
                if (string.IsNullOrWhiteSpace(id) || !this.ids.Add(id))
                    throw new ArgumentException("Missing or duplicate construction qualification.");
                copy.Add(id);
            }
            Ids = copy.AsReadOnly();
        }
        public bool Includes(string id) => ids.Contains(id);
    }
}
