using System;
using DungeonStory.World.Equipment;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Equipment/Wear Layer")]
    public sealed class EquipmentWearLayerSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        [SerializeField] private int order;
        [SerializeField, Min(1)] private int capacity = 1;
        public string Id => WorldContentKey.Require(id, name);
        public string Label => !string.IsNullOrWhiteSpace(label) ? label : throw new ArgumentException("Missing equipment layer label on " + name);
        internal EquipmentLayer Compile() => new EquipmentLayer(Id, order, capacity, Label);
    }
}
