using UnityEditor;

namespace DungeonStory.World.Editor
{
    internal static class UnderwearLayersAuthoring
    {
        // Preserve the established menu/API while applying the current single-item contract.
        [MenuItem("DungeonStory/Art/Separate Underwear Layers")]
        internal static void Install() => UnifiedUnderwearAuthoring.Install();
    }
}
