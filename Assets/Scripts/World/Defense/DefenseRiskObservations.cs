using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Industry
{
    public sealed partial class DefenseSystem
    {
        private bool hasRiskPolicies;
        private sealed class TrapRiskWitnesses : IDefenseRiskObservation
        {
            internal readonly List<(RaidRiskMemory memory,CellCoord cell)> Seen=new();
            public void Commit(){foreach(var row in Seen)row.memory.Observe(row.cell,RaidObservedRisk.Trap);}
        }
        // Snapshot sight before effects change support, health or positions. Commit
        // only after the actual activation's outputs all succeeded.
        private IDefenseRiskObservation CaptureTrapRiskWitnesses(IReadOnlyList<CellCoord> affected)
        {
            if(!hasRiskPolicies)return null;
            TrapRiskWitnesses result=null;
            foreach(var actor in incoming)
            {
                var policy=actor.Kind.Risk;
                if(policy==null||actor.Risk==null||!actor.Active||actor.ArrivalOffset!=0||characters.IsDowned(actor.CharacterId))continue;
                foreach(var cell in affected)
                {
                    double dx=(double)actor.Cell.X-cell.X,dy=(double)actor.Cell.Y-cell.Y;
                    if(dx*dx+dy*dy>policy.ObservationRange*policy.ObservationRange||!grid.Contains(cell)||!grid.HasLineOfSight(actor.Cell,cell))continue;
                    result??=new TrapRiskWitnesses();result.Seen.Add((actor.Risk,cell));
                }
            }
            return result;
        }
        private void ObserveBlockade(Invader actor,BoundaryCoord edge,bool destroyed)
        {
            if(actor.Risk==null)return;
            var beyond=edge.Axis==BoundaryAxis.Vertical?
                new CellCoord(actor.Cell.X<edge.X?edge.X:edge.X-1,edge.Y):
                new CellCoord(edge.X,actor.Cell.Y<edge.Y?edge.Y:edge.Y-1);
            if(!grid.Contains(beyond))return;
            if(destroyed)actor.Risk.Forget(beyond,RaidObservedRisk.Blockade);
            else actor.Risk.Observe(beyond,RaidObservedRisk.Blockade);
        }
        public long ReadObservedRisk(string actor,CellCoord cell)
        {int index=CombatIndex(actor);return index<0?0:incoming[index].Risk?.ReadCost(cell)??0;}
        private void RestoreRisk(Invader actor,SavedRaidRisk[] rows)
        {
            if(rows==null)throw new ArgumentException("Missing personal raid risk observations.");
            if(actor.Kind.Risk==null)
            {if(rows.Length>0)throw new ArgumentException("Raid observations require their authored personal policy.");return;}
            actor.Risk=new RaidRiskMemory(actor.Kind.Risk);actor.Risk.Restore(rows,grid);
        }
    }
}
