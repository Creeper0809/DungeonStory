using System;
using System.Diagnostics;

namespace DungeonStory.World.Loading
{
    // Build metadata only. Each domain owns its cold, latency-sensitive code paths.
    [Conditional("ENABLE_MONO")]
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
    public sealed class PrepareOnWorldLoadAttribute : Attribute
    {
        private readonly string[] entries;
        public PrepareOnWorldLoadAttribute(params string[] methods) => entries = (string[])methods.Clone();

        public bool Includes(string method)
        {
            if (string.IsNullOrEmpty(method)) return false;
            if (method.StartsWith("get_", StringComparison.Ordinal)) method = method.Substring(4);
            else if (method[0] == '<')
            {
                // A C# local function gets its own body, e.g. <SearchRoutes>g__Relax|40_1.
                int end = method.IndexOf(">g__", StringComparison.Ordinal);
                if (end > 1) method = method.Substring(1, end - 1);
            }
            return Array.IndexOf(entries, method) >= 0;
        }
    }
}
