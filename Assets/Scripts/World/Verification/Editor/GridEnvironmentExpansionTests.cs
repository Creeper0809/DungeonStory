using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.Persistence;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class GridEnvironmentExpansionTests
    {
        private static BoundaryEdit Edit(int x, int y, BoundaryKind kind, BoundaryAxis axis = BoundaryAxis.Vertical)
            => new BoundaryEdit(new BoundaryCoord(x, y, axis), new CellBoundary(kind));
        internal static void Enclose(GridWorld world)
        {
            var edits = new List<BoundaryEdit>();
            for (int x = 0; x < world.Grid.Width; x++) edits.Add(Edit(x, world.Grid.Height, BoundaryKind.Roof, BoundaryAxis.Horizontal));
            for (int y = 0; y < world.Grid.Height; y++) { edits.Add(Edit(0, y, BoundaryKind.Wall)); edits.Add(Edit(world.Grid.Width, y, BoundaryKind.Wall)); }
            Assert.That(world.TryChangeBoundaries(edits, out _, out var failure), Is.True, failure.ToString());
        }
        internal static GridWorld CompoundWorld(int width = 6, int height = 2)
        {
            var w = new GridWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Interior),
                new[] { new GasDefinition("gas.mist", .4f, 0, "Mist", new Color32(50, 120, 240, 255), halfLifeSeconds: 0) });
            Enclose(w); var edits = new List<BoundaryEdit>();
            for (int y = 0; y < height; y++) edits.Add(Edit(width / 2, y, y == 0 ? BoundaryKind.ClosedDoor : BoundaryKind.Wall));
            Assert.That(w.TryChangeBoundaries(edits, out _, out _), Is.True);
            w.Environment.TryAddDebugValue("gas.mist", new CellCoord(0, 0), 40, out _, out _);
            w.Environment.TryAddDebugValue("gas.mist", new CellCoord(width - 1, 0), 30, out _, out _);
            w.Environment.TryAddDebugValue(EnvironmentChannels.Temperature, new CellCoord(0, 0), 10, out _, out _);
            return w;
        }
        internal static EnvironmentStepInputs CompoundInputs(int width = 6, bool vent = true)
        {
            var sources = new List<EnvironmentSource> {
                new EnvironmentSource(new CellCoord(0, 0), "gas.mist", 6),
                new EnvironmentSource(new CellCoord(width - 1, 0), "gas.mist", 4),
                new EnvironmentSource(new CellCoord(1, 0), EnvironmentChannels.Smoke, 12),
                new EnvironmentSource(new CellCoord(width - 2, 0), EnvironmentChannels.ToxicGas, 8),
                new EnvironmentSource(new CellCoord(0, 0), EnvironmentChannels.Temperature, 12),
                new EnvironmentSource(new CellCoord(width - 1, 0), EnvironmentChannels.Temperature, 6),
                new EnvironmentSource(new CellCoord(1, 0), EnvironmentChannels.Light, 90, 3) };
            if (vent) sources.Add(new EnvironmentSource(new CellCoord(0, 0), EnvironmentChannels.Ventilation, 2));
            return new EnvironmentStepInputs(20, 70, sources);
        }
        private static float Value(GridWorld w, string id, int x, int y = 0)
        { Assert.That(w.Environment.Query.TryGetValue(id, new CellCoord(x, y), out float value), Is.True); return value; }
        private static double Sum(GridWorld w, string id)
        { double total = 0; for (int y = 0; y < w.Grid.Height; y++) for (int x = 0; x < w.Grid.Width; x++) total += Value(w, id, x, y); return total; }

        [Test] public static void BoundaryBatchValidatesFinalSupportAndRejectsWholeFailure()
        {
            var w = new GridWorld(3, 1, new CellData(TerrainKind.Ground, CellArea.Interior)); Enclose(w);
            w.TryChangeBoundary(new BoundaryCoord(1, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall), out _, out _);
            var shape = new Footprint(new[] { new CellCoord(0, 0) }, OccupancyLayer.WallFixture, SupportRequirement.Wall);
            Assert.That(w.TryPlace(new PlacementRequest("fixture", new CellCoord(1, 0), shape), out _, out _), Is.True);
            long gridRevision = w.Grid.Revision, roomRevision = w.Rooms.Revision;
            Assert.That(w.TryChangeBoundaries(new[] { Edit(1, 0, BoundaryKind.Open), Edit(2, 0, BoundaryKind.Wall) }, out var change, out _), Is.True);
            Assert.That(w.Grid.Revision, Is.EqualTo(gridRevision + 1)); Assert.That(w.Rooms.Revision, Is.EqualTo(roomRevision + 1));
            Assert.That(change.Boundaries.Count, Is.EqualTo(2)); Assert.That(w.Grid.Placements.Count, Is.EqualTo(1));
            gridRevision = w.Grid.Revision; roomRevision = w.Rooms.Revision;
            Assert.That(w.TryChangeBoundaries(new[] { Edit(0, 0, BoundaryKind.Open), Edit(99, 0, BoundaryKind.Wall) }, out _, out _), Is.False);
            Assert.That(w.Grid.GetBoundary(new BoundaryCoord(0, 0, BoundaryAxis.Vertical)).Kind, Is.EqualTo(BoundaryKind.Wall));
            Assert.That(w.TryChangeBoundaries(new[] { Edit(2, 0, BoundaryKind.Open), Edit(0, 0, BoundaryKind.Open) }, out _, out var failure), Is.False);
            Assert.That(failure, Is.EqualTo(GridFailure.WouldRemoveSupport));
            Assert.That(w.TryChangeBoundaries(new[] { Edit(2, 0, BoundaryKind.Wall), Edit(2, 0, BoundaryKind.Open) }, out _, out failure), Is.False);
            Assert.That(failure, Is.EqualTo(GridFailure.InvalidRequest));
            Assert.That(w.TryChangeBoundaries(new[] { Edit(2, 0, BoundaryKind.Wall) }, out change, out _), Is.True);
            Assert.That(change.Boundaries.Count, Is.Zero); Assert.That(w.Grid.Revision, Is.EqualTo(gridRevision)); Assert.That(w.Rooms.Revision, Is.EqualTo(roomRevision));
        }
        [Test] public static void DependenciesAndChannelRevisionsAreIndependent()
        {
            var insulated = CompoundWorld();
            var heatOnly = new TopologyObserver("probe.heat", BoundaryImpact.Heat);
            var airOnly = new TopologyObserver("probe.air", BoundaryImpact.Air);
            insulated.RegisterEnvironmentModule(heatOnly); insulated.RegisterEnvironmentModule(airOnly);
            insulated.TryChangeBoundary(new BoundaryCoord(3, 1, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.ClosedDoor), out var thermalChange, out _);
            Assert.That((thermalChange.Impact & BoundaryImpact.Heat) != 0, Is.True);
            Assert.That(heatOnly.Updates, Is.EqualTo(1)); Assert.That(airOnly.Updates, Is.Zero);
            var w = CompoundWorld(); var light = new TopologyObserver("probe.light", BoundaryImpact.Light | BoundaryImpact.Rooms);
            var air = new TopologyObserver("probe.air", BoundaryImpact.Air); w.RegisterEnvironmentModule(light); w.RegisterEnvironmentModule(air);
            long rooms = w.Rooms.Revision;
            Assert.That(w.TryChangeBoundaries(new[] { Edit(3, 0, BoundaryKind.OpenDoor) }, out _, out _), Is.True);
            Assert.That(w.Rooms.Revision, Is.EqualTo(rooms)); Assert.That(light.Updates, Is.Zero); Assert.That(air.Updates, Is.EqualTo(1));
            long smoke = w.Environment.GetChannelRevision(EnvironmentChannels.Smoke), toxic = w.Environment.GetChannelRevision(EnvironmentChannels.ToxicGas);
            w.Environment.TryAddDebugValue(EnvironmentChannels.Temperature, new CellCoord(0, 0), 1, out _, out _);
            Assert.That(w.Environment.GetChannelRevision(EnvironmentChannels.Smoke), Is.EqualTo(smoke));
            w.Environment.TryAddDebugValue(EnvironmentChannels.ToxicGas, new CellCoord(0, 0), 1, out _, out _);
            Assert.That(w.Environment.GetChannelRevision(EnvironmentChannels.Smoke), Is.EqualTo(smoke)); Assert.That(w.Environment.GetChannelRevision(EnvironmentChannels.ToxicGas), Is.GreaterThan(toxic));
            w.Tick(.25, new EnvironmentStepInputs(20, 70));
            Assert.That(w.Environment.GetChannelRevision(EnvironmentChannels.Smoke), Is.EqualTo(smoke), "Empty smoke does not invalidate its view when another gas advances.");
            Assert.That(w.TryChangeBoundaries(new[] { Edit(3, 1, BoundaryKind.Open), Edit(3, 0, BoundaryKind.Open) }, out _, out _), Is.True);
            Assert.That(light.Updates, Is.EqualTo(1)); Assert.That(air.Updates, Is.EqualTo(2));
        }
        [Test] public static void DoorDemolitionSourcesAndVentilationWorkTogether()
        {
            foreach (double frameDelta in new[] { .25, 4.0 / 144 })
            {
                var w = CompoundWorld(); var unvented = CompoundWorld(); double elapsed = 0;
                for (int stage = 0; stage < 3; stage++)
                {
                    var edits = stage == 0 ? Array.Empty<BoundaryEdit>() : stage == 1 ? new[] { Edit(3, 0, BoundaryKind.OpenDoor) }
                        : new[] { Edit(3, 0, BoundaryKind.Open), Edit(3, 1, BoundaryKind.Open) };
                    foreach (var world in new[] { w, unvented }) Assert.That(world.TryChangeBoundaries(edits, out _, out _), Is.True);
                    double remaining = 1;
                    while (remaining > 1e-10)
                    { double delta = Math.Min(frameDelta, remaining); w.Tick(delta, CompoundInputs()); unvented.Tick(delta, CompoundInputs(vent: false)); remaining -= delta; }
                    elapsed++;
                    Assert.That(Sum(unvented, "gas.mist"), Is.EqualTo(70 + 10 * (elapsed - unvented.Environment.GetPendingSeconds("gas"))).Within(.002));
                    Assert.That(Sum(w, "gas.mist"), Is.EqualTo(70 + 8 * (elapsed - w.Environment.GetPendingSeconds("gas"))).Within(.002));
                    Assert.That(w.Environment.IsFaulted, Is.False);
                    Assert.That(Value(w, EnvironmentChannels.Light, 1), Is.GreaterThan(20));
                    if (stage == 0) Assert.That(Value(w, EnvironmentChannels.Smoke, 3), Is.Zero);
                    else Assert.That(Value(w, EnvironmentChannels.Smoke, 3), Is.GreaterThan(0));
                }
                w.Rooms.TryGetRoom(new CellCoord(0, 0), out var left); w.Rooms.TryGetRoom(new CellCoord(5, 0), out var right);
                Assert.That(left.Id, Is.EqualTo(right.Id)); Assert.That(Value(w, EnvironmentChannels.Temperature, 0), Is.GreaterThan(25));
                var data = GridWorldPersistence.Capture(w);
                Assert.That(GridWorldPersistence.TryCreateWorld(data, out var restored, out var error), Is.True, error);
                restored.Tick(1, CompoundInputs()); Assert.That(restored.Environment.IsFaulted, Is.False);
                Assert.That(restored.Environment.TryGetChannel("gas.mist", out var definition), Is.True);
                Assert.That(definition.Name, Is.EqualTo("Mist")); Assert.That(definition.OverlayColor.Value.b, Is.EqualTo(240));
            }
        }
        [Test] public static void SavedDefinitionDefaultsAndFailuresAreExplicit()
        {
            var w = CompoundWorld(); var saved = GridWorldPersistence.Capture(w);
            foreach (var gas in saved.gases) { gas.displayName = null; gas.overlayRgb = null; }
            Assert.That(GridWorldPersistence.TryCreateWorld(saved, out var restored, out var error), Is.True, error);
            Assert.That(restored.Environment.TryGetChannel("gas.mist", out var definition), Is.True); Assert.That(definition.Name, Is.EqualTo("gas.mist"));
            saved.gases[0].overlayRgb = new[] { -1, 0, 0 };
            Assert.That(GridWorldPersistence.TryCreateWorld(saved, out _, out _), Is.False);
        }
        private sealed class TopologyObserver : IEnvironmentModule
        {
            public int Updates { get; private set; }
            public string Id { get; }
            public IReadOnlyList<EnvironmentChannelDefinition> Channels { get; }
            public BoundaryImpact TopologyDependencies { get; }
            public double StepSeconds => 1;
            public TopologyObserver(string id, BoundaryImpact dependencies)
            { Id = id; TopologyDependencies = dependencies; Channels = Array.AsReadOnly(new[] { new EnvironmentChannelDefinition(id, id, "", 0, 1) }); }
            public void TopologyChanged(GridChange change, RoomChange roomChange) { Updates++; }
            public long GetChannelRevision(string channel) => 0;
            public void ValidateSource(EnvironmentSource source) { }
            public void Accumulate(double seconds, EnvironmentStepInputs inputs) { }
            public void Step(double seconds) { }
            public bool TrySample(string channel, CellCoord cell, out float value) { value = 0; return channel == Id; }
        }
    }
}
