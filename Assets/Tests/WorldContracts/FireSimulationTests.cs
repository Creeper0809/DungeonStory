using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Fire;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class FireSimulationTests
    {
        private static FireMaterialDefinition Material(double fuel = 10, double ignition = 2) =>
            new("wood", fuel, ignition, 2, 3, 4, .5, gasChannel: "gas.test-smoke");

        private static FireSimulation World() => new((_, _) => true, (_, _, _, _) => { });

        [Test]
        public void BurningMaterialsEmitTheirOwnGasAndPureHeatAllowsNoGas()
        {
            var emitted = new Dictionary<CellCoord, (float heat, string channel, float gas)>();
            var world = new FireSimulation((_, _) => false,
                (cell, heat, channel, gas) => emitted.Add(cell, (heat, channel, gas)));
            var first = new FireMaterialDefinition("wood", 2, 1, 1, 3, 4, 1, gasChannel: "gas.wood-smoke");
            var second = new FireMaterialDefinition("ore", 3, 1, 2, 5, 6, 1, gasChannel: "gas.metal-fumes");
            var pureHeat = new FireMaterialDefinition("clean", 2, 1, 1, 7, 0, 1);
            var a = new CellCoord(0, 0); var b = new CellCoord(4, 0); var c = new CellCoord(8, 0);
            Assert.That(world.Register("a", a, first), Is.True);
            Assert.That(world.Register("b", b, second), Is.True);
            Assert.That(world.Register("c", c, pureHeat), Is.True);
            foreach (string id in new[] { "a", "b", "c" }) Assert.That(world.Ignition.TryExpose(id, 1), Is.True);
            world.Advance(1);
            Assert.That(emitted[a], Is.EqualTo((3f, "gas.wood-smoke", 4f)));
            Assert.That(emitted[b], Is.EqualTo((10f, "gas.metal-fumes", 12f)));
            Assert.That(emitted[c], Is.EqualTo((7f, (string)null, 0f)));
            Assert.That(Read(world, "a").Fuel, Is.EqualTo(1));
            Assert.That(Read(world, "b").Fuel, Is.EqualTo(1));
            Assert.That(Read(world, "c").Fuel, Is.EqualTo(1));
            Assert.Throws<ArgumentException>(() => new FireMaterialDefinition("missing", 2, 1, 1, 3, 4, 1));
            Assert.Throws<ArgumentException>(() => new FireMaterialDefinition("blank", 2, 1, 1, 3, 4, 1, gasChannel: " "));
        }

        [Test]
        public void CombustionProfileRequiresGasDefinitionAndUsesRegistrationResolver()
        {
            var profile = ScriptableObject.CreateInstance<CombustionProfileSO>();
            var channel = ScriptableObject.CreateInstance<EnvironmentChannelSO>();
            try
            {
                using var material = new SerializedObject(profile);
                material.FindProperty("id").stringValue = "fire:typed-emission";
                material.ApplyModifiedPropertiesWithoutUndo();
                Assert.Throws<ArgumentException>(() => profile.Compile());
                material.FindProperty("smokePerFuel").floatValue = 0;
                material.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(profile.Compile().GasChannel, Is.Null);
                material.FindProperty("smokePerFuel").floatValue = 2;
                material.FindProperty("gasChannel").objectReferenceValue = channel;
                material.ApplyModifiedPropertiesWithoutUndo();
                using var gas = new SerializedObject(channel);
                gas.FindProperty("id").stringValue = "gas.authored-fumes";
                gas.ApplyModifiedPropertiesWithoutUndo();
                Assert.Throws<ArgumentException>(() => profile.Compile());
                gas.FindProperty("registerGas").boolValue = true;
                gas.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(profile.Compile().GasChannel, Is.EqualTo("gas.authored-fumes"));
                EnvironmentChannelSO resolved = null;
                var compiled = profile.Compile(value => { resolved = value; return "gas.registered-fumes"; });
                Assert.That(resolved, Is.SameAs(channel));
                Assert.That(compiled.GasChannel, Is.EqualTo("gas.registered-fumes"));
                Assert.Throws<ArgumentException>(() => profile.Compile(_ => throw new ArgumentException("Unregistered gas reference.")));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(profile);
                UnityEngine.Object.DestroyImmediate(channel);
            }
        }

        [Test]
        public void ExposureRevisionIgnoresFuelButTracksIgnitionSuppressionRemovalAndRestore()
        {
            var world = World();
            var material = new FireMaterialDefinition("contact", 10, 2, 2, 0, 0, .5, 5, 2);
            long exposure = world.Query.ExposureRevision;
            Assert.That(world.Register("target", default, material), Is.True);
            Assert.That(world.Ignition.TryExpose("target", 1), Is.True);
            Assert.That(world.Query.ExposureRevision, Is.EqualTo(exposure));
            Assert.That(world.Ignition.TryExpose("target", 1), Is.True);
            Assert.That(world.Query.ExposureRevision, Is.GreaterThan(exposure));
            exposure = world.Query.ExposureRevision;
            long general = world.Query.Revision;
            world.Advance(.25);
            Assert.That(world.Query.Revision, Is.GreaterThan(general));
            Assert.That(world.Query.ExposureRevision, Is.EqualTo(exposure));
            Assert.That(world.Query.TryReadExposure(default, out var active), Is.True);
            Assert.That(active.DamagePerSecond, Is.EqualTo(5));
            Assert.That(world.Response.TrySuppress("target", 0, 1), Is.False);
            Assert.That(world.Query.ExposureRevision, Is.EqualTo(exposure));
            Assert.That(world.Response.TrySuppress("target", 1, 1), Is.True);
            Assert.That(world.Query.ExposureRevision, Is.GreaterThan(exposure));
            Assert.That(world.Query.TryReadExposure(default, out active), Is.True);
            Assert.That(active.DamagePerSecond, Is.EqualTo(2.5));
            var saved = world.Capture(); exposure = world.Query.ExposureRevision;
            Assert.That(world.Response.TrySuppress("target", 1, 1), Is.True);
            Assert.That(world.Query.ExposureRevision, Is.GreaterThan(exposure));
            Assert.That(world.Query.TryReadExposure(default, out _), Is.False);
            exposure = world.Query.ExposureRevision;
            world.Restore(saved);
            Assert.That(world.Query.ExposureRevision, Is.GreaterThan(exposure));
            Assert.That(world.Query.TryReadExposure(default, out active) && active.DamagePerSecond == 2.5, Is.True);
            exposure = world.Query.ExposureRevision;
            Assert.That(world.Remove("target"), Is.True);
            Assert.That(world.Query.ExposureRevision, Is.GreaterThan(exposure));
            Assert.That(world.Query.TryReadExposure(default, out _), Is.False);
            world.Register("exhaustion", default, material);
            world.Ignition.TryExpose("exhaustion", 2);
            exposure = world.Query.ExposureRevision; world.Advance(10);
            Assert.That(world.Query.ExposureRevision, Is.GreaterThan(exposure));
            Assert.That(world.Query.TryReadExposure(default, out _), Is.False);
        }

        private static FireView Read(FireSimulation world, string id)
        {
            Assert.That(world.Query.TryRead(id, out var value), Is.True);
            return value;
        }

        [Test]
        public void Exposure_AccumulatesUntilIgnition_AndDoesNotRestartBurningGeneration()
        {
            var world = World();
            Assert.That(world.Register("table", new CellCoord(0, 0), Material()), Is.True);
            Assert.That(world.Ignition.TryExpose("table", 1), Is.True);
            Assert.That(Read(world, "table").Burning, Is.False);
            Assert.That(world.Ignition.TryExpose("table", 1), Is.True);
            Assert.That(Read(world, "table").Generation, Is.EqualTo(1));
            long revision = world.Query.Revision;
            Assert.That(world.Ignition.TryExpose("table", 10), Is.True);
            Assert.That(Read(world, "table").Generation, Is.EqualTo(1));
            Assert.That(world.Query.Revision, Is.EqualTo(revision));
            Assert.That(world.Query.Count, Is.EqualTo(1));
            Assert.That(world.Query.ReadAt(0).Id, Is.EqualTo("table"));
            Assert.That((object)world.Query, Is.Not.InstanceOf<FireSimulation>());
            Assert.That((object)world.Query, Is.Not.InstanceOf<IFireIgnition>());
            Assert.That((object)world.Ignition, Is.Not.InstanceOf<IFireResponse>());
            Assert.That((object)world.Response, Is.Not.InstanceOf<FireSimulation>());
        }

        [Test]
        public void Suppression_RechecksGeneration_AndExtinguishedTargetStartsANewGeneration()
        {
            var world = World(); world.Register("table", default, Material());
            world.Ignition.TryExpose("table", 2);
            Assert.That(world.Response.TrySuppress("table", 0, 2), Is.False);
            Assert.That(world.Response.TrySuppress("table", 1, 1), Is.True);
            Assert.That(Read(world, "table").Intensity, Is.EqualTo(.5));
            Assert.That(world.Response.TrySuppress("table", 1, 1), Is.True);
            Assert.That(Read(world, "table").Burning, Is.False);
            Assert.That(world.Response.TrySuppress("table", 1, 1), Is.False);
            world.Ignition.TryExpose("table", 1);
            Assert.That(Read(world, "table").Burning, Is.False);
            world.Ignition.TryExpose("table", 1);
            Assert.That(Read(world, "table").Generation, Is.EqualTo(2));
            Assert.That(world.Response.TrySuppress("table", 1, 2), Is.False);
        }

        [Test]
        public void Burn_EmitsOnlyConsumedFuel_AndStopsWhenFuelIsExhausted()
        {
            var emitted = new List<(float heat, float smoke)>();
            var world = new FireSimulation((_, _) => true, (_, heat, _, smoke) => emitted.Add((heat, smoke)));
            world.Register("table", default, Material(3)); world.Ignition.TryExpose("table", 2);
            world.Advance(1);
            Assert.That(Read(world, "table").Fuel, Is.EqualTo(1));
            Assert.That(emitted[0], Is.EqualTo((6f, 8f)));
            world.Advance(10);
            Assert.That(Read(world, "table").Fuel, Is.Zero);
            Assert.That(Read(world, "table").Burning, Is.False);
            Assert.That(emitted[1], Is.EqualTo((3f, 4f)));
            long revision = world.Query.Revision;
            world.Advance(100);
            Assert.That(emitted.Count, Is.EqualTo(2));
            Assert.That(world.Query.Revision, Is.EqualTo(revision));
            Assert.That(world.Ignition.TryExpose("table", 100), Is.False);
        }

        [Test]
        public void Spread_NewlyIgnitedNeighborBurnsOnNextAdvance_WithoutSameStepChain()
        {
            var world = World();
            world.Register("a", new CellCoord(0, 0), Material());
            world.Register("b", new CellCoord(1, 0), Material());
            world.Register("c", new CellCoord(2, 0), Material());
            world.Ignition.TryExpose("a", 2); world.Advance(1);
            Assert.That(Read(world, "b").Burning, Is.True);
            Assert.That(Read(world, "b").Fuel, Is.EqualTo(10));
            Assert.That(Read(world, "c").Burning, Is.False);
            world.Advance(1);
            Assert.That(Read(world, "b").Fuel, Is.EqualTo(8));
            Assert.That(Read(world, "c").Burning, Is.True);
            Assert.That(Read(world, "c").Fuel, Is.EqualTo(10));
        }

        [Test]
        public void Spread_UsesCurrentBoundary_AndIgnoresDiagonalTargets()
        {
            bool open = false;
            var world = new FireSimulation((_, _) => open, (_, _, _, _) => { });
            world.Register("a", default, Material());
            world.Register("b", new CellCoord(1, 0), Material());
            world.Register("diagonal", new CellCoord(1, 1), Material());
            world.Ignition.TryExpose("a", 2); world.Advance(1);
            Assert.That(Read(world, "b").Burning, Is.False);
            open = true; world.Advance(1);
            Assert.That(Read(world, "b").Burning, Is.True);
            Assert.That(Read(world, "diagonal").Burning, Is.False);
        }

        [Test]
        public void Registration_RejectsDuplicateIdentity_AndKeepsOneFuelBudgetPerTarget()
        {
            var world = World(); var material = Material();
            Assert.That(world.Register("table", default, material), Is.True);
            Assert.That(world.Register("table", new CellCoord(1, 0), material), Is.False);
            Assert.That(world.Query.Count, Is.EqualTo(1));
            world.Ignition.TryExpose("table", 2); world.Advance(1);
            Assert.That(Read(world, "table").Cell, Is.EqualTo(default(CellCoord)));
            Assert.That(Read(world, "table").Fuel, Is.EqualTo(8));
            Assert.That(world.Remove("table"), Is.True);
            Assert.That(world.Remove("table"), Is.False);
            Assert.That(world.Response.TrySuppress("table", 1, 1), Is.False);
            Assert.That(world.Query.Count, Is.Zero);
        }

        [Test]
        public void InactiveAdvance_DoesNotScanBoundariesOrEmit_AndRejectsInvalidElapsedTime()
        {
            int reads = 0, emissions = 0;
            var world = new FireSimulation((_, _) => { reads++; return true; }, (_, _, _, _) => emissions++);
            for (int i = 0; i < 50; i++) world.Register("table" + i, new CellCoord(i, 0), Material());
            long revision = world.Query.Revision;
            world.Advance(1000);
            Assert.That(reads, Is.Zero); Assert.That(emissions, Is.Zero);
            Assert.That(world.Query.Revision, Is.EqualTo(revision));
            Assert.Throws<ArgumentOutOfRangeException>(() => world.Advance(double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => world.Advance(-1));
        }

        [Test]
        public void Restore_RebuildsBurnersAndPartialExposure_WithoutReplayingEmissions()
        {
            var world = World();
            world.Register("a", default, Material()); world.Register("b", new CellCoord(5, 0), Material());
            world.Ignition.TryExpose("a", 2); world.Advance(1);
            world.Response.TrySuppress("a", 1, 1); world.Ignition.TryExpose("b", 1);
            var saved = world.Capture();
            int emissions = 0;
            var restored = new FireSimulation((_, _) => true, (_, _, _, _) => emissions++);
            restored.Register("a", default, Material()); restored.Register("b", new CellCoord(5, 0), Material());
            restored.Restore(saved);
            Assert.That(emissions, Is.Zero);
            Assert.That(Read(restored, "a").Fuel, Is.EqualTo(8));
            Assert.That(Read(restored, "a").Intensity, Is.EqualTo(.5));
            Assert.That(Read(restored, "a").Generation, Is.EqualTo(1));
            restored.Ignition.TryExpose("b", 1);
            Assert.That(Read(restored, "b").Burning, Is.True);
            restored.Advance(1);
            Assert.That(Read(restored, "a").Fuel, Is.EqualTo(7));
            Assert.That(emissions, Is.EqualTo(2));
        }

        [TestCase("fuel")]
        [TestCase("intensity")]
        [TestCase("generation")]
        [TestCase("exposure")]
        [TestCase("duplicate")]
        [TestCase("unknown")]
        [TestCase("missing")]
        public void Restore_InvalidLaterRowRejectsEntireCheckpoint_WithoutChangingLiveState(string invalid)
        {
            var world = World();
            world.Register("a", default, Material()); world.Register("b", new CellCoord(5, 0), Material());
            world.Ignition.TryExpose("a", 2); world.Advance(1);
            var saved = world.Capture();
            saved[0].fuel = 7; // A valid earlier row must not be applied before rejecting the second row.
            switch (invalid)
            {
                case "fuel": saved[1].fuel = 11; break;
                case "intensity": saved[1].intensity = double.NaN; break;
                case "generation": saved[1].generation = -1; break;
                case "exposure": saved[1].exposure = 2; break;
                case "duplicate": saved[1].id = "a"; break;
                case "unknown": saved[1].id = "other"; break;
                case "missing": saved = new[] { saved[0] }; break;
            }
            long revision = world.Query.Revision;
            Assert.Throws<ArgumentException>(() => world.Restore(saved));
            Assert.That(Read(world, "a").Fuel, Is.EqualTo(8));
            Assert.That(Read(world, "a").Intensity, Is.EqualTo(1));
            Assert.That(Read(world, "b").Generation, Is.Zero);
            Assert.That(world.Query.Revision, Is.EqualTo(revision));
            world.Advance(1);
            Assert.That(Read(world, "a").Fuel, Is.EqualTo(6));
        }

        [Test]
        public void InvalidCommands_LeaveBurningTargetUnchanged_AndCallbacksCannotReenterMutation()
        {
            FireSimulation world = null;
            world = new FireSimulation((_, _) => true, (_, _, _, _) =>
                Assert.Throws<InvalidOperationException>(() => world.Response.TrySuppress("a", 1, 2)));
            world.Register("a", default, Material()); world.Ignition.TryExpose("a", 2);
            long revision = world.Query.Revision;
            Assert.That(world.Ignition.TryExpose("a", double.PositiveInfinity), Is.False);
            Assert.That(world.Response.TrySuppress("a", 1, -1), Is.False);
            Assert.That(world.Response.TrySuppress("a", 1, double.NaN), Is.False);
            Assert.That(world.Query.Revision, Is.EqualTo(revision));
            world.Advance(1);
            Assert.That(Read(world, "a").Intensity, Is.EqualTo(1));
        }
    }
}
