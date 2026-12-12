using System;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class FireExposureWorldTests
    {
        public const string Person = ResidentNeedTests.Person;
        public const string Contact = "contact-flame", Medic = "flame-medic", Bed = "flame-ward", RecoverySite = "after-fire-work";
        public static void Verify()
        {
            ActualContactUsesSharedBodyAndLogsOnceAcrossReload();
            SpentLegacyBurnPotencyDoesNotRestartFireOrInvalidateOtherStatus();
            SuppliedWaterCoolsTheSameBodyOnlyAfterActualSuppression();
            DefaultMovementRejectsFlamesAndResidentFindsRefuge();
            BurnedResidentIsRescuedTreatedAndReturnsToWork();
            new EquipmentLoadoutTests().HeatProtectionUsesActualCoverageLayersAndCondition();
        }
        public static GridWorld Create(double damage = 5)
        {
            var world = FireWorldTests.Create(contactDamagePerSecond: damage);
            foreach (var actor in world.Construction.Workforce.WorkerSnapshots)
                foreach (string kind in ResidentWorkKinds.Supported)
                    Assert.That(world.Residents.TrySetWorkPriority(actor.Id, kind, 0), Is.True);
            var patient = world.Construction.Workforce.WorkerSnapshots.Single(p => p.Id == ResidentNeedTests.Person);
            var kitchen = world.Facilities.Definitions.First(d => d.Combustion != null && d.BuffetTarget > 0);
            // Keep the authored combustion contact on the patient while rotating clear of the stockpile at x3.
            var offset = kitchen.Network.WorldCell(default, 1, kitchen.Combustion.LocalCell);
            var origin = new CellCoord(patient.Cell.X - offset.X, patient.Cell.Y - offset.Y);
            Assert.That(kitchen.Network.WorldCell(origin, 1, kitchen.Combustion.LocalCell), Is.EqualTo(patient.Cell));
            Assert.That(world.Facilities.TryPlaceForSetup(Contact, kitchen.Id, origin, 1, out var error), Is.True, error);
            return world;
        }
        public static void Ignite(GridWorld world)
        {
            Assert.That(world.Facilities.TryGetSnapshot(Contact, out var node), Is.True);
            Assert.That(world.TryIgnite(Contact, node.Definition.Combustion.Material.IgnitionDose), Is.True);
        }
        public static double Health(GridWorld world, string actor = ResidentNeedTests.Person)
        {
            double sum = 0;
            for (int i = 0; i < world.Bodies.GetPartCount(actor); i++)
                if (world.Bodies.TryReadPart(actor, i, out var part)) sum += Math.Max(0, part.Health);
            return sum;
        }
        public static int Burns(GridWorld world) => world.Residents.GetRecentActivity(ResidentNeedTests.Person)
            .Where(e => e.Description.Contains("화상 피해")).Sum(e => e.Count);
        public static void Step(GridWorld world, int count = 1)
        { for (int i = 0; i < count; i++) world.Tick(.1, FireWorldTests.Ambient); }
        private static void Until(GridWorld world, Func<bool> complete, string message, int limit = 3500)
        {
            for (int i = 0; i < limit && !complete(); i++) Step(world);
            if (!complete())
            {
                var worker = world.Construction.Workforce.WorkerSnapshots.Single(w => w.Id == Person);
                world.Residents.TryRead(Person, out var resident);
                string body = string.Join(", ", Enumerable.Range(0, world.Bodies.GetPartCount(Person)).Select(i =>
                { world.Bodies.TryReadPart(Person, i, out var part); return part.Id + "=" + part.Health; }));
                message += $"\nworker={worker.Stage} at {worker.Cell}, paused={worker.Paused}, site={worker.SiteId}, item={worker.Item}, units={worker.Units}; resident={resident.Action}/{resident.ActivityId} target={resident.TargetId}; body={body}\n" +
                    string.Join("\n", world.Residents.GetRecentActivity(Person).Select(e => e.Description));
            }
            Assert.That(complete(), Is.True, message);
        }
        [Test]
        public static void ActualContactUsesSharedBodyAndLogsOnceAcrossReload()
        {
            var world = Create();
            Assert.That(world.Construction.Workforce.SetPaused(ResidentNeedTests.Person, true), Is.True);
            double healthy = Health(world), helper = Health(world, FireWorldTests.Other);
            Ignite(world); Step(world, 10);
            Assert.That(healthy - Health(world), Is.EqualTo(5).Within(1e-6));
            Assert.That(Health(world, FireWorldTests.Other), Is.EqualTo(helper));
            Assert.That(Burns(world), Is.EqualTo(1));
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(saved.environment.All(e => e.id != "fire-exposure"), Is.True, "Derived flames must not duplicate fire state in saves.");
            world = FireWorldTests.Reload(world); double before = Health(world);
            Step(world, 10);
            Assert.That(before - Health(world), Is.EqualTo(5).Within(1e-6));
            Assert.That(Burns(world), Is.EqualTo(1));
            Assert.That(world.Environment.Query.TryGetValue(EnvironmentChannels.Flame,
                world.Construction.Workforce.WorkerSnapshots.Single(p => p.Id == ResidentNeedTests.Person).Cell, out var dose), Is.True);
            Assert.That(dose, Is.EqualTo(5).Within(1e-6));
        }
        [Test]
        public static void SpentLegacyBurnPotencyDoesNotRestartFireOrInvalidateOtherStatus()
        {
            var world = Create();
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            saved.version = 82;
            var body = saved.construction.workers.Single(w => w.id == Person).body;
            body.combat = new SavedCombatVitals { suppression = 1, burnPotency = 5 };
            double health = Health(world);
            int water = FireWorldTests.PhysicalWater(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out _, out var reason), Is.False);
            Assert.That(reason, Does.Contain("Unsupported"));
            Assert.That(Health(world), Is.EqualTo(health));
            Assert.That(FireWorldTests.PhysicalWater(world), Is.EqualTo(water));
            Assert.That(Burns(world), Is.Zero);
            var current = GridWorldPersistence.CaptureForSceneReload(world);
            current.construction.workers.Single(w => w.id == Person).body.combat =
                new SavedCombatVitals { suppression = 1, burnPotency = -1 };
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(current, world, out _, out _), Is.False);
            Assert.That(Health(world), Is.EqualTo(health));
            Assert.That(FireWorldTests.PhysicalWater(world), Is.EqualTo(water));
        }
        [Test]
        public static void SuppliedWaterCoolsTheSameBodyOnlyAfterActualSuppression()
        {
            var world = Create(1);
            Assert.That(world.Construction.Workforce.SetPaused(ResidentNeedTests.Person, true), Is.True);
            Ignite(world); Step(world, 2);
            Assert.That(world.Bodies.TryReadCombatVitals(ResidentNeedTests.Person, out var burning) && burning.BurningSeconds > 0, Is.True);
            int water = FireWorldTests.PhysicalWater(world);
            Assert.That(world.Residents.TrySetWorkPriority(FireWorldTests.Other, ResidentWorkKinds.Firefighting, 1), Is.True);
            Until(world, () => world.Fire.TryRead(Contact, out var flame) && !flame.Burning, "The actual water porter did not extinguish the contact fire.");
            Assert.That(FireWorldTests.PhysicalWater(world), Is.EqualTo(water - 4));
            Assert.That(world.Bodies.TryReadCombatVitals(ResidentNeedTests.Person, out burning) && burning.BurningSeconds == 0, Is.True);
            double cooled = Health(world); Step(world, 20);
            Assert.That(Health(world), Is.EqualTo(cooled));
            Assert.That(Burns(world), Is.EqualTo(1));
        }
        [Test]
        public static void DefaultMovementRejectsFlamesAndResidentFindsRefuge()
        {
            var world = Create(1); Ignite(world);
            var start = world.Construction.Workforce.WorkerSnapshots.Single(p => p.Id == ResidentNeedTests.Person).Cell;
            Until(world, () => world.Construction.Workforce.WorkerSnapshots.Single(p => p.Id == ResidentNeedTests.Person).Cell != start,
                "The exposed resident did not use the existing refuge routine.", 200);
            Assert.That(world.Fire.TryRead(Contact, out var flame) && flame.Burning, Is.True);
            Assert.That(world.Environment.Query.TryGetValue(EnvironmentChannels.Flame, start, out float value) && value > 0, Is.True);
        }
        public static GridWorld RescueScenario()
        {
            var world = Create(10);
            Assert.That(world.Construction.Workforce.SetPaused(ResidentNeedTests.Person, true), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd(Medic, new CellCoord(9, 0), 8), Is.True);
            Assert.That(world.Residents.TryEnroll(Medic), Is.True);
            foreach (string kind in ResidentWorkKinds.Supported)
                Assert.That(world.Residents.TrySetWorkPriority(Medic, kind, 0), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup(Bed, "medical-bed", new CellCoord(8, 0), 0, out var error), Is.True, error);
            Assert.That(world.Construction.TryAddSupply("flame-medical-stock", new CellCoord(7, 0), 128, out error), Is.True, error);
            foreach (string item in world.Medicine.Procedures.Select(p => p.RequiredItemId).Where(i => i != null).Distinct())
                Assert.That(world.Construction.TryDepositSupply("flame-medical-stock", item, 12), Is.True, item);
            Assert.That(world.Construction.TryDepositSupply(FireWorldTests.Stock, "wood", 8), Is.True);
            Ignite(world); return world;
        }
        public static bool Down(GridWorld world) => world.Bodies.TryReadVitals(ResidentNeedTests.Person, out var v) && v.IsDowned;
        public static void EnableResponse(GridWorld world)
        {
            Assert.That(world.Residents.TrySetWorkPriority(FireWorldTests.Other, ResidentWorkKinds.Firefighting, 1), Is.True);
        }
        [Test]
        public static void BurnedResidentIsRescuedTreatedAndReturnsToWork()
        {
            var world = RescueScenario();
            Until(world, () => Down(world), "Actual flames did not cause the held resident's collapse.");
            EnableResponse(world);
            Until(world, () => world.Medicine.TryReadRescue(ResidentNeedTests.Person, out var rescue) && rescue.Phase == RescuePhase.InBed,
                "Existing rescue did not place the burned resident in the actual medical bed.");
            double admittedHealth = Health(world);
            world = FireWorldTests.Reload(world);
            Until(world, () => !Down(world) && !world.Medicine.TryReadRescue(ResidentNeedTests.Person, out _),
                "Existing bedside treatment did not recover and discharge the burned resident.");
            string history = string.Join("\n", world.Residents.GetRecentActivity(ResidentNeedTests.Person).Select(e => e.Description));
            Assert.That(Health(world), Is.GreaterThan(admittedHealth), history);
            Assert.That(world.Residents.GetRecentActivity(ResidentNeedTests.Person).Any(e =>
                world.Medicine.Procedures.Any(p => e.Description.Contains(p.Label + " 완료"))), Is.True, history);
            Assert.That(world.Construction.Workforce.SetPaused(ResidentNeedTests.Person, false), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(ResidentNeedTests.Person, ResidentWorkKinds.Hauling, 1), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(ResidentNeedTests.Person, ResidentWorkKinds.Construction, 1), Is.True);
            Assert.That(world.Construction.TryStart(RecoverySite, "table", new CellCoord(16, 0), 0, out var error), Is.True, error);
            Until(world, () => world.Facilities.TryGetSnapshot(RecoverySite, out _), "The recovered resident did not return to actual hauling/construction.");
        }
    }
}
