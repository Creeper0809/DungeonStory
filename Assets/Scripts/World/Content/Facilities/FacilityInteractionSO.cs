using System;
using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Interaction")]
    public sealed class FacilityInteractionSO : FacilityFeatureSO
    {
        [Tooltip("Stable local station key. Keep it unchanged when reordering features or changing the interaction kind. Whitespace and ':' are not allowed.")]
        [SerializeField] private string interactionKey;
        [SerializeField] private FacilityInteractionKind kind;
        [Tooltip("Cell units from the unrotated origin cell's center.")]
        [SerializeField] private Vector2 anchor;
        [SerializeField] private float angleDegrees;
        [Tooltip("Merchandise sold from this shelf.")]
        [SerializeField] private WorldItemSO item;
        [SerializeField, Min(1)] private int unitPrice = 1;
        [Tooltip("Time spent browsing this shelf or serving one customer at this checkout.")]
        [SerializeField, Min(.01f)] private float serviceSeconds = 1;

        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            if (string.IsNullOrWhiteSpace(interactionKey))
                throw new ArgumentException("Missing stable interaction key on " + name);
            bool shelf = kind == FacilityInteractionKind.Shelf;
            features.Interactions.Add(new FacilityInteraction(kind, anchor, angleDegrees,
                shelf ? relations.Item(item) : null, shelf ? unitPrice : 0,
                shelf || kind == FacilityInteractionKind.Checkout ? serviceSeconds : 0, key: interactionKey));
        }
    }
}
