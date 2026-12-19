using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace DungeonStory.World.Content
{
    [Serializable]
    public sealed class BackdropScatterLayer
    {
        [SerializeField, Min(1)] private int layer;
        [SerializeField] private Sprite[] sprites = Array.Empty<Sprite>();
        [SerializeField, Min(1)] private float spacingCells = 7;
        [SerializeField, Range(0, 1)] private float density = .85f;
        [SerializeField, Min(0)] private float heightVariationCells = 3;
        public int Layer => layer;
        public int Count => sprites.Length;
        public Sprite Sprite(int index) => sprites[index];
        public float SpacingCells => spacingCells;
        public float Density => density;
        public float HeightVariationCells => heightVariationCells;
    }
    // Authored references to the tile palette, furnishings and character artwork used by GameplayScene.
    [CreateAssetMenu(menuName = "DungeonStory/World/Site Art Palette")]
    public class WorldSiteArtSO : ScriptableObject
    {
        [SerializeField] private Material material;
        [SerializeField] private UndergroundSceneryProfileSO undergroundScenery;
        public UndergroundSceneryProfileSO UndergroundScenery => undergroundScenery;
        [SerializeField] private Tile hallway, wall, floor, stair, entrance, surface, soil;
        [SerializeField] private Tile slopedStair;
        public Tile SlopedStair => slopedStair;
        [SerializeField, Min(0)] private int slopedStairFootPixels = 8;
        public int SlopedStairFootPixels => slopedStairFootPixels;
        [SerializeField] private Sprite gate, winch, commandChair, barricade;
        [SerializeField] private Sprite openGate;
        [SerializeField, Min(0)] private float nativePixelsPerCell;
        [SerializeField, Min(0), Tooltip("Walking line below the rear edge of the floor's top face, in source pixels. Does not change navigation.")]
        private int floorWalkDepthPixels = 16;
        [SerializeField, Min(0), Tooltip("Vertical inset below the logical cell boundary where built and cave floor top faces start, aligning them with the outdoor turf top.")]
        private int floorTopInsetPixels = 12;
        [SerializeField, Min(0), Tooltip("Shared top-face depth of floor, turf and thresholds in source pixels.")]
        private int surfaceDepthPixels = 24;
        [SerializeField, Min(1)] private float stairLandingHeightCells = 3;
        public int SurfaceDepthPixels => nativePixelsPerCell > 0 ? surfaceDepthPixels : 0;
        public float SurfaceDepth => nativePixelsPerCell > 0 ? surfaceDepthPixels / nativePixelsPerCell : 0;
        public int FloorTopInsetPixels => nativePixelsPerCell > 0 ? floorTopInsetPixels : 0;
        public float FloorTopInset => nativePixelsPerCell > 0 ? floorTopInsetPixels / nativePixelsPerCell : 0;
        public float FloorWalkOffset => nativePixelsPerCell > 0 ? -floorWalkDepthPixels / nativePixelsPerCell : 0;
        [SerializeField] private float[] backdropParallax = Array.Empty<float>();
        [SerializeField, Tooltip("Per-layer canopy edge: height variation and horizontal span, in cells. Zero keeps the authored edge.")]
        private Vector2[] backdropCanopyRelief = Array.Empty<Vector2>();
        public Vector2 BackdropCanopyRelief(int layer) => layer < backdropCanopyRelief.Length ? backdropCanopyRelief[layer] : Vector2.zero;
        [SerializeField] private BackdropScatterLayer[] backdropScattering = Array.Empty<BackdropScatterLayer>();
        public BackdropScatterLayer BackdropScatter(int layer)
        {
            foreach (var entry in backdropScattering) if (entry.Layer == layer) return entry;
            return null;
        }
        [SerializeField] private Color skyColor;
        public Color SkyColor => skyColor;
        [Header("Seeded surrounding landscape")]
        [SerializeField] private WorldSymbolProfileSO backdropTrees;
        [SerializeField, Min(0)] private float backdropReliefCells = 10;
        [SerializeField, Min(8)] private float backdropHillSpanCells = 48;
        [SerializeField, Min(1)] private float backdropTreeSpacingCells = 5;
        [SerializeField, Range(0, 1)] private float backdropTreeDensity = .72f;
        public WorldSymbolProfileSO BackdropTrees => backdropTrees;
        public float BackdropReliefCells => backdropReliefCells;
        public float BackdropHillSpanCells => backdropHillSpanCells;
        public float BackdropTreeSpacingCells => backdropTreeSpacingCells;
        public float BackdropTreeDensity => backdropTreeDensity;
        [SerializeField] private Tile[] surfaceVariants = Array.Empty<Tile>(), soilVariants = Array.Empty<Tile>();
        [SerializeField, Min(0), Tooltip("Columns in the continuous soil sheet, ordered left-to-right then top-to-bottom. Zero selects independent random variants.")]
        private int soilPatternColumns = 2;
        public Sprite OpenGate => openGate ? openGate : Gate;
        public bool HasOpenGate => openGate != null;
        public float NativePixelsPerCell => nativePixelsPerCell;
        [SerializeField] private Sprite[] meadowProps = Array.Empty<Sprite>(), bankProps = Array.Empty<Sprite>();
        [SerializeField, Range(0, 1)] private float sceneryDensity = .32f;
        public float SceneryDensity => sceneryDensity;
        public int SceneryCount(bool bank) => (bank ? bankProps : meadowProps).Length;
        public Sprite ScenerySprite(bool bank, int index) => (bank ? bankProps : meadowProps)[index];
        public float BackdropParallax(int i) => i < backdropParallax.Length ? backdropParallax[i] : 1;
        public Tile SurfaceAt(int x) => surfaceVariants.Length == 0 ? surface : surfaceVariants[(x % surfaceVariants.Length + surfaceVariants.Length) % surfaceVariants.Length];
        public Tile SoilAt(int x, int y)
        {
            if (soilVariants.Length == 0) return soil;
            if (soilPatternColumns == 0) return soilVariants[(int)((uint)(x * 73856093 ^ y * 19349663) % soilVariants.Length)];
            int rows = soilVariants.Length / soilPatternColumns;
            int column = (x % soilPatternColumns + soilPatternColumns) % soilPatternColumns;
            int row = rows - 1 - (y % rows + rows) % rows;
            return soilVariants[row * soilPatternColumns + column];
        }
        [SerializeField, Range(0, 1)] private float gateBottomPadding;
        [SerializeField] private Sprite[] backdrop, character;
        [SerializeField] private Color nightBackdropTint = new Color(.16f, .22f, .38f, 1);
        public Color NightBackdropTint => nightBackdropTint;
        [Header("World lighting")]
        [SerializeField] private Color unlitSurfaceTint = new Color(.32f, .39f, .55f, 1);
        [SerializeField] private Color interiorLightTint = new Color(1f, .91f, .77f, 1);
        [SerializeField, Range(.4f, 1f)] private float wallpaperLightScale = .82f;
        public Color UnlitSurfaceTint => unlitSurfaceTint;
        public Color InteriorLightTint => interiorLightTint;
        public float WallpaperLightScale => wallpaperLightScale;
        [SerializeField, Range(.5f, 12)] private float earthShadeDepth = 4;
        public float EarthShadeDepth => earthShadeDepth;
        [SerializeField, Range(0, .6f)] private float earthContactShade = .3f;
        public float EarthContactShade => earthContactShade;
        [SerializeField] private Color subsurfaceBackdropTint = new Color(.63f, .70f, .70f, 1);
        public Color SubsurfaceBackdropTint => subsurfaceBackdropTint;
        [SerializeField, Range(.1f, 1)] private float darknessEdgeCells = .8f;
        [SerializeField, Range(1, 100)] private float darknessClearLight = 22;
        public float DarknessEdgeCells => darknessEdgeCells;
        public float DarknessClearLight => darknessClearLight;
        [SerializeField] private SurfaceLightingAppearance surfaceLighting = new SurfaceLightingAppearance();
        public SurfaceLightingAppearance SurfaceLighting => surfaceLighting;
        [SerializeField] private AtmosphereAppearance atmosphere = new AtmosphereAppearance();
        public AtmosphereAppearance Atmosphere => atmosphere;
        [SerializeField] private WaterAppearance water = new WaterAppearance();
        public WaterAppearance Water => water;
        [Serializable] private sealed class LiquidSurface
        {
            [SerializeField] internal WorldItemSO fluid;
            [SerializeField] internal Color shallow, deep;
        }
        [SerializeField] private LiquidSurface[] liquidSurfaces = Array.Empty<LiquidSurface>();
        public (Color shallow, Color deep) RequireLiquidSurface(string fluidKind)
        {
            ValidateLiquidSurfaces();
            foreach (var surface in liquidSurfaces)
                if (surface.fluid.Id == fluidKind) return (surface.shallow, surface.deep);
            throw new InvalidOperationException("Missing liquid surface colors on " + name + ": " + fluidKind);
        }
        private void ValidateLiquidSurfaces()
        {
            if (liquidSurfaces == null) throw new InvalidOperationException("Missing liquid surface list on " + name);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var surface in liquidSurfaces)
                if (surface == null || !surface.fluid || !ids.Add(surface.fluid.Id) ||
                    !ValidLiquidColor(surface.shallow) || !ValidLiquidColor(surface.deep))
                    throw new InvalidOperationException("Invalid or repeated liquid surface on " + name);
        }
        private static bool ValidLiquidColor(Color value) => float.IsFinite(value.r) && value.r >= 0 && value.r <= 1 &&
            float.IsFinite(value.g) && value.g >= 0 && value.g <= 1 && float.IsFinite(value.b) && value.b >= 0 && value.b <= 1 &&
            float.IsFinite(value.a) && value.a >= 0 && value.a <= 1;
        [SerializeField] private SurfaceDetailAppearance surfaceDetails = new SurfaceDetailAppearance();
        public SurfaceDetailAppearance SurfaceDetails => surfaceDetails;
        [SerializeField] private int landscapeSurfaceRow;
        public int LandscapeSurfaceRow => landscapeSurfaceRow;
        [SerializeField] private PrecipitationAppearance rain = PrecipitationAppearance.Rain();
        [SerializeField] private PrecipitationAppearance snow = PrecipitationAppearance.Snow();
        public PrecipitationAppearance RainAppearance => rain ?? throw new InvalidOperationException("Rain appearance is not assigned on " + name);
        public PrecipitationAppearance SnowAppearance => snow ?? throw new InvalidOperationException("Snow appearance is not assigned on " + name);
        [SerializeField] private Sprite[] wallpaperColumns;
        [SerializeField] private Sprite[] aboveGroundWallpaperColumns = Array.Empty<Sprite>();
        [SerializeField, Min(1)] private int wallpaperBaseRows = 16, wallpaperCorniceRows = 16;
        public Sprite WallpaperColumn(int x) => wallpaperColumns[x % wallpaperColumns.Length];
        public Sprite WallpaperColumn(int x, bool aboveGround) =>
            aboveGround && aboveGroundWallpaperColumns != null && aboveGroundWallpaperColumns.Length > 0
                ? aboveGroundWallpaperColumns[x % aboveGroundWallpaperColumns.Length]
                : WallpaperColumn(x);
        public int WallpaperColumnCount => wallpaperColumns.Length;

        public bool CanJoinWallpaperColumns(int left, int right, bool aboveGround = false)
        {
            var first = WallpaperColumn(left, aboveGround);
            var next = WallpaperColumn(right, aboveGround);
            if (first.packed || next.packed || first.texture.filterMode != FilterMode.Point) return false;
            var a = first.rect;
            var b = next.rect;
            return a.y == b.y && a.xMax == b.xMin;
        }

        public int WallpaperBaseRows => wallpaperBaseRows;
        public int WallpaperCorniceRows => wallpaperCorniceRows;

        public Material Material => material;
        public Tile Hallway => hallway;
        public Tile Wall => wall;
        public Tile Floor => floor;
        public Tile Surface => surface;
        public Tile Soil => soil;
        public Tile Stair => stair;
        public Tile Entrance => entrance;
        public Sprite Gate => RequireSprite(gate, "gate");
        public float GateBottomPadding => gateBottomPadding;
        public Sprite Winch => RequireSprite(winch, "winch");
        public Sprite CommandChair => RequireSprite(commandChair, "command chair");
        public Sprite Barricade => RequireSprite(barricade, "barricade");
        private Sprite RequireSprite(Sprite sprite, string feature) => sprite ? sprite :
            throw new InvalidOperationException($"Site art '{name}' has no {feature} sprite for the requested feature.");
        public int BackdropCount => backdrop.Length;
        public Sprite Backdrop(int i) => backdrop[i];
        public Sprite Idle => character[0];
        public Sprite Walk(int step) => character[step % character.Length];

        public Rect StairLandingPixels(bool lower)
        {
            var pixels = stair.sprite.rect;
            pixels.height *= .5f;
            if (!lower) pixels.y += pixels.height;
            return pixels;
        }

        // Each half of the authored stair pair occupies 3x3 logical cells by default.
        public Rect StairLandingBounds(int x, int y, float cellWidth, float cellHeight, int openingWidth = 3)
        {
            if (!(cellWidth > 0) || !(cellHeight > 0) || !float.IsFinite(cellWidth) || !float.IsFinite(cellHeight) || openingWidth <= 0)
                throw new ArgumentException("Stair footprint requires finite positive cell dimensions.");
            float height = stairLandingHeightCells;
            return new Rect(x - (openingWidth - 1) / 2, y, openingWidth, height);
        }

        public static WorldSiteArtSO Resolve(WorldSiteArtSO selected)
        {
            // Every world and site names its palette; there is no implicit default resource.
            var art = selected ? selected : throw new InvalidOperationException("Site art is not assigned.");
            if (art) (art.atmosphere ?? throw new InvalidOperationException("Site art requires atmosphere settings.")).Validate();
            if (art) (art.water ?? throw new InvalidOperationException("Site art requires water settings.")).Validate();
            if (art) art.ValidateLiquidSurfaces();
            if (art) (art.surfaceLighting ?? throw new InvalidOperationException("Site art requires surface lighting settings.")).Validate();
            if(art && (art.meadowProps==null || art.bankProps==null || Array.Exists(art.meadowProps,s=>!s) || Array.Exists(art.bankProps,s=>!s) ||
                !float.IsFinite(art.sceneryDensity) || art.sceneryDensity<0 || art.sceneryDensity>1))
                throw new InvalidOperationException("Invalid surface scenery references or density.");
            if (art && (!float.IsFinite(art.earthShadeDepth) || art.earthShadeDepth < .5f || art.earthShadeDepth > 12 ||
                !float.IsFinite(art.earthContactShade) || art.earthContactShade < 0 || art.earthContactShade > .6f))
                throw new InvalidOperationException("Invalid earth shading depth.");
            if (art && (art.soilPatternColumns < 0 || (art.soilPatternColumns > 0 && art.soilVariants != null &&
                art.soilVariants.Length % art.soilPatternColumns != 0)))
                throw new InvalidOperationException("Soil pattern must contain complete rows.");
            if (art && (!float.IsFinite(art.nativePixelsPerCell) || art.nativePixelsPerCell < 0 ||
                art.surfaceDepthPixels < 0 || art.floorWalkDepthPixels < 0 || art.floorWalkDepthPixels > art.surfaceDepthPixels ||
                art.surfaceVariants == null || art.soilVariants == null || art.backdropParallax == null ||
                Array.Exists(art.surfaceVariants, t => !t) || Array.Exists(art.soilVariants, t => !t) ||
                Array.Exists(art.backdropParallax, p => !float.IsFinite(p) || p < 0 || p > 1)))
                throw new InvalidOperationException("Invalid native terrain appearance settings.");
            if (art == null || !art.material || !art.hallway || !art.wall || !art.floor || !art.stair || !art.entrance ||
                !art.surface || !art.soil ||
                art.backdrop == null || art.backdrop.Length == 0 || Array.Exists(art.backdrop, s => !s) ||
                art.character == null || art.character.Length == 0 || Array.Exists(art.character, s => !s))
                throw new InvalidOperationException("Site art requires the dungeon tiles, scenery, fixtures and character sprites.");
            if (art.wallpaperColumns == null || art.wallpaperColumns.Length == 0 ||
                art.wallpaperBaseRows < 1 || art.wallpaperCorniceRows < 1)
                throw new InvalidOperationException("Site art requires wallpaper columns and border heights.");
            var original = art.hallway.sprite;
            foreach (var column in art.wallpaperColumns)
                if (!column || column.texture != original.texture || column.rect.size != original.rect.size ||
                    column.pixelsPerUnit != original.pixelsPerUnit ||
                    art.wallpaperBaseRows + art.wallpaperCorniceRows >= column.rect.height)
                    throw new InvalidOperationException("Wallpaper columns must share pixel size and leave a repeatable body between their borders.");
            return art;
        }
    }

    // Immutable authoring values; weather occurrence and intensity remain in the environment domain.
    [Serializable]
    public sealed class PrecipitationAppearance
    {
        private PrecipitationAppearance() { }
        [SerializeField] private Color particleTint, mistTint;
        [SerializeField, Range(0, 6)] private float mistHeight;
        [SerializeField, Range(0, 3)] private float wind;
        [SerializeField, Range(.1f, 30)] private float fallSpeed;
        [SerializeField, Range(.002f, .1f), Tooltip("입자 기본 폭(그리드 한 칸 기준). 화면 확대와 함께 커집니다.")]
        private float particleCellWidth;
        [SerializeField, Range(.1f, 8)] private float particleDensity = 2.8f;
        [Header("강한 강수 / 눈폭풍")]
        [SerializeField, Range(0, .99f)] private float stormThreshold = .75f;
        [SerializeField, Range(1, 3)] private float stormDensityMultiplier = 1;
        [SerializeField, Range(-12, 12)] private float stormWind;
        [SerializeField, Range(0, 12)] private float gustStrength;
        [SerializeField, Range(.5f, 12)] private float gustSeconds = 3;
        [SerializeField, Range(1, 2.5f)] private float stormParticleOpacity = 1;
        [SerializeField, Range(0, .03f), Tooltip("눈송이 크기를 유지하며 이동 방향 뒤로 남기는 짧은 도트 잔상의 시간(초).")]
        private float stormTrailSeconds;
        [SerializeField, Range(0, 5)] private float stormMistDensity = 1;
        [SerializeField, Range(1, 3)] private float stormMistHeight = 1;
        public Color ParticleTint => particleTint;
        public Color MistTint => mistTint;
        public float MistHeight => mistHeight;
        public float Wind => wind;
        public float FallSpeed => fallSpeed;
        public float ParticleCellWidth => particleCellWidth;
        public float ParticleDensity => particleDensity;
        public float StormBlend(float intensity) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(stormThreshold, 1, intensity));
        public float StormDensityMultiplier => stormDensityMultiplier;
        public float StormWind => stormWind;
        public float GustStrength => gustStrength;
        public float GustSeconds => gustSeconds;
        public float StormParticleOpacity => stormParticleOpacity;
        public float StormTrailSeconds => stormTrailSeconds;
        public float StormMistDensity => stormMistDensity;
        public float StormMistHeight => stormMistHeight;

        internal static PrecipitationAppearance Rain() => new() {
            particleTint = new Color(.61f, .78f, .91f, .66f), mistTint = new Color(.52f, .67f, .79f, .40f),
            mistHeight = 3.1f, wind = .65f, fallSpeed = 17, particleCellWidth = .012f,
            particleDensity = 4, stormWind = 1.105f, gustStrength = .715f };
        internal static PrecipitationAppearance Snow() => new() {
            particleTint = new Color(.92f, .97f, 1, .85f), mistTint = new Color(.73f, .82f, .92f, .52f),
            mistHeight = 3.8f, wind = .32f, fallSpeed = 1.6f, particleCellWidth = .02f,
            particleDensity = 2.8f, stormDensityMultiplier = 3, stormWind = 10,
            gustStrength = 6, gustSeconds = 1.8f, stormParticleOpacity = 1.8f, stormTrailSeconds = .012f,
            stormMistDensity = 2.2f, stormMistHeight = 1.5f };
    }
}
