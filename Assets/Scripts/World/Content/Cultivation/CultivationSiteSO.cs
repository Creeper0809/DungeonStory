using System;
using System.Collections.Generic;
using DungeonStory.World.Cultivation;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Cultivation/Site")]
    public sealed class CultivationSiteSO : ScriptableObject
    {
        [Serializable] private struct Slot { public string key; public Vector2Int offset; public CropDefinitionSO[] crops; }
        [SerializeField] private FacilityBlueprintSO facility;
        [SerializeField] private Slot[] slots = Array.Empty<Slot>();
        [SerializeField] private bool usesPipeWater, autoWater;
        [SerializeField, Tooltip("수확물과 씨앗을 해당 슬롯의 실제 바닥 더미에 함께 생성합니다. 꺼져 있으면 시설 재고에 넣습니다.")]
        private bool harvestOnGround;
        internal FacilityBlueprintSO Facility => facility;
        internal CultivationSiteDefinition Compile(IReadOnlyDictionary<CropDefinitionSO, CropDefinition> catalog)
        {
            if (facility == null || slots == null) throw new ArgumentException("Missing cultivation facility or slots on " + name);
            var compiled = Array.ConvertAll(slots, slot =>
            {
                var offset = new CellCoord(slot.offset.x, slot.offset.y);
                if (!facility.ContainsLocalCell(offset)) throw new ArgumentException("Cultivation slot is outside its facility: " + name + "/" + slot.key);
                if (slot.crops == null) throw new ArgumentException("Missing allowed crops on " + name + "/" + slot.key);
                var crops = Array.ConvertAll(slot.crops, crop => crop != null && catalog.TryGetValue(crop, out var definition)
                    ? definition : throw new ArgumentException("Unregistered crop on " + name + "/" + slot.key));
                return new CultivationSlot(slot.key, offset, crops);
            });
            return new CultivationSiteDefinition(facility.Id, compiled, usesPipeWater, autoWater, harvestOnGround);
        }
    }
}
