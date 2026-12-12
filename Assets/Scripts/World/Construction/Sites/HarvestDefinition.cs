namespace DungeonStory.World.Construction
{
    public sealed class HarvestDefinition
    {
        public string Id { get; }
        public string Item { get; }
        public int YieldUnits { get; }
        public double WorkSeconds { get; }
        public string WorkSpeedFormula { get; }
        public bool ExcavatesTerrain { get; }
        public HarvestDefinition(string id, string item, int yieldUnits, double workSeconds, string workSpeedFormula, bool excavatesTerrain = false)
        { Id = id; Item = item; YieldUnits = yieldUnits; WorkSeconds = workSeconds; WorkSpeedFormula = workSpeedFormula; ExcavatesTerrain = excavatesTerrain; }
    }
}
