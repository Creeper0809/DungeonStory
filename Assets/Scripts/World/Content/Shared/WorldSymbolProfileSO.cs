using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public enum WorldSymbolShape { Package, Timber, Stone, Foliage, Tree, Rock, Bucket }

    [CreateAssetMenu(menuName = "DungeonStory/World/Symbol Profile")]
    public sealed class WorldSymbolProfileSO : ScriptableObject
    {
        [Serializable]
        public struct GroundTreeVariant
        {
            [SerializeField] private Sprite trunk;
            [SerializeField] private Sprite crown;
            public Sprite Trunk => trunk;
            public Sprite Crown => crown;
        }

        [SerializeField] private WorldSymbolShape shape;
        [SerializeField] private Color color = new Color32(210, 231, 226, 255);
        [SerializeField] private Color accent = new Color32(72, 162, 92, 255);
        [SerializeField] private Sprite groundSprite;
        [SerializeField] private Sprite attachmentSprite;
        [SerializeField, Min(1)] private float attachmentPixelsPerCell = 64;
        [SerializeField, Tooltip("Normalized contact point on the attachment canvas. The slot places this point on the supporting surface.")]
        private Vector2 attachmentAnchor = new Vector2(.5f, 0);
        public Sprite AttachmentSprite => attachmentSprite;
        public Vector2 AttachmentAnchor => float.IsFinite(attachmentAnchor.x) && float.IsFinite(attachmentAnchor.y) &&
            attachmentAnchor.x >= 0 && attachmentAnchor.x <= 1 && attachmentAnchor.y >= 0 && attachmentAnchor.y <= 1
            ? attachmentAnchor : throw new InvalidOperationException("Invalid attachment contact point on " + name);
        public float AttachmentPixelsPerCell => float.IsFinite(attachmentPixelsPerCell) && attachmentPixelsPerCell > 0
            ? attachmentPixelsPerCell : throw new InvalidOperationException("Invalid attachment pixel density on " + name);
        [SerializeField, Min(1)] private int cargoUnitsAtFull = 10;
        [SerializeField] private Sprite[] carriedSprites = Array.Empty<Sprite>();
        public Sprite ReadCarriedSprite(int count)
        {
            if(count<=0 || carriedSprites==null || carriedSprites.Length==0)return null;
            int index=Mathf.Min(carriedSprites.Length-1,Mathf.CeilToInt(count*(float)carriedSprites.Length/CargoUnitsAtFull)-1);
            var sprite=carriedSprites[index];
            if(!sprite)throw new InvalidOperationException($"Missing carried sprite {index} on {name}.");
            return sprite;
        }
        [SerializeField, Min(.01f)] private float groundHeight = 1;
        [SerializeField] private GroundTreeVariant[] groundTreeVariants = Array.Empty<GroundTreeVariant>();
        [SerializeField, Tooltip("Optional transparent mineral/ore vein overlay sprites (64x64) composited over soil or rock when excavatesTerrain is enabled.")]
        private Sprite[] embeddedVeinSprites = Array.Empty<Sprite>();
        [SerializeField, Min(1)] private float groundPixelsPerCell = 64;
        public int GroundTreeVariantCount => groundTreeVariants?.Length ?? 0;
        public int EmbeddedVeinVariantCount => embeddedVeinSprites?.Length ?? 0;
        public Sprite ReadEmbeddedVeinSprite(int index)
        {
            var sprite = embeddedVeinSprites[index];
            if (!sprite) throw new InvalidOperationException($"Missing embedded vein sprite {index} on {name}.");
            return sprite;
        }
        public float GroundPixelsPerCell => groundPixelsPerCell;
        public GroundTreeVariant ReadGroundTreeVariant(int index)
        {
            if (!float.IsFinite(groundPixelsPerCell) || groundPixelsPerCell <= 0)
                throw new ArgumentException($"Invalid ground pixels per cell on {name}.");
            var variant = groundTreeVariants[index];
            if (!variant.Trunk || (variant.Crown && variant.Trunk.rect.size != variant.Crown.rect.size))
                throw new ArgumentException($"Invalid tree variant {index} on {name}: expected trunk and matching crown canvas.");
            return variant;
        }

        public WorldSymbolShape Shape => shape;
        public Color32 Color => color;
        public Color32 Accent => accent;
        public Sprite GroundSprite => groundSprite;
        public int CargoUnitsAtFull => Mathf.Max(1, cargoUnitsAtFull);
        public float GroundHeight => groundHeight;
        public float GroundWidthCells =>
            groundTreeVariants != null && groundTreeVariants.Length > 0 ? 1f :
            groundSprite && groundSprite.rect.height > 0f ? groundHeight * groundSprite.rect.width / groundSprite.rect.height : 1f;
        /// <summary>Integer grid cell width occupied by a standing surface prop (1, 2, 3, 4...).</summary>
        public int GroundSpanCells
        {
            get
            {
                float width = GroundWidthCells;
                return width <= 1.20f ? 1 : Mathf.Max(1, Mathf.CeilToInt(width - 0.125f));
            }
        }
        /// <summary>Extra grid cells occupied to the left of the anchor cell.</summary>
        public int GroundLeftClearanceCells => (GroundSpanCells - 1) / 2;
        /// <summary>Extra grid cells occupied to the right of the anchor cell.</summary>
        public int GroundRightClearanceCells => GroundSpanCells / 2;
        /// <summary>Horizontal sprite center offset from anchor cell X (0.5 for odd spans 1/3, 1.0 for even spans 2/4).</summary>
        public float GroundCenterOffsetX => 0.5f + (GroundRightClearanceCells - GroundLeftClearanceCells) * 0.5f;
        public int GroundSideClearanceCells => Math.Max(GroundLeftClearanceCells, GroundRightClearanceCells);
    }
}
