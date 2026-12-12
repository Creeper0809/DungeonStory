using System;
using System.Collections.Generic;
using DungeonStory.World.Battlefields;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class FieldBattleVictoryContractTests
    {
        private sealed class Characters : IBattlefieldCharacters
        {
            internal readonly HashSet<string> Down = new();
            internal readonly Dictionary<string, double> Walking = new() { ["a"] = 1, ["b"] = 1, ["c"] = 1 };
            internal bool DamageEnabled = true;
            public bool TryRead(string id, out BattlefieldCondition value)
            { value = new BattlefieldCondition(Down.Contains(id), Down.Contains(id), Walking.GetValueOrDefault(id)); return Walking.ContainsKey(id); }
            public void AdvanceNeeds(string id, double seconds, bool working) { }
            public bool ChoosesCombat(string id) => true;
            public bool TryHit(string id, uint seed, double damage) { if (DamageEnabled) Down.Add(id); return true; }
            public void Record(string id, string outcome, string field, CellCoord cell) { }
        }
        private static BattlefieldSimulation Simulation(Characters characters)
        {
            var cells = new CellData[3]; var floors = new BoundaryEdit[3]; var standing = new CellCoord[3];
            for (int x = 0; x < 3; x++)
            {
                cells[x] = new CellData(TerrainKind.Ground, CellArea.Exterior); standing[x] = new CellCoord(x, 0);
                floors[x] = new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor));
            }
            var layout = new BattlefieldLayout(3, 1, cells, floors, Array.Empty<TraversalLink>(), standing, Array.Empty<CellCoord>());
            var simulation = new BattlefieldSimulation(characters);
            simulation.Configure(new[] { new FieldBattleDefinition("plain", layout, new CellCoord(0, 0), new CellCoord(2, 0), 1, 1, 1) });
            return simulation;
        }
        private static void Begin(BattlefieldSimulation simulation, bool extra = false)
        { Assert.That(simulation.TryBegin("battle", "plain", extra ? new[] { "a", "c" } : new[] { "a" }, new[] { "b" }, out var reason), Is.True, reason); }
        private static BattlefieldView Read(BattlefieldSimulation simulation)
        { Assert.That(simulation.TryRead("battle", out var view), Is.True); return view; }

        [Test]
        public void AllOpponentsDownProducesWinnerIncludingFailedWithdrawal()
        {
            var bodies = new Characters(); var battle = Simulation(bodies); Begin(battle); battle.Advance(1);
            Assert.That(Read(battle).Phase, Is.EqualTo(FieldBattlePhase.Complete));
            Assert.That(Read(battle).WinningSide, Is.EqualTo(0));
            Assert.That(bodies.Down.Contains("b"), Is.True);
            Assert.That(bodies.Down.Contains("a"), Is.False);
            var retreatBodies = new Characters { DamageEnabled = false }; var retreat = Simulation(retreatBodies); Begin(retreat);
            retreat.Advance(1);
            Assert.That(retreat.TryWithdraw("battle", 0, out var reason), Is.True, reason);
            retreatBodies.Walking["a"] = 0; retreatBodies.DamageEnabled = true;
            retreat.Advance(1);
            Assert.That(Read(retreat).Phase, Is.EqualTo(FieldBattlePhase.Complete));
            Assert.That(Read(retreat).WinningSide, Is.EqualTo(1));
            Assert.That(retreatBodies.Down.Contains("a"), Is.True);
            foreach (var member in Read(retreat).Members) Assert.That(member.Withdrawn, Is.False);
        }

        [Test]
        public void AnySuccessfulExitPreventsCaptureVictoryEvenWhenOtherRetreatersFall()
        {
            var bodies = new Characters { DamageEnabled = false }; var battle = Simulation(bodies); Begin(battle, true);
            battle.Advance(1);
            Assert.That(battle.TryWithdraw("battle", 0, out var reason), Is.True, reason);
            bodies.Walking["c"] = 0; bodies.DamageEnabled = true;
            battle.Advance(1);
            var view = Read(battle);
            Assert.That(view.Phase, Is.EqualTo(FieldBattlePhase.Complete));
            Assert.That(view.WinningSide, Is.EqualTo(-1));
            bool escaped = false, down = false;
            foreach (var member in view.Members)
            {
                if (member.Id == "a") { escaped = member.Withdrawn; Assert.That(member.Cell, Is.EqualTo(new CellCoord(0, 0))); }
                if (member.Id == "c") down = member.Down;
            }
            Assert.That(escaped, Is.True); Assert.That(down, Is.True);
        }

        [Test]
        public void VictoryRoundtripPreservesResultAndLegacyCompletionReconstructsIt()
        {
            var bodies = new Characters(); var original = Simulation(bodies); Begin(original); original.Advance(1);
            var saved = JsonUtility.FromJson<BattlefieldCheckpoint>(JsonUtility.ToJson(original.Capture()));
            Assert.That(saved.version, Is.EqualTo(2));
            Assert.That(saved.sessions[0].winningSide, Is.EqualTo(0));
            var restored = Simulation(bodies); restored.Restore(saved);
            Assert.That(Read(restored).WinningSide, Is.EqualTo(0));
            var invalid = original.Capture(); invalid.sessions[0].winningSide = 2;
            Assert.Throws<ArgumentException>(() => restored.Restore(invalid));
            Assert.That(Read(restored).WinningSide, Is.EqualTo(0));
            var legacy = original.Capture(); legacy.version = 1; legacy.sessions[0].winningSide = -1;
            var restoredLegacy = Simulation(bodies); restoredLegacy.Restore(legacy);
            Assert.That(Read(restoredLegacy).WinningSide, Is.EqualTo(0));
            var activeBodies = new Characters { DamageEnabled = false }; var active = Simulation(activeBodies); Begin(active);
            var invalidActive = active.Capture(); invalidActive.sessions[0].winningSide = 0;
            Assert.Throws<ArgumentException>(() => active.Restore(invalidActive));
            Assert.That(Read(active).WinningSide, Is.EqualTo(-1));
        }
    }
}
