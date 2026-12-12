#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
using System.Collections.Generic;

namespace DungeonStory.World.Runtime
{
    // Existing setup callers keep their syntax without adding a production GridWorld API.
    public static class WorldEquipmentSetup
    {
        public static bool TryGrantStartingEquipmentForSetup(this GridWorld world, string actor, IReadOnlyList<string> items) =>
            world.ReceiveStartingEquipment(actor, items);
        public static bool TryCreateIndividualItemForSetup(this GridWorld world, string facility, string item, out string instance) =>
            world.TryCreateSetupIndividualItem(facility, item, out instance);
        public static bool TryReceiveCountedPossessionForSetup(this GridWorld world,string actor,string item,int units) =>
            world.TryReceiveSetupCountedPossession(actor,item,units);
    }
}
#endif
