using System;
using System.Collections.Generic;
using DungeonStory.World.Equipment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Construction;

namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private readonly ItemInstances individualItems;
        private readonly EquipmentRuntime equipment;
        public IEquipmentCommands Equipment => equipment.Commands;
        public IEquipmentQuery EquipmentQuery => equipment.Query;
        public IItemInstancesQuery IndividualItems => individualItems.Query;
        public DungeonStory.World.Expeditions.IFortRecruitment GarrisonRecruitment => expeditions.Recruitment;
        internal void ConfigureEquipment(EquipmentDefinition[] definitions) => equipment.Configure(definitions);
        internal void ConfigureEquipmentPolicies(EquipmentPolicyDefinition[] definitions) => equipment.ConfigurePolicies(definitions);
        private double CarryingCapacityFactor(string actor) => performance.Rate(actor, actions.Carrying);
        private void RecordEquipmentOutcome(string actor, string detail)
        {
            CompletedDirectedEquipment(actor);
            if (residentSimulation == null) return;
            if (expeditions != null && Campaign.Phase == DungeonStory.World.Expeditions.ExpeditionPhase.Siege) {
                foreach (var member in Campaign.Members) if (member.Id == actor) { residentSimulation.RecordExpeditionOutcome(actor, detail, (Campaign.FortId, member.Cell)); return; }
                foreach (var guard in Campaign.Guards) if (guard.Id == actor) { residentSimulation.RecordExpeditionOutcome(actor, detail, (Campaign.FortId, guard.Cell)); return; }
            }
            if (battlefields != null && battlefields.TryReadLocation(actor, out var site, out var cell)) { residentSimulation.RecordExpeditionOutcome(actor, detail, (site, cell)); return; }
            if (actors.TryFind(actor, out var person) || actors.TryFindRemote(actor, out person)) residentSimulation.RecordEquipmentOutcome(actor, detail, person.Cell);
        }
        private string EquipmentBag(string actor)
        {
            if (actor == null) return null;
            string key = IndividualContainerKey.Character(actor);
            return individualItems.HasContainer(key) ? key : null;
        }
        private void EnsurePersonalPossessions(string actor) => EnsurePersonalPossessions(actor, personalPossessionsCapacity);
        private void EnsurePersonalPossessions(string actor, int capacity)
        {
            string key = IndividualContainerKey.Character(actor);
            if (individualItems.HasContainer(key)) return;
            if (!actors.HasIdentity(actor)) throw new ArgumentException("Missing physical equipment owner: " + actor);
            var stock=new StockInventory(capacity, massGrams: ((IConstructionItemRules)FacilitySimulation).GetItemMassGrams,requiresIdentity:Facilities.RequiresIdentity);
            preservation.BindTravelBag(stock,actor,Array.Empty<SavedStockLot>());
            individualItems.RegisterContainer(key,stock);
        }
        private void RestorePersonalPossessions(string actor,int capacity,InventoryStack[] contents,SavedStockLot[] food)
        {
            if(!actors.HasIdentity(actor)||contents==null||food==null)throw new ArgumentException("Missing saved personal possessions owner or contents.");
            foreach(var row in contents)if(!Facilities.AcceptsCountedItem(row.Item))throw new ArgumentException("Unknown personal counted item: "+row.Item);
            foreach(var row in food)if(row==null||!Facilities.AcceptsCountedItem(row.item)||preservation.Definition(row.item)==null)throw new ArgumentException("Unknown personal food lot.");
            string key=IndividualContainerKey.Character(actor);
            var stock=StockInventory.FromSavedStock(capacity,contents,massGrams:((IConstructionItemRules)FacilitySimulation).GetItemMassGrams,
                allowLegacyOverweight:true,requiresIdentity:Facilities.RequiresIdentity,food:food);
            foreach(var row in contents)if(preservation.Definition(row.Item)!=null)throw new ArgumentException("Personal food must be stored only in its lots.");
            preservation.BindTravelBag(stock,actor,food);
            if(individualItems.HasContainer(key))
            {if(!individualItems.RebindPossessions(key,stock,preserveExistingLoad:true))throw new ArgumentException("Personal counted stock has another restored owner: "+actor);}
            else individualItems.RegisterContainer(key,stock);
        }
        private bool ReceiveInitialEquipment(string actor, IReadOnlyList<string> definitions)
        {
            EnsurePersonalPossessions(actor);
            return equipment.TryGrantInitial(actor, definitions);
        }
        internal bool ReceiveStartingEquipment(string actor, IReadOnlyList<string> items) => !ticking && actors.ReceiveEquipment(actor, items);
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
        internal bool TryReceiveSetupCountedPossession(string actor,string item,int units) =>
            !ticking && units>0 && Facilities.AcceptsCountedItem(item) &&
            individualItems.TryReturnContents(EquipmentBag(actor),item,units);
        internal bool TryCreateSetupIndividualItem(string facility, string item, out string instance)
        {
            instance = null;
            return !ticking && individualItems.TryCreate(IndividualContainerKey.Facility(facility), item, out instance);
        }
#endif
    }
}
