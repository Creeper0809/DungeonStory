using System;
using DungeonStory.World.Equipment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Runtime
{
    internal sealed class ResidentEquipmentAccess : IResidentEquipment
    {
        private readonly IEquipmentWork equipment;
        private readonly IResidentWork movement;
        private readonly Func<string, string> resolvePickup;
        private readonly Func<string, double> capacity;
        internal ResidentEquipmentAccess(IEquipmentWork equipment, IResidentWork movement, Func<string, string> resolvePickup, Func<string, double> capacity)
        { this.equipment = equipment; this.movement = movement; this.resolvePickup = resolvePickup; this.capacity = capacity; }
        public bool HasOrder(string actor) => equipment.HasWork(actor);
        public bool Begin(string actor,out string reason) => equipment.TryBeginWork(actor,out reason);
        public void Failed(string actor,string reason)=>equipment.FailWork(actor,reason);
        public MovementResult ApproachPickup(string actor, double seconds)
        {
            if (!equipment.TryReadTask(actor, out var task)) return MovementResult.Interrupted;
            if(task.Kind==EquipmentTaskKind.Return)
            {
                var destination=resolvePickup(task.Destination);
                return destination!=null?movement.TryApproachFacilityForActivity(actor,destination,seconds,acceptHeldCargo:true):MovementResult.Unreachable;
            }
            if (task.Source == task.Destination) return MovementResult.Arrived;
            if (ItemInstances.TryReadLooseLocation(task.Source, out var site, out int x, out int y) && site == WorldSites.Local)
                return movement.TryMoveForActivity(actor, new CellCoord(x,y), seconds);
            var source = resolvePickup(task.Source);
            return source != null
                ? movement.TryApproachFacilityForActivity(actor, source, seconds)
                : MovementResult.Unreachable;
        }
        public bool Collect(string actor, out string reason)
        {
            reason = "착용 지시가 만료됐습니다.";
            return equipment.TryReadTask(actor, out var task) && equipment.Collect(task.Id, actor, capacity(actor), out reason);
        }
        public bool AdvanceWear(string actor, double seconds, out bool completed, out string reason)
        {
            completed = false; reason = "착용 지시가 만료됐습니다.";
            return equipment.TryReadTask(actor, out var task) && equipment.AdvanceWear(task.Id, actor, seconds, out completed, out reason);
        }
    }
}
