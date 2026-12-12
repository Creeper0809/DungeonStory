using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Battlefields;
using DungeonStory.World.Encounters;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class WorldTravelBattleTests
    {
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        public static void Verify() { foreach (var _ in Frames()) { } }
        private static void Until(GridWorld world, Func<bool> ready)
        {
            for (int i = 0; i < 2400 && !ready(); i++) world.Tick(.1, Air);
            Assert.That(ready(), Is.True, "Actual travel/battle must make progress.");
        }
        public static IEnumerable<(GridWorld world, string moment, string encounter, string operation)> Frames(
            Action<GridWorld, string> chooseFight = null, Action<GridWorld, string> requestWithdrawal = null)
        {
            var world = HexCampaignTests.NewGame(111);
            const string second = "원정 동료";
            Assert.That(world.Construction.Workforce.TryAdd(second, new CellCoord(3, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(second), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("battle-store", "warehouse", new CellCoord(6, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem("battle-store", "wood", 2), Is.True);
            Assert.That(world.Defense.TryPlanRaid("warehouse-raid", "battle-store", "invader:scout", new CellCoord(0, 0), 1, 2, 0, out reason), Is.True, reason);
            Assert.That(world.Campaign.TryDepart(HexCampaignTests.Fort, new[] { HexCampaignTests.Scout, second }, ExpeditionMode.Direct, out reason), Is.True, reason);
            world.Tick(.1, Air);
            var raidId = world.CaptureCheckpoint(false).travel.parties.Single(p => p.definition == "raid-march").members.Single();
            yield return (world, "travelling", null, null);
            for (int i = 0; i < 2400 && !world.Encounters.Sessions.Any(e => e.CanChoose); i++)
            { world.Tick(.1, Air); if (i % 5 == 0) yield return (world, "approach-" + i, null, null); }
            Assert.That(world.Encounters.Sessions.Any(e => e.CanChoose), Is.True);
            var contact = world.Encounters.Sessions.Single(e => e.CanChoose);
            Assert.That(world.Information.Knowledge.KnownParties.Any(p => p.Party != null && p.Hostile), Is.True);
            yield return (world, "contact", contact.Id, null);
            if (chooseFight == null) Assert.That(world.Encounters.TryChoose(contact.Id, "fight", out reason), Is.True, reason);
            else chooseFight(world, contact.Id);
            var running = world.Encounters.Sessions.Single(e => e.Id == contact.Id);
            string operation = running.OperationId;
            Assert.That(world.Battlefields.TryRead(operation, out var battle), Is.True);
            Assert.That(battle.Members.Where(p => p.Side == 0).Select(p => p.Id), Is.EquivalentTo(new[] { HexCampaignTests.Scout, second }));
            Assert.That(battle.Members.Single(p => p.Side == 1).Id, Is.EqualTo(raidId));
            yield return (world, "battle-start", contact.Id, operation);
            world = HexCampaignTests.Reload(world);
            Assert.That(world.Battlefields.TryRead(operation, out battle), Is.True);
            Assert.That(world.Encounters.Sessions.Single(e => e.Id == contact.Id).OperationId, Is.EqualTo(operation));
            yield return (world, "battle-restored", contact.Id, operation);
            bool EnemyWounded() => world.Battlefields.TryRead(operation, out var current) && current.Members.Any(p => p.Side == 1 && p.Wounded);
            for (int i = 0; i < 2400 && !EnemyWounded(); i++)
            { world.Tick(.1, Air); if (i % 5 == 0) yield return (world, "battle-" + i, contact.Id, operation); }
            Assert.That(EnemyWounded(), Is.True);
            Assert.That(world.Battlefields.TryRead(operation, out battle), Is.True);
            var health = new List<(string person, int slot, double value)>();
            foreach (var member in battle.Members)
                for (int slot = 0; slot < world.Bodies.GetPartCount(member.Id); slot++)
                {
                    Assert.That(world.Bodies.TryReadPart(member.Id, slot, out var part), Is.True);
                    health.Add((member.Id, slot, part.Health));
                }
            Assert.That(health.Count, Is.GreaterThan(0));
            yield return (world, "wounded", contact.Id, operation);
            world = HexCampaignTests.Reload(world);
            foreach (var part in health)
            { Assert.That(world.Bodies.TryReadPart(part.person, part.slot, out var current), Is.True); Assert.That(current.Health, Is.EqualTo(part.value)); }
            Assert.That(world.Information.Knowledge.KnownParties.Any(p => p.Hostile), Is.True);
            if (requestWithdrawal == null) Assert.That(world.Encounters.TryCancel(contact.Id, out reason), Is.True, reason);
            else requestWithdrawal(world, contact.Id);
            Assert.That(world.Battlefields.TryRead(operation, out battle), Is.True);
            Assert.That(battle.Phase, Is.EqualTo(FieldBattlePhase.Withdrawing));
            yield return (world, "withdrawing", contact.Id, operation);
            world = HexCampaignTests.Reload(world);
            Assert.That(world.Battlefields.TryRead(operation, out battle), Is.True);
            Assert.That(battle.Phase, Is.EqualTo(FieldBattlePhase.Withdrawing));
            for (int i = 0; i < 2400 && world.Battlefields.TryRead(operation, out _); i++)
            { world.Tick(.1, Air); if (i % 5 == 0) yield return (world, "withdraw-" + i, contact.Id, operation); }
            Assert.That(world.Battlefields.TryRead(operation, out _), Is.False);
            Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Returning));
            yield return (world, "journey-resumed", contact.Id, null);
            Until(world, () => world.Defense.Entered == 1);
            Assert.That(world.Defense.ReadInvader(0).CharacterId, Is.EqualTo(raidId));
            bool stillWounded = false;
            for (int slot = 0; slot < world.Bodies.GetPartCount(raidId); slot++)
            {
                Assert.That(world.Bodies.TryReadPart(raidId, slot, out var part), Is.True);
                stillWounded |= part.Health < part.MaxHealth;
            }
            Assert.That(stillWounded, Is.True, "The wounded marching character must not be recreated at the settlement entrance.");
            yield return (world, "wounded-raider-arrived", contact.Id, null);
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Home);
            Assert.That(world.Campaign.CanDepart(HexCampaignTests.Scout), Is.True);
            world = HexCampaignTests.Reload(world);
            Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Home));
            yield return (world, "home", contact.Id, null);
        }
    }
}
