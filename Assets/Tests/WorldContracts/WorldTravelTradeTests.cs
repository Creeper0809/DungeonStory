using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using DungeonStory.World.Trade;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class WorldTravelTradeTests
    {
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        public static void FieldTradeUsesActualBagCapacityAndReloadDoesNotRepeatPayment() { foreach (var step in Frames()) { } }
        private static GridWorld NewGame()
        {
            var source = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var catalog = Object.Instantiate(source); TradeCaravanSO caravan = null;
            try
            {
                var content = new SerializedObject(catalog); var references = content.FindProperty("caravans");
                caravan = Object.Instantiate((TradeCaravanSO)references.GetArrayElementAtIndex(0).objectReferenceValue);
                references.GetArrayElementAtIndex(0).objectReferenceValue = caravan; content.ApplyModifiedPropertiesWithoutUndo();
                var trade = new SerializedObject(caravan); var offers = trade.FindProperty("offers");
                WorldItemSO ore = null;
                for (int i = 0; i < offers.arraySize; i++)
                { var item = offers.GetArrayElementAtIndex(i).FindPropertyRelative("item").objectReferenceValue as WorldItemSO; if (item && item.Id == "ore") ore = item; }
                Assert.That(ore, Is.Not.Null);
                // A second valid SO combination, without editing any shared asset or runtime branch.
                offers.arraySize = 2;
                for (int i = 0; i < 2; i++)
                {
                    var row = offers.GetArrayElementAtIndex(i); row.FindPropertyRelative("item").objectReferenceValue = ore;
                    row.FindPropertyRelative("direction").enumValueIndex = i;
                    row.FindPropertyRelative("units").intValue = 8; row.FindPropertyRelative("unitPrice").intValue = i == 0 ? 3 : 2;
                }
                trade.ApplyModifiedPropertiesWithoutUndo();
                var world = catalog.CreateNewGame(12, 9, new CellData(TerrainKind.Ground, CellArea.Interior), seed: 111);
                Assert.That(world.Construction.Workforce.TryAdd(HexCampaignTests.Scout, new CellCoord(2, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(HexCampaignTests.Scout), Is.True);
                // Controlled initial save input: 100G starting capital, before any journey or transaction.
                var saved = ResidentNeedTests.Save(world); saved.trade.netTrade = 100;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var funded, out var reason), Is.True, reason);
                return funded;
            }
            finally { if (caravan) Object.DestroyImmediate(caravan); Object.DestroyImmediate(catalog); }
        }
        public static IEnumerable<(GridWorld world, string moment, string encounter, string operation)> Frames(
            Action<GridWorld, string> chooseTrade = null, Action<GridWorld> buy = null, Action<GridWorld> end = null)
        {
            var world = NewGame();
            Assert.That(world.Facilities.TryPlaceForSetup("field-store", "warehouse", new CellCoord(6, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Residents.TrySetWorkPriority(HexCampaignTests.Scout, ResidentWorkKinds.Hauling, 1), Is.True);
            Assert.That(world.Trade.TryRequestVisit(CaravanTradeTests.Caravan, new CellCoord(0, 0), out reason), Is.True, reason);
            Assert.That(world.Campaign.TryDepart(HexCampaignTests.Fort, new[] { HexCampaignTests.Scout }, ExpeditionMode.Reconnaissance, out reason), Is.True, reason);
            for (int i = 0; i < 2400 && !world.Encounters.Sessions.Any(e => e.CanChoose); i++) world.Tick(.1, Air);
            var contact = world.Encounters.Sessions.Single(e => e.CanChoose);
            Assert.That(contact.Choices.Any(c => c.Id == "trade"), Is.True);
            yield return (world, "trade-contact", contact.Id, null);
            if (chooseTrade == null) Assert.That(world.Encounters.TryChoose(contact.Id, "trade", out reason), Is.True, reason); else chooseTrade(world, contact.Id);
            Assert.That(world.Trade.TryReadFieldTrade(out var trade), Is.True);
            yield return (world, "trade-menu", contact.Id, null);
            Assert.That(world.Trade.TryBuyField(trade.Operation, "absent-member", "ore", 1, out _), Is.False);
            int free = world.Trade.FieldPackFreeUnits(trade.Operation, HexCampaignTests.Scout, "ore"); Assert.That(free, Is.GreaterThanOrEqualTo(2));
            Assert.That(world.Trade.TryBuyField(trade.Operation, HexCampaignTests.Scout, "ore", free + 1, out _), Is.False);
            Assert.That(world.Trade.Balance, Is.EqualTo(100)); Assert.That(world.Trade.Available("ore", TradeDirection.Buy), Is.EqualTo(8));
            if (buy == null) Assert.That(world.Trade.TryBuyField(trade.Operation, HexCampaignTests.Scout, "ore", 2, out reason), Is.True, reason); else buy(world);
            Assert.That(world.Trade.FieldPackAvailable(trade.Operation, HexCampaignTests.Scout, "ore"), Is.EqualTo(2));
            var bad = ResidentNeedTests.Save(world);
            bad.trade.cargo[0].units++;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(bad, world, out _, out _), Is.False, "Unexplained stock must be rejected without altering the live trade.");
            Assert.That(world.Trade.Balance, Is.EqualTo(94));
            Assert.That(world.Trade.Balance, Is.EqualTo(94));
            yield return (world, "trade-bought-actual-bag", contact.Id, null);
            world = HexCampaignTests.Reload(world);
            Assert.That(world.Trade.Balance, Is.EqualTo(94));
            Assert.That(world.Trade.FieldPackAvailable(trade.Operation, HexCampaignTests.Scout, "ore"), Is.EqualTo(2));
            Assert.That(world.Trade.TrySellField(trade.Operation, HexCampaignTests.Scout, "ore", 3, out _), Is.False);
            Assert.That(world.Trade.TrySellField(trade.Operation, HexCampaignTests.Scout, "ore", 1, out reason), Is.True, reason);
            Assert.That(world.Trade.Balance, Is.EqualTo(96));
            Assert.That(world.Trade.FieldPackAvailable(trade.Operation, HexCampaignTests.Scout, "ore"), Is.EqualTo(1));
            yield return (world, "trade-sold-one-and-restored", contact.Id, null);
            world = HexCampaignTests.Reload(world);
            Assert.That(world.Trade.Balance, Is.EqualTo(96));
            yield return (world, "trade-ready-to-end", contact.Id, null);
            if (end == null) Assert.That(world.Encounters.TryCancel(contact.Id, out reason), Is.True, reason); else end(world);
            world.Tick(.1, Air);
            Assert.That(world.Trade.TryReadFieldTrade(out _), Is.False);
            Assert.That(world.Trade.TryBuyField(trade.Operation, HexCampaignTests.Scout, "ore", 1, out _), Is.False);
            world = HexCampaignTests.Reload(world);
            for (int i = 0; i < 2400 && world.Campaign.Phase != ExpeditionPhase.Home; i++) world.Tick(.1, Air);
            Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Home));
            yield return (world, "trade-bag-returned-home", contact.Id, null);
            for (int i = 0; i < 2400; i++)
            {
                if (world.Facilities.TryGetSnapshot("field-store", out var store) && store.Inventory.Count("ore") == 1) break;
                world.Tick(.1, Air);
            }
            Assert.That(world.Facilities.TryGetSnapshot("field-store", out var final), Is.True);
            Assert.That(final.Inventory.Count("ore"), Is.EqualTo(1), "The same purchased bag must use ordinary return hauling.");
            Assert.That(world.Trade.Balance, Is.EqualTo(96));
            yield return (world, "trade-delivered-by-existing-haul", contact.Id, null);
        }
    }
}
