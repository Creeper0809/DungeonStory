using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Industry
{
    public sealed class FacilityImmersionDefinition
    {
        public CellCoord LocalCell { get; }
        public float MaximumDepth { get; }
        public float ResumeDepth { get; }
        public FacilityImmersionDefinition(CellCoord localCell,float maximumDepth,float resumeDepth)
        {
            if(!float.IsFinite(maximumDepth)||!float.IsFinite(resumeDepth)||resumeDepth<0||maximumDepth>1||maximumDepth<resumeDepth)throw new ArgumentException("Invalid facility immersion condition.");
            LocalCell=localCell;MaximumDepth=maximumDepth;ResumeDepth=resumeDepth;
        }
    }
    public sealed partial class FacilitySimulation
    {
        public void RefreshImmersion()=>Facilities.RefreshImmersion();
    }
    public sealed partial class FacilitySystem
    {
        private readonly List<FacilityNode> immersionNodes=new();
        private bool ReleaseImmersionPorts(FacilityNode node)
        {
            if(!node.ImmersionPortsReserved)return false;
            connections.Release(node.Cell,node.Definition.Network,node.Rotation);node.ImmersionPortsReserved=false;return true;
        }
        internal void RefreshImmersion()
        {
            if(immersionNodes.Count==0)return;
            if(terrainLiquids==null)throw new InvalidOperationException("Immersion conditions require terrain liquid query.");
            foreach(var node in immersionNodes)
            {
                if(node.Ruined)continue;
                bool observed=node.ImmersionInitialized;node.ImmersionInitialized=true;
                var f=node.Definition.Immersion;
                float depth=terrainLiquids.DepthAt(node.Definition.WorldCell(node.Cell,node.Rotation,f.LocalCell));
                bool suspend=node.Immersed?depth>f.ResumeDepth:depth>f.MaximumDepth;
                if(suspend==node.Immersed)continue;
                node.SetImmersed(suspend);
                if(suspend)
                {
                    DeactivateOperations(node);connections.Detach(node);
                    connections.Reserve(node.Cell,node.Definition.Network,node.Rotation);node.ImmersionPortsReserved=true;
                    transport.Changed(node,false);
                    node.DetachRestockWork();unregisterWorkplace?.Invoke(node.Id);
                    if(node.Definition.HasDefense)unregisterDefense?.Invoke(node);
                    if(node.OffersHauling)unregisterWarehouse?.Invoke(node.Id);
                    unavailable?.Invoke(node.Id);
                    foreach(var station in node.ShopStations)if(station.Id!=node.Id)unavailable?.Invoke(station.Id);
                }
                else
                {
                    ReleaseImmersionPorts(node);node.ResumeRestockAfterImmersion();ActivateOperations(node);registerWorkplace?.Invoke(node.Id,node.Definition.Id);
                    if(node.Definition.HasDefense)registerDefense?.Invoke(node);
                    if(node.OffersHauling)registerWarehouse?.Invoke(node.Id,node.Cell,node.Pickup,node.Definition.ShapeAt(node.Rotation));
                }
                LayoutRevision++;StockOrSeatingChanged();OperationChanged();InvalidateProductionSupply();environmentInputs.Invalidate();
                if(observed)RecordImmersionStateChange(node,suspend);
            }
        }
    }
    internal sealed partial class FacilityNode
    {
        internal bool Immersed { get; private set; }
        internal bool ImmersionPortsReserved;
        internal bool ImmersionInitialized;
        internal void SetImmersed(bool value)
        {
            Immersed=value;
            if(!value)return;
            // Existing cancellation releases inputs/output reservations and retains queued intent.
            production?.Suspend();
            OperatingFraction=0;ExtractionUnits=0;PumpRemainder=0;
            pendingPrisonWorkSeconds=pendingActivitySeconds=pendingCoolingSeconds=0;
        }
    }
}
