using System;
using DungeonStory.World.Equipment;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Runtime
{
    internal sealed class EquipmentSupplyRoutes : IEquipmentSupplyRoutes
    {
        private readonly FacilitySimulation facilities;
        private readonly IResidentWork movement;
        private readonly ItemInstances items;
        private readonly Func<long> geometry;
        internal EquipmentSupplyRoutes(FacilitySimulation facilities,IResidentWork movement,ItemInstances items,Func<long> geometry)
        {this.facilities=facilities;this.movement=movement;this.items=items;this.geometry=geometry;}
        public (long World,long Position) Revision(string actor)
        {
            long position=movement.TryObserveForRoutine(actor,out var worker)?((long)worker.Cell.Y<<32)|(uint)worker.Cell.X:long.MinValue;
            return (geometry(),position);
        }
        public bool TryPickupCost(string actor,string container,out long cost)
        {
            cost=0;
            return facilities.TryResolveIndividualPickup(container,out var facility) &&
                movement.TryPlanActivityFacility(actor,facility,out cost,acceptHeldCargo:true);
        }
        public bool TryFindStorage(string actor,string item,out string container,out long cost)
        {
            container=null;cost=long.MaxValue; int priority = -1;
            foreach(var facility in facilities.Facilities.Snapshots)
            {
                if(!facility.Definition.IsDispatchStorage || facility.Definition.EquipmentReturnPriority < priority)continue;
                string key=IndividualContainerKey.Facility(facility.Id);
                if(!items.CanReceive(key,item) || !facilities.TryResolveIndividualPickup(key,out _) ||
                    !movement.TryPlanActivityFacility(actor,facility.Id,out long route,acceptHeldCargo:true) || facility.Definition.EquipmentReturnPriority == priority && route>=cost)continue;
                container=key;cost=route;priority=facility.Definition.EquipmentReturnPriority;
            }
            return container!=null;
        }
        public bool TryFindStorage(string actor, ItemInstanceView item, out string container, out long cost)
        {
            container = null; cost = long.MaxValue;
            foreach (var facility in facilities.Facilities.Snapshots)
            {
                bool services = false;
                foreach (var rule in facility.Definition.ItemServices) if (rule.Accepts(item)) { services = true; break; }
                if (!services) continue;
                string key = IndividualContainerKey.Facility(facility.Id);
                if (!items.CanReceive(key, item.Item) || !facilities.TryResolveIndividualPickup(key, out _) ||
                    !movement.TryPlanActivityFacility(actor, facility.Id, out long route, acceptHeldCargo: true) || route >= cost) continue;
                container = key; cost = route;
            }
            return container != null || TryFindStorage(actor, item.Item, out container, out cost);
        }
    }
}
