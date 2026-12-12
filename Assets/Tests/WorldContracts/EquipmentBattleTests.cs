using System;
using System.Collections.Generic;
using DungeonStory.World.Battlefields;
using DungeonStory.World.Equipment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class EquipmentBattleTests
    {
        private sealed class Hands : IBodyAttachments
        {
            public long AttachmentRevision(string actor) => 0;
            public string ReadBodyPlan(string actor) => "hand-body";
            public bool HasAttachment(string actor, string slot, string kind) => slot == "hand" && kind == "grip";
            public bool CanUseAttachment(string actor, string slot, double minimumFunction) => slot == "hand" && minimumFunction <= 1;
            public void CollectCompatibleAttachments(string actor, string kind, double minimumFunction, List<BodyAttachmentPoint> points)
            {
                points.Clear();
                if (kind == "grip" && minimumFunction <= 1) points.Add(new BodyAttachmentPoint("hand", 1));
            }
        }
        private sealed class Characters : IBattlefieldCharacters, ICharacterArmament
        {
            private readonly EquipmentRuntime equipment;
            public readonly List<double> ReceivedByTarget = new List<double>();
            public Characters(bool armed, double range)
            {
                var items = new ItemInstances(_ => true);
                items.RegisterContainer("bag", new StockInventory(2, requiresIdentity: _ => true));
                equipment = new EquipmentRuntime(items, new Hands(), _ => "bag", () => true, null);
                equipment.Configure(new[] { new EquipmentDefinition("sword", "sword", "sword", new EquipmentLayer("grip", 0),
                    new[] { new EquipmentMountRequirement("grip") }, Array.Empty<string>(),
                    new[] { EquipmentFeatures.PersonalWeapon(new CharacterAttack(0.4, 0.5, range)) }) });
                if (armed)
                {
                    Assert.That(items.TryCreate("bag", "sword", out var id), Is.True);
                    Assert.That(equipment.TryWearInitial("attacker", id, out var reason), Is.True, reason);
                }
            }
            public bool TryReadAttack(string actor, out CharacterAttack attack)
            {
                return equipment.Armament.TryReadAttack(actor, out attack);
            }
            public bool TryRead(string id, out BattlefieldCondition state)
            { state = new BattlefieldCondition(false, false, 0); return id == "attacker" || id == "target"; }
            public bool ChoosesCombat(string id) => true;
            public void AdvanceNeeds(string id, double seconds, bool working) { }
            public void Record(string id, string outcome, string field, CellCoord cell) { }
            public bool TryHit(string id, uint seed, double damage)
            { if (id == "target") ReceivedByTarget.Add(damage); return true; }
        }

        private static BattlefieldSimulation Begin(Characters characters, int distance, bool wall = false)
        {
            var cells = new CellData[5];
            var standing = new CellCoord[5];
            var boundaries = new List<BoundaryEdit>();
            for (int x = 0; x < 5; x++)
            {
                cells[x] = new CellData(TerrainKind.Ground, CellArea.Exterior);
                standing[x] = new CellCoord(x, 0);
                boundaries.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            }
            if (wall) boundaries.Add(new BoundaryEdit(new BoundaryCoord(2, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            // A portal keeps this sight-only fixture connected. Stairs require distinct heights.
            var links = wall ? new[] { new TraversalLink("bypass", new CellCoord(0, 0), new CellCoord(4, 0), TraversalKind.Portal, 100, true) }
                : Array.Empty<TraversalLink>();
            var layout = new BattlefieldLayout(5, 1, cells, boundaries, links, standing, Array.Empty<CellCoord>());
            var simulation = new BattlefieldSimulation(characters);
            simulation.Configure(new[] { new FieldBattleDefinition("field", layout, new CellCoord(0, 0), new CellCoord(distance, 0), 1, 1, 0.1) });
            Assert.That(simulation.TryBegin("battle", "field", new[] { "attacker" }, new[] { "target" }, out var reason), Is.True, reason);
            return simulation;
        }

        [Test]
        public void EquippedWeapon_UsesItsDamageAndCadenceAtRange_WithoutMovement()
        {
            var characters = new Characters(true, 3);
            var battle = Begin(characters, 3);
            battle.Advance(0.25);
            Assert.That(characters.ReceivedByTarget, Is.Empty);
            battle.Advance(0.25);
            Assert.That(characters.ReceivedByTarget, Is.EqualTo(new[] { 0.4 }));
            battle.Advance(0.5);
            Assert.That(characters.ReceivedByTarget, Is.EqualTo(new[] { 0.4, 0.4 }));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EquippedWeapon_OutOfRangeOrBehindWall_DoesNotHit(bool wall)
        {
            var characters = new Characters(true, wall ? 4 : 3);
            var battle = Begin(characters, 4, wall);
            battle.Advance(2);
            Assert.That(characters.ReceivedByTarget, Is.Empty);
        }

        [Test]
        public void UnequippedCharacter_UsesExistingFieldDamageAndInterval_OnlyAtContact()
        {
            var adjacent = new Characters(false, 3);
            var battle = Begin(adjacent, 1);
            battle.Advance(0.5);
            Assert.That(adjacent.ReceivedByTarget, Is.Empty);
            battle.Advance(0.5);
            Assert.That(adjacent.ReceivedByTarget, Is.EqualTo(new[] { 0.1 }));
            var distant = new Characters(false, 3);
            Begin(distant, 3).Advance(2);
            Assert.That(distant.ReceivedByTarget, Is.Empty);
        }
    }
}
