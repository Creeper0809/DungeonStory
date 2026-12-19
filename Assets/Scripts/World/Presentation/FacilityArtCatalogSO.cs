using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Appearance/Facility Art")]
    internal sealed class FacilityArtCatalogSO : ScriptableObject
    {
        internal enum ActivitySource { None, Operating, Powered, Tap, Sprinkler, Available }
        [Serializable] internal sealed class Entry
        {
            [SerializeField] private FacilityBlueprintSO definition;
            [SerializeField] private Sprite body, contents, activity, foreground;
            [SerializeField, Tooltip("Optional implicit seat artwork included with this table. Pivot is floor-center.")] private Sprite seating;
            internal Sprite Seating => seating;
            [SerializeField, Tooltip("Foreground used while an occupant is drawn lying inside this facility.")] private Sprite occupiedForeground;
            [SerializeField, Min(1)] private float pixelsPerCell = 64;
            [SerializeField] private Vector2 floorPixel;
            [SerializeField] private Vector2 mountOffset;
            [SerializeField, Tooltip("Optional Z depth offset for backwall finishes and wall fixtures.")] private float depthOffset;
            internal float DepthOffset => depthOffset;
            [SerializeField, Tooltip("Optional transparent window opening in source pixels (x, y from bottom-left, width, height) that cuts through indoor wallpaper.")]
            private Rect wallCutoutPixels;
            internal Rect WallCutoutPixels => wallCutoutPixels;
            [SerializeField, Tooltip("Round the top of wallCutoutPixels into a semicircle arch.")]
            private bool wallCutoutArch;
            internal bool WallCutoutArch => wallCutoutArch;
            [SerializeField, Tooltip("Place floor-standing artwork on the same visible walking surface as its users.")] private bool alignToWalkSurface;
            internal bool AlignToWalkSurface => alignToWalkSurface;
            [SerializeField, Tooltip("Crop root position relative to each cultivation slot, in cells.")]
            private Vector2 cropRootOffset = new Vector2(0,.08f);
            internal Vector2 CropRootOffset => cropRootOffset;
            [SerializeField] private Vector2 contactShadowSize;
            [SerializeField, Range(0,1)] private float contactShadowOpacity=.65f;
            [SerializeField] private ActivitySource activitySource;
            [SerializeField] private FacilityFlameStyleSO flame;
            [SerializeField, Tooltip("Float cast from this fixture while its operator works on the bank.")]
            private Sprite fishingFloat;
            [SerializeField, Tooltip("Rod tip measured in source pixels from the bottom left of the body.")]
            private Vector2 rodTipPixel;
            [SerializeField, Tooltip("Catch shown on the line, facing right.")]
            private Sprite hookedFish;
            [SerializeField, Tooltip("Line attachment in pixels from the bottom left of the catch sprite.")]
            private Vector2 mouthPixel;
            internal Sprite HookedFish => hookedFish;
            internal Vector2 MouthPixel => mouthPixel;
            internal Sprite FishingFloat => fishingFloat;
            internal Vector2 RodTip => (rodTipPixel - floorPixel) / pixelsPerCell;
            internal FacilityFlameStyleSO Flame=>flame;
            [SerializeField,Range(0,2)] private int activityLiftPixels;
            [SerializeField] private bool showSurfaceDetails = true;
            [SerializeField] private bool showStoredItems = true;
            internal bool ShowStoredItems => showStoredItems;
            [SerializeField] private WorkpieceVisualSO[] workpieces = Array.Empty<WorkpieceVisualSO>();
            [SerializeField] private ConstructionMaterialStyleSO constructionMaterials;
            [SerializeField, Min(0), Tooltip("Visible artwork height above its floor. Zero uses the logical footprint height.")] private float constructionHeight;
            internal float ConstructionHeight => constructionHeight;
            [SerializeField, Min(0)] private float constructionWidth;
            internal float ConstructionWidth => constructionWidth;
            [NonSerialized] private string[] workpieceKeys;
            internal int WorkpieceCount => workpieces.Length;
            internal WorkpieceVisualSO Workpiece(int index) => workpieces[index];
            internal string WorkpieceKey(int index) => workpieceKeys[index];
            internal ConstructionMaterialStyleSO ConstructionMaterials => constructionMaterials;
            [SerializeField] private Vector2 detailOrigin = new Vector2(0, .25f);
            [SerializeField, Min(.1f), Tooltip("Usable surface width in grid cells.")] private float detailWidth = .55f;
            [SerializeField] private PoseAnchor[] anchors = Array.Empty<PoseAnchor>();
            [SerializeField] private bool clipOccupantBelowSurface;
            [SerializeField, Min(0)] private float occupantSurfaceHeight;
            [SerializeField] private float occupantVisibleMaxX;
            [SerializeField, Tooltip("Upper-right region hidden behind the cover; retain the head to its left and neckline below it. Zero disables it.")] private Vector2 occupantCoveredUpperRight;
            internal string Id => definition.Id;
            internal Sprite Body => body;
            internal Sprite Contents => contents;
            internal Sprite Activity => activity;
            internal Sprite Foreground => foreground;
            internal Sprite OccupiedForeground => occupiedForeground;
            internal float PixelsPerCell => pixelsPerCell;
            internal Vector2 FloorPixel => floorPixel;
            internal Vector2 MountOffset => mountOffset;
            internal Vector2 ContactShadowSize => contactShadowSize;
            internal byte ContactShadowOpacity => (byte)Mathf.RoundToInt(contactShadowOpacity*255);
            internal int ActivityLiftPixels => activityLiftPixels;
            internal bool ShowSurfaceDetails => showSurfaceDetails;
            internal Vector2 DetailOrigin => detailOrigin;
            internal float DetailWidth => detailWidth;
            internal float? OccupantSurfaceHeight => clipOccupantBelowSurface ? occupantSurfaceHeight : null;
            internal float? OccupantVisibleMaxX => clipOccupantBelowSurface ? occupantVisibleMaxX : null;
            internal Vector2? OccupantCoveredUpperRight => clipOccupantBelowSurface && occupantCoveredUpperRight!=Vector2.zero ? occupantCoveredUpperRight : null;
            internal bool IsActive(in FacilitySnapshot node) => node.Operational && (activitySource switch {
                ActivitySource.Operating=>node.OperatingFraction>0,
                ActivitySource.Powered=>node.PowerFraction>0,
                ActivitySource.Tap=>node.IsTapOpen,
                ActivitySource.Sprinkler=>node.SprinklerSprayTarget.HasValue,
                ActivitySource.Available=>true,
                _=>false });
            internal bool TryAnchor(FacilityInteractionKind kind, out Vector2 point, out float angle)
            {
                foreach(var anchor in anchors) if(anchor.kind==kind) { point=anchor.point;angle=anchor.angle;return true; }
                point=default;angle=0;return false;
            }
            internal void Validate()
            {
                if(flame)flame.Validate();
                if (fishingFloat && (!body || !new Rect(Vector2.zero, body.rect.size).Contains(rodTipPixel)))
                    throw new InvalidOperationException("Fishing rod tip must be within the facility sprite.");
                if (fishingFloat && (!hookedFish || !new Rect(Vector2.zero, hookedFish.rect.size).Contains(mouthPixel)))
                    throw new InvalidOperationException($"Check the catch sprite and mouth attachment for {definition?.name}.");
                if (!float.IsFinite(cropRootOffset.x) || !float.IsFinite(cropRootOffset.y))
                    throw new InvalidOperationException("Invalid crop root offset.");
                var keys = new HashSet<string>(StringComparer.Ordinal);
                workpieceKeys = new string[workpieces.Length];
                int workpieceIndex = 0;
                foreach (var workpiece in workpieces)
                {
                    if (!workpiece) throw new InvalidOperationException("Missing workpiece visual.");
                    workpiece.Validate(definition);
                    if (!keys.Add(workpiece.Key(definition))) throw new InvalidOperationException("Duplicate workpiece recipe on " + definition.name);
                    workpieceKeys[workpieceIndex++] = workpiece.Key(definition);
                }
                if (constructionMaterials) constructionMaterials.Validate();
                if(!float.IsFinite(constructionHeight+constructionWidth) || constructionHeight<0 || constructionWidth<0)throw new InvalidOperationException("Invalid construction artwork bounds.");
                if (!float.IsFinite(detailOrigin.x) || !float.IsFinite(detailOrigin.y) || !float.IsFinite(detailWidth) || detailWidth <= 0)
                    throw new InvalidOperationException("Invalid facility surface detail layout.");
                if (!float.IsFinite(contactShadowSize.x) || !float.IsFinite(contactShadowSize.y) || contactShadowSize.x<0 || contactShadowSize.y<0 || !float.IsFinite(contactShadowOpacity) || contactShadowOpacity<0 || contactShadowOpacity>1)
                    throw new InvalidOperationException("Invalid facility contact shadow.");
                if (!definition || !body || !float.IsFinite(pixelsPerCell) || pixelsPerCell <= 0)
                    throw new InvalidOperationException("Incomplete facility artwork relationship.");
                if (clipOccupantBelowSurface && (!float.IsFinite(occupantSurfaceHeight) || occupantSurfaceHeight < 0 || !float.IsFinite(occupantVisibleMaxX)))
                    throw new InvalidOperationException("Invalid facility occupant surface height.");
                if(!float.IsFinite(occupantCoveredUpperRight.x)||!float.IsFinite(occupantCoveredUpperRight.y))
                    throw new InvalidOperationException("Invalid facility occupant cover corner.");
            }
        }
        [Serializable] private sealed class PoseAnchor
        {
            [SerializeField] internal FacilityInteractionKind kind;
            [SerializeField] internal Vector2 point;
            [SerializeField] internal float angle;
        }
        [SerializeField] private Entry[] entries = Array.Empty<Entry>();
        [SerializeField] private ConstructionMaterialStyleSO constructionMaterials;
        internal ConstructionMaterialStyleSO ConstructionMaterials => constructionMaterials;
        internal Dictionary<string, Entry> Compile()
        {
            var result = new Dictionary<string, Entry>(StringComparer.Ordinal);
            if (constructionMaterials) constructionMaterials.Validate();
            foreach (var entry in entries)
            {
                if (entry == null) throw new InvalidOperationException("Missing facility artwork.");
                entry.Validate();
                if (!result.TryAdd(entry.Id, entry)) throw new InvalidOperationException("Duplicate facility artwork: " + entry.Id);
            }
            return result;
        }
    }
}
