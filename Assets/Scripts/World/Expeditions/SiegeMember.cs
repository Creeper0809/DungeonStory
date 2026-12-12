using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
using DungeonStory.World.Battlefields;

namespace DungeonStory.World.Expeditions
{
    internal sealed class SiegeMember
    {
        internal readonly string Id;
        internal readonly DungeonStory.World.Tactics.EngagementPosition FiringPosition=new();
        internal FortEntrance Entry;
        internal ExpeditionOrder Order;
        internal CellCoord Cell;
        internal bool Down, Wounded, Waiting, CrossedGate;
        internal string Container, Item, InteractionResult;
        internal int RequestedUnits;
        internal double OpeningElapsed;
        internal void StopInteraction(string result)
        { Container = null; Item = null; RequestedUnits = 0; OpeningElapsed = 0; InteractionResult = result; Order = ExpeditionOrder.Hold; Waiting = false; }
        internal readonly DungeonStory.World.Tactics.StrikeCadence EquipmentCombat = new();
        private BattlefieldWalker movement;
        private double walking;
        private readonly Predicate<CellCoord> checkExposure;
        private readonly Action<CellCoord, CellCoord> crossedStep;
        private Func<CellCoord, bool> currentExposure;
        private FortLayout currentLayout;

        internal SiegeMember(string id, IExpeditionRoster roster)
        {
            Id = id; ReadBody(roster);
            checkExposure = cell => currentExposure(cell);
            crossedStep = (from, to) => { if (currentLayout.CrossesInward(from, to)) CrossedGate = true; };
        }

        internal void ReadBody(IExpeditionRoster roster)
        {
            ReadCondition(roster);
            walking = roster.Walking(Id);
        }

        internal void ReadCondition(IExpeditionRoster roster)
        {
            if (!roster.TryReadCondition(Id, out Down, out Wounded))
                throw new InvalidOperationException("Missing expedition resident body: " + Id);
        }

        internal void Deploy(FortEntrance entry, CellCoord cell, ExpeditionOrder order)
        { Entry = entry; Cell = cell; Order = order; movement = new BattlefieldWalker(cell); }

        internal void Advance(FortBattlefield board, FortLayout layout, CellCoord target, double seconds,
            bool sneak, Func<CellCoord, bool> exposed, bool pauseForEncounter = false)
        {
            if (Down) return;
            currentExposure = exposed; currentLayout = layout;
            if (movement == null || movement.Cell != Cell) movement = new BattlefieldWalker(Cell);
            movement.Advance(board.Terrain, target, seconds, walking, layout.SoldierStepSeconds,
                sneak ? checkExposure : null, pauseForEncounter ? checkExposure : null, crossedStep);
            Cell = movement.Cell; Waiting = movement.Waiting;
        }
    }
}
