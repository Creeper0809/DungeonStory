using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Fire;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    // Contact danger is a live projection of fire state, independent of environment steps.
    internal sealed class FireExposureField : IEnvironmentDerivedModule
    {
        private readonly IFireQuery fires;
        public string Id => "fire-exposure";
        public IReadOnlyList<EnvironmentChannelDefinition> Channels { get; } = Array.AsReadOnly(new[]
        {
            new EnvironmentChannelDefinition(EnvironmentChannels.Flame, "Flame", "hp/s", 0, float.MaxValue,
                EnvironmentChannelScope.Derived)
        });
        public BoundaryImpact TopologyDependencies => BoundaryImpact.None;
        public double StepSeconds => 1;

        internal FireExposureField(IFireQuery fires)
            => this.fires = fires ?? throw new ArgumentNullException(nameof(fires));

        public long GetChannelRevision(string channel) => fires.ExposureRevision;
        public void ValidateSource(EnvironmentSource source)
            => throw new ArgumentException("Flame exposure is derived from active fires and cannot accept sources.", nameof(source));
        public void Accumulate(double seconds, EnvironmentStepInputs inputs) { }
        public void Step(double seconds) { }
        public void TopologyChanged(GridChange change, RoomChange roomChange) { }

        public bool TrySample(string channel, CellCoord cell, out float value)
        {
            value = 0;
            if (channel != EnvironmentChannels.Flame) return false;
            if (fires.TryReadExposure(cell, out var exposure)) value = (float)exposure.DamagePerSecond;
            return true;
        }
    }
}
