using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class EnvironmentCapabilityTests
    {
        private const string GasChannel = "gas.contract.extension";
        private const string DerivedChannel = "contract.extension.derived";
        private const string PlainChannel = "contract.extension.plain";

        [Test]
        public static void Verify()
        {
            var builtIn = new GasDefinition(EnvironmentChannels.Smoke, 0, 1);
            var world = new WorldGridSimulation(2, 1,
                new CellData(TerrainKind.Ground, CellArea.Interior), new[] { builtIn });
            world.RegisterEnvironmentModule(new GasProbe(GasChannel, 1));
            world.RegisterEnvironmentModule(new Probe(PlainChannel));
            var environment = world.Environment;

            // The first registered gas catalog remains the compatibility catalog.
            Assert.That(environment.GasDefinitions.Count, Is.EqualTo(1));
            Assert.That(environment.GasDefinitions[0], Is.SameAs(builtIn));
            Assert.That(environment.Query.HasActiveGas(GasChannel), Is.True);
            Assert.That(environment.Query.HasActiveGas(DerivedChannel), Is.False);
            Assert.That(environment.Query.HasActiveGas(PlainChannel), Is.False);
            Assert.That(environment.Query.HasActiveGas(null), Is.False);
            Assert.That(environment.Query.HasActiveGas("unregistered"), Is.False);

            const string inactiveGas = "gas.contract.inactive";
            world.RegisterEnvironmentModule(new GasProbe(inactiveGas, 0, "contract.inactive.derived"));
            Assert.That(environment.Query.HasActiveGas(inactiveGas), Is.False);

            // Outdoor input uses species membership, independently of current activity.
            Assert.DoesNotThrow(() => environment.ValidateStep(.25, Outdoor(GasChannel)));
            Assert.DoesNotThrow(() => environment.ValidateStep(.25, Outdoor(inactiveGas)));
            Assert.Throws<ArgumentException>(() => environment.ValidateStep(.25, Outdoor(DerivedChannel)));
            Assert.Throws<ArgumentException>(() => environment.ValidateStep(.25, Outdoor(PlainChannel)));
            Assert.Throws<ArgumentException>(() => environment.ValidateStep(.25, Outdoor("unregistered")));
            Assert.That(environment.IsFaulted, Is.False);
        }

        private static EnvironmentStepInputs Outdoor(string channel) =>
            new EnvironmentStepInputs(20, 60, outdoorGases: new[] { new OutdoorGas(channel, 10) });

        private class Probe : IEnvironmentModule
        {
            public string Id { get; }
            public IReadOnlyList<EnvironmentChannelDefinition> Channels { get; }
            public BoundaryImpact TopologyDependencies => BoundaryImpact.None;
            public double StepSeconds => .25;
            internal Probe(string channel, params EnvironmentChannelDefinition[] extra)
            {
                Id = channel;
                var channels = new List<EnvironmentChannelDefinition>
                {
                    new EnvironmentChannelDefinition(channel, channel, "", 0, 100)
                };
                channels.AddRange(extra);
                Channels = channels.AsReadOnly();
            }
            public long GetChannelRevision(string channel) => 0;
            public void ValidateSource(EnvironmentSource source) { }
            public void Accumulate(double seconds, EnvironmentStepInputs inputs) { }
            public void Step(double seconds) { }
            public void TopologyChanged(GridChange change, RoomChange roomChange) { }
            public bool TrySample(string channel, CellCoord cell, out float value)
            { value = 0; return false; }
        }

        private sealed class GasProbe : Probe, IGasFieldReader
        {
            private readonly string species;
            private readonly int activeCells;
            public IReadOnlyList<GasDefinition> Definitions { get; }
            internal GasProbe(string channel, int activeCells, string derived = DerivedChannel)
                : base(channel, new EnvironmentChannelDefinition(derived, derived, "", 0, 100,
                    EnvironmentChannelScope.Derived))
            {
                species = channel;
                this.activeCells = activeCells;
                Definitions = Array.AsReadOnly(new[] { new GasDefinition(channel, 0, 0) });
            }
            public bool HasSpecies(string channel) => channel == species;
            public int GetActiveCellCount(string channel)
            {
                if (!HasSpecies(channel)) throw new ArgumentException("Not a gas species.", nameof(channel));
                return activeCells;
            }
        }
    }
}
