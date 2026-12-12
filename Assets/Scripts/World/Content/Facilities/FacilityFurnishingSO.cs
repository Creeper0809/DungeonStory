using System;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Furnishing")]
    public sealed class FacilityFurnishingSO : FacilityFeatureSO
    {
        [Serializable]
        private sealed class AttachmentSlot
        {
            [SerializeField] private string id;
            [SerializeField] private WorldItemSO[] allowedItems = Array.Empty<WorldItemSO>();
            [SerializeField] private WorldTagSO[] tags = Array.Empty<WorldTagSO>();
            [SerializeField] private AttachmentOwnershipScope ownership;
            [SerializeField] private Vector2 displayOffset;
            [SerializeField] private float displayDepth = .119f;
            [SerializeField] private AttachmentAlignment alignment;
            internal FacilityAttachmentSlotDefinition Compile(ContentRelations relations) => new FacilityAttachmentSlotDefinition(id,
                Array.ConvertAll(allowedItems ?? throw new ArgumentException("Missing attachment item list."), item => relations.RegisteredItem(item)),
                Array.ConvertAll(tags ?? throw new ArgumentException("Missing slot tags."), tag => relations.Tag(tag)),
                ownership, displayOffset.x, displayOffset.y, displayDepth, alignment);
        }
        [Tooltip("Local cell on the room-facing side. Wall furnishings can point outside their occupied footprint.")]
        [SerializeField] private Vector2Int interiorLocalCell;
        [SerializeField] private WorldTagSO[] tags = Array.Empty<WorldTagSO>();
        [SerializeField] private AttachmentSlot[] attachmentSlots = Array.Empty<AttachmentSlot>();
        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            features.RequireSingle(this);
            features.Furnishing = new FacilityFurnishingDefinition(new CellCoord(interiorLocalCell.x, interiorLocalCell.y),
                Array.ConvertAll(tags ?? throw new ArgumentException("Missing furnishing tags."), tag => relations.Tag(tag)),
                Array.ConvertAll(attachmentSlots ?? throw new ArgumentException("Missing attachment slots."), slot =>
                    slot != null ? slot.Compile(relations) : throw new ArgumentException("Missing attachment slot.")));
        }
    }
}
