using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class LocalCombatInjuryTests
    {
        [Test]
        public static void Verify()
        {
            var world = ResidentNeedTests.World(r => ResidentNeedTests.HoldNeedsAtFraction(r));
            Assert.That(world.Facilities.TryPlaceForSetup("watch", "watch-turret", new CellCoord(0, 0), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryPlaceForSetup("jail", "prison-workshop", new CellCoord(9, 0), 0, out error), Is.True, error);
            Assert.That(world.Defense.TryEnter("invader:scout", new CellCoord(2, 0), new CellCoord(16, 0)), Is.True);
            string id = world.Defense.ReadInvader(0).CharacterId;
            double[] Health(GridWorld source) => Enumerable.Range(0, source.Bodies.GetPartCount(id))
                .Select(i => source.Bodies.TryReadPart(id, i, out var part) ? part.Health : -1).ToArray();
            var initial = Health(world);
            var previous = ResidentNeedTests.Save(world);
            world.Tick(.1, new EnvironmentStepInputs(20, 70));
            Assert.That(world.Defense.Hits, Is.EqualTo(1));
            var struck = Health(world);
            Assert.That(struck.Where((value, i) => value < initial[i]).Count(), Is.EqualTo(1));
            Assert.That(world.Bodies.TryReadVitals(id, out var hit), Is.True);
            Assert.That(hit.BloodLoss, Is.Positive);
            Assert.That(world.Defense.ReadInvader(0).Readiness, Is.EqualTo(hit.IsDowned ? 0 : hit.Consciousness));
            var saved = ResidentNeedTests.Save(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out error), Is.True, error);
            Assert.That(Health(loaded), Is.EqualTo(struck));
            CharacterRecruitmentTests.WoundForSurrender(loaded, id);
            var capturable = Health(loaded);
            Assert.That(loaded.TryCaptureInvader(id, "jail", out error), Is.True, error);
            Assert.That(Health(loaded), Is.EqualTo(capturable), "Taking custody must preserve the local hit exactly once.");

            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(previous, world, out var vulnerable, out error), Is.True, error);
            for (int i = 0; i < 3; i++)
            {
                Assert.That(vulnerable.Bodies.TryInjure(id, "arm:left", 22), Is.True);
                Assert.That(vulnerable.Bodies.TryTreat(id, "arm:left", 22), Is.True);
            }
            Assert.That(vulnerable.Bodies.TryInjure(id, "arm:left", 9), Is.True);
            Assert.That(vulnerable.Bodies.TryTreat(id, "arm:left", 9), Is.True);
            Assert.That(vulnerable.Bodies.TryReadVitals(id, out var beforeHit) && !beforeHit.IsDowned, Is.True);
            vulnerable.Tick(.1, new EnvironmentStepInputs(20, 70));
            Assert.That(vulnerable.Bodies.TryReadVitals(id, out var afterHit) && afterHit.IsDowned, Is.True);
            Assert.That(vulnerable.Defense.ActiveCount, Is.EqualTo(1), "A downed invader remains available for custody.");
            Assert.That(vulnerable.Defense.Defeated, Is.Zero);
            Assert.That(vulnerable.Defense.ReadInvader(0).IsDowned, Is.True);
            Assert.That(vulnerable.Defense.ReadInvader(0).Readiness, Is.Zero);
            Assert.That(vulnerable.Residents.GetRecentActivity(id).Count(entry => entry.Description.Contains("공격을 받고 쓰러졌다")), Is.EqualTo(1));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(vulnerable), world, out var stillDown, out error), Is.True, error);
            Assert.That(stillDown.Residents.GetRecentActivity(id).Count(entry => entry.Description.Contains("공격을 받고 쓰러졌다")), Is.EqualTo(1));

            Assert.That(stillDown.Defense.ReadInvader(0).IsDowned, Is.True);
            Assert.That(stillDown.Defense.ReadInvader(0).Readiness, Is.Zero);
            var downedWounds = Health(stillDown);
            Assert.That(stillDown.TryCaptureInvader(id, "jail", out error), Is.True, error);
            Assert.That(Health(stillDown), Is.EqualTo(downedWounds));
            Assert.That(stillDown.Defense.ActiveCount, Is.Zero);
            Assert.That(stillDown.Defense.Captured, Is.EqualTo(1));

            ResidentNeedTests.WriteLegacySandboxNeeds(previous, 28);
            previous.defense.invaders.Single().hp = 3;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(previous, world, out var migrated, out error), Is.True, error);
            var legacyWounds = Health(migrated);
            Assert.That(legacyWounds.Where((value, i) => value < initial[i]).Count(), Is.GreaterThan(1));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(migrated), world, out var resumed, out error), Is.True, error);
            Assert.That(Health(resumed), Is.EqualTo(legacyWounds));
        }
    }
}
