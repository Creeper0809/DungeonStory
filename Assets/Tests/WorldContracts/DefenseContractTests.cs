using DungeonStory.World.Authoring;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class DefenseContractTests
    {
        private const string Brute = "invader:brute", Scout = "invader:scout";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        public static void Verify()
        {
            EntryAndMovementRequireAnAccessibleRoute();
            AVisitingScoutResumesWalkingWhenItsLegIsTreated();
            ScoutSlowsWhenEnteringShallowWater();
            StairTraversalUsesTheAuthoredDurationAndScoutPace();
            TransportLinksKeepTheirConfiguredDuration();
            CompletedTowerSelectsNearestAndPreservesWoundsAndCooldown();
            BurstHitsTheLeadingGroupAndKeepsDownedInvaders();
        }

        [Test]
        public static void EntryAndMovementRequireAnAccessibleRoute()
        {
            var world = Sandbox();
            var gate = new BoundaryCoord(2, 0, BoundaryAxis.Vertical);
            var goal = new CellCoord(4, 0);
            Assert.That(world.Defense.TryEnter("unknown", default, goal), Is.False);
            SetEdge(world, gate, BoundaryKind.ClosedDoor);
            Assert.That(world.Defense.TryEnter(Scout, default, goal), Is.False);
            Assert.That(world.Defense.Entered, Is.Zero);
            SetEdge(world, gate, BoundaryKind.OpenDoor);
            Assert.That(world.Defense.TryEnter(Scout, default, goal), Is.True);
            SetEdge(world, gate, BoundaryKind.ClosedDoor);
            world.Tick(3, Air);
            Assert.That(world.Defense.ActiveCount, Is.EqualTo(1));
            Assert.That(world.Defense.ReadInvader(0).X, Is.LessThan(2));
            SetEdge(world, gate, BoundaryKind.OpenDoor);
            world.Tick(3, Air);
            Assert.That(world.Defense.Escaped, Is.EqualTo(1));
            Assert.That(world.Defense.ActiveCount, Is.Zero);
        }

        [Test]
        public static void AVisitingScoutResumesWalkingWhenItsLegIsTreated()
        {
            var world = Sandbox();
            Assert.That(world.Defense.TryEnter(Scout, default, new CellCoord(6, 0)), Is.True);
            string id = world.Defense.ReadInvader(0).CharacterId;
            Assert.That(world.Bodies.TryInjure(id, "leg:left", 100), Is.True);
            Assert.That(world.Bodies.TryInjure(id, "leg:right", 100), Is.True);
            world.Tick(1, Air);
            Assert.That(world.Defense.ReadInvader(0).X, Is.Zero);
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out var error), Is.True, error);
            Assert.That(restored.Bodies.TryTreat(id, "leg:right", 100), Is.True);
            restored.Tick(1, Air);
            // One functioning leg caps combat movement at .25 + .75 * .5 = .625.
            Assert.That(restored.Defense.ReadInvader(0).X, Is.EqualTo(2 * .625).Within(.001));
        }

        [Test]
        public static void ScoutSlowsWhenEnteringShallowWater()
        {
            var source = Sandbox();
            var save = GridWorldPersistence.CaptureForSceneReload(source);
            save.cells[1] = (int)TerrainKind.ShallowWater;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, source, out var world, out var reason), Is.True, reason);
            Assert.That(world.Defense.TryEnter(Scout, default, new CellCoord(2, 0)), Is.True);
            world.Tick(.5, Air);
            Assert.That(world.Defense.ReadInvader(0).X, Is.EqualTo(.5).Within(.001));
            world.Tick(.8, Air);
            Assert.That(world.Defense.ReadInvader(0).X, Is.EqualTo(1.6).Within(.001));
        }

        [Test]
        public static void StairTraversalUsesTheAuthoredDurationAndScoutPace()
        {
            var world = Sandbox();
            var destination = new CellCoord(10, 0);
            Assert.That(world.TryAddTraversalLink(new TraversalLink("short-stairs", default, destination,
                TraversalKind.Stairs, 400), out _), Is.True);
            Assert.That(world.Defense.TryEnter(Scout, default, destination), Is.True);
            world.Tick(1, Air);
            Assert.That(world.Defense.ReadInvader(0).X, Is.EqualTo(5).Within(.001));
            world.Tick(1.1, Air);
            Assert.That(world.Defense.Escaped, Is.EqualTo(1));
        }

        [Test]
        public static void TransportLinksKeepTheirConfiguredDuration()
        {
            ATransportLinkKeepsItsDurationForAnInjuredScout(TraversalKind.Portal);
            ATransportLinkKeepsItsDurationForAnInjuredScout(TraversalKind.Elevator);
        }

        private static void ATransportLinkKeepsItsDurationForAnInjuredScout(TraversalKind kind)
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var scout = Object.Instantiate(AssetDatabase.LoadMainAssetAtPath(folder + "Scout invader.asset"));
            var pace = Object.Instantiate(AssetDatabase.LoadMainAssetAtPath(folder + "Running pace.asset"));
            try
            {
                using var movement = new SerializedObject(pace);
                movement.FindProperty("allowedKinds").intValue = (int)(TraversalKind.Walk | kind);
                movement.ApplyModifiedPropertiesWithoutUndo();
                using var blueprint = new SerializedObject(scout);
                blueprint.FindProperty("movement").objectReferenceValue = pace;
                blueprint.ApplyModifiedPropertiesWithoutUndo();
                var world = ResidentNeedTests.World(_ => { }, catalog =>
                {
                    var invaders = catalog.FindProperty("invaders");
                    invaders.arraySize = 1;
                    invaders.GetArrayElementAtIndex(0).objectReferenceValue = scout;
                });
                var destination = new CellCoord(10, 0);
                Assert.That(world.TryAddTraversalLink(new TraversalLink("transport", default, destination, kind, 100), out _), Is.True);
                Assert.That(world.Defense.TryEnter(Scout, default, destination), Is.True);
                string id = world.Defense.ReadInvader(0).CharacterId;
                Assert.That(world.Bodies.TryInjure(id, "leg:left", 100), Is.True);
                Assert.That(world.Bodies.TryInjure(id, "leg:right", 100), Is.True);
                world.Tick(1.2, Air);
                Assert.That(world.Defense.ActiveCount, Is.EqualTo(1), "A downed invader cannot board a transport.");
                Assert.That(world.Bodies.TryTreat(id, "leg:right", 100), Is.True);
                world.Tick(.9, Air);
                Assert.That(world.Defense.ActiveCount, Is.EqualTo(1));
                Assert.That(world.Defense.ReadInvader(0).X, Is.EqualTo(kind == TraversalKind.Portal ? 0 : 9).Within(.001));
                world.Tick(.2, Air);
                Assert.That(world.Defense.Escaped, Is.EqualTo(1));
            }
            finally
            {
                Object.DestroyImmediate(pace);
                Object.DestroyImmediate(scout);
            }
        }

        [Test]
        public static void CompletedTowerSelectsNearestAndPreservesWoundsAndCooldown()
        {
            var world = Sandbox();
            var jobs = world.Construction;
            var site = new CellCoord(4, 1);
            var goal = new CellCoord(11, 0);
            for (int x = 0; x <= 5; x++)
                SetEdge(world, new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), BoundaryKind.Floor);
            Assert.That(jobs.TryStart("unfinished", "watch-turret", site, 0, out var error), Is.True, error);
            Assert.That(world.Defense.TryEnter(Scout, new CellCoord(4, 0), goal), Is.True);
            world.Tick(.2, Air);
            Assert.That(world.Defense.Shots, Is.Zero);
            Assert.That(jobs.TryCancel("unfinished", out error), Is.True, error);
            world.Tick(4, Air);
            Assert.That(world.Defense.Escaped, Is.EqualTo(1));
            Assert.That(world.Defense.Shots, Is.Zero);
            Assert.That(jobs.TryAddSupply("depot", new CellCoord(1, 1), 10, out error), Is.True, error);
            Assert.That(jobs.TryDepositSupply("depot", "wood", 2), Is.True);
            Assert.That(jobs.TryDepositSupply("depot", "stone", 2), Is.True);
            Assert.That(jobs.Workforce.TryAdd("builder", new CellCoord(2, 1), 4), Is.True);
            Assert.That(jobs.TryStart("watch", "watch-turret", site, 0, out error), Is.True, error);
            for (int step = 0; step < 300 && !world.Facilities.TryGetSnapshot("watch", out _); step++)
                world.Tick(.1, Air);
            Assert.That(world.Facilities.TryGetSnapshot("watch", out _), Is.True, "Builder did not finish the turret.");
            Assert.That(world.Defense.OperationalTowers, Is.EqualTo(1));
            Assert.That(world.Defense.TryEnter(Brute, new CellCoord(1, 0), goal), Is.True);
            var farId = world.Defense.Entered;
            Assert.That(world.Defense.TryEnter(Brute, new CellCoord(4, 0), goal), Is.True);
            var nearId = world.Defense.Entered;
            world.Tick(.1, Air);
            Assert.That(Wounds(world, farId), Is.Zero);
            Assert.That(Wounds(world, nearId), Is.Positive);

            double firstWounds = Wounds(world, nearId);
            Assert.That(world.Defense.ReadInvader(1).IsDowned, Is.True, "The first localized hit incapacitates the nearest raider.");
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out error), Is.True, error);
            Assert.That(Wounds(loaded, nearId), Is.EqualTo(firstWounds));
            Assert.That(loaded.Defense.ReadInvader(1).IsDowned, Is.True);
            loaded.Tick(.4, Air);
            Assert.That(loaded.Defense.Shots, Is.EqualTo(1), "Reload allowed an early shot.");
            loaded.Tick(.7, Air);
            Assert.That(loaded.Defense.Shots, Is.EqualTo(2));
            Assert.That(Wounds(loaded, nearId), Is.EqualTo(firstWounds), "A downed raider must not receive another shot.");
            Assert.That(Wounds(loaded, farId), Is.Positive, "The next shot selects the remaining able raider.");

            save.defense.cooldowns[0].site = "depot";
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var rejected, out error), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(error, Does.Contain("cooldown"));
            save.defense.cooldowns[0].site = "watch";
            save.defense.invaders[0].kind = "missing-invader-definition";
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out rejected, out error), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(error, Does.Contain("invader"));
            Assert.That(Wounds(world, nearId), Is.EqualTo(firstWounds));
        }

        [Test]
        public static void BurstHitsTheLeadingGroupAndKeepsDownedInvaders()
        {
            var world = Sandbox();
            SetEdge(world, new BoundaryCoord(3, 1, BoundaryAxis.Horizontal), BoundaryKind.Floor);
            Assert.That(world.Facilities.TryPlaceForSetup("burst", "burst-turret", new CellCoord(3, 1), 0,
                out var error), Is.True, error);
            var goal = new CellCoord(11, 0);
            Assert.That(world.Defense.TryEnter(Brute, new CellCoord(3, 0), goal), Is.True);
            var brute = world.Defense.Entered;
            Assert.That(world.Defense.TryEnter(Scout, new CellCoord(5, 0), goal), Is.True);
            var scout = world.Defense.Entered;
            Assert.That(world.Defense.TryEnter(Scout, new CellCoord(6, 0), goal), Is.True);
            var leader = world.Defense.Entered;
            world.Tick(.1, Air);
            Assert.That(world.Defense.Shots, Is.EqualTo(1));
            Assert.That(world.Defense.Hits, Is.EqualTo(2));
            Assert.That(Wounds(world, brute), Is.Zero);
            Assert.That(Wounds(world, scout), Is.Positive);
            Assert.That(Wounds(world, leader), Is.Positive);
            Assert.That(world.Defense.ReadShot(0).TargetX, Is.GreaterThanOrEqualTo(6));
            SetEdge(world, new BoundaryCoord(7, 0, BoundaryAxis.Vertical), BoundaryKind.ClosedDoor);
            for (int step = 0; step < 600 && world.Defense.DownedCount < 2; step++) world.Tick(.1, Air);
            Assert.That(world.Defense.DownedCount, Is.GreaterThanOrEqualTo(2));
            Assert.That(world.Defense.Defeated, Is.Zero);
            Assert.That(world.Defense.Escaped, Is.Zero);
            Assert.That(world.Defense.ActiveCount, Is.EqualTo(3));
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out error), Is.True, error);
            Assert.That(restored.Defense.DownedCount, Is.EqualTo(world.Defense.DownedCount));
            Assert.That(restored.Defense.ActiveCount, Is.EqualTo(3));
        }

        private static GridWorld Sandbox() => AssetDatabase.LoadAssetAtPath<GridDefinitionSO>(
            "Assets/Settings/World/GridSandbox.asset").CreateWorld();

        private static void SetEdge(GridWorld world, BoundaryCoord edge, BoundaryKind kind) =>
            Assert.That(world.TryChangeBoundary(edge, new CellBoundary(kind), out _, out var error), Is.True, error.ToString());

        internal static double Wounds(GridWorld world, long id)
        {
            for (int i = 0; i < world.Defense.ActiveCount; i++)
            {
                var invader = world.Defense.ReadInvader(i);
                if (invader.Id != id) continue;
                double wounds = 0;
                for (int slot = 0; slot < world.Bodies.GetPartCount(invader.CharacterId); slot++)
                {
                    Assert.That(world.Bodies.TryReadPart(invader.CharacterId, slot, out var part), Is.True);
                    wounds += part.MaxHealth - part.Health;
                }
                return wounds;
            }
            throw new AssertionException($"Missing active invader {id}.");
        }
    }
}
