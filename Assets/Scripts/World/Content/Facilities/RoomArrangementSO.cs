using System;
using DungeonStory.World.Industry;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Room Arrangement")]
    public sealed class RoomArrangementSO : ScriptableObject
    {
        [Serializable]
        private sealed class RelatedRequirement
        {
            [SerializeField] private string key;
            [SerializeField] private WorldTagSO[] tags = Array.Empty<WorldTagSO>();
            [SerializeField] private WorldItemSO item;
            [SerializeField] private FacilityBlueprintSO facility;
            [SerializeField, Min(1)] private int count = 1;
            [SerializeField, Min(0)] private int minimumUsableSeats;
            [SerializeField] private RoomArrangementRelation relation;
            internal RoomArrangementRequirement Compile(ContentRelations relations)
            {
                if (item && facility) throw new ArgumentException("Choose either an attached item or a facility requirement.");
                return new RoomArrangementRequirement(key, count,
                    Array.ConvertAll(tags ?? throw new ArgumentException("Missing arrangement tags."), tag => relations.Tag(tag)),
                    item ? relations.RegisteredItem(item) : facility ? facility.Id : null, minimumUsableSeats, relation, requiredKind: item ? RoomArrangementObjectKind.Attachment : facility ? RoomArrangementObjectKind.Facility : (RoomArrangementObjectKind?)null);
            }
        }
        [Serializable]
        private sealed class FurnitureRequirement
        {
            [SerializeField] private string key;
            [SerializeField] private FacilityBlueprintSO facility;
            [SerializeField] private WorldTagSO[] tags = Array.Empty<WorldTagSO>();
            [SerializeField, Min(1)] private int count = 1;
            [SerializeField, Min(0)] private int minimumUsableSeats;
            [SerializeField] private RelatedRequirement[] related = Array.Empty<RelatedRequirement>();
            internal RoomArrangementRequirement Compile(ContentRelations relations) => new RoomArrangementRequirement(key, count,
                Array.ConvertAll(tags ?? throw new ArgumentException("Missing furniture tags."), tag => relations.Tag(tag)),
                facility ? facility.Id : null, minimumUsableSeats, related: Array.ConvertAll(related ?? throw new ArgumentException("Missing related requirements."),
                    entry => entry != null ? entry.Compile(relations) : throw new ArgumentException("Missing related furniture requirement.")), requiredKind: RoomArrangementObjectKind.Facility);
        }
        [SerializeField] private FurnitureRequirement[] requirements = Array.Empty<FurnitureRequirement>();
        public RoomArrangementRequirements Compile(ContentRelations relations)
        {
            if (relations == null) throw new ArgumentNullException(nameof(relations));
            return new RoomArrangementRequirements(Array.ConvertAll(requirements ?? throw new ArgumentException("Missing arrangement requirements."),
                entry => entry != null ? entry.Compile(relations) : throw new ArgumentException("Missing furniture requirement.")));
        }
    }
}
