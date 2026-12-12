using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ChildcareLegacyTests
    {
        [Test]
        public static void Verify()
        {
            CaptivityContractTests.LegacyUnderageEscortReturnsToTheDispatchQueue();
            RestoreSurgeryWithYoungClinician();
            RestoreShopWithYoungWorker(true);
            RestoreShopWithYoungWorker(false);
        }

        private static void RestoreSurgeryWithYoungClinician()
        {
            var (world, _, _, patient) = ReproductiveMedicineTests.Frames().First(f => f.scenario == 1 && f.moment == "started");
            Assert.That(world.Medicine.TryRead(patient, out var order), Is.True);
            Assert.That(order.Progress, Is.GreaterThan(0).And.LessThan(1));
            Assert.That(world.Bodies.IsContracepted(patient), Is.False);
            var restored = RestoreWithYoungerWorker(world, order.ClinicianId);
            Assert.That(world.Medicine.TryRead(patient, out var original), Is.True);
            Assert.That(original.Progress, Is.EqualTo(order.Progress));
            Assert.That(restored.Medicine.TryRead(patient, out _), Is.False);
            Assert.That(restored.Bodies.IsContracepted(patient), Is.False);
            Assert.That(restored.Residents.GetRecentActivity(patient).Any(e =>
                e.Description.Contains(order.Label) && e.Description.Contains("중단")), Is.True);
            restored.Tick(10, new EnvironmentStepInputs(20, 70));
            Assert.That(restored.Bodies.IsContracepted(patient), Is.False);
        }

        private static void RestoreShopWithYoungWorker(bool kitchen)
        {
            const string staff = ResidentNeedTests.Person, station = "assigned-station";
            var world = ResidentNeedTests.World(routine => ResidentNeedTests.HoldNeedsAtFraction(routine));
            Assert.That(world.Facilities.TryPlaceForSetup(station, kitchen ? "restaurant-kitchen" : "shop-checkout",
                new CellCoord(3, 0), 0, out string error), Is.True, error);
            bool Assign(GridWorld target) => kitchen
                ? target.Shops.TryAssignCook(station, staff) : target.Shops.TryAssignCashier(station, staff);
            bool Assigned(GridWorld target) => kitchen
                ? target.Shops.TryReadCook(station, out var id) && id == staff
                : target.Shops.TryReadAssignedCheckout(staff, out var checkout) && checkout == station;
            Assert.That(Assign(world), Is.True);
            Assert.That(Assigned(world), Is.True);
            var restored = RestoreWithYoungerWorker(world, staff);
            Assert.That(Assigned(world), Is.True);
            Assert.That(Assigned(restored), Is.False);
            Assert.That(Assign(restored), Is.False);
        }

        private static GridWorld RestoreWithYoungerWorker(GridWorld original, string worker)
        {
            var saved = ResidentNeedTests.Save(original);
            var body = saved.construction.workers.Single(row => row.id == worker).body;
            Assert.That(body.hasAge, Is.True);
            body.ageYears = 7;
            saved.version = 50;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, original, out var rejected, out var error), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(error, Does.Contain(worker));
            saved.version = 49;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, original, out var restored, out error), Is.True, error);
            Assert.That(restored.Bodies.TryReadAge(worker, out var age), Is.True);
            Assert.That(age.Years, Is.EqualTo(7));
            Assert.That(age.Autonomy & ResidentAutonomy.Work, Is.EqualTo(ResidentAutonomy.None));
            return restored;
        }
    }
}
