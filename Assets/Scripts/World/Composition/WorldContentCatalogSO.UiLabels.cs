namespace DungeonStory.World.Content
{
    public sealed partial class WorldContentCatalogSO
    {
        public bool TryReadConstructionLabel(string id, out string label, out string category)
        {
            foreach (var facility in facilities)
                if (facility && facility.Id == id && facility.ShowInBuildMenu)
                { label = facility.DisplayName; category = facility.BuildCategory; return true; }
            label = category = null;
            return false;
        }

        public bool TryReadFacilityLabel(string id, out string label, out string category)
        {
            foreach (var facility in facilities)
                if (facility && facility.Id == id)
                { label = facility.DisplayName; category = facility.BuildCategory; return true; }
            label = category = null;
            return false;
        }

        public string NeedDisplayName(string id) => residentRoutine ? residentRoutine.NeedDisplayName(id) : id;
        public bool ShowInNeeds(string id) => !residentRoutine || residentRoutine.ShowInNeeds(id);
        public string DungeonDisplayName(string id)
        {
            string settlement = worldMapGeneration ? worldMapGeneration.PatronOriginDisplayName(id) : null;
            if (settlement != null) return settlement;
            foreach (var origin in dungeonOrigins)
                if (origin && origin.Id == id) return origin.DisplayName;
            return "알 수 없는 거점";
        }
    }
}
