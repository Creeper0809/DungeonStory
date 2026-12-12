using System;
using System.Collections.Generic;
using DungeonStory.World.Battlefields;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class BattlefieldContractTests
    {
        private sealed class Characters : IBattlefieldCharacters
        {
            internal readonly Dictionary<string, double> Health = new();
            internal readonly Dictionary<string, double> Walking = new();
            internal int Hits, Needs, Records;
            internal readonly List<uint> Seeds = new();
            internal Characters(params string[] ids)
            { foreach (string id in ids) { Health.Add(id, 10); Walking.Add(id, 1); } }
            public bool TryRead(string id, out BattlefieldCondition condition)
            {
                condition = default;
                if (!Health.TryGetValue(id, out double value)) return false;
                condition = new BattlefieldCondition(value <= 0, value < 10, Walking[id]); return true;
            }
            public void AdvanceNeeds(string id, double seconds, bool working)
            { Assert.That(Health.ContainsKey(id), Is.True); Needs++; }
            public bool ChoosesCombat(string id) => Health.ContainsKey(id);
            public bool TryHit(string id, uint seed, double damage)
            {
                if (!Health.ContainsKey(id)) return false;
                Health[id] -= damage; Hits++; Seeds.Add(seed); return true;
            }
            public void Record(string id, string outcome, string field, CellCoord cell)
            { Assert.That(Health.ContainsKey(id), Is.True); Records++; }
            internal Characters Copy()
            {
                var copy = new Characters();
                foreach (var row in Health) { copy.Health.Add(row.Key, row.Value); copy.Walking.Add(row.Key, Walking[row.Key]); }
                return copy;
            }
        }

        private static BattlefieldLayout Layout(bool door = false)
        {
            var cells = new CellData[9]; var standing = new CellCoord[9];
            var boundaries = new List<BoundaryEdit>();
            for (int x = 0; x < 9; x++)
            {
                cells[x] = new CellData(TerrainKind.Ground, CellArea.Exterior); standing[x] = new CellCoord(x, 0);
                boundaries.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            }
            if (door) boundaries.Add(new BoundaryEdit(new BoundaryCoord(4, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.ClosedDoor)));
            return new BattlefieldLayout(9, 1, cells, boundaries, Array.Empty<TraversalLink>(), standing, Array.Empty<CellCoord>());
        }
        private static BattlefieldSimulation Simulation(Characters characters)
        {
            var simulation = new BattlefieldSimulation(characters);
            simulation.Configure(new[] { new FieldBattleDefinition("plain", Layout(), new CellCoord(0, 0), new CellCoord(8, 0), 1, 1, .1) });
            return simulation;
        }
        private static void Begin(BattlefieldSimulation simulation)
        { Assert.That(simulation.TryBegin("battle", "plain", new[] { "a" }, new[] { "b" }, out var reason), Is.True, reason); }
        private static BattlefieldView Read(BattlefieldSimulation simulation)
        { Assert.That(simulation.TryRead("battle", out var view), Is.True); return view; }
        private static BattlefieldMemberView Member(BattlefieldView view, string id)
        {
            foreach (var member in view.Members) if (member.Id == id) return member;
            throw new AssertionException("Missing battlefield member " + id);
        }

        [Test]
        public void WalkerUsesWalkingRateAndClosedDoorBlocksUntilOpened()
        {
            var map = new BattlefieldMap(Layout(true));
            var walker = new BattlefieldWalker(new CellCoord(0, 0));
            Assert.That(map.Route(walker.Cell, new CellCoord(8, 0)), Is.Null);
            Assert.Throws<InvalidOperationException>(() => walker.Advance(map, new CellCoord(8, 0), 1, 1, 1));
            Assert.That(walker.Cell, Is.EqualTo(new CellCoord(0, 0)));
            Assert.That(map.TryOpenDoor(new BoundaryCoord(4, 0, BoundaryAxis.Vertical), out var reason), Is.True, reason);
            Assert.That(map.TryOpenDoor(new BoundaryCoord(4, 0, BoundaryAxis.Vertical), out reason), Is.True, reason);
            Assert.That(map.TryOpenDoor(new BoundaryCoord(0, 0, BoundaryAxis.Horizontal), out _), Is.False);
            walker.Advance(map, new CellCoord(8, 0), 1, .5, 1);
            Assert.That(walker.Cell, Is.EqualTo(new CellCoord(0, 0)));
            walker.Advance(map, new CellCoord(8, 0), 1, .5, 1);
            Assert.That(walker.Cell, Is.EqualTo(new CellCoord(1, 0)));
            walker.Advance(map, new CellCoord(8, 0), 10, 0, 1);
            Assert.That(walker.Cell, Is.EqualTo(new CellCoord(1, 0)));
            walker.Advance(map, new CellCoord(8, 0), 7, 1, 1);
            Assert.That(walker.Cell, Is.EqualTo(new CellCoord(8, 0)));
        }

        [Test]
        public void StrikeCadenceAndSeedContinueFromSavedProgress()
        {
            var strikes = new DungeonStory.World.Tactics.StrikeCadence(); strikes.Advance(1.25);
            Assert.That(strikes.TryTake(1, out uint first), Is.True);
            Assert.That(first, Is.EqualTo(2654435761u));
            Assert.That(strikes.TryTake(1, out _), Is.False);
            var restored = new DungeonStory.World.Tactics.StrikeCadence(); restored.Restore(strikes.Elapsed, strikes.Count, 1);
            restored.Advance(.75); strikes.Advance(.75);
            Assert.That(restored.TryTake(1, out uint actual), Is.True);
            Assert.That(strikes.TryTake(1, out uint expected), Is.True);
            Assert.That(actual, Is.EqualTo(expected));
            Assert.That(restored.Count, Is.EqualTo(2));
            Assert.Throws<ArgumentException>(() => restored.Restore(1, 2, 1));
            Assert.That(restored.Count, Is.EqualTo(2));
            Assert.That(restored.Elapsed, Is.EqualTo(0));
        }

        [Test]
        public void DuplicateActorBeginRejectsAtomicallyAndExistingBattleContinues()
        {
            var characters = new Characters("a", "b", "c", "d"); var simulation = Simulation(characters);
            Assert.That(simulation.TryBegin("invalid", "plain", new[] { "a" }, new[] { "a" }, out _), Is.False);
            Assert.That(simulation.IsDeployed("a"), Is.False);
            Assert.That(characters.Records, Is.EqualTo(0));
            Begin(simulation);
            Assert.That(simulation.TryBegin("other", "plain", new[] { "c" }, new[] { "a" }, out _), Is.False);
            Assert.That(simulation.IsDeployed("c"), Is.False);
            Assert.That(simulation.TryRead("other", out _), Is.False);
            Assert.That(characters.Records, Is.EqualTo(2));
            simulation.Advance(1);
            Assert.That(Member(Read(simulation), "a").Cell, Is.EqualTo(new CellCoord(1, 0)));
            Assert.That(characters.Needs, Is.EqualTo(2));
            Assert.That(simulation.TryBegin("other", "plain", new[] { "c" }, new[] { "d" }, out var reason), Is.True, reason);
        }

        [Test]
        public void WithdrawalCompletesOnlyAfterReachingActualEntry()
        {
            var characters = new Characters("a", "b"); var simulation = Simulation(characters); Begin(simulation);
            simulation.Advance(2);
            Assert.That(Member(Read(simulation), "a").Cell, Is.EqualTo(new CellCoord(2, 0)));
            Assert.That(simulation.TryWithdraw("battle", 0, out var reason), Is.True, reason);
            simulation.Advance(.5);
            Assert.That(Read(simulation).Phase, Is.EqualTo(FieldBattlePhase.Withdrawing));
            Assert.That(Member(Read(simulation), "a").Withdrawn, Is.False);
            Assert.That(simulation.TryAcknowledge("battle", out _), Is.False);
            simulation.Advance(1.5);
            Assert.That(Read(simulation).Phase, Is.EqualTo(FieldBattlePhase.Complete));
            Assert.That(Member(Read(simulation), "a").Cell, Is.EqualTo(new CellCoord(0, 0)));
            Assert.That(Member(Read(simulation), "a").Withdrawn, Is.True);
            Assert.That(simulation.TryAcknowledge("battle", out reason), Is.True, reason);
            Assert.That(simulation.IsDeployed("a"), Is.False);
        }

        [Test]
        public void JsonRestoreDoesNotReplayHitsAndResumesAttackCadence()
        {
            var characters = new Characters("a", "b"); var original = Simulation(characters); Begin(original);
            for (int i = 0; i < 4; i++) original.Advance(1);
            Assert.That(characters.Hits, Is.GreaterThan(0));
            original.Advance(.25);
            var saved = JsonUtility.FromJson<BattlefieldCheckpoint>(JsonUtility.ToJson(original.Capture()));
            var restoredCharacters = characters.Copy(); var restored = Simulation(restoredCharacters);
            restored.Restore(saved);
            Assert.That(restoredCharacters.Hits, Is.EqualTo(0));
            Assert.That(restoredCharacters.Needs, Is.EqualTo(0));
            Assert.That(restoredCharacters.Records, Is.EqualTo(0));
            foreach (string id in new[] { "a", "b" })
            {
                Assert.That(Member(Read(restored), id).Cell, Is.EqualTo(Member(Read(original), id).Cell));
                Assert.That(restoredCharacters.Health[id], Is.EqualTo(characters.Health[id]));
            }
            int previousHits = characters.Hits; int previousSeeds = characters.Seeds.Count;
            original.Advance(.75); restored.Advance(.75);
            Assert.That(restoredCharacters.Hits, Is.EqualTo(characters.Hits - previousHits).And.GreaterThan(0));
            Assert.That(restoredCharacters.Seeds, Is.EqualTo(characters.Seeds.GetRange(previousSeeds, characters.Seeds.Count - previousSeeds)));
            foreach (string id in new[] { "a", "b" }) Assert.That(restoredCharacters.Health[id], Is.EqualTo(characters.Health[id]));
        }

        [Test]
        public void DuplicateSavedMemberRejectsWithoutReplacingLiveBattle()
        {
            var characters = new Characters("a", "b"); var simulation = Simulation(characters); Begin(simulation);
            simulation.Advance(1);
            var before = Read(simulation); int records = characters.Records; int needs = characters.Needs;
            var malformed = simulation.Capture(); malformed.sessions[0].members[1].id = "a";
            Assert.Throws<ArgumentException>(() => simulation.Restore(malformed));
            Assert.That(Read(simulation).Phase, Is.EqualTo(before.Phase));
            foreach (string id in new[] { "a", "b" })
            {
                Assert.That(Member(Read(simulation), id).Cell, Is.EqualTo(Member(before, id).Cell));
                Assert.That(simulation.IsDeployed(id), Is.True);
            }
            Assert.That(characters.Records, Is.EqualTo(records));
            Assert.That(characters.Needs, Is.EqualTo(needs));
            simulation.Advance(1);
            Assert.That(Member(Read(simulation), "a").Cell, Is.EqualTo(new CellCoord(2, 0)));
        }
        [Test]
        public void CompletedFieldKeepsItsJournalLocationAfterAcknowledgementAndRestore()
        {
            var characters = new Characters("a", "b"); var simulation = Simulation(characters); Begin(simulation);
            Assert.That(simulation.TryWithdraw("battle", 0, out _), Is.True);
            simulation.Advance(.1);
            Assert.That(simulation.TryAcknowledge("battle", out _), Is.True);
            var saved = simulation.Capture();
            Assert.That(saved.sessions.Length, Is.Zero); Assert.That(saved.sites.Length, Is.EqualTo(1));
            var restored = Simulation(characters); restored.Restore(saved);
            Assert.That(restored.IsSavedLocationValid(saved, "battle", new CellCoord(0, 0)), Is.True);
            Assert.That(restored.IsSavedLocationValid(saved, "unknown", new CellCoord(0, 0)), Is.False);
            Assert.That(restored.IsSavedLocationValid(saved, "battle", new CellCoord(0, 1)), Is.False);
            Assert.That(restored.TryBegin("battle", "plain", new[] { "a" }, new[] { "b" }, out _), Is.False);
        }
    }
}
