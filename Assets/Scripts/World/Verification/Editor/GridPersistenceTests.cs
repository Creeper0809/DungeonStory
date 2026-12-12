using System;
using System.IO;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class GridPersistenceTests
    {
        private static GridWorld Fixture()
        {
            var world = new GridWorld(6, 4, new CellData(TerrainKind.Ground, CellArea.Interior), new[] { new GasDefinition("gas.mist", .3f, 0) });
            for (int x = 0; x < 6; x++) Edge(x, 4, BoundaryAxis.Horizontal, BoundaryKind.Roof);
            for (int y = 0; y < 4; y++) { Edge(0, y, BoundaryAxis.Vertical, BoundaryKind.Wall); Edge(6, y, BoundaryAxis.Vertical, BoundaryKind.Wall); Edge(3, y, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor); }
            Edge(5, 3, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            var block = new Footprint(new[] { new CellCoord(0, 0) }, OccupancyLayer.Structure, providesSupport: true, blocksMovement: true);
            Assert.That(world.TryPlace(new PlacementRequest("base", new CellCoord(0, 0), block), out _, out _), Is.True);
            Assert.That(world.TryPlace(new PlacementRequest("top", new CellCoord(0, 1), block), out _, out _), Is.True);
            Assert.That(world.TryAddTraversalLink(new TraversalLink("portal", new CellCoord(2, 0), new CellCoord(5, 3), TraversalKind.Portal, 100), out _), Is.True);
            world.Tick(3.4, Inputs()); return world;
            void Edge(int x, int y, BoundaryAxis axis, BoundaryKind kind)
            { Assert.That(world.TryChangeBoundary(new BoundaryCoord(x, y, axis), new CellBoundary(kind), out _, out _), Is.True); }
        }
        private static EnvironmentStepInputs Inputs() => new EnvironmentStepInputs(-10, 60, new[] {
            new EnvironmentSource(new CellCoord(1, 0), EnvironmentChannels.Temperature, 25),
            new EnvironmentSource(new CellCoord(4, 0), EnvironmentChannels.Smoke, 13.2f),
            new EnvironmentSource(new CellCoord(4, 0), "gas.mist", 9),
            new EnvironmentSource(new CellCoord(1, 0), EnvironmentChannels.Light, 90) });
        private static GridWorldSaveData Clone(GridWorldSaveData data) => JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(data));
        [Test] public static void RoundTripPreservesGameplayAndRebuildsDerivedState()
        {
            var original = Fixture(); var data = Clone(GridWorldPersistence.Capture(original));
            Array.Reverse(data.placements);
            Assert.That(GridWorldPersistence.TryCreateWorld(data, out var restored, out var error), Is.True, error);
            Assert.That(restored.Grid.Placements.Count, Is.EqualTo(2)); Assert.That(restored.Navigation.Links.Count, Is.EqualTo(1));
            Assert.That(restored.TryRemove("base", out _, out var failure), Is.False); Assert.That(failure, Is.EqualTo(GridFailure.WouldRemoveSupport));
            Assert.That(restored.Navigation.FindPath(new CellCoord(2, 0), new CellCoord(5, 3), new TraversalPolicy()).Status, Is.EqualTo(PathStatus.Success));
            for (int y = 0; y < 4; y++) for (int x = 0; x < 6; x++)
            {
                var cell = new CellCoord(x, y);
                original.Environment.TrySample(cell, out var before); restored.Environment.TrySample(cell, out var after);
                Assert.That(after.Temperature, Is.EqualTo(before.Temperature).Within(.051));
                foreach (string channel in new[] { EnvironmentChannels.Smoke, "gas.mist" })
                {
                    original.Environment.Query.TryGetValue(channel, cell, out float a); restored.Environment.Query.TryGetValue(channel, cell, out float b);
                    Assert.That(b, Is.EqualTo(a).Within(.501));
                }
            }
            Assert.That(restored.Environment.GetPendingSeconds("room-temperature"), Is.Zero);
            restored.Environment.TrySample(new CellCoord(1, 0), out var initial);
            restored.Tick(2, Inputs()); restored.Environment.TrySample(new CellCoord(1, 0), out var continued);
            Assert.That(continued.Temperature, Is.GreaterThan(initial.Temperature)); Assert.That(continued.Light, Is.GreaterThan(20));
            Assert.That(restored.TryRemove("top", out _, out _), Is.True); Assert.That(restored.TryRemove("base", out _, out _), Is.True);
            // Another valid layout, including blocked/exterior/water cells.
            var other = GridWorldPersistence.Capture(new GridWorld(2, 2, new CellData(TerrainKind.ShallowWater, CellArea.Exterior)));
            Assert.That(GridWorldPersistence.TryCreateWorld(Clone(other), out var second, out error), Is.True, error);
            Assert.That(second.Grid.TryGetCell(new CellCoord(1, 1), out var terrain), Is.True);
            Assert.That(terrain.Terrain, Is.EqualTo(TerrainKind.ShallowWater)); Assert.That(second.Rooms.IsExterior(new CellCoord(1, 1)), Is.True);
        }
        [Test] public static void MalformedCandidatesAreRejectedWithoutChangingLiveWorld()
        {
            var live = Fixture(); var saved = GridWorldPersistence.Capture(live); long revision = live.Grid.Revision;
            Reject(d => d.version = 99); Reject(d => d.width++); Reject(d => d.cells[0] = 99999);
            Reject(d => d.placements[1].id = d.placements[0].id); Reject(d => d.placements[0].origin.x = 999);
            Reject(d => d.vertical[0] = 99); Reject(d => d.environment = null);
            Reject(d => d.environment[1].id = d.environment[0].id); Reject(d => d.environment[0].payload = "{}");
            Reject(d => d.links[0].to.x = 99); Reject(d => d.gases[1].channel = d.gases[0].channel);
            Assert.That(live.Grid.Revision, Is.EqualTo(revision)); Assert.That(live.Grid.Placements.Count, Is.EqualTo(2));
            void Reject(Action<GridWorldSaveData> change)
            {
                var candidate = Clone(saved); change(candidate);
                Assert.That(GridWorldPersistence.TryCreateWorld(candidate, out var result, out var error), Is.False);
                Assert.That(result, Is.Null); Assert.That(error, Is.Not.Empty);
            }
        }
        [Test] public static void CustomModulesRequireAnExplicitSaveContractAndRegistration()
        {
            var world = Fixture(); world.RegisterEnvironmentModule(new Noise());
            var data = GridWorldPersistence.Capture(world);
            Assert.That(GridWorldPersistence.TryCreateWorld(Clone(data), out _, out _), Is.False);
            Assert.That(GridWorldPersistence.TryCreateWorld(Clone(data), out var restored, out var error, _ => new Noise()), Is.True, error);
            Assert.That(restored.Environment.Query.TryGetValue("noise", new CellCoord(0, 0), out float value), Is.True); Assert.That(value, Is.EqualTo(7));
            world.RegisterEnvironmentModule(new Unsaved()); Assert.Throws<InvalidOperationException>(() => GridWorldPersistence.Capture(world));
        }
        internal sealed class Noise : IEnvironmentModule, IEnvironmentCheckpoint
        {
            public int Value = 7;
            public string Id => "noise"; public IReadOnlyList<EnvironmentChannelDefinition> Channels => new[] {
                new EnvironmentChannelDefinition("noise", "Noise", "", 0, 100, overlayColor: new UnityEngine.Color32(120, 90, 80, 255)) };
            public double StepSeconds => 1;
            public void ValidateSource(EnvironmentSource source) { } public void Accumulate(double seconds, EnvironmentStepInputs inputs) { }
            public void Step(double seconds) { } public void TopologyChanged(GridChange change, RoomChange roomChange) { }
            public BoundaryImpact TopologyDependencies => BoundaryImpact.None;
            public long GetChannelRevision(string channel) => 0;
            public bool TrySample(string channel, CellCoord cell, out float value) { value = Value; return channel == "noise"; }
            public string CaptureCheckpoint() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            public void RestoreCheckpoint(string payload) { Value = int.Parse(payload, System.Globalization.CultureInfo.InvariantCulture); }
        }
        private sealed class Unsaved : IEnvironmentModule
        {
            public string Id => "unsaved"; public IReadOnlyList<EnvironmentChannelDefinition> Channels => new[] { new EnvironmentChannelDefinition("unsaved", "Noise", "", 0, 100) }; public double StepSeconds => 1;
            public void ValidateSource(EnvironmentSource source) { } public void Accumulate(double seconds, EnvironmentStepInputs inputs) { }
            public void Step(double seconds) { } public void TopologyChanged(GridChange change, RoomChange roomChange) { }
            public BoundaryImpact TopologyDependencies => BoundaryImpact.None;
            public long GetChannelRevision(string channel) => 0;
            public bool TrySample(string channel, CellCoord cell, out float value) { value = 0; return true; }
        }
        [Test] public static void FilesRoundTripReplaceAndRejectDamage()
        {
            string path = Path.Combine(Path.GetTempPath(), "grid-save-" + Guid.NewGuid().ToString("N") + ".gz");
            try
            {
                var data = new GridSandboxSaveData { version = 1, world = GridWorldPersistence.Capture(Fixture()), speed = 3 };
                GridSandboxSaveFile.Write(path, data); Assert.That(GridSandboxSaveFile.Read(path).speed, Is.EqualTo(3));
                data.speed = 4; GridSandboxSaveFile.Write(path, data); Assert.That(GridSandboxSaveFile.Read(path).speed, Is.EqualTo(4));
                using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                    Assert.Throws<IOException>(() => GridSandboxSaveFile.Write(path, data));
                Assert.That(GridSandboxSaveFile.Read(path).speed, Is.EqualTo(4), "A failed replace keeps the existing save.");
                data.version = 999; Assert.Throws<ArgumentException>(() => GridSandboxSaveFile.Write(path, data));
                Assert.That(GridSandboxSaveFile.Read(path).speed, Is.EqualTo(4));
                File.WriteAllText(path, "broken"); Assert.Catch<IOException>(() => GridSandboxSaveFile.Read(path));
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }
    }
}
