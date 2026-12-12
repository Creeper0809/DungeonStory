#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Navigation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridRaidObjectiveTrial
    {
        internal const int TargetOrders = 2;
        private const string Core = "crowd-site-keep", Treasury = "crowd-site-treasury";
        private const string Siege = "core-siege", Plunder = "warehouse-raid";
        private const int InitialTreasury = 64;
        // Residents collect construction timber at (12,17), on the treasury's eastern face.
        internal static readonly CellCoord TreasuryCell = new CellCoord(11, 17);
        internal static readonly CellCoord GuardRoomFurnishing = new CellCoord(26, 19);

        [Serializable] internal sealed class Objective
        {
            public string objectiveId, targetId, warning;
            public int admitted, peakMarching, peakWorking, peakRetreating;
            public double firstWorkGameSeconds = -1, firstRetreatGameSeconds = -1;
            internal Objective(string id, string target) { objectiveId = id; targetId = target; }
        }

        [Serializable] internal sealed class Report
        {
            public Objective siege = new Objective(Siege, Core), plunder = new Objective(Plunder, Treasury);
            public int coreHealthAtEntry, coreHealthAtEnd, coreCapacity, coreStrikes, destroyedCores;
            public int treasuryWoodAdded, treasuryWoodAtEntry, treasuryWoodAtEnd;
            public int lootTaken, lootEscaped, lootDropped, peakReturningWood;
            public List<Withdrawal> withdrawals = new List<Withdrawal>();
        }
        [Serializable] internal struct Withdrawal
        {
            public double gameSeconds;
            public int warehouseBefore, warehouseAfter, withdrawn, carried, escaped, dropped;
        }
        internal Report Results { get; } = new Report();
        private int previousWood, previousLoot;
        private RaidNotice siegeNotice, plunderNotice;

        internal void PlaceOrders(GridWorld world)
        {
            var stair = new TraversalLink("guardroom-treasury-stair", new CellCoord(27, 17), new CellCoord(27, 19),
                TraversalKind.Stairs, 200);
            if (!world.TryAddTraversalLink(stair, out var failure))
                throw new InvalidOperationException("Could not connect the guard room to the treasury: " + failure);
            // The core blocks its own cell as soon as construction is reserved.
            // Connect the plate's far work face to the workshop independently of build order.
            var serviceStair = new TraversalLink("treasury-service-stair", new CellCoord(30, 19), new CellCoord(30, 21),
                TraversalKind.Stairs, 200);
            if (!world.TryAddTraversalLink(serviceStair, out failure))
                throw new InvalidOperationException("Could not connect the service approach beside the core: " + failure);
            if (!world.Construction.TryStart(Core, "dungeon-core", new CellCoord(26, 21), 0, out var error) ||
                !world.Construction.TryStart(Treasury, "warehouse", TreasuryCell, 0, out error))
                throw new InvalidOperationException("Could not order the raid targets: " + error);
        }

        internal bool TargetsCommissioned(GridWorld world) =>
            world.Facilities.TryGetSnapshot(Core, out _) && world.Facilities.TryGetSnapshot(Treasury, out _);

        internal void Announce(GridWorld world)
        {
            if (!world.Facilities.TryGetSnapshot(Core, out var core) || !world.Facilities.TryDepositItem(Treasury, "wood", InitialTreasury) ||
                !world.Facilities.TryGetSnapshot(Treasury, out var warehouse))
                throw new InvalidOperationException("Both raid targets must be commissioned and the treasury stocked.");
            Results.coreCapacity = core.Definition.CoreCapacity;
            Results.coreHealthAtEntry = core.CoreHealth;
            Results.treasuryWoodAdded = InitialTreasury;
            Results.treasuryWoodAtEntry = warehouse.Inventory.Count("wood");
            previousWood = Results.treasuryWoodAtEntry;
            if (!world.Defense.TryAnnounceRaid(Siege, Core, out siegeNotice) || !world.Defense.TryAnnounceRaid(Plunder, Treasury, out plunderNotice))
                throw new InvalidOperationException("Both raid objectives must produce valid warnings.");
            Results.siege.warning = siegeNotice.Label; Results.plunder.warning = plunderNotice.Label;
            if (siegeNotice.TargetId != Core || plunderNotice.TargetId != Treasury)
                throw new InvalidOperationException("A raid warning identified the wrong target.");
        }

        internal void Admit(GridWorld world, int first, int count)
        {
            for (int i = first; i < first + count; i++)
            {
                var entry = GridAreaDefenseTrial.GetEntry(i, out var kind);
                bool attackCore = entry.Y == 21;
                if (!world.Defense.TrySendRaider(attackCore ? siegeNotice : plunderNotice, kind, entry))
                    throw new InvalidOperationException($"Objective raider {i} could not reach its target from {entry}.");
                (attackCore ? Results.siege : Results.plunder).admitted++;
            }
        }

        internal void Observe(GridWorld world, double game)
        {
            int siegeMarch = 0, siegeWork = 0, siegeRetreat = 0, lootMarch = 0, lootWork = 0, lootRetreat = 0, cargo = 0;
            var defense = world.Defense;
            for (int i = 0; i < defense.ActiveCount; i++)
            {
                var actor = defense.ReadInvader(i);
                bool siege = actor.ObjectiveId == Siege && actor.TargetId == Core;
                if (!siege && (actor.ObjectiveId != Plunder || actor.TargetId != Treasury))
                    throw new InvalidOperationException("Raider lost its announced objective or target.");
                switch (actor.Activity)
                {
                    case RaidActivity.Marching: if (siege) siegeMarch++; else lootMarch++; break;
                    case RaidActivity.Working: if (siege) siegeWork++; else lootWork++; break;
                    case RaidActivity.Retreating: if (siege) siegeRetreat++; else lootRetreat++; break;
                }
                if (actor.CargoUnits <= 0) continue;
                if (siege || actor.Activity != RaidActivity.Retreating || actor.CargoItem != "wood")
                    throw new InvalidOperationException("Unexpected cargo or carrier state during the raid.");
                cargo += actor.CargoUnits;
            }
            Update(Results.siege, game, siegeMarch, siegeWork, siegeRetreat);
            Update(Results.plunder, game, lootMarch, lootWork, lootRetreat);
            Results.peakReturningWood = Math.Max(Results.peakReturningWood, cargo);
            if (!world.Facilities.TryGetSnapshot(Treasury, out var warehouse))
                throw new InvalidOperationException("The treasury disappeared during the raid.");
            int wood = warehouse.Inventory.Count("wood");
            if (defense.LootTaken != previousLoot)
                Results.withdrawals.Add(new Withdrawal { gameSeconds = game, warehouseBefore = previousWood, warehouseAfter = wood,
                    withdrawn = defense.LootTaken - previousLoot, carried = cargo, escaped = defense.LootEscaped, dropped = defense.LootDropped });
            previousWood = wood; previousLoot = defense.LootTaken;
            if (cargo + defense.LootEscaped + defense.LootDropped != defense.LootTaken)
                throw new InvalidOperationException("Withdrawn loot must be on a retreating raider, dropped or escaped.");
        }

        private static void Update(Objective objective, double game, int marching, int working, int retreating)
        {
            objective.peakMarching = Math.Max(marching, objective.peakMarching);
            objective.peakWorking = Math.Max(working, objective.peakWorking);
            objective.peakRetreating = Math.Max(retreating, objective.peakRetreating);
            if (working > 0 && objective.firstWorkGameSeconds < 0) objective.firstWorkGameSeconds = game;
            if (retreating > 0 && objective.firstRetreatGameSeconds < 0) objective.firstRetreatGameSeconds = game;
        }

        internal void ReadRaidStock(GridWorld world, GridCrowdConstructionTrial.Snapshot sample)
        {
            sample.treasuryWoodSeeded = Results.treasuryWoodAdded;
            sample.escapedWood = world.Defense.LootEscaped;
            for (int i = 0; i < world.Defense.ActiveCount; i++)
            {
                var actor = world.Defense.ReadInvader(i);
                if (actor.CargoItem == "wood") sample.invaderWood += actor.CargoUnits;
            }
            foreach (var pile in world.Construction.Ground.PileSnapshots)
                sample.groundWood += pile.Inventory.Count("wood");
        }

        internal void Validate(GridWorld world, List<string> errors, bool paced)
        {
            var defense = world.Defense;
            Results.coreStrikes = defense.CoreStrikes; Results.destroyedCores = defense.DestroyedCores;
            Results.lootTaken = defense.LootTaken; Results.lootEscaped = defense.LootEscaped; Results.lootDropped = defense.LootDropped;
            if (!world.Facilities.TryGetSnapshot(Core, out var core) || !world.Facilities.TryGetSnapshot(Treasury, out var warehouse))
            {
                errors.Add("The constructed core and treasury must remain observable after the raid.");
                return;
            }
            Results.coreHealthAtEnd = core.CoreHealth;
            Results.treasuryWoodAtEnd = warehouse.Inventory.Count("wood");
            if (Results.coreCapacity <= 0 || Results.coreHealthAtEntry != Results.coreCapacity || Results.coreHealthAtEnd != 0 ||
                Results.coreStrikes <= 0 || Results.destroyedCores != 1)
                errors.Add("The siege must destroy the commissioned core through real strikes.");
            if (Results.lootTaken <= 0 || Results.lootEscaped <= 0 || Results.peakReturningWood <= 0 || Results.withdrawals.Count == 0 ||
                Results.lootEscaped + Results.lootDropped != Results.lootTaken)
                errors.Add("Warehouse loot must physically travel with a retreating carrier and reconcile at raid end.");
            foreach (var objective in new[] { Results.siege, Results.plunder })
                if (string.IsNullOrWhiteSpace(objective.warning) || objective.admitted == 0 || objective.peakMarching <= 0 ||
                    (!paced && objective.peakMarching != objective.admitted) ||
                    objective.peakWorking == 0 || objective.peakRetreating == 0)
                    errors.Add("Missing warning, march, target work or retreat for " + objective.objectiveId);
        }
    }
}
#endif
