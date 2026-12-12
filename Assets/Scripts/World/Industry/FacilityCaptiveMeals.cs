using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public delegate bool SelectCaptiveServing(string character,string item,bool urgent,out string activity);
    internal sealed class FacilityCaptiveMeals : ICaptiveMealSupply
    {
        private readonly FacilitySystem facilities;
        private readonly SelectCaptiveServing select;
        private readonly Func<string,string,string,bool> consume;
        private readonly Func<string,string,bool> supports;
        internal FacilityCaptiveMeals(FacilitySystem facilities,SelectCaptiveServing select,Func<string,string,string,bool> consume,Func<string,string,bool> supports)
        { this.facilities=facilities; this.select=select; this.consume=consume; this.supports=supports; }
        public bool TryReserve(string captive,string prison,CellCoord cell,out ICaptiveMeal meal)
        {
            meal=null;
            if (!facilities.TryGet(prison,out var node) || !node.Operational || node.Definition.Prison==null || !((IPrisonPlace)node).ContainsWorkCell(cell)) return false;
            var stock=node.Inventory;
            for (int i=0;i<stock.StackCount;i++)
            {
                var item=stock.GetStack(i).Item;
                if (node.AvailableItem(item)>0 && select(captive,item,true,out var activity) && node.ReservePortion(captive,item,out var ticket))
                { meal=new Meal(node,captive,item,activity,ticket,consume,facilities.ReportConsumedFood); return true; }
            }
            return false;
        }
        public bool TryRestore(string captive,string prison,CellCoord cell,string item,string activity,out ICaptiveMeal meal)
        {
            meal=null;
            if (!facilities.TryGet(prison,out var node) || !node.Operational || node.Definition.Prison==null || !((IPrisonPlace)node).ContainsWorkCell(cell) ||
                !supports(item,activity) || !node.ReservePortion(captive,item,out var ticket)) return false;
            meal=new Meal(node,captive,item,activity,ticket,consume,facilities.ReportConsumedFood); return true;
        }
        private sealed class Meal : ICaptiveMeal
        {
            private readonly FacilityNode node;
            private readonly string actor;
            private readonly StockReservation ticket;
            private readonly Func<bool> commit;
            private readonly Action<string,IReadOnlyList<FoodExposureDose>> consumedFood;
            public string ItemId { get; }
            public string ActivityId { get; }
            public double DurationSeconds => node.Definition.Prison.MealSeconds;
            public bool IsValid => node.Operational && ticket.State==StockReservationState.Held;
            internal Meal(FacilityNode node,string actor,string item,string activity,StockReservation ticket,Func<string,string,string,bool> consume,
                Action<string,IReadOnlyList<FoodExposureDose>> consumedFood)
            { this.node=node; this.actor=actor; ItemId=item; ActivityId=activity; this.ticket=ticket; commit=()=>consume(actor,item,activity); this.consumedFood=consumedFood; }
            public bool TryComplete()
            {
                if (!node.Operational || ticket.State != StockReservationState.Held) return false;
                var exposures = ticket.ReadFoodExposures();
                if (!ticket.TryConsumeIf(actor,ItemId,1,commit)) return false;
                if (exposures.Count > 0) consumedFood(actor,exposures);
                return true;
            }
            public bool Release() => ticket.State==StockReservationState.Closed || ticket.Release();
        }
    }
    public sealed partial class FacilitySimulation
    {
        public ICaptiveMealSupply CreateCaptiveMealSupply(SelectCaptiveServing select,Func<string,string,string,bool> consume,Func<string,string,bool> supports) =>
            new FacilityCaptiveMeals(Facilities,select ?? throw new ArgumentNullException(nameof(select)),consume ?? throw new ArgumentNullException(nameof(consume)),supports ?? throw new ArgumentNullException(nameof(supports)));
    }
}
