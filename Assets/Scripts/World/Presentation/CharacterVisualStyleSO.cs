using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Equipment;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Appearance/Character Visual Style")]
    public sealed class CharacterVisualStyleSO : ScriptableObject
    {
        [Serializable] private sealed class Layer
        {
            [SerializeField] internal Texture2D rgba, data, occlusion;
            [SerializeField, Tooltip("128x128 effect mask: R liquid body, G excludes bandages/splints, B fur wetness. Each channel uses 0/255.")]
            internal Texture2D effects;
            [SerializeField, Tooltip("Body layers in this group can be hidden by an outfit's matching occlusion mask.")]
            internal CharacterOcclusionGroupSO occlusionGroup;
            [SerializeField, Tooltip("Water-film surface within this real garment. Empty preserves one shared surface; matching keys share wetness.")]
            internal string wetSurface;
            [SerializeField] internal bool occlusionAlpha;
            [SerializeField, Min(0)] internal int stage;
            [SerializeField] internal BodySlotSO requiredSlot;
            [SerializeField] internal bool keepShapeWhenOtherPartsMissing;
        }
        [Serializable] private sealed class OcclusionMask
        {
            [SerializeField] internal CharacterOcclusionGroupSO group;
            [SerializeField] internal Texture2D texture;
            [SerializeField] internal bool alpha;
        }
        [Serializable] private sealed class Outfit
        {
            public enum Clipping { ByMount = 0, FollowBody = 1, KeepShape = 2, SelectedMount = 3 }
            [SerializeField] internal EquipmentDefinitionSO equipment;
            [SerializeField, Range(0,1), Tooltip("Fraction of rain blocked where this garment covers an inner garment.")] internal float rainBlocking = .85f;
            [SerializeField, Range(0,1), Tooltip("Equilibrium water film supplied by this body's contact with the garment. Zero allows normal drying.")] internal float bodyContactWetness;
            [SerializeField, Range(0,.5f), Tooltip("Transmission of thin pale fabric when soaked. Zero keeps thick cloth opaque.")] internal float wetTransmission;
            [SerializeField, Tooltip("ByMount keeps held equipment intact; clothing follows the missing body region.")]
            internal Clipping clipping;
            [SerializeField] internal Layer[] layers = Array.Empty<Layer>();
            [SerializeField] internal OcclusionMask[] occlusionMasks = Array.Empty<OcclusionMask>();
            // Retained only as explicit Editor migration inputs. They never drive composition.
            [SerializeField, HideInInspector] internal Texture2D headMask, backMask, bodyMask;
            [SerializeField, HideInInspector] internal bool headAlpha, backAlpha, bodyAlpha;
        }
        public enum AppendageKind : byte
        {
            None = 0,
            Tail = 1,
            FarEar = 2,
            NearEar = 3,
        }
        [Serializable] private sealed class Appendage
        {
            [SerializeField] internal AppendageKind kind = AppendageKind.Tail;
            [SerializeField] internal Texture2D rgba, data, effects;
            [SerializeField] internal CharacterOcclusionGroupSO occlusionGroup;
            [SerializeField] internal BodySlotSO requiredSlot;
            [SerializeField, Tooltip("Attachment pivot in 128x128 top-left source pixel coordinates.")]
            internal Vector2 pivotPixel;
            [SerializeField, Tooltip("Render behind the body (e.g., tail) instead of in front of the head (e.g., ears).")]
            internal bool behindBody = true;
        }
        [Serializable] private sealed class Region
        {
            [SerializeField] internal BodySlotSO slot;
            [SerializeField, Tooltip("Pixel coordinates from the top left. Applied to both the body and clothing.")]
            internal Vector2[] outline = Array.Empty<Vector2>();
        }
        [SerializeField] private CharacterSpeciesSO species;
        [SerializeField] private string form;
        [SerializeField] private CharacterPaletteSO palette;
        [SerializeField] private CharacterWetnessSO wetness;
        [SerializeField, Range(.1f,1)] private float bodyOpacity = 1;
        [SerializeField, Range(0,1), Tooltip("Liquid response on body pixels selected by the effects mask. Zero disables it.")] private float liquidStrength;
        [SerializeField, Range(.1f,4)] private float liquidFlowSpeed = 1;
        [SerializeField, Range(0,1)] private float liquidBubbles = .45f;
        [SerializeField] private CharacterDigestionStyleSO digestion;
        [SerializeField] private Vector2 pivot = new(.43359375f, .03125f);
        [SerializeField, Min(.01f), Tooltip("Uniform body, clothing and equipment scale about the authored foot pivot. Does not change grid occupancy or sprite PPU.")]
        private float displayScale = 1;
        [SerializeField, Tooltip("The original body and outfit artwork faces left. Normalize the composed sprite to the renderer's right-facing basis.")]
        private bool sourceFacesLeft = true;
        [SerializeField, Range(0,1), Tooltip("Mouth height within the visible body bounds; excludes empty canvas padding.")]
        private float mouthHeight = .75f;
        [SerializeField, Range(0,64), Tooltip("Mouth contact offset toward the facing direction, in native body pixels.")]
        private float mouthForwardPixels = 14;
        [SerializeField] private Layer[] body = Array.Empty<Layer>();
        [SerializeField] private Appendage[] appendages = Array.Empty<Appendage>();
        [SerializeField] private Outfit[] outfits = Array.Empty<Outfit>();
        [SerializeField] private Region[] missingRegions = Array.Empty<Region>();
        private CompiledStyle compiled;
        private void OnValidate() => compiled = null;

        internal CompiledStyle Compile()
        {
            if (compiled != null) return compiled;
            if (!species || !palette || string.IsNullOrWhiteSpace(form) || body == null || body.Length == 0 ||
                outfits == null || missingRegions == null || missingRegions.Length > 32 ||
                !float.IsFinite(displayScale) || displayScale <= 0 ||
                !float.IsFinite(pivot.x) || !float.IsFinite(pivot.y) || pivot.x < 0 || pivot.x > 1 || pivot.y < 0 || pivot.y > 1)
                throw new ArgumentException("Incomplete character visual style: " + name);
            bool found = false;
            var definition = species.Compile();
            foreach (var entry in definition.Forms) found |= entry.Id == form;
            if (!found || palette.RowCount != definition.DyeCount) throw new ArgumentException("Unregistered form/palette on " + name);
            return compiled = new CompiledStyle(this);
        }

        internal sealed class CompiledStyle
        {
            private const byte LiquidEffect = 1, TreatmentExcluded = 2, FurSurface = 4;
            private static readonly Unity.Profiling.ProfilerMarker ConditionsMarker = new("Character.ReadConditions");
            private static readonly Unity.Profiling.ProfilerMarker ExposureMarker = new("Character.RainExposure");
            private sealed class Pixels
            {
                internal readonly Color32[] Color, Data;
                internal readonly byte[] Mask, Effects;
                internal readonly int Stage, OcclusionGroup;
                internal readonly bool KeepShape;
                internal readonly string WetSurface;
                internal int WetSurfaceIndex { get; set; }
                internal readonly string requiredSlot;
                internal uint RequiredRegion { get; private set; }
                internal Pixels(Layer source, Dictionary<CharacterOcclusionGroupSO, int> groups, bool bodyLayer)
                {
                    if (source == null || !source.rgba || !source.data || source.stage < 0)
                        throw new ArgumentException("Missing style layer.");
                    if (!bodyLayer && source.occlusionGroup)
                        throw new ArgumentException("Only body layers may be occlusion targets.");
                    Color = Read(source.rgba); Data = Read(source.data); Stage = source.stage;
                    WetSurface = source.wetSurface ?? string.Empty;
                    if (WetSurface.Length != 0 && string.IsNullOrWhiteSpace(WetSurface))
                        throw new ArgumentException("A wet surface key must be empty or non-whitespace.");
                    if (bodyLayer && WetSurface.Length != 0) throw new ArgumentException("Wet surface keys belong to garment layers.");
                    KeepShape = source.keepShapeWhenOtherPartsMissing; requiredSlot = source.requiredSlot ? source.requiredSlot.Id : null;
                    Mask = ReadMask(source.occlusion, source.occlusionAlpha);
                    Effects = ReadEffects(source.effects);
                    OcclusionGroup = source.occlusionGroup ? groups[source.occlusionGroup] : -1;
                }
                internal bool HasVisibleLiquid()
                {
                    if (Effects == null) return false;
                    for (int i = 0; i < Effects.Length; i++)
                        if ((Effects[i] & LiquidEffect) != 0 && Color[i].a > 0 && (Mask?[i] ?? 0) < 255) return true;
                    return false;
                }
                internal void BindRegions(string[] regions)
                {
                    if (requiredSlot == null) return;
                    int index = Array.IndexOf(regions, requiredSlot);
                    if (index < 0) throw new ArgumentException("Layer requires an unregistered body region: " + requiredSlot);
                    RequiredRegion = 1u << index;
                }
            }
            private sealed class Wardrobe
            {
                internal readonly Pixels[] Layers;
                internal readonly byte[][] OcclusionMasks;
                internal readonly Outfit.Clipping Clipping;
                internal readonly float Transmission, RainBlocking, BodyContactWetness;
                internal readonly byte[] Coverage = new byte[128 * 128];
                internal readonly string[] WetSurfaceKeys;
                internal readonly byte[][] WetCoverage;
                private readonly Dictionary<string, Wardrobe> byMount;

                internal Wardrobe Fitted(EquippedItemView item)
                {
                    if (byMount == null) return this;
                    if (item.Bindings.Count == 1 && byMount.TryGetValue(item.Bindings[0].Slot, out var fitted)) return fitted;
                    throw new ArgumentException("No single mounted appearance for " + item.Definition.Id);
                }

                internal Wardrobe(Outfit source, Dictionary<CharacterOcclusionGroupSO, int> groups, Pixels[] subset = null)
                {
                    if (source.layers == null || source.occlusionMasks == null) throw new ArgumentException("Missing outfit layers/masks.");
                    if (source.headMask || source.backMask || source.bodyMask || source.headAlpha || source.backAlpha || source.bodyAlpha)
                        throw new ArgumentException("Legacy outfit masks must be converted to occlusion group bindings.");
                    Layers = subset ?? Array.ConvertAll(source.layers, layer => new Pixels(layer, groups, false));
                    if (Layers.Length == 0) throw new ArgumentException("An outfit requires at least one surface layer.");
                    var keys = new List<string>();
                    foreach (var layer in Layers)
                    {
                        int index = keys.IndexOf(layer.WetSurface);
                        if (index < 0) { index = keys.Count; keys.Add(layer.WetSurface); }
                        layer.WetSurfaceIndex = index;
                    }
                    WetSurfaceKeys = keys.ToArray();
                    WetCoverage = new byte[keys.Count][];
                    for (int i = 0; i < WetCoverage.Length; i++) WetCoverage[i] = new byte[Coverage.Length];
                    if (!Enum.IsDefined(typeof(Outfit.Clipping), source.clipping)) throw new ArgumentException("Invalid outfit clipping.");
                    Clipping = source.clipping;
                    // Split once so rain, damage and appearance all cover the actual attachment.
                    if (Clipping == Outfit.Clipping.SelectedMount && subset == null)
                    {
                        byMount = new Dictionary<string, Wardrobe>(StringComparer.Ordinal);
                        foreach (var layer in Layers)
                        {
                            if (layer.requiredSlot == null || keys.Count != 1)
                                throw new ArgumentException("Each alternative mount requires a slot and one shared wet surface.");
                            if (byMount.ContainsKey(layer.requiredSlot)) continue;
                            var matching = Array.FindAll(Layers, l => l.requiredSlot == layer.requiredSlot);
                            byMount.Add(layer.requiredSlot, new Wardrobe(source, groups, matching));
                        }
                    }
                    Transmission=source.wetTransmission;
                    RainBlocking=source.rainBlocking;
                    BodyContactWetness=source.bodyContactWetness;
                    if(!float.IsFinite(BodyContactWetness)||BodyContactWetness<0||BodyContactWetness>1) throw new ArgumentException("Invalid body contact wetness.");
                    if(!float.IsFinite(RainBlocking)||RainBlocking<0||RainBlocking>1) throw new ArgumentException("Invalid garment rain blocking.");
                    foreach(var layer in Layers) for(int i=0;i<Coverage.Length;i++)
                    {
                        byte covered = (byte)(layer.Color[i].a*(255-(layer.Mask?[i]??0))/255);
                        Coverage[i]=Math.Max(Coverage[i],covered);
                        var surface = WetCoverage[layer.WetSurfaceIndex];
                        surface[i]=Math.Max(surface[i],covered);
                    }
                    if(!float.IsFinite(Transmission)||Transmission<0||Transmission>.5f) throw new ArgumentException("Invalid wet transmission.");
                    OcclusionMasks = new byte[groups.Count][];
                    foreach (var mask in source.occlusionMasks)
                    {
                        if (mask == null || !mask.group || !mask.texture || !groups.TryGetValue(mask.group, out int index))
                            throw new ArgumentException("An outfit mask requires a texture and a group used by this body's layers.");
                        if (OcclusionMasks[index] != null)
                            throw new ArgumentException("Repeated outfit occlusion group: " + mask.group.name);
                        OcclusionMasks[index] = ReadMask(mask.texture, mask.alpha);
                    }
                }
            }
            internal readonly struct AppendageSpec
            {
                internal readonly AppendageKind Kind;
                internal readonly RectInt Bounds; // Unity bottom-left pixel rect within 128x128 tile
                internal readonly Vector2 PivotPixel; // Top-left source pixel coordinates
                internal readonly bool BehindBody;
                internal readonly uint RequiredRegion;
                internal AppendageSpec(AppendageKind kind, RectInt bounds, Vector2 pivotPixel, bool behindBody, uint requiredRegion)
                { Kind = kind; Bounds = bounds; PivotPixel = pivotPixel; BehindBody = behindBody; RequiredRegion = requiredRegion; }
            }
            private sealed class CompiledAppendage
            {
                internal readonly AppendageKind Kind;
                internal readonly Pixels Pixels;
                internal readonly RectInt Bounds;
                internal readonly Vector2 PivotPixel;
                internal readonly bool BehindBody;
                internal CompiledAppendage(Appendage source, Dictionary<CharacterOcclusionGroupSO, int> groups)
                {
                    if (source == null || source.kind == AppendageKind.None || !source.rgba || !source.data)
                        throw new ArgumentException("Incomplete character appendage.");
                    if (!float.IsFinite(source.pivotPixel.x) || !float.IsFinite(source.pivotPixel.y) ||
                        source.pivotPixel.x < 0 || source.pivotPixel.x > 128 || source.pivotPixel.y < 0 || source.pivotPixel.y > 128)
                        throw new ArgumentException("Appendage pivot outside 128x128 canvas.");
                    Kind = source.kind;
                    PivotPixel = source.pivotPixel;
                    BehindBody = source.behindBody;
                    var layer = new Layer
                    {
                        rgba = source.rgba,
                        data = source.data,
                        effects = source.effects,
                        occlusionGroup = source.occlusionGroup,
                        requiredSlot = source.requiredSlot,
                        stage = source.behindBody ? 0 : 10,
                        keepShapeWhenOtherPartsMissing = true,
                    };
                    Pixels = new Pixels(layer, groups, true);
                    int minX = 128, minY = 128, maxX = -1, maxY = -1;
                    for (int y = 0; y < 128; y++) for (int x = 0; x < 128; x++)
                        if (Pixels.Color[y * 128 + x].a > 0)
                        {
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                        }
                    if (maxX < minX) Bounds = new RectInt(0, 0, 0, 0);
                    else
                    {
                        int x0 = Math.Max(0, minX - 1), y0 = Math.Max(0, minY - 1);
                        int x1 = Math.Min(127, maxX + 1), y1 = Math.Min(127, maxY + 1);
                        Bounds = new RectInt(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
                    }
                }
            }
            internal int AppendageCount => compiledAppendages.Length;
            internal AppendageSpec GetAppendage(int index)
            {
                var item = compiledAppendages[index];
                return new AppendageSpec(item.Kind, item.Bounds, item.PivotPixel, item.BehindBody, item.Pixels.RequiredRegion);
            }
            internal CharacterWetnessSO Wetness { get; }
            internal CharacterDigestionStyleSO.Definition Digestion { get; }
            internal string Key { get; }
            internal string Species { get; }
            internal string Form { get; }
            internal string BodyPlan { get; }
            internal Vector2 Pivot { get; }
            internal float DisplayScale { get; }
            internal bool SourceFacesLeft { get; }
            internal float MouthHeight { get; }
            internal float MouthForwardPixels { get; }
            private readonly CharacterPaletteSO palette;
            private readonly float bodyOpacity;
            private readonly float liquidStrength, liquidFlowSpeed, liquidBubbles;
            private static readonly Color32[] EmptyLiquid = new Color32[128 * 128];
            private readonly Pixels[] body;
            private readonly CompiledAppendage[] compiledAppendages;
            private readonly uint appendageRegions;
            private readonly int[] stages;
            private readonly Dictionary<string, Wardrobe> outfits = new(StringComparer.Ordinal);
            private readonly string[] regions;
            private readonly uint[] regionPixels = new uint[128 * 128];
            private readonly uint[] splintWood = new uint[128 * 128], splintEdge = new uint[128 * 128], splintTies = new uint[128 * 128];
            private readonly uint[] bandageMiddle = new uint[128 * 128], bandageEdges = new uint[128 * 128];
            internal CompiledStyle(CharacterVisualStyleSO source)
            {
                Key = source.species.Id + "/" + source.form; Species = source.species.Id; Form = source.form;
                if (!float.IsFinite(source.mouthHeight) || source.mouthHeight < 0 || source.mouthHeight > 1)
                    throw new ArgumentException("Invalid mouth height: " + Key);
                MouthHeight = source.mouthHeight;
                if (!float.IsFinite(source.mouthForwardPixels) || source.mouthForwardPixels < 0 || source.mouthForwardPixels > 64)
                    throw new ArgumentException("Invalid mouth forward offset: " + Key);
                MouthForwardPixels = source.mouthForwardPixels;
                Wetness=source.wetness; if(Wetness) Wetness.Validate();
                Digestion=source.digestion ? source.digestion.Compile() : null;
                if(Digestion!=null && source.liquidStrength<=0) throw new ArgumentException("Digestion requires a liquid body: "+Key);
                BodyPlan = source.species.Body.Id; Pivot = source.pivot; palette = source.palette;
                bodyOpacity = source.bodyOpacity;
                liquidStrength=source.liquidStrength; liquidFlowSpeed=source.liquidFlowSpeed; liquidBubbles=source.liquidBubbles;
                if(!float.IsFinite(liquidStrength)||liquidStrength<0||liquidStrength>1||!float.IsFinite(liquidFlowSpeed)||liquidFlowSpeed<.1f||liquidFlowSpeed>4||!float.IsFinite(liquidBubbles)||liquidBubbles<0||liquidBubbles>1)
                    throw new ArgumentException("Invalid liquid appearance on "+Key);
                if (!float.IsFinite(bodyOpacity) || bodyOpacity < .1f || bodyOpacity > 1) throw new ArgumentException("Invalid body opacity on " + Key);
                DisplayScale = source.displayScale;
                SourceFacesLeft = source.sourceFacesLeft;
                var groups = new Dictionary<CharacterOcclusionGroupSO, int>();
                foreach (var layer in source.body)
                {
                    if (layer == null) throw new ArgumentException("Missing body layer on " + Key);
                    if (layer.occlusionGroup && !groups.ContainsKey(layer.occlusionGroup))
                        groups.Add(layer.occlusionGroup, groups.Count);
                }
                if (source.appendages != null)
                {
                    foreach (var app in source.appendages)
                        if (app != null && app.occlusionGroup && !groups.ContainsKey(app.occlusionGroup))
                            groups.Add(app.occlusionGroup, groups.Count);
                }
                body = Array.ConvertAll(source.body, layer => new Pixels(layer, groups, true));
                compiledAppendages = source.appendages == null || source.appendages.Length == 0
                    ? Array.Empty<CompiledAppendage>()
                    : Array.ConvertAll(source.appendages, app => new CompiledAppendage(app, groups));
                bool hasLiquid = false;
                foreach (var layer in body) hasLiquid |= layer.HasVisibleLiquid();
                if (liquidStrength > 0 && !hasLiquid)
                    throw new ArgumentException("Liquid appearance requires a visible liquid effects mask on " + Key);
                foreach (var outfit in source.outfits)
                    if (outfit == null || !outfit.equipment || !outfits.TryAdd(outfit.equipment.Id, new Wardrobe(outfit, groups)))
                        throw new ArgumentException("Invalid or repeated outfit on " + Key);
                var stageOrder = new SortedSet<int>();
                foreach (var layer in body) stageOrder.Add(layer.Stage);
                foreach (var outfit in outfits.Values) foreach (var layer in outfit.Layers) stageOrder.Add(layer.Stage);
                stages = new int[stageOrder.Count];
                stageOrder.CopyTo(stages);
                regions = new string[source.missingRegions.Length];
                for (int i = 0; i < regions.Length; i++)
                {
                    var region = source.missingRegions[i];
                    if (region == null || !region.slot || !source.species.Body.ContainsSlot(region.slot) || region.outline == null || region.outline.Length < 3)
                        throw new ArgumentException("Missing body region on " + Key);
                    regions[i] = region.slot.Id;
                    foreach (var point in region.outline)
                        if (!float.IsFinite(point.x) || !float.IsFinite(point.y) || point.x < 0 || point.y < 0 || point.x > 128 || point.y > 128)
                            throw new ArgumentException("Body mask outside canvas on " + Key);
                    int minY = 128, maxY = -1, minX = 128, maxX = -1;
                    uint bit = 1u << i;
                    for (int y = 0; y < 128; y++) for (int x = 0; x < 128; x++)
                        if (Inside(region.outline, new Vector2(x + .5f, 127.5f - y)))
                        {
                            regionPixels[y * 128 + x] |= bit;
                            minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                            minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                        }
                    // Precompute one continuous three-source-pixel wrap at the region's vertical centre.
                    // These immutable masks are shared by every actor using this style.
                    if (maxY >= minY)
                    {
                        int middle = (minY + maxY) / 2;
                        for (int y = Math.Max(minY, middle - 1); y <= Math.Min(maxY, middle + 1); y++)
                            for (int x = 0; x < 128; x++)
                            {
                                int pixel = y * 128 + x;
                                if ((regionPixels[pixel] & bit) == 0) continue;
                                if (y == middle) bandageMiddle[pixel] |= bit;
                                else bandageEdges[pixel] |= bit;
                            }
                        // Align a two-pixel support to the region's longest axis, clipped to the same anatomy mask.
                        bool horizontal = maxX - minX > maxY - minY;
                        int low = horizontal ? minX : minY, high = horizontal ? maxX : maxY;
                        int across = horizontal ? (minY + maxY) / 2 : (minX + maxX) / 2;
                        int firstTie = low + (high - low) / 3, secondTie = low + (high - low) * 2 / 3;
                        for (int y = minY; y <= maxY; y++) for (int x = minX; x <= maxX; x++)
                        {
                            int pixel = y * 128 + x;
                            if ((regionPixels[pixel] & bit) == 0) continue;
                            int along = horizontal ? x : y, cross = horizontal ? y : x;
                            if (along <= low || along >= high) continue;
                            if (cross == across) splintWood[pixel] |= bit;
                            else if (cross == across + 1) splintEdge[pixel] |= bit;
                            if ((along == firstTie || along == secondTie) && Math.Abs(cross - across) <= 2)
                                splintTies[pixel] |= bit;
                        }
                    }
                }
                // Independently moving parts need a presence bit, not a hole in the torso silhouette.
                if (source.appendages != null)
                {
                    var names = new List<string>(regions);
                    foreach (var app in source.appendages)
                    {
                        if (!app.requiredSlot) continue;
                        if (!source.species.Body.ContainsSlot(app.requiredSlot))
                            throw new ArgumentException("Foreign appendage slot on " + Key);
                        if (names.Contains(app.requiredSlot.Id)) continue;
                        if (names.Count >= 32) throw new ArgumentException("Too many body regions on " + Key);
                        appendageRegions |= 1u << names.Count;
                        names.Add(app.requiredSlot.Id);
                    }
                    regions = names.ToArray();
                }
                // Some species have a static head sprite and no separate moving appendages.
                foreach (var outfit in source.outfits)
                    if (outfit.clipping == Outfit.Clipping.SelectedMount)
                        foreach (var layer in outfit.layers)
                        {
                            if (!source.species.Body.ContainsSlot(layer.requiredSlot))
                                throw new ArgumentException("Foreign outfit mount on " + Key);
                            if (Array.IndexOf(regions, layer.requiredSlot.Id) >= 0) continue;
                            if (regions.Length >= 32) throw new ArgumentException("Too many body regions on " + Key);
                            Array.Resize(ref regions, regions.Length + 1);
                            regions[regions.Length - 1] = layer.requiredSlot.Id;
                        }
                foreach (var layer in body) layer.BindRegions(regions);
                foreach (var app in compiledAppendages) app.Pixels.BindRegions(regions);
                foreach (var outfit in outfits.Values) foreach (var layer in outfit.Layers) layer.BindRegions(regions);
            }
            internal uint Missing(string actor, Func<string, string, bool> present)
            {
                uint mask = 0;
                for (int i = 0; i < regions.Length; i++) if (!present(actor, regions[i])) mask |= 1u << i;
                return mask;
            }
            internal void ReadConditions(string actor, ResidentBodySystem bodies, out uint treated, out uint burden, out uint bandaged, out uint splinted)
            {
                using var timing = ConditionsMarker.Auto();
                treated = burden = bandaged = splinted = 0;
                if (bodies == null) return;
                for (int i = 0; i < regions.Length; i++)
                {
                    if (!bodies.TryReadPart(actor, regions[i], out var part) || part.Missing) continue;
                    if (part.Closed) treated |= 1u << i;
                    if (part.Dressed) bandaged |= 1u << i;
                    if (part.Splinted) splinted |= 1u << i;
                    if (bodies.TryReadImplantActivation(actor, regions[i], out var activation) &&
                        (activation.Active || activation.Burden >= activation.Warning && activation.Burden > 0)) burden |= 1u << i;
                }
            }
            internal bool ContainsEquipment(string id) => outfits.ContainsKey(id);
            internal float BodyContactWetness(string id) => outfits.TryGetValue(id,out var outfit) ? outfit.BodyContactWetness : 0;
            private Wardrobe RequireOutfit(string id) => outfits.TryGetValue(id, out var outfit) ? outfit :
                throw new ArgumentException("Missing garment surfaces for " + id + " on " + Key);
            internal int WetSurfaceCount(string id) => RequireOutfit(id).WetSurfaceKeys.Length;
            internal string WetSurfaceKey(string id, int index) => RequireOutfit(id).WetSurfaceKeys[index];
            internal int WetChannelCount(IReadOnlyList<EquippedItemView> equipped)
            {
                int count = 3;
                foreach (var item in equipped)
                {
                    count += WetSurfaceCount(item.Definition.Id);
                    if (count > CharacterClothingWetness.Channels)
                        throw new InvalidOperationException("Character wet atlas supports at most 253 garment surfaces.");
                }
                return count;
            }
            // Rebuilt only when the worn set changes; common body-grid pixels define actual overlap.
            internal void RainExposure(IReadOnlyList<EquippedItemView> equipped, List<float> result)
            {
                using var timing = ExposureMarker.Auto();
                WetChannelCount(equipped);
                result.Clear();
                for(int i=0;i<equipped.Count;i++)
                {
                    var garment = RequireOutfit(equipped[i].Definition.Id).Fitted(equipped[i]);
                    foreach (var coverage in garment.WetCoverage)
                    {
                        double exposed=0,area=0;
                        for(int p=0;p<coverage.Length;p++)
                        {
                            if(coverage[p]==0) continue;
                            float through=1;
                            for(int j=0;j<equipped.Count;j++)
                            {
                                if(j==i || equipped[j].Definition.Layer.Order<equipped[i].Definition.Layer.Order ||
                                    equipped[j].Definition.Layer.Order==equipped[i].Definition.Layer.Order && j<i) continue;
                                if(outfits.TryGetValue(equipped[j].Definition.Id,out var outer))
                                    through*=1-outer.RainBlocking*outer.Fitted(equipped[j]).Coverage[p]/255f;
                            }
                            area+=coverage[p]; exposed+=coverage[p]*through;
                        }
                        result.Add(area>0?(float)(exposed/area):1);
                    }
                }
            }
            internal Color32[] ComposeAppendages(IReadOnlyList<EquippedItemView> equipped, CharacterDyes dyes, uint missing, out Color32[] surface, out Color32[] liquid, bool wetVariant = false)
                => Compose(equipped, dyes, missing, out surface, out liquid, wetVariant: wetVariant, appendagesOnly: true);

            internal Color32[] Compose(IReadOnlyList<EquippedItemView> equipped, CharacterDyes dyes, uint missing, out Color32[] surface, out Color32[] liquid, uint treated = 0, uint burden = 0, int residue = 0, uint bandaged = 0, uint splinted = 0, bool wetVariant = false, bool outfitOnly = false, bool appendagesOnly = false)
            {
                var result = new Color32[128 * 128];
                // Shares paint order, masks and amputated regions with the visible picture.
                var response = new Color32[result.Length];
                bool paintLiquid=liquidStrength>0 && !wetVariant && !appendagesOnly;
                var liquidPixels = paintLiquid ? new Color32[result.Length] : EmptyLiquid;
                WetChannelCount(equipped);
                var wear = new List<(Wardrobe pixels, int order, int sequence, int channel, bool clip, int damage, byte[] damageMask)>(equipped.Count);
                int channel = 3;
                foreach (var item in equipped)
                {
                    var layers = RequireOutfit(item.Definition.Id).Fitted(item);
                    int damage = CharacterAppearanceComposer.WearTier(item.Condition);
                    byte[] damageMask = damage > 0
                        ? CharacterGarmentDamage.BuildMask(layers.Coverage, layers.Layers.Length > 0 ? layers.Layers[0].Data : null,
                            damage, item.Definition.Layer.Order, CharacterGarmentDamage.PatternVariant(item.Instance), out _)
                        : null;
                    wear.Add((layers, item.Definition.Layer.Order, wear.Count, channel, layers.Clipping == Outfit.Clipping.FollowBody ||
                        layers.Clipping == Outfit.Clipping.ByMount && !item.Definition.ExclusiveMounts, damage, damageMask));
                    channel += layers.WetSurfaceKeys.Length;
                }
                wear.Sort((a, b) => a.order == b.order ? a.sequence.CompareTo(b.sequence) : a.order.CompareTo(b.order));
                if (appendagesOnly)
                    foreach (var part in compiledAppendages)
                        Paint(part.Pixels, true, false, 0, null, 0, 0);
                foreach (int stage in stages)
                {
                    if (!outfitOnly && !appendagesOnly)
                        foreach (var layer in body)
                            if (layer.Stage == stage) Paint(layer, true, true, 0, null, 0, 0);
                    foreach (var outfit in wear) foreach (var layer in outfit.pixels.Layers)
                    {
                        if (layer.Stage != stage) continue;
                        bool followsPart = (layer.RequiredRegion & appendageRegions) != 0;
                        if (!outfitOnly && followsPart != appendagesOnly) continue;
                        Paint(layer, false, !followsPart && outfit.clip, outfit.damage, outfit.damageMask,
                            outfit.pixels.Transmission, outfit.channel + layer.WetSurfaceIndex);
                    }
                }
                if (outfitOnly) { liquid = liquidPixels; surface = response; return result; }
                // One source-pixel inner edge, computed only when appearance changes.
                // Neighbours are bounded to this tile, never another actor's atlas slot.
                for (int y = 0; y < 128; y++) for (int x = 0; x < 128; x++)
                {
                    int i = y * 128 + x;
                    int left = x > 0 && result[i - 1].a >= 128 ? 1 : 0;
                    int right = x < 127 && result[i + 1].a >= 128 ? 1 : 0;
                    int down = y > 0 && result[i - 128].a >= 128 ? 1 : 0;
                    int up = y < 127 && result[i + 128].a >= 128 ? 1 : 0;
                    response[i].r = (byte)((left - right + 1) * 127 + 1);
                    response[i].g = (byte)((down - up + 1) * 127 + 1);
                }
                if(paintLiquid) for(int y=0;y<128;y++) for(int x=0;x<128;x++)
                {
                    int i=y*128+x;if(liquidPixels[i].r==0)continue;
                    int distance=1;
                    for(;distance<9;distance++)
                        if(x-distance<0||x+distance>=128||y-distance<0||y+distance>=128||
                            result[i-distance].a==0||result[i+distance].a==0||result[i-distance*128].a==0||result[i+distance*128].a==0)break;
                    liquidPixels[i].g=(byte)(distance*255/9);
                }
                liquid=liquidPixels; surface = response;
                return result;
                void Paint(Pixels layer, bool baseLayer, bool clip, int damage, byte[] damageMask, float transmission, int wetChannel)
                {
                    if ((layer.RequiredRegion & missing) != 0) return;
                    clip &= !layer.KeepShape;
                    for (int i = 0; i < result.Length; i++)
                    {
                        var pixel = layer.Color[i];
                        if (pixel.a == 0 || clip && (regionPixels[i] & missing) != 0) continue;
                        if (!baseLayer && damageMask != null && damageMask[i] == CharacterGarmentDamage.Torn) continue;
                        int alpha = pixel.a * (255 - (layer.Mask?[i] ?? 0)) / 255;
                        if (baseLayer) alpha = Mathf.RoundToInt(alpha * bodyOpacity);
                        if (baseLayer)
                            foreach (var worn in wear)
                            {
                                if (worn.damageMask != null && worn.damageMask[i] == CharacterGarmentDamage.Torn) continue;
                                byte[] mask = layer.OcclusionGroup < 0 ? null : worn.pixels.OcclusionMasks[layer.OcclusionGroup];
                                int covered=mask?[i]??0;
                                if(wetVariant && worn.pixels.Transmission>0) covered=Mathf.RoundToInt(covered*(1-worn.pixels.Transmission));
                                alpha = alpha * (255 - covered) / 255;
                            }
                        if (alpha == 0) continue;
                        var data = layer.Data[i];
                        pixel = palette.Resolve(pixel, data, dyes); pixel.a = (byte)alpha;
                        byte effects = layer.Effects?[i] ?? 0;
                        if(paintLiquid) liquidPixels[i]=baseLayer && (effects & LiquidEffect) != 0
                            ? new Color32((byte)(liquidStrength*255),0,(byte)(liquidFlowSpeed/4*255),(byte)(liquidBubbles*255)) : default;
                        int x = i % 128, y = i / 128;
                        // Native-pixel frayed/cracked tear rim (soft fold shadow + crisp frayed thread tips, zero dirty noise).
                        if (!baseLayer && damageMask != null)
                        {
                            byte dm = damageMask[i];
                            if (dm == CharacterGarmentDamage.RimShadow || dm == CharacterGarmentDamage.RimThread)
                                pixel = CharacterGarmentDamage.ShadeRim(pixel, dm, data.g, x, y);
                        }
                        if (!baseLayer && ((residue >> 2) & 3) > 0 && (x * 3 + y * 7) % 19 < ((residue >> 2) & 3) * 2)
                            pixel = Shade(pixel, .68f, .54f, .37f);
                        // Blood is a finite cosmetic stain from a newly observed injury event.
                        if (!baseLayer && ((residue >> 4) & 3) > 0 && (x * 11 + y * 3) % 31 < ((residue >> 4) & 3) * 2)
                            pixel = new Color32((byte)(pixel.r * .62f), (byte)(pixel.g * .24f), (byte)(pixel.b * .22f), pixel.a);
                        if ((regionPixels[i] & burden) != 0 && (x + y * 2) % 17 == 0)
                            pixel = new Color32(75, 49, 86, pixel.a);
                        // Closed is a sutured wound, not a bandage/splint material claim.
                        if ((regionPixels[i] & treated) != 0 && y % 17 == 0 && x % 6 < 2)
                            pixel = new Color32(87, 55, 44, pixel.a);
                        // Paint skin only. Existing outfit/occlusion compositing covers the wrap naturally.
                        if (baseLayer && (effects & TreatmentExcluded) == 0 && (bandageEdges[i] & bandaged) != 0)
                            pixel = new Color32(151, 140, 114, pixel.a);
                        if (baseLayer && (effects & TreatmentExcluded) == 0 && (bandageMiddle[i] & bandaged) != 0)
                            pixel = new Color32(220, 211, 183, pixel.a);
                        if (baseLayer && (effects & TreatmentExcluded) == 0 && (splintEdge[i] & splinted) != 0)
                            pixel = new Color32(90, 61, 38, pixel.a);
                        if (baseLayer && (effects & TreatmentExcluded) == 0 && (splintWood[i] & splinted) != 0)
                            pixel = new Color32(156, 114, 65, pixel.a);
                        if (baseLayer && (effects & TreatmentExcluded) == 0 && (splintTies[i] & splinted) != 0)
                            pixel = new Color32(220, 211, 183, pixel.a);
                        int kind=baseLayer?((effects & FurSurface) != 0?3:1):2;
                        if(!wetVariant) response[i].a=Wetness?(byte)Mathf.RoundToInt(Wetness.Highlights[kind-1]*255): (byte)0;
                        if(wetVariant && Wetness)
                        {
                            var tint=Wetness.Tint(kind);
                            // Keep wet pale fabric visibly clingy rather than overly hollow/transparent.
                            float through=!baseLayer && data.g!=2 && data.g!=3 ? transmission*Wetness.WhiteFactor(pixel)*0.58f:0;
                            // Preserve the silhouette and dark seams. Actual lower clothing/body is already painted.
                            bool edge=x==0||x==127||y==0||y==127||layer.Color[i-1].a==0||layer.Color[i+1].a==0||layer.Color[i-128].a==0||layer.Color[i+128].a==0;
                            if(!edge && result[i].a>=128) alpha=Mathf.RoundToInt(alpha*(1-through));
                            if(data.g!=2) pixel=Shade(pixel,tint.r,tint.g,tint.b);
                            response[i].a=(byte)(baseLayer ? (kind==3 ? 2 : 1) : wetChannel);
                        }
                        var below = result[i];
                        int a = alpha * 255 + below.a * (255 - alpha);
                        if (a == 0) continue;
                        response[i].b = (byte)(((data.g == 2 ? 255 : 0) * alpha * 255 +
                            response[i].b * below.a * (255 - alpha) + a / 2) / a);
                        result[i] = new Color32((byte)((pixel.r * alpha * 255 + below.r * below.a * (255 - alpha) + a / 2) / a),
                            (byte)((pixel.g * alpha * 255 + below.g * below.a * (255 - alpha) + a / 2) / a),
                            (byte)((pixel.b * alpha * 255 + below.b * below.a * (255 - alpha) + a / 2) / a), (byte)((a + 127) / 255));
                    }
                }
            }
            private static Color32 Shade(Color32 color, float r, float g, float b) =>
                new((byte)(color.r * r), (byte)(color.g * g), (byte)(color.b * b), color.a);
            private static Color32[] Read(Texture2D texture)
            {
                if (!texture || texture.width != 128 || texture.height != 128) throw new ArgumentException("Character layer must be 128x128.");
                return texture.GetPixels32();
            }
            private static byte[] ReadMask(Texture2D texture, bool alpha)
            {
                if (!texture) return null;
                var pixels = Read(texture); var mask = new byte[pixels.Length];
                for (int i = 0; i < mask.Length; i++) mask[i] = alpha ? pixels[i].a : pixels[i].r;
                return mask;
            }
            private static byte[] ReadEffects(Texture2D texture)
            {
                if (!texture) return null;
                var pixels = Read(texture);
                var effects = new byte[pixels.Length];
                for (int i = 0; i < effects.Length; i++)
                    effects[i] = (byte)((pixels[i].r >= 128 ? LiquidEffect : 0) |
                        (pixels[i].g >= 128 ? TreatmentExcluded : 0) | (pixels[i].b >= 128 ? FurSurface : 0));
                return effects;
            }
            private static bool Inside(Vector2[] polygon, Vector2 p)
            {
                bool inside = false;
                for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
                    if ((polygon[i].y > p.y) != (polygon[j].y > p.y) &&
                        p.x < (polygon[j].x - polygon[i].x) * (p.y - polygon[i].y) / (polygon[j].y - polygon[i].y) + polygon[i].x) inside = !inside;
                return inside;
            }
        }
    }
}
