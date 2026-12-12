using System;
using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Inventory and Transport")]
    public sealed class FacilityInventorySO : FacilityFeatureSO
    {
        [SerializeField] private TransportRole transport = TransportRole.Storage;
        [SerializeField, Min(0)] private int capacity = 8, fluidCapacity;
        [SerializeField] private bool offersHauling;
        [SerializeField, Min(0), Tooltip("Higher priorities receive returned equipment before ordinary storage.")] private int equipmentReturnPriority;
        [SerializeField] private WorldItemSO initialDispatchItem;
        [SerializeField] private WorldItemSO[] allowedItems = Array.Empty<WorldItemSO>();
        [Tooltip("Stock levels residents replenish from available supplies.")]
        [SerializeField] private ItemAmount[] replenishmentTargets = Array.Empty<ItemAmount>();
        [SerializeField] private FacilityPortSides beltIn, beltOut, fluidIn, fluidOut;

        internal override void Apply(FacilityFeatures f, ContentRelations relations)
        {
            f.RequireSingle(this);
            if (capacity < 0 || fluidCapacity < 0 || equipmentReturnPriority < 0 || equipmentReturnPriority > 0 && !offersHauling || !Enum.IsDefined(typeof(TransportRole), transport))
                throw new ArgumentException($"Invalid capacity or transport role on {name}.");
            if (initialDispatchItem && transport != TransportRole.Ejector)
                throw new ArgumentException($"Initial dispatch item is only valid for an ejector on {name}.");
            f.SetInventoryTransport(transport, initialDispatchItem ? relations.Item(initialDispatchItem) : null);
            f.Capacity = capacity; f.FluidCapacity = fluidCapacity;
            f.BeltIn = FacilityFeatures.Ports(beltIn); f.BeltOut = FacilityFeatures.Ports(beltOut);
            f.FluidIn = FacilityFeatures.Ports(fluidIn); f.FluidOut = FacilityFeatures.Ports(fluidOut);
            f.OffersHauling = offersHauling; f.EquipmentReturnPriority = equipmentReturnPriority;
            f.AllowedItems = Array.ConvertAll(allowedItems ?? throw new ArgumentException("Missing allowed item list."), relations.RegisteredItem);
            if (new System.Collections.Generic.HashSet<string>(f.AllowedItems).Count != f.AllowedItems.Length)
                throw new ArgumentException($"Duplicate allowed item on {name}.");
            if (f.AllowedItems.Length == 0) f.AllowedItems = null;
            f.ReplenishmentTargets = ItemAmount.CompileAll(replenishmentTargets, relations.RegisteredItem);
        }
    }
}
