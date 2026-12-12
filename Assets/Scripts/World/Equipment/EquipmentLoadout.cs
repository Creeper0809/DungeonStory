using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Equipment
{
    internal sealed class EquipmentLoadout
    {
        internal sealed class Worn
        {
            internal readonly string Instance;
            internal readonly EquipmentDefinition Definition;
            internal readonly IReadOnlyList<EquipmentBinding> Bindings;
            internal ItemInstanceReservation Claim;
            internal Worn(string instance, EquipmentDefinition definition, IReadOnlyList<EquipmentBinding> bindings, ItemInstanceReservation claim)
            { Instance = instance; Definition = definition; Bindings = bindings; Claim = claim; }
        }
        internal readonly List<Worn> Items = new();
        internal IReadOnlyList<EquippedItemView> Snapshot = Array.Empty<EquippedItemView>();
        internal long BodyRevision = -1;
        internal bool Dirty = true;
        internal string ActiveWeapon;
        internal bool WeaponSelectionInitialized;
        internal double WeaponHoldRemaining;
    }
    internal sealed class EquipmentWorkOrder
    {
        internal readonly long Id;
        internal readonly string Actor, Instance;
        internal readonly string[] Replacements;
        internal bool Automatic;
        internal bool CombatSwitch, SelectionOnly;
        internal readonly EquipmentDefinition Definition;
        internal readonly IReadOnlyList<EquipmentBinding> Bindings;
        internal ItemInstanceReservation Claim;
        internal double Elapsed;
        internal DungeonStory.World.Hauling.ReservedIndividualDelivery Delivery;
        internal EquipmentWorkOrder(long id, string actor, string instance, string[] replacing, EquipmentDefinition definition,
            IReadOnlyList<EquipmentBinding> bindings, ItemInstanceReservation claim)
        { Id = id; Actor = actor; Instance = instance; Replacements = (string[])replacing.Clone(); Definition = definition; Bindings = bindings; Claim = claim; }
    }
}
