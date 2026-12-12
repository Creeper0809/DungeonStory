namespace DungeonStory.World.Content
{
    public sealed partial class WorldContentCatalogSO
    {
        public bool TryReadCropVisual(string crop, string stage, out WorldSymbolProfileSO appearance, out UnityEngine.Vector2 size)
        {
            if (cultivation) return cultivation.TryReadVisual(crop, stage, out appearance, out size);
            appearance = null; size = default; return false;
        }
        public WorldSymbolProfileSO FindItemAppearance(string id)
        {
            foreach (var item in items)
                if (item && item.Id == id) return item.Appearance;
            return null;
        }

        public WorldSymbolProfileSO FindHarvestAppearance(string id)
        {
            foreach (var source in harvestSources)
                if (source && source.Id == id) return source.Appearance;
            return null;
        }
        public string HarvestDisplayName(string id)
        {
            foreach (var source in harvestSources)
                if (source && source.Id == id) return source.DisplayName;
            throw new System.ArgumentException("Unregistered harvest source: " + id);
        }
    }
}
