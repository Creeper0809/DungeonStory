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
        public bool Begin(string actor, out string reason) => equipment.TryBeginWork(actor, out reason);
        public bool TryReadTask(string actor, out long taskId, out ResidentEquipmentTransport? transport)
        {
            bool active = equipment.TryReadTask(actor, out var task);
            taskId = task.Id;
            transport = null;
            if (active && task.NeedsTransport)
            {
                bool returning = task.Kind == EquipmentTaskKind.Return;
                transport = new ResidentEquipmentTransport(returning ? task.Destination : task.Source, returning);
            }
            return active;
        }
        public void Failed(string actor, string reason) => equipment.FailWork(actor, reason);
        public MovementResult ApproachTransport(string actor, ResidentEquipmentTransport transport, double seconds)
        {
            if (!transport.Returning && ItemInstances.TryReadLooseLocation(transport.Container, out var site, out int x, out int y)
                && site == WorldSites.Local)
                return movement.TryMoveForActivity(actor, new CellCoord(x, y), seconds);
            var facility = resolvePickup(transport.Container);
            return facility != null
                ? movement.TryApproachFacilityForActivity(actor, facility, seconds, acceptHeldCargo: transport.Returning)
                : MovementResult.Unreachable;
        }
        public bool Collect(string actor, long taskId, out string reason) =>
            equipment.Collect(taskId, actor, capacity(actor), out reason);
        public bool AdvanceWear(string actor, long taskId, double seconds, out bool completed, out string reason) =>
            equipment.AdvanceWear(taskId, actor, seconds, out completed, out reason);
    }
}
