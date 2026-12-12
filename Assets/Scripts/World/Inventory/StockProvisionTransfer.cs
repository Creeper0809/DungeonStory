using System;
using System.Collections.Generic;
namespace DungeonStory.World.Inventory
{
    public readonly struct StockTransferTarget
    {
        internal StockInventory Receiver { get; }
        public string Item { get; }
        public int Units { get; }
        internal double Factor { get; }
        public StockTransferTarget(StockInventory.TransferPort receiver,string item,int units,double capacityFactor=1)
        {
            if(receiver.Stock==null || string.IsNullOrWhiteSpace(item) || units<1 || !double.IsFinite(capacityFactor) || capacityFactor<=0)throw new ArgumentException("Invalid provision transfer target.");
            Receiver=receiver.Stock;Item=item;Units=units;Factor=capacityFactor;
        }
    }
    public sealed partial class StockInventory
    {
        public bool TryPrepareTransfers(string owner,IReadOnlyList<StockTransferTarget> targets,out TransferBatch batch)
            =>TransferBatch.Prepare(this,owner,targets,out batch);
        public sealed class TransferBatch : IDisposable
        {
            private readonly StockInventory source;
            private readonly List<(StockTransferTarget target,StockReservation reservation)> rows=new();
            private bool closed,committing;
            private TransferBatch(StockInventory source)=>this.source=source;
            internal static bool Prepare(StockInventory source,string owner,IReadOnlyList<StockTransferTarget> targets,out TransferBatch batch)
            {
                batch=null;
                if(string.IsNullOrWhiteSpace(owner)||targets==null||targets.Count==0)return false;
                var pending=new TransferBatch(source);
                try
                {
                    for(int i=0;i<targets.Count;i++)
                    {
                        var row=targets[i];var receiver=row.Receiver;
                        if(receiver==null || ReferenceEquals(source,receiver) || row.Units<1 || source.RequiresIdentity?.Invoke(row.Item)==true ||
                            !source.CanTransferFood(receiver,row.Item) || !receiver.RemainingLoad(row.Factor).TryInclude(row.Item,row.Units) ||
                            !source.TryReserve(owner+":"+i,row.Item,row.Units,out var reservation))return false;
                        receiver.incomingInstanceUnits=checked(receiver.incomingInstanceUnits+row.Units);
                        receiver.incomingInstanceGrams=checked(receiver.incomingInstanceGrams+(long)receiver.InstanceUnitMass(row.Item)*row.Units);
                        pending.rows.Add((row,reservation));receiver.InstanceReservationChanged();
                    }
                    batch=pending;return true;
                }
                finally {if(batch==null)pending.Dispose();}
            }
            public bool IsUsable
            {
                get
                {
                    if(closed||committing||source.retired)return false;
                    foreach(var row in rows)
                    {
                        var target=row.target;var receiver=target.Receiver;
                        if(!row.reservation.Holds(target.Item,target.Units)||receiver.retired || !source.CanTransferFood(receiver,target.Item))return false;
                        var allowance=new InventoryAllowance(receiver.Capacity,receiver.Total+receiver.reservedGrowth+receiver.incomingInstanceUnits-target.Units,
                            receiver.UsedGrams+receiver.incomingInstanceGrams-(long)receiver.InstanceUnitMass(target.Item)*target.Units,target.Factor,
                            receiver.MassGrams,receiver.acceptedItem,receiver.acceptsItem,receiver.RequiresIdentity);
                        if(!allowance.TryInclude(target.Item,target.Units))return false;
                    }
                    return true;
                }
            }
            // Callback commits the prepared departure only. It must not mutate
            // inventories or advance their clocks. Rejection leaves all stock held.
            public bool TryCommit(Func<bool> departure)
            {
                if(departure==null || !IsUsable)return false;
                committing=true;
                try
                {
                    if(!departure())return false;
                    closed=true;
                    foreach(var row in rows)
                    {
                        var target=row.target;var receiver=target.Receiver;
                        receiver.incomingInstanceUnits-=target.Units;
                        receiver.incomingInstanceGrams-=(long)receiver.InstanceUnitMass(target.Item)*target.Units;
                        if(!source.Reservations.TryCollect(row.reservation.Ticket,receiver.RemainingLoad(target.Factor),out var load))
                            throw new InvalidOperationException("Prepared provision transfer lost its reserved source or destination.");
                        source.Withdraw(load,receiver,row.reservation.Ticket);
                    }
                    // All physical transfers finish before any observer can act.
                    foreach(var row in rows)source.NotifyTransfer(row.target.Receiver);
                    return true;
                }
                finally {committing=false;}
            }
            public void Dispose()
            {
                if(closed||committing)return;
                closed=true;
                foreach(var row in rows)
                {
                    var target=row.target;
                    target.Receiver.incomingInstanceUnits-=target.Units;
                    target.Receiver.incomingInstanceGrams-=(long)target.Receiver.InstanceUnitMass(target.Item)*target.Units;
                    if(row.reservation.State!=StockReservationState.Closed && !row.reservation.Release())throw new InvalidOperationException("Cannot release prepared provision stock.");
                    target.Receiver.InstanceReservationChanged();
                }
            }
        }
    }
    public sealed partial class ItemInstances
    {
        public bool TryCreateTransferTarget(string container,string item,int units,double capacityFactor,out StockTransferTarget target)
        {
            target=default;
            if(container==null || string.IsNullOrWhiteSpace(item)||units<1||!double.IsFinite(capacityFactor)||capacityFactor<=0||individual(item)||!containers.TryGetValue(container,out var stock)||!stock.RemainingLoad(capacityFactor).TryInclude(item,units))return false;
            target=new(stock.Transfers,item,units,capacityFactor);return true;
        }
    }
}
