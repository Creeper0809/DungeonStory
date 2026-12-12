using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class OutdoorAndPassageTests
    {
        private static readonly CellData Ground = new CellData(TerrainKind.Ground, CellArea.Interior);
        private static readonly EnvironmentStepInputs Clean = new EnvironmentStepInputs(20, 60);

        [Test]
        public static void Verify()
        {
            foreach (int width in new[] { 1, 12 }) OutdoorExchange(width);
            RestrictedDoorsSurviveMovementAndRestore();
            HazardsBlockEntryAndAllowEscape();
        }

        private static void OutdoorExchange(int width)
        {
            const string spores = "gas.spores";
            var world = new GridWorld(width, 1, Ground, new[] { new GasDefinition(spores, 1, 1, halfLifeSeconds: 0) });
            var roof = new List<BoundaryEdit>();
            for (int x = 0; x < width; x++)
                roof.Add(new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            roof.Add(new BoundaryEdit(new BoundaryCoord(width, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            Assert.That(world.TryChangeBoundaries(roof, out _, out _), Is.True);
            var intake = new BoundaryCoord(0, 0, BoundaryAxis.Vertical);
            var settings = new[] { new OutdoorGas(spores, 40), new OutdoorGas(EnvironmentChannels.Smoke, 20) };
            var polluted = new EnvironmentStepInputs(20, 60, outdoorGases: settings);
            settings[0] = new OutdoorGas(spores, 1);
            polluted = polluted.WithSources(null);
            var saved = new GridSandboxSaveData { outdoorGases = SavedOutdoorGas.Capture(polluted) };
            var decoded = JsonUtility.FromJson<GridSandboxSaveData>(JsonUtility.ToJson(saved));
            polluted = new EnvironmentStepInputs(20, 60, outdoorGases: SavedOutdoorGas.Restore(decoded.outdoorGases));

            Change(world, intake, new CellBoundary(BoundaryKind.ClosedDoor));
            world.Tick(.25, polluted);
            Assert.That(Value(world, spores, default), Is.Zero);
            Change(world, intake, new CellBoundary(BoundaryKind.OpenDoor));
            world.Tick(.125, Clean);
            world.Tick(.125, polluted);
            Assert.That(Value(world, spores, default), Is.EqualTo(5).Within(.001));
            Assert.That(Value(world, EnvironmentChannels.Smoke, default), Is.GreaterThan(0));
            Assert.That(Value(world, EnvironmentChannels.ToxicGas, default), Is.Zero);
            Change(world, intake, new CellBoundary(BoundaryKind.ClosedDoor));
            world.Tick(.25, polluted);
            float sum = 0;
            for (int x = 0; x < width; x++) sum += Value(world, spores, new CellCoord(x, 0));
            Assert.That(sum, Is.EqualTo(5).Within(.001));

            var invalid = new EnvironmentStepInputs(20, 60, outdoorGases: new[] { new OutdoorGas("unknown-gas", 4) });
            Assert.Throws<ArgumentException>(() => world.Tick(.25, invalid));
            Assert.That(world.Environment.IsFaulted, Is.False);
        }

        private static void RestrictedDoorsSurviveMovementAndRestore()
        {
            var world = new GridWorld(2, 1, Ground);
            var destination = new CellCoord(1, 0);
            var step = new TraversalStep(default, destination);
            var edge = step.WalkBoundary;
            var guest = new TraversalPolicy(access: 1);
            var staff = new TraversalPolicy(access: 3);
            Change(world, edge, new CellBoundary(BoundaryKind.ClosedDoor));
            Assert.That(world.Navigation.FindPath(default, destination, guest).Status, Is.EqualTo(PathStatus.Success));
            Change(world, edge, new CellBoundary(BoundaryKind.ClosedDoor, 2));
            Assert.That(world.Navigation.FindPath(default, destination, guest).Status, Is.EqualTo(PathStatus.Unreachable));
            Assert.That(world.Navigation.TryGetStepDuration(step, staff, out _), Is.True);
            Change(world, edge, world.Grid.GetBoundary(edge).WithDoorOpen(true));
            Assert.That(world.Navigation.IsStepCurrent(step, guest), Is.False);
            Assert.That(world.Navigation.IsStepCurrent(step, new TraversalPolicy(canOpenDoors: false, access: 2)), Is.True);
            var save = GridWorldPersistence.Capture(world);
            Assert.That(GridWorldPersistence.TryCreateWorld(save, out var restored, out var error), Is.True, error);
            Assert.That(restored.Grid.GetBoundary(edge).RequiredAccess, Is.EqualTo(2u));
            Assert.That(restored.Navigation.IsStepCurrent(step, guest), Is.False);
            save.doorAccess[0].x = 0;
            Assert.That(GridWorldPersistence.TryCreateWorld(save, out restored, out _), Is.False);
            Assert.That(restored, Is.Null);
            save.version = 5;
            save.doorAccess = null;
            Assert.That(GridWorldPersistence.TryCreateWorld(save, out restored, out error), Is.True, error);
            Assert.That(restored.Navigation.IsStepCurrent(step, guest), Is.True);
        }

        private static void HazardsBlockEntryAndAllowEscape()
        {
            var world = new GridWorld(3, 1, Ground);
            var mid = new CellCoord(1, 0);
            var end = new CellCoord(2, 0);
            var child = new TraversalPolicy(environmentLimits: new[] { new TraversalLimit(EnvironmentChannels.Smoke, float.NegativeInfinity, 4) });
            var dto = JsonUtility.FromJson<SavedTraversalPolicy>(JsonUtility.ToJson(SavedTraversalPolicy.Capture(child)));
            child = dto.CreatePolicy();
            Assert.That(child.CanBind(world.Environment, out _), Is.True);
            var path = world.Navigation.FindPath(default, end, child);
            Assert.That(path.Status, Is.EqualTo(PathStatus.Success));
            world.Tick(.25, Clean.WithSources(new[] { new EnvironmentSource(mid, EnvironmentChannels.Smoke, 40) }));
            Assert.That(world.Navigation.IsStepCurrent(path.Steps[0], child), Is.False);
            Assert.That(world.Navigation.TryGetStepDuration(path.Steps[0], child, out _), Is.False);
            Assert.That(world.Navigation.FindPath(default, end, child).Status, Is.EqualTo(PathStatus.Unreachable));
            Assert.That(world.Navigation.FindReachableCosts(default, child).Costs.ContainsKey(mid), Is.False);
            Assert.That(world.Navigation.FindPath(mid, end, child).Status, Is.EqualTo(PathStatus.Success));
            var adult = new TraversalPolicy(environmentCosts: new[] { new TraversalCostBand(EnvironmentChannels.Smoke, 0, 4, 100) });
            Assert.That(world.Navigation.FindPath(default, end, adult).Cost, Is.GreaterThan(200));
            var bad = new TraversalPolicy(environmentLimits: new[] { new TraversalLimit(EnvironmentChannels.Ventilation, 0, 50) });
            Assert.That(bad.CanBind(world.Environment, out _), Is.False);
        }

        private static float Value(GridWorld world, string channel, CellCoord cell)
        {
            Assert.That(world.Environment.Query.TryGetValue(channel, cell, out float value), Is.True);
            return value;
        }

        private static void Change(GridWorld world, BoundaryCoord edge, CellBoundary boundary)
            => Assert.That(world.TryChangeBoundary(edge, boundary, out _, out var error), Is.True, error.ToString());
    }
}
