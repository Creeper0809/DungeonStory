using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Fire;
using DungeonStory.World.Fire.Work;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private readonly FireSimulation fire;
        private readonly FirefightingWork fireWork;
        private readonly IFireResponse fireResponse;
        private (double damagePerSecond, double burningSeconds) ReadFlameExposure(CellCoord cell) =>
            fire.Query.TryReadExposure(cell, out var exposure) ? (exposure.DamagePerSecond, exposure.BurningSeconds) : default;
        // Water is consumed by the caller only after suppression succeeds. Cooling follows that result.
        private sealed class BodyCoolingResponse : IFireResponse
        {
            private readonly GridWorld world;
            internal BodyCoolingResponse(GridWorld world) => this.world = world;
            public bool TrySuppress(string id, long generation, double units)
            {
                if (!world.fire.Query.TryRead(id, out var before) || !world.fire.Response.TrySuppress(id, generation, units)) return false;
                world.fire.Query.TryRead(id, out var after);
                double removed = Math.Clamp((before.Intensity - after.Intensity) / before.Intensity, 0, 1);
                if (removed > 0)
                    foreach (var actor in world.actors.Members)
                        if (!actor.OnExpedition && actor.Cell == before.Cell) world.actors.TrySuppressBurning(actor.Id, removed);
                return true;
            }
        }
        public IFireQuery Fire => fire.Query;
        internal void ConfigureFireResponse(FireWorkDefinition definition) => fireWork.Configure(definition);
        public bool TryIgnite(string facility, double exposure) => !ticking && !placements.IsNotifying && fire.Ignition.TryExpose(facility, exposure);
        private bool CanSpreadFire(CellCoord from, CellCoord to)
        {
            if (!Grid.Contains(to)) return false;
            var edge = from.X == to.X ? new BoundaryCoord(from.X, Math.Max(from.Y, to.Y), BoundaryAxis.Horizontal) :
                new BoundaryCoord(Math.Max(from.X, to.X), from.Y, BoundaryAxis.Vertical);
            return !Grid.GetBoundary(edge).IsSolid;
        }
        private readonly EnvironmentEmission[] fireEmissions = new EnvironmentEmission[2];
        private readonly EnvironmentEmission[] fireHeat = new EnvironmentEmission[1];
        private void EmitFire(CellCoord cell, float heat, string gasChannel, float gasAmount)
        {
            var thermal = new EnvironmentEmission(EnvironmentChannels.Temperature, cell, heat);
            if (gasAmount > 0)
            {
                fireEmissions[0] = thermal;
                fireEmissions[1] = new EnvironmentEmission(gasChannel, cell, gasAmount);
                Environment.Emissions.Deposit(fireEmissions);
            }
            else { fireHeat[0] = thermal; Environment.Emissions.Deposit(fireHeat); }
        }
    }
}
