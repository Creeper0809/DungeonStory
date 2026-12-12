using System;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Appearance/Construction Materials")]
    internal sealed class ConstructionMaterialStyleSO : ScriptableObject
    {
        [SerializeField] private Vector2 offset = new(0, .2f);
        [SerializeField, Min(1)] private float pixelsPerCell = 64;
        [SerializeField, Min(.1f)] private float spacing = .4f;
        [SerializeField, Min(.1f)] private float rowHeight = .18f;
        [SerializeField, Tooltip("Wrapped material used when an item has no carried sprite.")] private Sprite wrappedMaterial;
        internal Sprite WrappedMaterial => wrappedMaterial;
        [SerializeField] private Sprite post, beam, platform, foot;
        [SerializeField, Range(0, .5f)] private float revealStart;
        [SerializeField, Range(.5f, 1)] private float revealCompleteAt = .9f;
        [SerializeField, Min(1)] private int revealSteps = 12;
        [SerializeField] private Sprite stockpileBase;
        [SerializeField] private Vector2 stockpileMaterialOffset = new(0, .38f);
        internal Sprite Post => post;
        internal Sprite Beam => beam;
        internal Sprite Platform => platform;
        internal Sprite Foot => foot;
        internal float Reveal(double progress) => Mathf.Floor(Mathf.InverseLerp(revealStart,revealCompleteAt,(float)progress)*revealSteps)/revealSteps;
        internal Sprite StockpileBase => stockpileBase;
        internal Vector2 StockpileMaterialOffset => stockpileMaterialOffset;
        internal Vector2 Offset => offset;
        internal float PixelSize => 1 / pixelsPerCell;
        internal float Spacing => spacing;
        internal float RowHeight => rowHeight;
        internal void Validate()
        {
            if (!float.IsFinite(offset.x + offset.y + stockpileMaterialOffset.x + stockpileMaterialOffset.y + pixelsPerCell + spacing + rowHeight) ||
                pixelsPerCell <= 0 || spacing <= 0 || rowHeight <= 0)
                throw new InvalidOperationException("Invalid construction material layout: " + name);
            if(!post || !beam || !platform || !foot || revealSteps<1 ||
                !float.IsFinite(revealStart+revealCompleteAt) || revealStart<0 || revealCompleteAt>1 || revealCompleteAt<=revealStart)
                throw new InvalidOperationException("Incomplete construction frame or reveal settings: " + name);
            if(beam.rect.width!=platform.rect.width || beam.rect.height>post.rect.height || platform.rect.height>post.rect.height)
                throw new InvalidOperationException("Frame beam and platform must share their span and fit a post tier: " + name);
        }
    }
}
