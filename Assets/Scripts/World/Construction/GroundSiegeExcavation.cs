using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
using DungeonStory.World.Navigation;
namespace DungeonStory.World.Construction
{
    public sealed partial class GroundResourceField
    {
        private sealed class SiegeExcavationClaim { internal string Worksite,Actor; }
        private readonly Dictionary<CellCoord,SiegeExcavationClaim> siegeExcavations=new();
        private bool CanSiegeWorkNode(GroundResourceNode node)=>system.Excavation!=null&&system.Excavation.CanExcavate(node.Cell)&&
            stock.CanDrop(node.Cell,node.Item,Math.Min(node.Units,node.Definition.YieldUnits));
        public bool CanSiegeExcavate(CellCoord cell,string source)
        {
            if(source==null||!FindNode(cell,out var node)||node.Definition.Id!=source||!node.Definition.ExcavatesTerrain||!CanSiegeWorkNode(node))return false;
            return node.WorkerId==null||siegeExcavations.TryGetValue(cell,out var claim)&&claim.Actor==node.WorkerId;
        }
        public bool TryReadSiegeExcavationWork(CellCoord cell,string source,out double seconds)
        {
            seconds=0;if(!CanSiegeExcavate(cell,source)||!FindNode(cell,out var node))return false;
            seconds=Math.Max(0,node.Units-node.PartialYield)*node.Definition.WorkSeconds/node.Definition.YieldUnits;return double.IsFinite(seconds);
        }
        public bool CanSiegeExcavate(CellCoord cell,string source,CellCoord from,TraversalPolicy policy)=>
            policy!=null&&CanSiegeExcavate(cell,source)&&FindNode(cell,out var node)&&node.Area.CanInteract(system.Travel.Navigation,policy,from);
        public bool TryClaimSiegeExcavation(CellCoord cell,string source,string worksite,string actor)
        {
            if(string.IsNullOrWhiteSpace(worksite)||!FindNode(cell,out var node)||node.Definition.Id!=source||!node.Definition.ExcavatesTerrain||!CanSiegeWorkNode(node))return false;
            if(siegeExcavations.TryGetValue(cell,out var prior))
            {
                if(prior.Worksite!=worksite||prior.Actor!=null&&prior.Actor!=actor)return false;
                if(actor!=null&&node.WorkerId!=actor&&!node.TryClaim(actor))return false;
                prior.Actor=actor;return true;
            }
            if(node.WorkerId!=null)return false;
            if(node.OrderedUnits==0&&!node.TryOrder(node.Units))return false;
            if(actor!=null&&!node.TryClaim(actor))return false;
            siegeExcavations.Add(cell,new SiegeExcavationClaim{Worksite=worksite,Actor=actor});
            Revision++;system.MarkChanged();return true;
        }
        public bool WorkSiegeExcavation(CellCoord cell,string source,string worksite,string actor,double seconds,out bool complete)
        {
            complete=false;
            if(actor==null||!siegeExcavations.TryGetValue(cell,out var claim)||claim.Worksite!=worksite||claim.Actor!=actor||
                !FindNode(cell,out var node)||node.Definition.Id!=source)return false;
            if(!WorkHarvest(cell,actor,seconds))return false;
            complete=!FindNode(cell,out _);
            if(complete)siegeExcavations.Remove(cell);
            return true;
        }
        public void ReleaseSiegeExcavation(CellCoord cell,string source,string worksite,string actor)
        {
            if(!siegeExcavations.TryGetValue(cell,out var claim)||claim.Worksite!=worksite||claim.Actor!=actor)return;
            if(FindNode(cell,out var node)&&node.Definition.Id==source&&actor!=null&&!node.Release(actor))
                throw new InvalidOperationException("Cannot release siege excavation worker.");
            claim.Actor=null;Revision++;system.MarkChanged();
        }
    }
}
