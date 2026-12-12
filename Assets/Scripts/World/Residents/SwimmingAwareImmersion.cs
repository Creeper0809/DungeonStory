using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Residents
{
    internal sealed class SwimmingAwareImmersion : HighEnvironmentalExposure
    {
        internal SwimmingAwareImmersion(string channel, float danger, float safe) : base(channel, danger, safe, true) { }
        internal override bool IsDangerousFor(EnvironmentQuery environment, CellCoord cell, string actor, IResidentSwimming swimming) =>
            !(actor != null && swimming?.CanSwimAt(actor, cell) == true) && IsDangerous(environment, cell);
    }
}
