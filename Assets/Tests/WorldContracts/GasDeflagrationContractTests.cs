using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class GasDeflagrationContractTests
    {
        private const string DustChannel = "dust.sawdust";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        private static EnvironmentChannelSO CreateDustChannelAsset(float boundaryDamage, EnvironmentChannelSO smokeByproduct = null)
        {
            var dustSo = ScriptableObject.CreateInstance<EnvironmentChannelSO>();
            using var so = new SerializedObject(dustSo);
            so.FindProperty("id").stringValue = DustChannel;
            so.FindProperty("registerGas").boolValue = true;
            so.FindProperty("displayName").stringValue = "톱밥 분진";
            so.FindProperty("diffusion").floatValue = 0.25f;
            so.FindProperty("airQualityPenalty").floatValue = 0.4f;
            so.FindProperty("halfLifeSeconds").floatValue = 120f;
            so.FindProperty("overlay").colorValue = new Color(198f / 255f, 162f / 255f, 98f / 255f, 1f);
            so.FindProperty("lowerExplosiveLimit").floatValue = 12f;
            so.FindProperty("blastDamagePerConcentration").floatValue = 0.95f;
            so.FindProperty("burnSeconds").floatValue = 6f;
            so.FindProperty("burnPotency").floatValue = 1.6f;
            so.FindProperty("boundaryDamagePerConcentration").floatValue = boundaryDamage;
            so.FindProperty("impulseStrength").floatValue = 14f;
            so.FindProperty("heatPerConcentration").floatValue = 2.5f;
            so.FindProperty("smokeByproduct").objectReferenceValue = smokeByproduct;
            so.FindProperty("smokePerConcentration").floatValue = 0.85f;
            so.FindProperty("secondaryFireExposure").floatValue = 1.5f;
            so.ApplyModifiedPropertiesWithoutUndo();
            return dustSo;
        }

        private static GridWorld CreateWorldWithCombustibleDust(float boundaryDamage, out EnvironmentChannelSO dustSo, out string smokeChannel)
        {
            string foundSmoke = null;
            EnvironmentChannelSO created = null;
            var world = ResidentNeedTests.World(
                settings => ResidentNeedTests.HoldNeedsAtFraction(settings),
                content =>
                {
                    var channels = content.FindProperty("channels");
                    EnvironmentChannelSO smokeSo = null;
                    for (int i = 0; i < channels.arraySize; i++)
                    {
                        var ch = channels.GetArrayElementAtIndex(i).objectReferenceValue as EnvironmentChannelSO;
                        if (ch != null && ch.IsGas && ch.Id == "smoke") { smokeSo = ch; foundSmoke = ch.Id; break; }
                    }
                    created = CreateDustChannelAsset(boundaryDamage, smokeSo);
                    int idx = channels.arraySize;
                    channels.InsertArrayElementAtIndex(idx);
                    channels.GetArrayElementAtIndex(idx).objectReferenceValue = created;
                    var motionProp = content.FindProperty("forcedMotion");
                    if (motionProp != null && motionProp.objectReferenceValue == null)
                    {
                        var guid = AssetDatabase.FindAssets("t:ForcedMotionProfileSO").FirstOrDefault();
                        if (!string.IsNullOrEmpty(guid))
                            motionProp.objectReferenceValue = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(AssetDatabase.GUIDToAssetPath(guid));
                    }
                });
            dustSo = created;
            smokeChannel = foundSmoke;
            return world;
        }

        private static double TotalBodyHealth(GridWorld world, string actor)
        {
            double sum = 0;
            for (int i = 0; i < world.Bodies.GetPartCount(actor); i++)
                if (world.Bodies.TryReadPart(actor, i, out var part))
                    sum += Math.Max(0, part.Health);
            return sum;
        }

        [Test]
        public static void DustExplosionDamagesAndBurnsVictims_IsolatesBehindSealedWall_AndPersistsCombustionDefinition()
        {
            EnvironmentChannelSO dustSo = null;
            try
            {
                var world = CreateWorldWithCombustibleDust(boundaryDamage: 0f, out dustSo, out string smokeChannel);
                // Place an indestructible wall separating left chamber (x < 6) and right safe chamber (x >= 6)
                var wallEdits = Enumerable.Range(0, world.Grid.Height)
                    .Select(y => new BoundaryEdit(new BoundaryCoord(6, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)))
                    .ToArray();
                Assert.That(world.TryChangeBoundaries(wallEdits, out _, out var bErr), Is.True, bErr.ToString());

                // Add a safe bystander in the sealed right room; ResidentNeedTests.Person starts in the left chamber!
                var victim = world.Construction.Workforce.WorkerSnapshots.Single(w => w.Id == ResidentNeedTests.Person);
                Assert.That(victim.Cell.X, Is.LessThan(6));
                Assert.That(world.Construction.Workforce.TryAdd("safe-bystander", new CellCoord(8, victim.Cell.Y), 6), Is.True);
                Assert.That(world.Residents.TryEnroll("safe-bystander"), Is.True);

                // Below LEL: ignition must fail cleanly with zero injury and zero event
                GasExplosionEvent observed = null;
                world.GasExplosionObserved += ev => observed = ev;
                Assert.That(world.TryIgniteGas(victim.Cell, out var emptyReport), Is.False);
                Assert.That(emptyReport, Is.Null);
                Assert.That(observed, Is.Null);

                // Deposit combustible dust above LEL in the left chamber only
                var dustEmissions = new List<EnvironmentEmission>();
                for (int x = 0; x <= 5; x++)
                    dustEmissions.Add(new EnvironmentEmission(DustChannel, new CellCoord(x, victim.Cell.Y), 48f));
                world.Environment.Emissions.Deposit(dustEmissions.ToArray());
                world.Tick(0.25, Ambient);

                Assert.That(world.Environment.Query.TryGetValue(DustChannel, victim.Cell, out float beforeDust), Is.True);
                Assert.That(beforeDust, Is.GreaterThanOrEqualTo(12f));
                double victimBefore = TotalBodyHealth(world, victim.Id);
                double safeBefore = TotalBodyHealth(world, "safe-bystander");

                // Ignite at left edge -> chain deflagration across left chamber!
                Assert.That(world.TryIgniteGas(new CellCoord(0, victim.Cell.Y), out var report), Is.True);
                Assert.That(report, Is.Not.Null);
                Assert.That(observed, Is.SameAs(report));
                Assert.That(report.Channel, Is.EqualTo(DustChannel));
                Assert.That(report.Cells.Count, Is.GreaterThanOrEqualTo(4));
                Assert.That(report.AffectedActors, Does.Contain(victim.Id));
                Assert.That(report.AffectedActors, Does.Not.Contain("safe-bystander"));

                // Dust is consumed, victim took real damage, safe bystander behind wall untouched!
                Assert.That(world.Environment.Query.TryGetValue(DustChannel, victim.Cell, out float afterDust), Is.True);
                Assert.That(afterDust, Is.LessThan(12f));
                Assert.That(TotalBodyHealth(world, victim.Id), Is.LessThan(victimBefore));
                Assert.That(TotalBodyHealth(world, "safe-bystander"), Is.EqualTo(safeBefore));

                // Advance ticks so smoke/heat publish AND physical blast knockback launches victim across the room!
                int victimStartX = victim.Cell.X;
                for (int t = 0; t < 6; t++) world.Tick(0.1, Ambient);
                var victimAfter = world.Construction.Workforce.WorkerSnapshots.Single(w => w.Id == victim.Id);
                Assert.That(victimAfter.Cell.X, Is.GreaterThan(victimStartX),
                    "Blast overpressure must physically launch the victim away from the ignition origin.");
                if (smokeChannel != null)
                {
                    Assert.That(world.Environment.Query.TryGetValue(smokeChannel, victim.Cell, out float smokeAfter), Is.True);
                    Assert.That(smokeAfter, Is.GreaterThan(0f));
                }

                // Save & restore must preserve GasCombustionDefinition cleanly
                var save = GridWorldPersistence.CaptureForSceneReload(world);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out var restoreErr), Is.True, restoreErr);
                var restoredDust = restored.Environment.GasDefinitions.Single(g => g.Channel == DustChannel);
                Assert.That(restoredDust.Combustion.IsCombustible, Is.True);
                Assert.That(restoredDust.Combustion.LowerExplosiveLimit, Is.EqualTo(12f));
            }
            finally
            {
                if (dustSo != null) UnityEngine.Object.DestroyImmediate(dustSo);
            }
        }

        [Test]
        public static void OverpressureShattersBreakableClosedDoor_AndChainsIntoAdjacentDustHall()
        {
            EnvironmentChannelSO dustSo = null;
            try
            {
                var blastWorld = CreateWorldWithCombustibleDust(boundaryDamage: 8.5f, out dustSo, out _);
                var doorDef = blastWorld.Construction.BoundaryDefinitions.FirstOrDefault(d => d.Kind == BoundaryKind.ClosedDoor);
                Assert.That(doorDef, Is.Not.Null, "Catalog must provide at least one breakable ClosedDoor boundary definition.");

                // Place a breakable closed wooden door at x=5, y=0
                var doorEdge = new BoundaryCoord(5, 0, BoundaryAxis.Vertical);
                var sealedDoor = new CellBoundary(BoundaryKind.ClosedDoor, connectsServices: doorDef.ConnectsServices).WithProfile(doorDef.Profile);
                Assert.That(blastWorld.TryChangeBoundary(doorEdge, sealedDoor, out _, out var doorErr), Is.True, doorErr.ToString());
                Assert.That(blastWorld.Construction.TryReadBoundaryIntegrity(doorEdge, out var doorHealthBefore), Is.True);
                Assert.That(doorHealthBefore.Health, Is.GreaterThan(0));

                // Fill BOTH sides of the closed door with dense combustible dust
                var em = new List<EnvironmentEmission>();
                for (int x = 3; x <= 6; x++)
                    em.Add(new EnvironmentEmission(DustChannel, new CellCoord(x, 0), 55f));
                blastWorld.Environment.Emissions.Deposit(em.ToArray());
                blastWorld.Tick(0.25, Ambient);

                // Ignite on the LEFT side (x=4, y=0): overpressure must shatter the closed door AND chain-ignite x=5,6!
                Assert.That(blastWorld.TryIgniteGas(new CellCoord(4, 0), out var report), Is.True);
                Assert.That(report.DestroyedBoundaries, Does.Contain(doorEdge));
                Assert.That(blastWorld.Grid.GetBoundary(doorEdge).Kind, Is.EqualTo(BoundaryKind.Open));
                Assert.That(report.Cells.Any(c => c.Cell.X >= 5 && !c.IsSpillover), Is.True,
                    "Overpressure shattering the closed door must chain-ignite combustible dust on the far side.");
            }
            finally
            {
                if (dustSo != null) UnityEngine.Object.DestroyImmediate(dustSo);
            }
        }
    }
}
