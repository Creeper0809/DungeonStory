using DungeonStory.World.Content;
using DungeonStory.World.Inventory;
using System;
using DungeonStory.World.Navigation;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using Unity.Burst;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    [BurstCompile, DisallowMultipleComponent]
    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(DrawBeltCargo))]
    public sealed class GridFacilityView : MonoBehaviour, IGridSymbolCanvas, ICharacterSymbolCanvas
    {
        private CharacterSpriteBatch crewCharacters, visitorCharacters, hostileCharacters, captiveCharacters, activeCharacters;
        // Role batches have separate poses and wetness, but use the same immutable pixel pages.
        private readonly CharacterPaletteAtlas characterAtlas = new();
        private GridView waterPresentation;
        private GridSandboxTools selectionTools;
        private GroundHarvestView harvestView;
        private HuntingView huntingView;
        private GroundResourceField fallingGround;
        private readonly List<GroundFall> groundFalls = new();
        private double groundFallSeconds;
        private readonly struct GroundFall
        {
            internal readonly CellCoord From, To;
            internal readonly string Item;
            internal readonly int Units;
            internal readonly double Began, Duration;
            internal GroundFall(CellCoord from, CellCoord to, string item, int units, double began)
            { From = from; To = to; Item = item; Units = units; Began = began; Duration = Math.Sqrt(2.0 * (from.Y - to.Y) / 24.0); }
        }
        private void OnGroundSettled(CellCoord from, CellCoord to, string item, int units)
        {
            if (from.Y > to.Y) groundFalls.Add(new GroundFall(from, to, item, units, groundFallSeconds));
        }
        private FacilitySpriteView facilitySprites;
        internal FacilityArtCatalogSO.Entry PlacementArt(string id, CellCoord cell, Footprint shape, out Vector2 foot)
        {
            foot = new Vector2(cell.X, cell.Y);
            return facilitySprites?.PlacementArt(id, cell, shape, out foot);
        }
        private CoreFractureView coreFracture;
        private GridWorld coreFractureWorld;
        private string fracturedFacility;
        internal void SetCoreFracture(string facilityId, float elapsed)
        {
            if (!float.IsFinite(elapsed) || elapsed < 0) throw new ArgumentOutOfRangeException(nameof(elapsed));
            if (host?.World == null || !host.World.Facilities.TryGetSnapshot(facilityId, out var facility))
                throw new InvalidOperationException("The core fracture target is missing.");
            if (coreFractureWorld != host.World || fracturedFacility != facilityId) ClearCoreFracture();
            facilitySprites ??= new FacilitySpriteView(transform);
            facilitySprites.BindGround(host.World.Grid, walkingArt ??= WorldSiteArtSO.Resolve(host.Definition.Appearance), host.Coordinates.CellWidth / host.Coordinates.CellHeight);
            if (!facilitySprites.TryReadFractureArt(facility, out var artwork, out var foot))
                throw new InvalidOperationException("The core fracture target has no authored artwork.");
            if (coreFracture == null)
            {
                coreFracture = new CoreFractureView(transform, artwork);
                coreFractureWorld = host.World; fracturedFacility = facilityId;
                facilitySprites.HideFacility(facilityId);
                waterPresentation = host.GetComponent<GridView>();
                waterPresentation?.HideFacilityAmbience(facilityId);
            }
            var basis = transform.worldToLocalMatrix * host.Coordinates.CellToWorld;
            var depth = transform.worldToLocalMatrix.MultiplyVector(-host.Coordinates.Normal);
            basis.SetColumn(2, new Vector4(depth.x, depth.y, depth.z, 0));
            coreFracture.SetVisible(host.HomePresentationVisible && isActiveAndEnabled);
            // Debris lands on the visible floor, including terrain drawn below the cell boundary.
            if (!artwork.AlignToWalkSurface) foot.y += WalkingOffset(foot.x, foot.y);
            coreFracture.Show(elapsed, foot, basis);
        }
        internal void ClearCoreFracture()
        {
            coreFracture?.Dispose(); coreFracture = null;
            coreFractureWorld = null; fracturedFacility = null;
            facilitySprites?.HideFacility(null);
            waterPresentation?.HideFacilityAmbience(null);
        }
        private TableMealView tableMeals;
        private WorldPropArtSO propArt;
        private ItemSpriteBatch groundProps, beltProps, installedProps;
        private WorldPropArtSO PropArt => propArt ? propArt : propArt = WorldPropArtSO.Load();
        internal void DrawProp(WorldPropKind kind, Vector2 point, float depth, float scale = 1)
            => DrawActorProp(kind, point, CharacterDepth(depth), scale);
        internal void DrawPropAboveSurface(WorldPropKind kind, Vector2 point, float depth)
            => DrawActorProp(kind, point, depth, 1);
        internal void DrawEatingSpoon(Vector2 contact)
        {
            if (activeCharacters == null || drawingCharacter == null) return;
            activeCharacters.DrawCarriedItem(drawingCharacter, PropArt.Read(WorldPropKind.Spoon), contact,
                TableMealView.UtensilDepth, PropArt.EatingUtensilScale, Color.white, PropArt.SpoonTipPixels);
        }
        private void DrawActorProp(WorldPropKind kind, Vector2 point, float depth, float scale)
        {
            if (activeCharacters == null || drawingCharacter == null) return;
            activeCharacters.DrawCarriedItem(drawingCharacter, PropArt.Read(kind), point, depth, scale, Color.white);
        }
        private Sprite ItemSprite(WorldSymbolProfileSO appearance, int count) =>
            appearance && appearance.ReadCarriedSprite(count) is { } sprite ? sprite : PropArt.Read(WorldPropKind.Package);
        private void GroundSprite(ItemSpriteBatch batch, Sprite sprite, Vector2 floor, float depth)
        {
            // Keep the source pixel size and put the bottom of its canvas on the walking surface.
            batch.Add(sprite, PropArt.SurfaceAnchor(sprite, floor), PropArt.PixelSize, depth, Color.white, symbolToLocal);
        }
        internal bool IsForcedMoving(string actor) =>
            host.World.Construction.Workforce.TryReadMotion(actor,out var workerMotion) && workerMotion.Active ||
            host.World.Shops.TryReadMotion(actor,out var customerMotion) && customerMotion.Active ||
            host.World.Defense.TryReadMotion(actor,out var invaderMotion) && invaderMotion.Active;
        internal bool TryReadDiningSeat(string actor, out Vector2 seat)
        { if (!IsForcedMoving(actor) && tableMeals != null) return tableMeals.TrySeat(actor, out seat); seat=default; return false; }
        internal bool TryReadDiningSeat(out Vector2 seat) => TryReadDiningSeat(drawingCharacter, out seat);
        internal bool TryReadDiningPlace(out Vector2 seat, out Vector2 dish, out int facing, out ShopPhase phase, out float progress)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var allocationScope = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.CrewDiningPlace);
#endif
            if (!IsForcedMoving(drawingCharacter) && tableMeals != null) return tableMeals.TryMeal(drawingCharacter,out seat,out dish,out facing,out phase,out progress);
            seat=dish=default;facing=1;phase=default;progress=0;return false;
        }
        internal bool TryReadCookingSurface(string actor,out Vector2 point)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var allocationScope = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.CrewCookSurface);
#endif
            foreach(var node in host.World.Facilities.Snapshots)
                if(node.Definition.IsRestaurantKitchen && host.World.Shops.TryReadCook(node.Id,out var cook) && cook==actor)
                { point=facilitySprites.Contains(node.Definition.Id)?facilitySprites.AttachmentCenter(node):Center(node);return true; }
            point=default;return false;
        }
        internal double ArtSeconds => host.World.Facilities.SimulatedSeconds;
        internal void CookingSteam(string actor,Vector2 surface)
        {
            if(!waterPresentation)waterPresentation=host.GetComponentInChildren<GridView>();
            waterPresentation?.Particles?.Cooking(actor,surface);
        }
        private WorldSiteArtSO walkingArt;
        internal float WalkingOffset(float x, float y) => DungeonTerrainView.WalkingOffset(host.World.Grid,
            walkingArt ??= WorldSiteArtSO.Resolve(host.Definition.Appearance), x, y, host.World.Navigation) *
            host.Coordinates.CellWidth / host.Coordinates.CellHeight;

        internal float WalkingOffset(in CustomerSnapshot customer) => customer.IsForcedMoving ? 0 : WalkingOffset(
            Mathf.Lerp(customer.Cell.X, customer.NextCell.X, customer.TravelFraction),
            Mathf.Lerp(customer.Cell.Y, customer.NextCell.Y, customer.TravelFraction));
        private string drawingCharacter;
        private Vector2? characterMotionAnchor;
        private Vector2? characterFlightLanding;
        private float characterPoseSpeed;
        private bool characterSynchronizedPose, characterFeetPlanted;
        private (int crew, int visitors, int hostiles, int prisoners) characterCounts;
        private int drawingCharacterOrder;
        private float characterOrderStep = 1;
        private bool drawingInsideFixture;
        private float characterPassageOpacity = 1;
        private Vector4? characterPassageWindows;
        private void BeginCharacter(string id, int order)
        { characterSynchronizedPose = characterFeetPlanted = false; drawingCharacter = id; drawingCharacterOrder = order; drawingInsideFixture = false; characterMotionAnchor = characterFlightLanding = null; characterPoseSpeed = 0; characterPassageOpacity = 1; characterPassageWindows = null; }

        private void ObserveLedgeLanding(CellCoord from, CellCoord? destination, float fraction, float lift)
        {
            if (!characterMotionAnchor.HasValue || !destination.HasValue || lift <= 0) return;
            var to = destination.Value;
            if (Math.Abs(to.X-from.X)!=1 || Math.Abs(to.Y-from.Y)!=1) return;
            var delta = new Vector2(to.X-from.X,to.Y-from.Y);
            float surface = WalkingOffset(Mathf.Lerp(from.X,to.X,fraction),Mathf.Lerp(from.Y,to.Y,fraction));
            characterFlightLanding = characterMotionAnchor.Value + delta*(1-fraction) +
                Vector2.up*(WalkingOffset(to.X,to.Y)-surface-lift);
        }

        private void ObserveStairPassage(CellCoord from, CellCoord? destination, float fraction)
        {
            if (!destination.HasValue || destination.Value.Y == from.Y) return;
            var to = destination.Value;
            foreach (var link in host.World.Navigation.Links)
            {
                if (link.Kind != TraversalKind.Stairs || !((link.From == from && link.To == to) ||
                    (link.Bidirectional && link.To == from && link.From == to))) continue;
                var art = walkingArt ??= WorldSiteArtSO.Resolve(host.Definition.Appearance);
                var lower = from.Y < to.Y ? from : to;
                var upper = from.Y < to.Y ? to : from;
                var low = art.StairLandingBounds(lower.X, lower.Y, host.Coordinates.CellWidth, host.Coordinates.CellHeight, link.OpeningWidth);
                var high = art.StairLandingBounds(upper.X, upper.Y, host.Coordinates.CellWidth, host.Coordinates.CellHeight, link.OpeningWidth);
                float floorThickness = (art.NativePixelsPerCell > 0 ? art.Floor.sprite.rect.height / art.NativePixelsPerCell : 1) *
                    host.Coordinates.CellWidth / host.Coordinates.CellHeight;
                // Both openings are visible, but the wall/floor between them is opaque.
                characterPassageWindows = new Vector4(low.yMin, Mathf.Min(low.yMax, high.yMin-floorThickness), high.yMin, high.yMax);
                // Enter the recessed stairwell, remain hidden inside, then emerge at the landing.
                characterPassageOpacity = 1 - Mathf.SmoothStep(0, 1, Mathf.Min(fraction, 1-fraction) / .12f);
                return;
            }
        }

        // A whole actor owns a depth interval: body, clothing and carried props.
        // The existing population/list order breaks ties on the same walking plane.
        private float CharacterDepth(float localDepth) =>
            (drawingInsideFixture ? .130f : .140f) +
            (drawingInsideFixture ? .006f : .160f) * characterOrderStep *
            (drawingCharacterOrder + (localDepth - .130f) / .040f);
        private float characterScale = 1;
        private long equipmentRevision = -1;
        private double prisonerMealReadSeconds = -1;
        private bool prisonerMealVisible;
        private CharacterDrawScope BeginCharacters(ref CharacterSpriteBatch batch, bool visitor = false)
        {
            batch ??= new CharacterSpriteBatch(transform, "Layered characters", host.Definition.CharacterAppearance, characterAtlas, visitor);
            if (!waterPresentation) waterPresentation = host.GetComponentInChildren<GridView>();
            batch.Begin(host.World, symbolToLocal, water: waterPresentation?.Water); activeCharacters = batch;
            drawingCharacter = null; characterScale = 1;
            return new CharacterDrawScope(this, batch);
        }
        private readonly struct CharacterDrawScope : IDisposable
        {
            private readonly GridFacilityView owner;
            private readonly CharacterSpriteBatch batch;
            internal CharacterDrawScope(GridFacilityView owner, CharacterSpriteBatch batch) { this.owner = owner; this.batch = batch; }
            public void Dispose() { batch.End(); owner.activeCharacters = null; owner.drawingCharacter = null; owner.characterScale = 1; }
        }
        internal bool UsesCharacterSprites => activeCharacters != null && drawingCharacter != null;
        bool ICharacterSymbolCanvas.UsesCharacterSprites => UsesCharacterSprites;
        bool ICharacterSymbolCanvas.TryDrawCharacter(Vector2 center, Vector2 right, Vector2 up, bool insideFixture, Vector2? visibleCorner, Vector2? coveredUpperRight)
        {
            if (!UsesCharacterSprites) return false;
            drawingInsideFixture = insideFixture;
            activeCharacters.Draw(drawingCharacter, center, right * (GridActorSymbols.BodyScale * characterScale), up * (GridActorSymbols.BodyScale * characterScale), Color.white,
                depth: CharacterDepth(.144f), nativeAxisMultiplier: 1 / GridActorSymbols.BodyScale, visibleCorner: visibleCorner,
                partDepthRange: (insideFixture ? .006f : .160f) * characterOrderStep * .04f, groundContact: !insideFixture, coveredUpperRight: coveredUpperRight, locomotionAnchor: characterMotionAnchor, poseSpeed: characterPoseSpeed, passageOpacity: characterPassageOpacity, passageWindows: characterPassageWindows, flightLanding: characterFlightLanding, synchronizedPose: characterSynchronizedPose, feetPlanted: characterFeetPlanted);
            return true;
        }
        private static readonly Vector2[] Sides = { Vector2.right, Vector2.up, Vector2.left, Vector2.down };
        private static readonly Color32 Power = new Color32(240, 176, 46, 255);
        private static readonly Color32 Water = new Color32(55, 168, 219, 255);
        private static readonly Color32 Conveyor = new Color32(104, 136, 153, 255);
        private static readonly Color32 Housing = new Color32(45, 64, 76, 255);
        private static readonly Color32 Mark = new Color32(210, 231, 226, 255);
        private static readonly Color32 Food = new Color32(185, 213, 76, 255);
        private static readonly Color32 Freight = new Color32(246, 133, 51, 255);
        private static readonly Color32 Timber = new Color32(200, 137, 78, 255);
        private static readonly Color32 Foliage = new Color32(72, 162, 92, 255);
        private static readonly Color32 Stone = new Color32(183, 194, 210, 255);
        private static readonly Color32 Invader = new Color32(214, 69, 76, 255);
        private static readonly Color32 Tracer = new Color32(255, 216, 107, 255);
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private readonly struct SymbolVertex
        {
            private readonly Vector3 position;
            private readonly Color32 color;
            internal SymbolVertex(float x, float y, float depth, Color32 color)
            { position = new Vector3(x, y, depth); this.color = color; }
            internal float Y => position.y;
            internal SymbolVertex ShiftY(float delta) => new(position.x, position.y + delta, position.z, color);
        }
        private readonly struct SymbolQuad
        {
            private readonly Vector2 center, axisA, axisB;
            private readonly float depth;
            private readonly Color32 color;

            internal SymbolQuad(Vector2 center, Vector2 axisA, Vector2 axisB, Color32 color, float depth)
            { this.center = center; this.axisA = axisA; this.axisB = axisB; this.color = color; this.depth = depth; }

            internal float Top => center.y + Mathf.Abs(axisA.y) + Mathf.Abs(axisB.y);
            internal float Bottom => center.y - Mathf.Abs(axisA.y) - Mathf.Abs(axisB.y);
            internal SymbolQuad ShiftY(float delta) => new(center + Vector2.up * delta, axisA, axisB, color, depth);
            internal float Depth => depth;
            internal SymbolQuad ScaledAbout(Vector2 pivot, float scale) =>
                new(pivot + (center - pivot) * scale, axisA * scale, axisB * scale, color, depth);

            internal void Expand(out SymbolVertex p0, out SymbolVertex p1, out SymbolVertex p2, out SymbolVertex p3,
                ref Vector3 min, ref Vector3 max)
            {
                var diagonal = axisA + axisB;
                var cross = axisA - axisB;
                p0 = new SymbolVertex(center.x - diagonal.x, center.y - diagonal.y, depth, color);
                p1 = new SymbolVertex(center.x + cross.x, center.y + cross.y, depth, color);
                p2 = new SymbolVertex(center.x + diagonal.x, center.y + diagonal.y, depth, color);
                p3 = new SymbolVertex(center.x - cross.x, center.y - cross.y, depth, color);
                float extentX = Mathf.Abs(axisA.x) + Mathf.Abs(axisB.x), extentY = Mathf.Abs(axisA.y) + Mathf.Abs(axisB.y);
                min = Vector3.Min(min, new Vector3(center.x - extentX, center.y - extentY, depth));
                max = Vector3.Max(max, new Vector3(center.x + extentX, center.y + extentY, depth));
            }
        }
        private static readonly VertexAttributeDescriptor[] VertexLayout =
        {
            new(VertexAttribute.Position), new(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4)
        };
        private const MeshUpdateFlags UploadFlags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
        private readonly List<SymbolVertex> vertices = new();
        private readonly Dictionary<string, Vector3> conversationHeads = new(StringComparer.Ordinal);
        private SymbolQuad[] quads = Array.Empty<SymbolQuad>();
        private SymbolVertex[] quadVertices = Array.Empty<SymbolVertex>();
        private int quadCount;
        private int ActiveVertexCount => mixedTopology ? vertices.Count : quadCount * 4;
        private readonly List<int> indices = new List<int>();
        private readonly List<int> quadIndices = new List<int>();
        private Vector3 boundsMin, boundsMax;
        private long prisonerPoseRevision = -1;
        private long constructionLayoutRevision = -1;
        private Mesh prisonersMesh;
        private GameObject prisonersObject;
        private bool mixedTopology;
        private readonly List<Indicator> indicators = new List<Indicator>();
        private readonly List<Indicator> conveyors = new();
        private readonly List<Indicator> continuousIndicators = new();
        private readonly List<Indicator> animatedIndicators = new();
        private readonly Dictionary<string, LayoutGeometry> layoutGeometry = new(StringComparer.Ordinal);
        private readonly List<FacilitySnapshot> layoutNodes = new();
        private readonly HashSet<string> liveLayoutIds = new(StringComparer.Ordinal), dirtyLayoutIds = new(StringComparer.Ordinal), changedLayoutIds = new(StringComparer.Ordinal), rebuiltLayoutIds = new(StringComparer.Ordinal);
        private readonly List<string> removedLayoutIds = new();
        private readonly List<int> sprinklerIndices = new();
        private LayoutGeometry recordingLayout;
        private int deferredSymbolsFrame = -1;
        private bool pendingSymbolLayout, pendingSymbolRead;
        private long indicatorOperationRevision = -1;
        private long indicatorStockRevision = -1;
        private long furnishingVisualRevision = -1;
        private readonly HashSet<string> changedFurnishingIds = new(StringComparer.Ordinal);
        private readonly Dictionary<string, GridInteractionArt.Fixture> fixtures = new Dictionary<string, GridInteractionArt.Fixture>(StringComparer.Ordinal);
        private readonly Dictionary<(string facility, string item), int> itemsInHands = new();
        private GridInteractionArt interactionArt;
        private bool hasCareFixture, hasCheckout;
        private readonly List<string> fishingFixtures = new();
        private readonly Dictionary<CellCoord, (string worker, int facing)> bankOperators = new();
        private long shopRevision = -1;
        private bool compactCustomers;
        private Mesh customersMesh;
        private GameObject customersObject;
        internal int DrawnCustomerCount { get; private set; }
        // Profiles are resolved once per content identity for the bound world.
        private readonly Dictionary<string, WorldSymbolProfileSO> itemArt = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (WorldSymbolProfileSO profile, bool mineral)> harvestArt = new(StringComparer.Ordinal);
        private WorldSymbolProfileSO ItemArt(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (!itemArt.TryGetValue(id, out var profile))
            {
                profile = host.Definition.Content?.FindItemAppearance(id);
                itemArt.Add(id, profile);
            }
            return profile;
        }
        private (WorldSymbolProfileSO profile, bool mineral) HarvestArt(in GroundNodeSnapshot node)
        {
            if (!harvestArt.TryGetValue(node.DefinitionId, out var art))
            {
                art.profile = host.Definition.Content?.FindHarvestAppearance(node.DefinitionId);
                art.mineral = DungeonResourceSiteView.IsMineral(host.World, node.Item);
                if (art.mineral && !art.profile) art.profile = ItemArt(node.Item);
                harvestArt.Add(node.DefinitionId, art);
            }
            return art;
        }
        private Color32 ItemColor(string id, Color32 unconfigured) => ItemArt(id) is { } art ? art.Color : unconfigured;
        private GridWorldBehaviour host;
        private FacilitySystem drawn;
        private GridCoordinates mapping;
        private Matrix4x4 drawnTransform;
        private readonly List<ItemInstanceView> looseItems = new();
        private long looseRevision = -1;
        private long revision = -1, constructionRevision = -1, groundRevision = -1;
        private long drawnCaravanRevision = -1;
        private readonly List<DungeonStory.World.Trade.CaravanVisitView> caravanVisits = new();
        private int deferredCrewFrame = -1;
        private readonly List<string> drawnCrewIds = new();
        private readonly List<(long bagRevision, bool cookDuty, bool carryingMeal)> drawnCrewCargo = new();
        private int deferredDefenseFrame = -1;
        private bool homePresentationSuspended;
#if DUNGEONSTORY_GRID_RENDERED_QA
        internal int DeferredCrewDraws { get; private set; }
        internal int CrewDrawsAfterDeferral { get; private set; }
        internal int LateCrewDraws { get; private set; }
        internal int DeferredDefenseDraws { get; private set; }
        internal int DefenseDrawsAfterDeferral { get; private set; }
        internal int LateDefenseDraws { get; private set; }
        internal int DeferredSymbolDraws { get; private set; }
        internal int LateSymbolDraws { get; private set; }
#endif
        private Material material;
        private Mesh structures, contents, beltCargo, constructionMesh, groundMesh;
        private Mesh cropsMesh;
        private ItemSpriteBatch cropSprites;
        private GameObject cropsObject;
        private long cropsRevision = -1;
        private Mesh fireMesh;
        private GameObject fireObject;
        private long fireRevision = -1;
        private readonly HashSet<string> missingCropArt = new(StringComparer.Ordinal);
        private GameObject structuresObject, contentsObject, beltCargoObject, constructionObject, groundObject;
        private Mesh defenseMesh;
        private GameObject defenseObject;
        private long defenseRevision = -1;
        private WeaponShotEffects shotEffects;
        internal int DrawnInvaderCount { get; private set; }
        internal int DrawnShotCount => shotEffects?.DrawnDefenseCount ?? 0;
        private Matrix4x4 symbolToLocal;
        private static readonly int SymbolRowX = Shader.PropertyToID("_SymbolRowX");
        private static readonly int SymbolRowY = Shader.PropertyToID("_SymbolRowY");
        private static readonly int SymbolRowZ = Shader.PropertyToID("_SymbolRowZ");

        // One record per changing symbol. Contents and transport progress belong to the simulation.
        [Flags]
        private enum SymbolChange { None = 0, Contents = 1, Cargo = 2 }

        // Cell-space geometry depends on placement and directly connected neighbours, not stock or time.
        private sealed class LayoutGeometry
        {
            private readonly string id;
            private readonly FacilityDefinition definition;
            private readonly CellCoord cell;
            private readonly int rotation;
            private readonly bool ruined;
            private readonly long placementRevision;
            internal readonly List<string> Neighbours = new();
            internal readonly Dictionary<string, GridInteractionArt.Fixture> Fixtures = new(StringComparer.Ordinal);
            internal readonly IReadOnlyList<FacilityAttachmentView> Attachments;
            internal SymbolVertex[] Vertices;
            internal int[] Indices;
            internal Vector3 Min, Max;
            internal Indicator Indicator;
            internal bool AffectsWorkerPose => definition.Seats > 0 || definition.Interactions.Count > 0;
            internal LayoutGeometry(in FacilitySnapshot placement, IReadOnlyList<FacilityAttachmentView> attachments)
            { id = placement.Id; definition = placement.Definition; cell = placement.Cell; rotation = placement.Rotation; ruined = placement.Ruined; placementRevision = placement.PlacementRevision; Attachments = attachments; }
            internal bool Matches(in FacilitySnapshot node) => id == node.Id &&
                ReferenceEquals(definition, node.Definition) && cell == node.Cell &&
                rotation == node.Rotation && ruined == node.Ruined && placementRevision == node.PlacementRevision;
        }

        private sealed class Indicator
        {
            public int Index { get; private set; }
            public readonly FacilityDefinition Definition;
            public readonly string Id;
            public readonly int Rotation;
            public readonly Vector2 Position;
            public readonly GridInteractionArt.Fixture Fixture;
            public readonly bool IsShelf;
            private readonly bool drawStorage;
            public string Item, Fluid;
            public double Credit;
            private double stepCredit;
            private float rate;
            private bool tapOpen;
            public bool Animates => Item != null && rate > 0 && stepCredit < 1 || tapOpen || FluidPulseCount > 0 && FluidTravel < 1;
            public float Power;
            public int Units, CoreHealth;
            public float FluidMurk, FluidPulseMurk, FluidTravel = 1;
            public int FluidPulseCount, FluidExit;
            private long transferredUnits;
            private double transferredPollution, fluidPulseBorn = double.NegativeInfinity;
            public string FirstStockItem, SecondStockItem;
            private long inventoryRevision = -1;
            private readonly IReadOnlyList<DiningMenu> buffetMenus;
            public readonly bool[] Seats;
            public int Entry, Exit;
            public int DisplayStock, FlowFrame;
            public readonly int[] ShelfStocks;
            public IReadOnlyList<ShelfOfferView> ShelfOffers;
            public Indicator(int index, in FacilitySnapshot node, in GridInteractionArt.Fixture fixture, IReadOnlyList<DiningMenu> buffetMenus)
            {
                Index = index; Id = node.Id; Definition = node.Definition;
                transferredUnits = node.FluidUnitsTransferred; transferredPollution = node.FluidPollutionTransferred;
                Rotation = node.Rotation; Position = Center(node); Fixture = fixture;
                IsShelf = node.ShelfOffers.Count > 0;
                ShelfOffers = node.ShelfOffers;
                ShelfStocks = new int[ShelfOffers.Count];
                drawStorage = !fixture.Valid && node.Definition.IsDispatchStorage && node.Definition.Seats == 0;
                this.buffetMenus = buffetMenus;
                Seats = !fixture.Valid && node.Definition.Seats > 0 ? new bool[node.Definition.Seats] : Array.Empty<bool>();
            }
            internal void RebindIndex(int index) => Index = index;
            public SymbolChange Animate(double timeSinceTick, double simulatedSeconds)
            {
                double credit = Item != null ? Math.Floor(64 * Math.Min(1, stepCredit + timeSinceTick * rate)) / 64 : 0;
                int flow = tapOpen ? 1 + (int)(simulatedSeconds * 9 % 6) : 0;
                float fluidTravel = Mathf.Clamp01((float)((simulatedSeconds + timeSinceTick - fluidPulseBorn) / .35));
                var changed = credit != Credit ? SymbolChange.Cargo : SymbolChange.None;
                if (fluidTravel != FluidTravel) changed |= SymbolChange.Contents;
                FluidTravel = fluidTravel;
                if (flow != FlowFrame) changed |= SymbolChange.Contents;
                Credit = credit;
                FlowFrame = flow;
                return changed;
            }

            public SymbolChange Read(FacilitySystem facilities, IReadOnlyDictionary<(string facility, string item), int> liftedItems)
            {
                var current = facilities.Snapshots[Index];
                string item = current.Definition.IsConveyor ? current.Inventory.FirstItem() : null;
                int exit = current.BeltOutputSide ?? 0;
                // Keep simulation ownership on its tick. Interpolate between ticks for display,
                // uploading a new position only after the symbol moves 1/64 of a cell.
                stepCredit = current.Credit;
                rate = current.Rate;
                tapOpen = current.IsTapOpen;
                bool cargoChanged = item != Item || item != null && (Exit != exit || Entry != current.EntrySide);
                double pollutionMass = 0;
                for (int i = 0; i < current.FluidLots.Count; i++) pollutionMass += current.FluidLots[i].PollutionMass;
                double concentration = current.FluidUnits > 0 ? pollutionMass / current.FluidUnits : 0;
                float murk = (float)(concentration / (.1 + concentration));
                bool transferred = current.FluidUnitsTransferred > transferredUnits;
                if (transferred)
                {
                    long moved = current.FluidUnitsTransferred - transferredUnits;
                    double carried = Math.Max(0, current.FluidPollutionTransferred - transferredPollution) / moved;
                    FluidPulseMurk = (float)(carried / (.1 + carried));
                    bool newPulse = facilities.SimulatedSeconds - fluidPulseBorn >= .35;
                    FluidPulseCount = (int)Math.Min(4, moved + (newPulse ? 0 : FluidPulseCount));
                    FluidExit = current.FluidTransferSide;
                    if (newPulse) fluidPulseBorn = facilities.SimulatedSeconds;
                }
                // Restore and world replacement reset the display observation; old transfers are never replayed.
                transferredUnits = current.FluidUnitsTransferred; transferredPollution = current.FluidPollutionTransferred;
                bool changed = Units != current.FluidUnits || FluidMurk != murk || transferred
                    || Fluid != current.FluidKind || Power != current.PowerFraction || CoreHealth != current.CoreHealth;
                FluidMurk = murk;
                if (IsShelf)
                {
                    changed |= !ReferenceEquals(ShelfOffers, current.ShelfOffers);
                    ShelfOffers = current.ShelfOffers;
                    for (int i = 0; i < ShelfOffers.Count; i++)
                    {
                        var offer = ShelfOffers[i];
                        liftedItems.TryGetValue((Id, offer.Item), out int lifted);
                        int count = 0, rank = 0;
                        for (int j = 0; j < ShelfOffers.Count; j++)
                            if (ShelfOffers[j].Item == offer.Item) { count++; if (j < i) rank++; }
                        int total = Mathf.Max(0, current.Inventory.Count(offer.Item) - lifted);
                        int shown = Mathf.Min(6, total / count + (rank < total % count ? 1 : 0));
                        changed |= ShelfStocks[i] != shown; ShelfStocks[i] = shown;
                    }
                }
                if ((drawStorage || buffetMenus != null) && inventoryRevision != current.Inventory.Revision)
                {
                    inventoryRevision = current.Inventory.Revision;
                    if (drawStorage)
                    {
                        string first = null, second = null;
                        for (int stack = 0; stack < current.Inventory.StackCount && second == null; stack++)
                        {
                            var entry = current.Inventory.GetStack(stack);
                            if (entry.Count <= 0) continue;
                            if (first == null) first = entry.Item; else second = entry.Item;
                        }
                        changed |= first != FirstStockItem || second != SecondStockItem;
                        FirstStockItem = first; SecondStockItem = second;
                    }
                    if (buffetMenus != null)
                    {
                        int portions = 0;
                        for (int i = 0; i < buffetMenus.Count && portions < 6; i++)
                            portions += Math.Min(6 - portions, current.Inventory.Count(buffetMenus[i].Item));
                        changed |= portions != DisplayStock;
                        DisplayStock = portions;
                    }
                }
                for (int i = 0; i < Seats.Length; i++)
                {
                    bool occupied = current.SeatHolder(i) != null;
                    changed |= Seats[i] != occupied;
                    Seats[i] = occupied;
                }
                Item = item; Entry = current.EntrySide; Exit = exit;
                Fluid = current.FluidKind; Units = current.FluidUnits; Power = current.PowerFraction; CoreHealth = current.CoreHealth;
                var symbols = changed ? SymbolChange.Contents : SymbolChange.None;
                if (cargoChanged) symbols |= SymbolChange.Cargo;
                return symbols | Animate(facilities.SecondsSinceLastStep, facilities.SimulatedSeconds);
            }
        }

        private void Awake()
        {
            host = GetComponent<GridWorldBehaviour>();
            selectionTools = GetComponent<GridSandboxTools>();
            interactionArt = new GridInteractionArt(this);
        }

        private SelectedCharacterPathView selectedPath;

        private void LateUpdate()
        {
            RefreshView();
            string actor = selectionTools?.SelectedCharacterId;
            crewCharacters?.Select(actor); visitorCharacters?.Select(actor);
            hostileCharacters?.Select(actor); captiveCharacters?.Select(actor);
            if(host.HomePresentationVisible)
            {
                crewCharacters?.Animate(); visitorCharacters?.Animate();
                hostileCharacters?.Animate(); captiveCharacters?.Animate();
            }
            if(host.World != null && host.HomePresentationVisible)
            {
                harvestView?.UpdateMotion(host.World.Facilities.SimulatedSeconds);
                huntingView?.Tick(host.World.Facilities.SimulatedSeconds, symbolToLocal, waterPresentation?.Water);
            }
            if (host.World != null && host.HomePresentationVisible && actor != null &&
                (crewCharacters != null && crewCharacters.TryReadBodyCenter(host.World, actor, out var pathPosition, out var pathHeight) ||
                 visitorCharacters != null && visitorCharacters.TryReadBodyCenter(host.World, actor, out pathPosition, out pathHeight) ||
                 hostileCharacters != null && hostileCharacters.TryReadBodyCenter(host.World, actor, out pathPosition, out pathHeight) ||
                 captiveCharacters != null && captiveCharacters.TryReadBodyCenter(host.World, actor, out pathPosition, out pathHeight)))
            {
                selectedPath ??= new SelectedCharacterPathView(host, this);
                selectedPath.Draw(actor, pathPosition, pathHeight);
            }
            else selectedPath?.Hide();
        }

        private void RefreshView()
        {
            if (coreFracture != null && coreFractureWorld != host.World) ClearCoreFracture();
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var cpu = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.FacilityView);
#endif
            if (!host.HomePresentationVisible)
            {
                homePresentationSuspended = true;
                shotEffects?.Suspend();
                return;
            }
            if (host.World == null) return;
            facilitySprites ??= new FacilitySpriteView(transform);
            facilitySprites.BindGround(host.World.Grid, walkingArt ??= WorldSiteArtSO.Resolve(host.Definition.Appearance), host.Coordinates.CellWidth/host.Coordinates.CellHeight);
            tableMeals ??= new TableMealView(transform);
            var diningTransform = transform.worldToLocalMatrix * host.Coordinates.CellToWorld;
            var diningDepth = transform.worldToLocalMatrix.MultiplyVector(-host.Coordinates.Normal);
            diningTransform.SetColumn(2,new Vector4(diningDepth.x,diningDepth.y,diningDepth.z,0));
            tableMeals.Refresh(host.World,facilitySprites,diningTransform,
                walkingArt ??= WorldSiteArtSO.Resolve(host.Definition.Appearance),host.Coordinates.CellWidth/host.Coordinates.CellHeight);
            bool resuming = homePresentationSuspended;
            homePresentationSuspended = false;
            if (resuming)
            {
                constructionRevision = -1;
                deferredCrewFrame = -1;
                defenseRevision = -1;
                deferredDefenseFrame = -1;
            }
            var system = host.World.Facilities;
            var construction = host.World.Construction;
            var defense = host.World.Defense;
            var ground = construction.Ground;
            long caravanRevision = host.World.Trade.VisitRevision;
            bool hasGround = host.World.Trade.VisitingCount > 0 || ground.NodeSnapshots.Count > 0 || ground.PileSnapshots.Count > 0 || host.World.IndividualItems.Revision != looseRevision;
            var captivity = host.World.Captivity;
            var counts = (construction.Workforce.WorkerSnapshots.Count, host.World.Shops.Customers.Count,
                defense.ActiveCount, captivity.Prisoners.Count);
            bool characterOrderChanged = characterCounts != counts;
            if (characterOrderChanged)
            {
                characterCounts = counts;
                characterOrderStep = 1f / (1 + counts.Item1 + counts.Item2 + counts.Item3 + counts.Item4);
                constructionRevision = shopRevision = defenseRevision = prisonerPoseRevision = -1;
                // A changing arrival stream must not restart an already pending
                // one-render hostile refresh. Its deadline remains the next render.
                deferredCrewFrame = -1;
            }
            bool hasConstruction = construction.SiteSnapshots.Count > 0 || construction.SupplySnapshots.Count > 0 ||
                construction.Workforce.WorkerSnapshots.Count > 0;
            if (structures == null && system.Snapshots.Count == 0 && !hasConstruction && !hasGround
                && defense.ActiveCount == 0 && defense.LastVolleyCount == 0 && host.World.Shops.Customers.Count == 0 && captivity.Prisoners.Count == 0) return;
            if (structures == null)
            {
                var shader = Resources.Load<Shader>("GridFacilitySymbols");
                if (shader == null) throw new InvalidOperationException("Missing GridFacilitySymbols shader.");
                material = new Material(shader) { name = "World Grid Facility Colors" };
                structures = MakeMesh("World Grid Facilities", out structuresObject);
                contents = MakeMesh("World Grid Facility Contents", out contentsObject);
                contents.MarkDynamic();
            }
            var currentTransform = transform.worldToLocalMatrix;
            if (!ReferenceEquals(system, drawn))
            {
                itemArt.Clear();
                harvestArt.Clear();
                defenseRevision = -1;
            }
            if (resuming)
            {
                defenseRevision = -1;
            }
            bool worldChanged = !ReferenceEquals(system, drawn) || !ReferenceEquals(host.Coordinates, mapping) || currentTransform != drawnTransform;
            bool furnishingChanged = ReadFurnishingVisualChanges(system, worldChanged);
            bool layout = worldChanged || system.LayoutRevision != revision || furnishingChanged;
            bool workerPoseLayoutChanged = worldChanged;
            if (layout)
            {
#if DUNGEONSTORY_GRID_RENDERED_QA
                using var layoutTiming = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.FacilityLayout);
#endif
                drawn = system; revision = system.LayoutRevision; mapping = host.Coordinates; drawnTransform = currentTransform;
                symbolToLocal = drawnTransform * mapping.CellToWorld;
                Vector3 depthAxis = drawnTransform.MultiplyVector(-mapping.Normal);
                symbolToLocal.SetColumn(2, new Vector4(depthAxis.x, depthAxis.y, depthAxis.z, 0));
                material.SetVector(SymbolRowX, symbolToLocal.GetRow(0));
                material.SetVector(SymbolRowY, symbolToLocal.GetRow(1));
                material.SetVector(SymbolRowZ, symbolToLocal.GetRow(2));
                workerPoseLayoutChanged = RebuildLayoutGeometry(system, worldChanged);
                indicators.Clear(); conveyors.Clear(); continuousIndicators.Clear(); fixtures.Clear(); sprinklerIndices.Clear();
                hasCareFixture = hasCheckout = false;
                fishingFixtures.Clear();
                for (int i = 0; i < layoutNodes.Count; i++)
                {
                    var node = layoutNodes[i];
                    var def = node.Definition;
                    if (!node.Ruined)
                        foreach (var pair in layoutGeometry[node.Id].Fixtures)
                        {
                            var f = pair.Value;
                            fixtures[pair.Key] = f;
                            hasCareFixture |= f.Kind == FacilityInteractionKind.Bed || f.Kind == FacilityInteractionKind.Tap;
                            hasCheckout |= f.Kind == FacilityInteractionKind.Checkout;
                        }
                    if (def.Sprinkler != null && !node.Ruined) sprinklerIndices.Add(i);
                    if (!node.Ruined && facilitySprites.HasFishingRod(def.Id)) fishingFixtures.Add(node.Id);
                    string primary = def.Interaction == null ? node.Id : def.InteractionStationId(node.Id, def.Interaction);
                    fixtures.TryGetValue(primary, out var fixture);
                    if (fixture.Valid && (fixture.Kind is FacilityInteractionKind.Shelf or FacilityInteractionKind.Tap) ||
                        def.IsConveyor || def.FluidCapacity > 0 || def.Demand > 0 || def.CoreCapacity > 0 ||
                        def.BuffetTarget > 0 || !fixture.Valid && (def.IsDispatchStorage || def.Seats > 0))
                    {
                        var cached = layoutGeometry[node.Id];
                        var indicator = cached.Indicator ??= new Indicator(i, node, fixture, def.BuffetTarget > 0 ? host.World.Shops.Menus(node.Id) : null);
                        indicator.RebindIndex(i);
                        indicators.Add(indicator);
                        if (def.IsConveyor) conveyors.Add(indicator);
                        if (def.IsConveyor || def.FluidCapacity > 0 || def.Demand > 0 || def.CoreCapacity > 0 ||
                            fixture.Valid && fixture.Kind == FacilityInteractionKind.Tap)
                            continuousIndicators.Add(indicator);
                    }
                }
                Upload(structures);
                DrawInstalledProps(system);
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_VERIFY_FACILITY_LAYOUT") == "1") ValidateLayoutGeometry(system);
#endif
                layoutNodes.Clear();
            }
            if ((host.World.Crops.Definitions.Count > 0 || cropsMesh != null) && (worldChanged || cropsRevision != host.World.Crops.VisualRevision))
            {
                cropsRevision = host.World.Crops.VisualRevision;
                DrawCrops(system);
            }
            if (layout || fireRevision != host.World.Fire.Revision)
            {
                fireRevision = host.World.Fire.Revision;
                DrawFire();
            }
            if (!ReferenceEquals(fallingGround, ground))
            {
                if (fallingGround != null) fallingGround.ItemSettled -= OnGroundSettled;
                fallingGround = ground; groundFalls.Clear(); groundFallSeconds = 0;
                fallingGround.ItemSettled += OnGroundSettled;
            }
            groundFallSeconds += Time.deltaTime * host.SimulationSpeed;
            bool falling = groundFalls.Count > 0;
            for (int i = groundFalls.Count - 1; i >= 0; i--)
                if (groundFallSeconds - groundFalls[i].Began >= groundFalls[i].Duration) groundFalls.RemoveAt(i);
            if ((hasGround || groundMesh != null) && (falling || worldChanged || groundRevision != ground.Revision || looseRevision != host.World.IndividualItems.Revision || drawnCaravanRevision != caravanRevision))
            {
                groundRevision = ground.Revision; looseRevision = host.World.IndividualItems.Revision;
                drawnCaravanRevision = caravanRevision;
                DrawGround();
            }
            if (equipmentRevision != host.World.EquipmentQuery.Revision)
            {
                equipmentRevision = host.World.EquipmentQuery.Revision;
                constructionRevision = shopRevision = defenseRevision = -1;
                prisonerPoseRevision = -1;
            }
            var camera = host.WorldCamera;
            bool compact = host.World.Shops.Customers.Count > 0 && camera.orthographic &&
                mapping.CellToWorld.MultiplyVector(Vector3.up).magnitude * camera.pixelHeight < 48f * camera.orthographicSize;
            bool shopChanged = layout || shopRevision != host.World.Shops.Revision || compact != compactCustomers;
            if (shopChanged)
            {
                shopRevision = host.World.Shops.Revision;
                compactCustomers = compact;
                DrawCustomers();
            }
            bool siteLayoutChanged = worldChanged || constructionLayoutRevision != construction.LayoutRevision;
            constructionLayoutRevision = construction.LayoutRevision;
            // Transfers must update both ends in the same render, including cook/table handoffs.
            bool crewCargoChanged = !MatchesDrawnCrewCargo(construction.Workforce.WorkerSnapshots);
            // With workers present, the construction revision advances every step, including cashier poses.
            if ((hasConstruction || constructionMesh != null || crewCharacters != null) &&
                (layout || crewCargoChanged || deferredCrewFrame >= 0 || constructionRevision != construction.Revision))
            {
                if (!crewCargoChanged && !characterOrderChanged && deferredCrewFrame < 0 && constructionRevision >= 0 && !workerPoseLayoutChanged && constructionMesh != null &&
                    host.CanDeferWorkVisuals(construction.Revision) &&
                    (!(layout || siteLayoutChanged) || MatchesDrawnCrew(construction.Workforce.WorkerSnapshots)))
                {
                    // Site outlines are already current. Unrelated placement changes can share
                    // the existing one-render crew delay; beds, seats and fixtures stay immediate.
                    deferredCrewFrame = Time.frameCount;
#if DUNGEONSTORY_GRID_RENDERED_QA
                    DeferredCrewDraws++;
#endif
                }
                else
                {
                    constructionRevision = construction.Revision;
                    DrawConstruction();
#if DUNGEONSTORY_GRID_RENDERED_QA
                    if (deferredCrewFrame >= 0)
                    {
                        CrewDrawsAfterDeferral++;
                        if (Time.frameCount - deferredCrewFrame > 1) LateCrewDraws++;
                    }
#endif
                    deferredCrewFrame = -1;
                }
            }
            bool mealPoseChanged = false;
            double mealTime = host.World.Facilities.SimulatedSeconds;
            if (worldChanged || prisonerMealReadSeconds != mealTime)
            {
                prisonerMealReadSeconds = mealTime;
                bool eating = false;
                for (int i = 0; i < captivity.Prisoners.Count; i++)
                    if (captivity.Prisoners[i].IsEating) { eating = true; break; }
                mealPoseChanged = prisonerMealVisible || eating;
                prisonerMealVisible = eating;
            }
            if ((prisonersMesh != null || captiveCharacters != null || captivity.Prisoners.Count > 0) &&
                (worldChanged || prisonerPoseRevision != captivity.PoseRevision || mealPoseChanged))
            {
                prisonerPoseRevision = captivity.PoseRevision;
                DrawPrisoners(captivity);
            }
            if (defenseMesh != null || hostileCharacters != null || defense.ActiveCount > 0 || defense.LastVolleyCount > 0)
                // Facility placement does not change hostile geometry or its coordinate
                // system. Keep its existing one-render deferral on completion frames too.
                DrawDefense(defense, worldChanged || resuming,
                    !characterOrderChanged && host.CanDeferWorkVisuals(construction.Revision));
            if (shotEffects == null && host.Definition.WeaponEffects != null)
                shotEffects = new WeaponShotEffects(transform, host.Definition.WeaponEffects);
            shotEffects?.Refresh(host.World, WorldSites.Local, symbolToLocal, new Vector2(.5f, .5f),
                symbolToLocal.MultiplyVector(Vector3.up).magnitude * .6f, host.SimulationSpeed, host.WorldCamera, defense: true);
            pendingSymbolLayout |= layout;
            pendingSymbolRead |= shopChanged;
            if (!waterPresentation) waterPresentation = host.GetComponentInChildren<GridView>();
            facilitySprites.Refresh(system, symbolToLocal, host.World.Environment, host.World.Liquids, ItemArt, selectionTools?.SelectedFacilityId,
                waterPresentation?.Particles, host.World.Construction.Ground, waterPresentation?.Water);
            facilitySprites.RefreshConstruction(construction, symbolToLocal, ItemArt);
            if (!crewCargoChanged && !worldChanged && !resuming && deferredSymbolsFrame < 0 && host.CanDeferWorkVisuals(construction.Revision))
            {
                deferredSymbolsFrame = Time.frameCount;
#if DUNGEONSTORY_GRID_RENDERED_QA
                DeferredSymbolDraws++;
#endif
                return;
            }
#if DUNGEONSTORY_GRID_RENDERED_QA
            if (!worldChanged && !resuming && deferredSymbolsFrame >= 0 && Time.frameCount - deferredSymbolsFrame > 1) LateSymbolDraws++;
#endif
            deferredSymbolsFrame = -1;
            var changed = pendingSymbolLayout ? SymbolChange.Contents | SymbolChange.Cargo : SymbolChange.None;
            // A shelf may lose a displayed package to a shopper's hand before inventory changes.
            bool readAll = pendingSymbolLayout || pendingSymbolRead || indicatorStockRevision != system.StockAndSeatingRevision;
            indicatorStockRevision = system.StockAndSeatingRevision;
            if (readAll || indicatorOperationRevision != system.OperationRevision)
            {
#if DUNGEONSTORY_GRID_RENDERED_QA
                using var readTiming = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.FacilityInventory);
#endif
                indicatorOperationRevision = system.OperationRevision;
                animatedIndicators.Clear();
                foreach (var indicator in readAll ? indicators : continuousIndicators)
                {
                    changed |= indicator.Read(system, itemsInHands);
                    if (indicator.Animates) animatedIndicators.Add(indicator);
                }
            }
            else
                foreach (var indicator in animatedIndicators)
                    changed |= indicator.Animate(system.SecondsSinceLastStep, system.SimulatedSeconds);
            if ((changed & SymbolChange.Contents) != 0)
            {
#if DUNGEONSTORY_GRID_RENDERED_QA
                using var contentTiming = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.FacilityContents);
#endif
                ClearBatch();
                foreach (var indicator in indicators) DrawContents(indicator);
                Upload(contents);
            }
            if ((changed & SymbolChange.Cargo) != 0 && (conveyors.Count > 0 || beltCargo != null || beltProps != null))
            {
                beltProps ??= new ItemSpriteBatch(transform, "Belt item art");
                beltProps.Begin();
                ClearBatch();
                foreach (var conveyor in conveyors)
                    if (conveyor.Item != null) DrawBeltCargo(conveyor);
                if (beltCargo == null && ActiveVertexCount != 0)
                {
                    beltCargo = MakeMesh("World Grid Belt Cargo", out beltCargoObject);
                    beltCargo.MarkDynamic();
                }
                if (beltCargo != null) Upload(beltCargo);
                beltProps.End();
            }
            pendingSymbolLayout = pendingSymbolRead = false;
        }

        private bool ReadFurnishingVisualChanges(FacilitySystem system, bool worldChanged)
        {
            changedFurnishingIds.Clear();
            if (!worldChanged && furnishingVisualRevision == system.FurnishingRevision) return false;
            furnishingVisualRevision = system.FurnishingRevision;
            if (worldChanged) return false;
            // The layout snapshot list is cleared after upload. Installed attachments must
            // compare against the retained geometry, otherwise stock-only changes never draw.
            foreach (var pair in layoutGeometry)
            {
                var geometry = pair.Value;
                if (geometry.Attachments.Count > 0)
                {
                    var current = system.ReadAttachments(pair.Key);
                    if (current.Count != geometry.Attachments.Count) { changedFurnishingIds.Add(pair.Key); continue; }
                    for (int i = 0; i < current.Count; i++)
                        if (current[i].SlotId != geometry.Attachments[i].SlotId || current[i].AppliedItem != geometry.Attachments[i].AppliedItem)
                        { changedFurnishingIds.Add(pair.Key); break; }
                }
            }
            return changedFurnishingIds.Count > 0;
        }

        private void CaptureLayoutGeometry(FacilitySystem system, in FacilitySnapshot node)
        {
            layoutGeometry.TryGetValue(node.Id, out var previous);
            var entry = new LayoutGeometry(node, node.Definition.Furnishing?.Slots.Count > 0
                ? system.ReadAttachments(node.Id) : Array.Empty<FacilityAttachmentView>());
            if (previous != null && previous.Matches(node)) entry.Indicator = previous.Indicator;
            ClearBatch(withTriangles: true);
            recordingLayout = entry;
            try { DrawFacility(system, node); }
            finally { recordingLayout = null; }
            entry.Vertices = vertices.ToArray(); entry.Indices = indices.ToArray();
            entry.Min = boundsMin; entry.Max = boundsMax;
            layoutGeometry[node.Id] = entry;
            rebuiltLayoutIds.Add(node.Id);
        }

        private bool RebuildLayoutGeometry(FacilitySystem system, bool reset)
        {
            bool workerPoseChanged = reset;
            if (reset) layoutGeometry.Clear();
            layoutNodes.Clear(); liveLayoutIds.Clear(); dirtyLayoutIds.Clear(); changedLayoutIds.Clear(); rebuiltLayoutIds.Clear(); removedLayoutIds.Clear();
            fixtures.Clear();
            foreach (var id in changedFurnishingIds) dirtyLayoutIds.Add(id);
            foreach (var node in system.Snapshots)
            {
                layoutNodes.Add(node); liveLayoutIds.Add(node.Id);
                if (!layoutGeometry.TryGetValue(node.Id, out var entry) || !entry.Matches(node))
                {
                    changedLayoutIds.Add(node.Id); dirtyLayoutIds.Add(node.Id);
                    workerPoseChanged |= node.Definition.Seats > 0 || node.Definition.Interactions.Count > 0 ||
                        entry != null && entry.AffectsWorkerPose;
                }
            }
            foreach (var pair in layoutGeometry)
            {
                if (!liveLayoutIds.Contains(pair.Key))
                {
                    removedLayoutIds.Add(pair.Key);
                    workerPoseChanged |= pair.Value.AffectsWorkerPose;
                }
                if (!liveLayoutIds.Contains(pair.Key) || changedLayoutIds.Contains(pair.Key))
                    foreach (var neighbour in pair.Value.Neighbours) dirtyLayoutIds.Add(neighbour);
            }
            foreach (var id in removedLayoutIds) layoutGeometry.Remove(id);
            // Capture changed placements first to discover new connector endpoints.
            foreach (var node in layoutNodes)
                if (changedLayoutIds.Contains(node.Id))
                {
                    CaptureLayoutGeometry(system, node);
                    foreach (var neighbour in layoutGeometry[node.Id].Neighbours) dirtyLayoutIds.Add(neighbour);
                }
            foreach (var node in layoutNodes)
                if (dirtyLayoutIds.Contains(node.Id) && !rebuiltLayoutIds.Contains(node.Id)) CaptureLayoutGeometry(system, node);
            ClearBatch(withTriangles: true);
            foreach (var node in layoutNodes)
            {
                var entry = layoutGeometry[node.Id]; int offset = vertices.Count;
                vertices.AddRange(entry.Vertices);
                foreach (int index in entry.Indices) indices.Add(offset + index);
                if (entry.Vertices.Length == 0) continue;
                boundsMin = Vector3.Min(boundsMin, entry.Min); boundsMax = Vector3.Max(boundsMax, entry.Max);
            }
            return workerPoseChanged;
        }

#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
        private void ValidateLayoutGeometry(FacilitySystem system)
        {
            var cachedVertices = vertices.ToArray(); var cachedIndices = indices.ToArray();
            ClearBatch(withTriangles: true);
            foreach (var node in layoutNodes) DrawFacility(system, node);
            if (vertices.Count != cachedVertices.Length || indices.Count != cachedIndices.Length)
                throw new InvalidOperationException("Facility layout cache changed geometry counts.");
            for (int i = 0; i < vertices.Count; i++)
                if (!vertices[i].Equals(cachedVertices[i])) throw new InvalidOperationException("Facility layout cache changed a vertex at " + i);
            for (int i = 0; i < indices.Count; i++)
                if (indices[i] != cachedIndices[i]) throw new InvalidOperationException("Facility layout cache changed a triangle at " + i);
            Debug.Log("FACILITY_LAYOUT_CACHE=PASS nodes=" + layoutNodes.Count + " rebuilt=" + rebuiltLayoutIds.Count);
        }
#endif

        private void DrawFire()
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var fireTiming = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.FireDrawing);
#endif
            ClearBatch();
            // Pixel-snapped flickering pixel-art flame cluster (replaces the old 3-rectangle placeholder!)
            const float px = 1f / 20f;
            float anim = Time.unscaledTime * 8.5f;
            var colRim = new Color32(142, 26, 18, 240);
            var colOuter = new Color32(224, 74, 24, 250);
            var colMid = new Color32(252, 152, 34, 255);
            var colCore = new Color32(255, 236, 134, 255);
            for (int i = 0; i < host.World.Fire.BurningCount; i++)
            {
                var flame = host.World.Fire.ReadBurningAt(i);
                float intensity = Mathf.Clamp((float)flame.Intensity, 0.35f, 1.5f);
                float seed = flame.Cell.X * 13.7f + flame.Cell.Y * 29.3f;
                float phase = anim + seed;
                float bx = flame.Cell.X + 0.5f;
                float by = flame.Cell.Y + 0.06f;

                // 3 tapered licking pixel tongues (left, center-tall, right)
                for (int t = -1; t <= 1; t++)
                {
                    float sway = Mathf.Round(Mathf.Sin(phase * (t == 0 ? 1.15f : 1.45f) + t * 2.1f) * 1.1f) * px;
                    float hScale = (t == 0 ? 1.0f : 0.72f) * (0.78f + 0.28f * intensity) * (0.88f + 0.16f * Mathf.Cos(phase * 1.7f + t));
                    float tx = bx + t * (2.6f * px);
                    int rows = Mathf.Clamp(Mathf.RoundToInt(9f * hScale), 4, 11);
                    for (int r = 0; r < rows; r++)
                    {
                        float frac = r / (float)rows;
                        float drift = sway * frac * frac;
                        int halfW = r == 0 ? 2 : (frac < 0.45f ? 2 : (frac < 0.78f ? 1 : 0));
                        float wy = by + (r + 0.5f) * px;
                        float cx = tx + drift;
                        // Outer silhouette pixel row
                        Box(new Vector2(cx, wy), Vector2.right * ((halfW + 0.5f) * px), Vector2.up * (0.5f * px),
                            r == 0 || frac > 0.80f ? colRim : colOuter, 0.190f);
                        // Bright inner orange/gold flame tongue
                        if (halfW >= 1 && frac < 0.76f)
                            Box(new Vector2(cx, wy), Vector2.right * (halfW * px * 0.75f), Vector2.up * (0.5f * px),
                                frac < 0.38f ? colCore : colMid, 0.192f);
                    }
                }

                // 2 tiny rising pixel ember sparks drifting upward above the flames
                for (int e = 0; e < 2; e++)
                {
                    float ef = Mathf.Repeat(phase * 0.22f + e * 0.53f, 1f);
                    float ex = bx + Mathf.Round((Mathf.Sin(phase * 0.9f + e * 3.1f) * 3.2f + (e == 0 ? -1.5f : 1.5f))) * px;
                    float ey = by + (4f + Mathf.Floor(ef * 11f)) * px;
                    byte ea = (byte)(255 * (1f - ef));
                    Box(new Vector2(ex, ey), Vector2.right * (0.5f * px), Vector2.up * (0.5f * px),
                        new Color32(255, (byte)(190 - 70 * ef), 64, ea), 0.193f);
                }
            }
            if (host.World.Fire.BurningCount > 0) foreach (int index in sprinklerIndices)
            {
                var node = host.World.Facilities.Snapshots[index];
                if (!node.SprinklerSprayTarget.HasValue || host.World.Fire.BurningCount == 0) continue;
                var from = new Vector2(node.Cell.X + .5f, node.Cell.Y + .8f);
                var to = new Vector2(node.SprinklerSprayTarget.Value.X + .5f, node.SprinklerSprayTarget.Value.Y + .5f);
                for (int dot = 1; dot <= 5; dot++)
                    Box(Vector2.Lerp(from, to, dot / 6f), Vector2.right * .055f, Vector2.up * .07f, new Color32(95, 213, 255, 255), .195f);
            }
            if (ActiveVertexCount == 0) { HideGeometry(fireMesh); return; }
            if (fireMesh == null) { fireMesh = MakeMesh("World Fire", out fireObject); fireMesh.MarkDynamic(); }
            Upload(fireMesh);
        }

        private void DrawDefense(DefenseSystem defense, bool worldChanged, bool mayDefer)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var allocationScope = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.DefenseDrawing);
#endif
            if (!worldChanged && defenseRevision == defense.Revision) return;
            // Admission registers bodies/equipment on the main thread. Prepare their
            // picture on the next render rather than adding both costs to that frame.
            // Removals and world/coordinate changes still publish immediately.
            bool arrivals = defense.ActiveCount > DrawnInvaderCount;
            if (!worldChanged && deferredDefenseFrame < 0 &&
                (arrivals || defenseRevision >= 0 && defense.ActiveCount == DrawnInvaderCount && mayDefer))
            {
                deferredDefenseFrame = Time.frameCount;
#if DUNGEONSTORY_GRID_RENDERED_QA
                DeferredDefenseDraws++;
#endif
                return;
            }
#if DUNGEONSTORY_GRID_RENDERED_QA
            if (deferredDefenseFrame >= 0)
            {
                DefenseDrawsAfterDeferral++;
                if (Time.frameCount - deferredDefenseFrame > 1) LateDefenseDraws++;
            }
#endif
            deferredDefenseFrame = -1;
            using var figures = BeginCharacters(ref hostileCharacters);
            ClearBatch();
            for (int i = 0; i < defense.ActiveCount; i++)
            {
                var invader = defense.ReadInvader(i);
                BeginCharacter(invader.CharacterId, characterCounts.crew + characterCounts.visitors + i);
                characterPoseSpeed=(float)invader.WalkingCellsPerSecond;
                float floorY = invader.Y + (IsForcedMoving(invader.CharacterId) ? 0 : WalkingOffset(invader.X - invader.ArrivalOffsetX, invader.Y));
                var center = new Vector2(invader.X + .5f, floorY + .5f);
                var bodyColor = invader.Activity == RaidActivity.Retreating ? new Color32(184, 112, 205, 255) : Invader;
                if (invader.IsDowned)
                    DrawProneActor(center + Vector2.down * .18f, bodyColor);
                else
                {
                    center.y = floorY + GridActorSymbols.StandingHeight;
                    GridActorSymbols.Guard(this, center, bodyColor, invader.FacingX);
                    if (!UsesCharacterSprites && invader.Activity == RaidActivity.Working)
                        Strip(center + new Vector2(.08f, -.03f), center + new Vector2(.23f, .13f), .043f, Tracer, .142f);
                }
                if (!invader.IsDowned && defense.TryReadSiegeDelivery(invader.CharacterId, out var delivery))
                    DrawCarriedItem(center, invader.FacingX, ItemArt(delivery.Item), delivery.Units);
                else if (invader.CargoUnits > 0)
                    DrawCarriedItem(center, invader.FacingX, ItemArt(invader.CargoItem), invader.CargoUnits);
                if (invader.Readiness < 1)
                {
                    float fraction = (float)invader.Readiness;
                    var bar = center + Vector2.up * .24f;
                    Box(bar, Vector2.right * .16f, Vector2.up * .025f, Housing, .142f);
                    Box(bar - Vector2.right * (.16f * (1 - fraction)),
                        Vector2.right * (.16f * fraction), Vector2.up * .025f, Invader, .143f);
                }
            }
            if (defenseMesh == null)
            {
                defenseMesh = MakeMesh("World Grid Defense", out defenseObject);
                defenseMesh.MarkDynamic();
            }
            Upload(defenseMesh);
            defenseRevision = defense.Revision;
            DrawnInvaderCount = defense.ActiveCount;
        }

        private void DrawCrops(FacilitySystem system)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var cropTiming = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.CropDrawing);
#endif
            ClearBatch();
            cropsMesh ??= MakeMesh("Growing crops", out cropsObject);
            cropSprites ??= new ItemSpriteBatch(cropsObject.transform,"Crop stage atlas");
            cropSprites.Begin();
            foreach (var facility in system.Snapshots)
                foreach (var site in host.World.Crops.Definitions)
                {
                    if (site.FacilityDefinition != facility.Definition.Id) continue;
                    foreach (var slot in site.Slots)
                    {
                        if (!host.World.Crops.TryRead(facility.Id, slot.Key, out var plot) || plot.GrowingCrop == null) continue;
                        var content = host.Definition.Content;
                        if (content == null || !content.TryReadCropVisual(plot.GrowingCrop, plot.Stage, out var art, out var size))
                        {
                            if (missingCropArt.Add(plot.GrowingCrop + "/" + plot.Stage)) Debug.LogWarning("Missing crop-stage art: " + plot.GrowingCrop + "/" + plot.Stage);
                            continue;
                        }
                        var bottom = new Vector2(plot.Cell.X + .5f, plot.Cell.Y + .08f);
                        if (art.GroundSprite)
                        {
                            float pixels = art.GroundPixelsPerCell;
                            var root = facilitySprites.CropRootPosition(facility.Definition.Id, plot.Cell);
                            root = new Vector2(Mathf.Round(root.x*pixels),Mathf.Round(root.y*pixels))/pixels;
                            cropSprites.Add(art.GroundSprite,root,1/pixels,.13f,Color.white,symbolToLocal);
                            continue;
                        }
                        Box(bottom + new Vector2(0, size.y * .45f), new Vector2(size.x * .06f, 0), new Vector2(0, size.y * .45f), art.Accent, .13f);
                        Box(bottom + new Vector2(-size.x * .2f, size.y * .45f), new Vector2(size.x * .2f, size.y * .12f), new Vector2(-size.x * .06f, size.y * .1f), art.Color, .14f);
                        Box(bottom + new Vector2(size.x * .2f, size.y * .62f), new Vector2(size.x * .2f, -size.y * .12f), new Vector2(size.x * .06f, size.y * .1f), art.Color, .14f);
                        Box(bottom + new Vector2(0, size.y * .86f), new Vector2(size.x * .18f, 0), new Vector2(0, size.y * .14f), art.Color, .15f);
                    }
                }
            Upload(cropsMesh);
            cropSprites.End();
        }

        private void DrawGround()
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var allocationScope = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.GroundDrawing);
#endif
            var ground = host.World.Construction.Ground;
            groundProps ??= new ItemSpriteBatch(transform, "Ground item art");
            groundProps.Begin();
            harvestView ??= new GroundHarvestView(transform, host.Definition.Appearance);
            harvestView.Begin(symbolToLocal, host.World.Facilities.SimulatedSeconds);
            huntingView ??= new HuntingView(transform);
            huntingView.Begin();
            ClearBatch();
            for (int i = 0; i < ground.NodeSnapshots.Count; i++)
            {
                var node = ground.NodeSnapshots[i];
                var center = new Vector2(node.Cell.X + .5f, node.Cell.Y + .53f);
                var (appearance, mineral) = HarvestArt(node);
                var color = appearance ? appearance.Color : Foliage;
                var accent = appearance ? appearance.Accent : Foliage;
                bool terrainBackgroundPresent = node.ExcavatesTerrain && host.World.Grid.TryGetCell(node.Cell, out var groundCell) && groundCell.IsNaturalTerrain;
                if (node.Roams && appearance && appearance.GroundSprite)
                {
                    var previous = node.MovedAt < 0 ? node.Cell : node.PreviousCell;
                    float Foot(CellCoord cell)
                    {
                        if (!node.Swims) return WalkingOffset(cell.X, cell.Y);
                        // A rendered liquid column is shifted down by the artwork's floor depth.
                        // Use the same band as the water mesh, without the shore walking offset.
                        var art = walkingArt ??= WorldSiteArtSO.Resolve(host.Definition.Appearance);
                        float offset = art.FloorWalkOffset * host.Coordinates.CellWidth / host.Coordinates.CellHeight;
                        return offset + (Mathf.Clamp01(host.World.Liquids.DepthAt(cell)) - appearance.GroundHeight) * .5f;
                    }
                    harvestView.DrawWildlife(node.Cell.X, node.Cell.Y, previous.X, previous.Y, node.MovedAt,
                        appearance, Foot(node.Cell), Foot(previous), node.Swims, node.SwimDuration, node.PreviousHeading, node.Wildlife);
                    var origin = node.Wildlife.Origin;
                    var aim = node.Wildlife.Aim;
                    huntingView.Add(node, appearance, new Vector2(aim.X + .5f, aim.Y + (node.Swims ? Foot(aim) + appearance.GroundHeight * .5f : WalkingOffset(aim.X, aim.Y) + appearance.GroundHeight * .5f)),
                        new Vector2(origin.X + .5f, origin.Y + WalkingOffset(origin.X, origin.Y)));
                }
                else if (mineral || appearance && (appearance.GroundSprite || appearance.GroundTreeVariantCount > 0 || node.ExcavatesTerrain))
                {
                    harvestView.Draw(node.Cell.X, node.Cell.Y, appearance, mineral, node.ExcavatesTerrain,
                        !host.World.Grid.TryGetCell(new CellCoord(node.Cell.X, node.Cell.Y + 1), out var above) || above.Area == CellArea.Exterior, terrainBackgroundPresent, WalkingOffset(node.Cell.X, node.Cell.Y));
                    if (node.ExcavatesTerrain && !mineral && !appearance.GroundSprite && !terrainBackgroundPresent)
                    {
                        Strip(center - new Vector2(.30f,.18f), center + new Vector2(.02f,.08f), .04f, accent, .122f);
                        Strip(center + new Vector2(.08f,-.12f), center + new Vector2(.31f,.15f), .03f, accent, .122f);
                    }
                }
                else if (node.ExcavatesTerrain)
                {
                    if (!terrainBackgroundPresent)
                    {
                        var terrainCenter = new Vector2(node.Cell.X + .5f, node.Cell.Y + .5f);
                        Box(terrainCenter, Vector2.right * .5f, Vector2.up * .5f, color, .121f);
                        Strip(terrainCenter - new Vector2(.36f, .16f), terrainCenter + new Vector2(.27f, .20f), .037f, accent, .122f);
                    }
                }
                else if (appearance && appearance.Shape == WorldSymbolShape.Tree)
                {
                    Box(center - Vector2.up * .06f, Vector2.right * .058f, Vector2.up * .19f, color, .120f);
                    Box(center + Vector2.up * .12f, new Vector2(.19f, .17f), new Vector2(-.19f, .17f), accent, .121f);
                }
                else if (appearance && appearance.Shape == WorldSymbolShape.Rock)
                {
                    Box(center, new Vector2(.23f, .09f), new Vector2(-.06f, .16f), color, .121f);
                    Strip(center - new Vector2(.21f, .02f), center + new Vector2(.12f, .10f), .037f, accent, .122f);
                }
                else
                    Box(center, new Vector2(.14f, .12f), new Vector2(-.14f, .12f), color, .121f);
                if (node.OrderedUnits > 0)
                {
                    var flag = center + new Vector2(.24f, .19f);
                    Box(flag, Vector2.right * .021f, Vector2.up * .13f, Housing, .124f);
                    Box(flag + new Vector2(.055f, .07f), Vector2.right * .07f, Vector2.up * .046f, Power, .125f);
                }
            }
            harvestView.End();
            for (int i = 0; i < ground.PileSnapshots.Count; i++)
            {
                var pile = ground.PileSnapshots[i];
                var appearance = ItemArt(pile.Item);
                int count = pile.Inventory.Count(pile.Item);
                if (count <= 0) continue;
                var floor = new Vector2(pile.Cell.X + .5f, pile.Cell.Y + WalkingOffset(pile.Cell.X, pile.Cell.Y));
                int remaining = count;
                foreach (var fall in groundFalls)
                {
                    if (!fall.To.Equals(pile.Cell) || fall.Item != pile.Item || remaining <= 0) continue;
                    int units = Math.Min(remaining, fall.Units); remaining -= units;
                    float progress = Mathf.Clamp01((float)((groundFallSeconds - fall.Began) / fall.Duration));
                    float startY = fall.From.Y + WalkingOffset(fall.From.X, fall.From.Y);
                    var fallingFloor = new Vector2(floor.x, Mathf.Lerp(startY, floor.y, progress * progress));
                    GroundSprite(groundProps, appearance && appearance.GroundSprite ? appearance.GroundSprite : ItemSprite(appearance, units), fallingFloor, .127f);
                }
                if (remaining > 0)
                    GroundSprite(groundProps, appearance && appearance.GroundSprite ? appearance.GroundSprite : ItemSprite(appearance, remaining), floor, .127f);
            }
            host.World.IndividualItems.Collect(null, looseItems);
            foreach (var item in looseItems)
                if (ItemInstances.TryReadLooseLocation(item.Container, out var site, out int x, out int y) && site == WorldSites.Local)
                {
                    var art=ItemArt(item.Item);
                    GroundSprite(groundProps,art && art.GroundSprite ? art.GroundSprite : ItemSprite(art,1),new Vector2(x+.5f,y+WalkingOffset(x,y)),.127f);
                }
            caravanVisits.Clear(); host.World.Trade.CollectVisits(caravanVisits);
            foreach (var caravan in caravanVisits) if (caravan.IsVisiting) DrawCaravan(caravan.Entrance);
            if (groundMesh == null) groundMesh = MakeMesh("World Grid Ground Resources", out groundObject);
            Upload(groundMesh);
            groundProps.End();
        }

        private void DrawCaravan(CellCoord cell)
        {
            GroundSprite(groundProps, PropArt.Read(WorldPropKind.Cart),
                new Vector2(cell.X+.5f,cell.Y+WalkingOffset(cell.X,cell.Y)), .128f);
        }

        private bool MatchesDrawnCrew(IReadOnlyList<ConstructionWorkerSnapshot> workers)
        {
            if (workers.Count != drawnCrewIds.Count) return false;
            for (int i = 0; i < workers.Count; i++)
                if (workers[i].Id != drawnCrewIds[i]) return false;
            return true;
        }

        private bool MatchesDrawnCrewCargo(IReadOnlyList<ConstructionWorkerSnapshot> workers)
        {
            if (workers.Count != drawnCrewCargo.Count || workers.Count != drawnCrewIds.Count) return false;
            for (int i = 0; i < workers.Count; i++)
            {
                var worker = workers[i];
                if (worker.Id != drawnCrewIds[i]) return false;
                var previous = drawnCrewCargo[i];
                if (worker.Bag.Revision != previous.bagRevision) return false;
                bool cookDuty = host.World.Shops.TryReadCookDuty(worker.Id, out bool carryingMeal);
                if (cookDuty != previous.cookDuty || carryingMeal != previous.carryingMeal) return false;
            }
            return true;
        }

        private void DrawConstruction()
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var allocationScope = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.CrewDrawing);
#endif
            using var figures = BeginCharacters(ref crewCharacters);
            facilitySprites.BeginOccupants();
            ClearBatch();
            var jobs = host.World.Construction;
            var workers = jobs.Workforce.WorkerSnapshots;
            var residents = host.World.Residents;
            bool hasConversations = residents.ConversationSpeakerIds.Count > 0;
            conversationHeads.Clear();
            bankOperators.Clear();
            foreach (var id in fishingFixtures)
                if (host.World.Facilities.TryReadProductionBank(id, out var bank, out var assigned) && assigned != null &&
                    jobs.Ground.TryReadBankWater(bank, out var water))
                    bankOperators[bank] = (assigned, Math.Sign(water.X - bank.X));
            drawnCrewIds.Clear();
            drawnCrewCargo.Clear();
            for (int i = 0; i < workers.Count; i++)
            {
                var worker = workers[i];
                drawnCrewIds.Add(worker.Id);
                bool cookDuty = host.World.Shops.TryReadCookDuty(worker.Id, out bool carryingMeal);
                drawnCrewCargo.Add((worker.Bag.Revision, cookDuty, carryingMeal));
                BeginCharacter(worker.Id, i);
                ObserveStairPassage(worker.Cell, worker.NextCell, worker.TravelFraction);
                var ageAutonomy = ReadAgeAutonomy(worker);
                characterScale = AgeScale(ageAutonomy);
                var position = WorkerPosePosition(worker, i, out bool held, out var playRole, out int facing, out float walkingOffset);
                var logicalPosition=WorkerPosition(worker,1,held,ageAutonomy);
                logicalPosition.y+=walkingOffset;
                characterMotionAnchor=worker.WalkingCellsPerSecond>0 && !worker.IsCarried ? logicalPosition : null;
                ObserveLedgeLanding(worker.Cell,worker.NextCell,worker.TravelFraction,worker.TravelLift);
                characterPoseSpeed=(float)worker.WalkingCellsPerSecond;
                int firstQuad = quadCount;
                var pivot = DrawConstructionWorker(worker, position, held, playRole, facing, ageAutonomy);
                if (ageAutonomy != ResidentAutonomy.All)
                {
                    float size = AgeScale(ageAutonomy);
                    if (size < 1)
                        for (int q = firstQuad; q < quadCount; q++)
                            quads[q] = quads[q].ScaledAbout(pivot, size);
                }
                if (hasConversations && residents.TryGetConversation(worker.Id, out _, out _))
                {
                    // The silhouette includes the actor's authored crest, horns and current pose.
                    if (firstQuad >= quadCount)
                    {
                        conversationHeads[worker.Id] = mapping.CellToWorld.MultiplyPoint3x4(new Vector3(pivot.x, pivot.y + .32f * characterScale, 0));
                        continue;
                    }
                    var top = quads[firstQuad];
                    for (int q = firstQuad + 1; q < quadCount; q++)
                        if (quads[q].Top > top.Top) top = quads[q];
                    conversationHeads[worker.Id] = mapping.CellToWorld.MultiplyPoint3x4(new Vector3(pivot.x, top.Top, 0)) -
                        mapping.Normal * top.Depth;
                }
            }
            facilitySprites.EndOccupants();
            if (ActiveVertexCount == 0)
            {
                HideGeometry(constructionMesh);
                return;
            }
            if (constructionMesh == null)
            {
                constructionMesh = MakeMesh("World Grid Construction", out constructionObject);
                constructionMesh.MarkDynamic();
            }
            Upload(constructionMesh);
        }

        internal bool TryGetConversationHead(string worker, out Vector3 worldPoint)
        {
            worldPoint = default;
            return host.HomePresentationVisible && !homePresentationSuspended &&
                ReferenceEquals(drawn, host.World.Facilities) && conversationHeads.TryGetValue(worker, out worldPoint);
        }

        private ResidentAutonomy ReadAgeAutonomy(in ConstructionWorkerSnapshot worker) =>
            host != null && host.World != null && host.World.Bodies.TryReadAge(worker.Id, out var age)
                ? age.Autonomy
                : ResidentAutonomy.All;

        private static float AgeScale(ResidentAutonomy ageAutonomy) =>
            (ageAutonomy & ResidentAutonomy.Move) == 0 ? .55f :
            (ageAutonomy & ResidentAutonomy.Sleep) == 0 ? .70f :
            (ageAutonomy & ResidentAutonomy.Work) == 0 ? .84f : 1f;

        private Vector2 DrawConstructionWorker(in ConstructionWorkerSnapshot worker, Vector2 c, bool held,
            ResidentPlayRole playRole, int facing, ResidentAutonomy ageAutonomy)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var allocationScope = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.CrewWorkerVisual);
#endif
            GridInteractionArt.MemberLook? form;
#if DUNGEONSTORY_GRID_RENDERED_QA
            using (new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.CrewMemberLook))
#endif
                form = GridInteractionArt.MemberLook.ForWorker(host.World, worker.Id);
            if (!held && !worker.NextCell.HasValue && !IsForcedMoving(worker.Id) && huntingView != null && huntingView.TryReadFacing(worker.Id, out int huntingFacing))
            {
                characterFeetPlanted = true;
                GridActorSymbols.Resident(this, c, Water, huntingFacing);
                huntingView.SetHand(worker.Id, c, TryReadDisplayedHand(out var huntingHand) ? huntingHand : c + new Vector2(.22f * huntingFacing, .35f));
                return c;
            }
            // Use the fixture's existing depth interval. The operator stands behind the mounted rod.
            if (!held && !worker.NextCell.HasValue && bankOperators.TryGetValue(worker.Cell, out var angler) &&
                worker.Id == angler.worker && !IsForcedMoving(worker.Id))
            {
                characterFeetPlanted = true;
                GridActorSymbols.Resident(this, c, Water, angler.facing, insideFixture: true);
                return c;
            }
            if (!held && worker.Stage == ConstructionWorkerStage.InstallingAccess && !IsForcedMoving(worker.Id) &&
                host.World.Construction.Workforce.TryReadAccessInstallation(worker.Id, out var landing, out float installationProgress))
            {
                facing = landing.X < worker.Cell.X ? -1 : 1;
                float floor = walkingArt.FloorWalkOffset * host.Coordinates.CellWidth / host.Coordinates.CellHeight;
                var start = new Vector2(worker.Cell.X + .5f, worker.Cell.Y + floor);
                var end = new Vector2(landing.X + .5f, landing.Y + floor);
                var installation = new FieldInstallationArt(this, start, end, facing, installationProgress);
                // Use the existing whole sprite, keeping the offset local to this drawing pass.
                characterFeetPlanted = true;
                c += installation.WorkerOffset();
                GridActorSymbols.Resident(this, c, Water, facing);
                installation.Draw(TryReadDisplayedHand(out var hand) ? hand : c + new Vector2(.28f * facing, .39f));
                return c;
            }
            if (playRole != ResidentPlayRole.None)
            {
                interactionArt.DrawPlay(c, facing, playRole, worker.TravelFraction, form);
                return c;
            }
            if (!held && TryGetInteractionPose(worker, c, out var pose))
            {
                if (pose.Fixture.Authored && pose.Fixture.Kind == FacilityInteractionKind.Bed && pose.Blend > .7f)
                    facilitySprites.AddOccupant(pose.Fixture.Id);
                interactionArt.DrawWorker(pose, worker, form);
                return pose.Position;
            }
            if (!held && TryReadDiningPlace(out var mealSeat,out var mealDish,out _,out var mealPhase,out var mealProgress))
                return interactionArt.DrawResidentDiner(mealSeat,mealDish,mealPhase,mealProgress,form);
            if (!held && host.World.Shops.IsCarryingResidentMeal(worker.Id))
                return interactionArt.DrawCook(c, worker, true, form);
            if (!held && !worker.NextCell.HasValue && host.World.Customs.TryReadPractice(worker.Id, out var practice))
            {
                interactionArt.DrawDiningCustom(c, facing, practice.Elapsed, form);
                return c;
            }
            if (host.World.Shops.TryReadResidentMeal(worker.Id, out var diningTable, out var phase, out float progress) &&
                phase is ShopPhase.Eating or ShopPhase.AwaitingMeal && host.World.Facilities.TryGetServiceSnapshot(diningTable, out var table))
            {
                return interactionArt.DrawResidentDiner(c, Center(table), phase, progress, form);
            }
            if (host.World.Shops.TryReadCookDuty(worker.Id, out bool carryingMeal))
            {
                return interactionArt.DrawCook(c, worker, carryingMeal, form);
            }
            if (form.HasValue) interactionArt.DrawTransformedWorker(c, worker, form.Value);
            else if ((ageAutonomy & ResidentAutonomy.Move) == 0)
            {
                Vector2 right = held ? new Vector2(.80f, -.60f) : Vector2.right;
                Vector2 up = new(-right.y, right.x);
                float depth = held ? .153f : .135f;
                if (!((ICharacterSymbolCanvas)this).TryDrawCharacter(c, right, up))
                {
                    Box(c, right * .105f, up * .118f, Water, depth);
                    Strip(c - right * .084f + up * .055f, c + right * .077f - up * .045f, .031f, Mark, depth + .001f);
                    Box(c + up * .13f, right * .076f, up * .070f, new Color32(242, 185, 143, 255), depth + .001f);
                }
            }
            else
            {
                GridActorSymbols.Resident(this, c, worker.Paused ? Conveyor : Water, facing);
            }
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var cargoAllocationScope = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.CrewCargo);
#endif
            if (worker.Stage == ConstructionWorkerStage.Harvesting && huntingView != null &&
                huntingView.IsHunter(worker.Id)) return c;
            bool carryingEquipment = host.World.EquipmentQuery.TryReadTask(worker.Id, out var equipmentTask) &&
                (equipmentTask.Source == equipmentTask.Destination || equipmentTask.Kind == DungeonStory.World.Equipment.EquipmentTaskKind.Return &&
                    host.World.IndividualItems.TryRead(equipmentTask.Instance, out var returningGear) &&
                    returningGear.Container == DungeonStory.World.Inventory.IndividualContainerKey.Character(worker.Id));
            if (worker.Bag.CountedTotal > 0)
            {
                bool groundContact = !worker.IsCarried && worker.TravelLift <= 0;
                float wetness = groundContact && host.World.Liquids != null ? Mathf.Clamp01(host.World.Liquids.DepthAt(worker.Cell) * 3) : 0;
                if (groundContact && waterPresentation?.Water != null)
                    wetness = Mathf.Max(wetness, waterPresentation.Water.SurfaceWetnessAt(worker.Cell));
                int kinds = Math.Min(3, worker.Bag.StackCount);
                for (int i = 0; i < kinds; i++)
                {
                    var stack = worker.Bag.GetStack(i);
                    var offset = kinds > 1 ? new Vector2((i - (kinds - 1) * .5f) * .15f * facing, -.035f * i) : Vector2.zero;
                    DrawCarriedItem(c, facing, ItemArt(stack.Item), stack.Count,
                        worker.Bag.SpoiledCount(stack.Item), offset, kinds > 1 ? .65f : 1, wetness);
                }
            }
            else if (worker.CarriedIndividualUnits > 0)
                DrawCarriedItem(c, facing, ItemArt(worker.CarriedIndividualItem), worker.CarriedIndividualUnits);
            else if (carryingEquipment)
                DrawCarriedItem(c, facing, host.World.IndividualItems.TryRead(equipmentTask.Instance, out var carriedEquipment) ? ItemArt(carriedEquipment.Item) : null);
            else if (!UsesCharacterSprites && (worker.Stage == ConstructionWorkerStage.Building || worker.Stage == ConstructionWorkerStage.Harvesting) && !worker.Paused)
                Strip(c + new Vector2(.065f, .01f), c + new Vector2(.18f, .15f), .045f, Power, .151f);
            return c;
        }

        internal bool TryReadDisplayedHand(out Vector2 position)
        {
            position = default;
            return activeCharacters != null &&
                activeCharacters.TryReadCarriedItemPosition(drawingCharacter, out position);
        }

        internal bool TryReadDisplayedMouth(out Vector2 position)
        {
            position = default;
            return activeCharacters != null && activeCharacters.TryReadMouthPosition(drawingCharacter, out position);
        }

        private void DrawCarriedItem(Vector2 position, int facing, WorldSymbolProfileSO appearance, int count = 1, int spoiled = 0, Vector2 offset = default, float scale = 1, float wetness = 0)
        {
            if (count <= 0) return;
            var center = position + new Vector2(.23f * facing, -.015f);
            if (TryReadDisplayedHand(out var carriedPoint)) center = carriedPoint;
            center += offset;
            if (activeCharacters == null || drawingCharacter == null) return;
            var sprite = ItemSprite(appearance, count);
            var tint = Color32.Lerp(Color.white, new Color32(122,117,82,255), spoiled/(float)Math.Max(1,count)*.55f);
            tint = Color32.Lerp(tint,new Color32(181,195,202,255),Mathf.Clamp01(wetness)*.2f);
            activeCharacters.DrawCarriedItem(drawingCharacter,sprite,center,CharacterDepth(.154f),scale,tint);
        }

        private void DrawPrisoners(Captivity captivity)
        {
            using var figures = BeginCharacters(ref captiveCharacters);
            if (captivity.Prisoners.Count == 0)
            {
                HideGeometry(prisonersMesh);
                return;
            }
            ClearBatch();
            for (int i = 0; i < captivity.Prisoners.Count; i++)
            {
                var prisoner = captivity.Prisoners[i];
                BeginCharacter(prisoner.CharacterId, characterCounts.crew + characterCounts.visitors + characterCounts.hostiles + i);
                var c = GetDisplayedPrisonerPosition(prisoner, i);
                if (prisoner.IsDowned)
                {
                    DrawProneActor(c, Invader);
                    if (!UsesCharacterSprites)
                        Strip(c + new Vector2(-.04f, -.055f), c + new Vector2(.025f, .055f), .033f, Housing, .143f);
                    continue;
                }
                if (prisoner.IsEating && prisoner.IsConscious) interactionArt.DrawCaptiveMeal(c, prisoner.MealElapsed, Invader);
                else GridActorSymbols.Resident(this, c, Invader);
                if (!UsesCharacterSprites)
                    Strip(c + new Vector2(-.06f, .035f), c + new Vector2(.06f, -.02f), .035f, Housing, .137f);
            }
            if (prisonersMesh == null)
            {
                prisonersMesh = MakeMesh("World Grid Prisoners", out prisonersObject);
                prisonersMesh.MarkDynamic();
            }
            Upload(prisonersMesh);
        }

        private void DrawProneActor(Vector2 c, Color32 color)
        {
            GridActorSymbols.Prone(this, c, color);
        }

        internal static Vector2 PrisonerPosition(CaptiveView prisoner, int index)
        {
            var center = new Vector2(prisoner.X + .5f, prisoner.Y + .5f);
            if (prisoner.IsCarried) return new Vector2(center.x - .045f, prisoner.Y + GridActorSymbols.StandingHeight + .17f);
            center.x += prisoner.EscortTogether ? .33f : (index % 3 - 1) * .12f;
            if (prisoner.IsDowned) center.y -= .18f;
            else center.y = prisoner.Y + GridActorSymbols.StandingHeight;
            return center;
        }

        internal Vector2 GetDisplayedPrisonerPosition(CaptiveView prisoner, int index) =>
            PrisonerPosition(prisoner, index) + Vector2.up * WalkingOffset(prisoner.X, prisoner.Y);

        internal static Vector2 WorkerPosition(ConstructionWorkerSnapshot worker, int index, bool held = false,
            ResidentAutonomy? ageAutonomyOverride = null)
        {
            var ageAutonomy = ageAutonomyOverride ?? worker.Autonomy;
            float scale = AgeScale(ageAutonomy);
            var position = new Vector2(worker.Cell.X + .5f, worker.Cell.Y + GridActorSymbols.StandingHeight * (held ? 1 : scale));
            // A carried worker already follows the guardian's exact cell and stride.
            if (held) position += new Vector2(.13f, .09f);
            else
            {
                if (!worker.Escorting) position.x += (index % 3 - 1) * .11f;
                if ((ageAutonomy & ResidentAutonomy.Move) == 0) position.x += .15f;
            }
            if (worker.NextCell is CellCoord next)
                position += new Vector2(next.X - worker.Cell.X, next.Y - worker.Cell.Y) * worker.TravelFraction;
            position.y += worker.TravelLift;
            return position;
        }

        private Vector2 WorkerPosePosition(in ConstructionWorkerSnapshot worker, int index, out bool held,
            out ResidentPlayRole playRole, out int facing, out float walkingOffset)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var allocationScope = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.CrewPose);
#endif
            var ageAutonomy = ReadAgeAutonomy(worker);
            held = (ageAutonomy & ResidentAutonomy.Move) == 0 && worker.IsCarried;
            facing = worker.NextCell.HasValue && worker.NextCell.Value.X < worker.Cell.X ? -1 : 1;
            playRole = IsForcedMoving(worker.Id) ? ResidentPlayRole.None : host.World.Residents.ReadPlayRole(worker.Id);
            var position = WorkerPosition(worker, index, held, ageAutonomy);
            var nextCell = worker.NextCell ?? worker.Cell;
            if (!held && bankOperators.Count != 0 && playRole == ResidentPlayRole.None && !IsForcedMoving(worker.Id))
            {
                // The rod faces the pool. Leave room behind it for another resident collecting food.
                float arrival = worker.NextCell.HasValue ? worker.TravelFraction : 0;
                float offset = position.x - Mathf.Lerp(worker.Cell.X, nextCell.X, arrival) - .5f;
                float BankOffset(CellCoord cell, string actor) => bankOperators.TryGetValue(cell, out var bank)
                    ? bank.facing * (bank.worker == actor ? .06f : -.44f) : offset;
                position.x += Mathf.Lerp(BankOffset(worker.Cell, worker.Id), BankOffset(nextCell, worker.Id), arrival) - offset;
            }
            walkingOffset = IsForcedMoving(worker.Id) ? 0 : WalkingOffset(Mathf.Lerp(worker.Cell.X, nextCell.X, worker.TravelFraction),
                Mathf.Lerp(worker.Cell.Y, nextCell.Y, worker.TravelFraction));
            position.y += walkingOffset;
            if (playRole != ResidentPlayRole.None)
            {
                if (playRole is ResidentPlayRole.TagChaser or ResidentPlayRole.TagRunner)
                {
                    if (worker.NextCell.HasValue && worker.NextCell.Value.X < worker.Cell.X) facing = -1;
                }
                else if (host.World.Residents.TryRead(worker.Id, out var player) &&
                    host.World.Construction.Workforce.TryReadWorker(player.PartnerId, out var partner))
                {
                    if (worker.Cell == partner.Cell)
                    {
                        facing = playRole is ResidentPlayRole.ShopSellerTakingOrder or ResidentPlayRole.ShopSellerHandingOver ? 1 : -1;
                        position.x = worker.Cell.X + .5f - facing * .15f;
                    }
                    else
                    {
                        facing = partner.Cell.X < worker.Cell.X ? -1 : 1;
                        position.x = worker.Cell.X + .5f + facing * .32f;
                    }
                }
            }
            return position;
        }

        public Vector2 GetDisplayedWorkerPosition(ConstructionWorkerSnapshot worker, int index)
        {
            if(crewCharacters != null && crewCharacters.TryReadDisplayPosition(host.World,worker.Id,out var displayed))return displayed;
            var position = WorkerPosePosition(worker, index, out bool held, out var playRole, out _, out _);
            if (held || playRole != ResidentPlayRole.None || IsForcedMoving(worker.Id)) return position;
            if (TryGetInteractionPose(worker, position, out var pose)) return pose.Position;
            if (TryReadDiningSeat(worker.Id,out var diningSeat)) return diningSeat;
            return host.World.Shops.TryReadResidentMeal(worker.Id, out var diningTable, out var phase, out _) &&
                phase is ShopPhase.Eating or ShopPhase.AwaitingMeal && host.World.Facilities.TryGetServiceSnapshot(diningTable, out var table)
                ? GridInteractionArt.DiningSeat(position, Center(table)) : position;
        }
#if UNITY_EDITOR
        public bool TryReadRenderedFacing(string actor,out float facing)
        {
            facing=0;
            return crewCharacters!=null && crewCharacters.TryReadRenderedFacing(actor,out facing);
        }
        internal bool TryPickWildlife(Vector3 point, out long id)
        {
            id = 0;
            if (harvestView == null || !host.HomePresentationVisible) return false;
            Vector3 local = symbolToLocal.inverse.MultiplyPoint3x4(transform.InverseTransformPoint(point));
            return harvestView.TryPickWildlife(local, out id);
        }

        internal bool TryReadRenderedWorker(string actor,out Vector2 position,out double seconds)
        {
            seconds=crewCharacters?.RenderedSeconds ?? double.NaN;
            position=default;
            return crewCharacters!=null && crewCharacters.TryReadDisplayPosition(host.World,actor,out position);
        }
#endif

        internal Vector2 GetDisplayedCustomerPosition(in CustomerSnapshot customer)
        {
            if(visitorCharacters != null && visitorCharacters.TryReadDisplayPosition(host.World,customer.CharacterId,out var displayed))return displayed;
            if (TryReadDiningSeat(customer.CharacterId,out var seat)) return seat;
            CustomerFixtures(customer, out var fixture, out var tableCenter);
            return GridInteractionArt.CustomerPosition(customer, fixture, tableCenter, out _, WalkingOffset(customer));
        }

        internal bool TryReadDrawnFixture(string id, out GridInteractionArt.Fixture fixture)
        {
            fixture = default;
            return host && ReferenceEquals(drawn, host.World.Facilities) && fixtures.TryGetValue(id, out fixture);
        }

        private void CustomerFixtures(in CustomerSnapshot customer, out GridInteractionArt.Fixture fixture, out Vector2? tableCenter)
        {
            if (customer.IsForcedMoving || customer.ExperienceId != null) { fixture = default; tableCenter = null; return; }
            bool atShelf = customer.Phase == ShopPhase.Browsing || customer.Phase == ShopPhase.Picking;
            string target = atShelf ? customer.ShelfId : customer.CheckoutId;
            fixture = default;
            if (target != null) fixtures.TryGetValue(target, out fixture);
            tableCenter = null;
            if (TryReadDiningSeat(customer.CharacterId, out _) &&
                host.World.Facilities.TryGetServiceSnapshot(customer.TableId, out var table)) tableCenter = Center(table);
        }

        private bool TryGetInteractionPose(in ConstructionWorkerSnapshot worker, Vector2 position, out GridInteractionArt.WorkerPose pose)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var allocationScope = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.CrewInteractionPose);
#endif
            if(IsForcedMoving(worker.Id)){pose=default;return false;}
            if (host.World.Residents.TryRead(worker.Id, out var resting) && (resting.GroundRest || resting.IncapacitatedByBreakdown))
            {
                pose = GridInteractionArt.WorkerPose.Patient(position, default, false);
                return true;
            }
            if (host.World.Medicine.TryReadRescue(worker.Id, out var rescue) &&
                (rescue.Phase == RescuePhase.InBed || rescue.Phase == RescuePhase.Carrying ||
                 ((rescue.Phase == RescuePhase.Waiting || rescue.Phase == RescuePhase.Approaching) &&
                  host.World.Bodies.TryReadVitals(worker.Id, out var vitals) && vitals.IsDowned)))
            {
                GridInteractionArt.Fixture bed = default;
                if (rescue.Phase == RescuePhase.InBed && rescue.BedId != null && fixtures.TryGetValue(rescue.BedId, out bed))
                    AlignSleepingPlace(rescue.BedId, worker.Id, ref bed);
                pose = GridInteractionArt.WorkerPose.Patient(position, bed, rescue.Phase == RescuePhase.Carrying);
                return true;
            }
            if (hasCheckout && host.World.Shops.TryReadCashier(worker.Id, out var checkout, out bool scanning)
                && fixtures.TryGetValue(checkout, out var counter))
            {
                pose = GridInteractionArt.WorkerPose.Cashier(counter, scanning, host.World.Facilities.SimulatedSeconds,
                    WalkingOffset(worker.Cell.X, worker.Cell.Y));
                return true;
            }
            if (hasCareFixture && host.World.Residents.TryRead(worker.Id, out var resident) && resident.UsingFacility && resident.TargetId != null
                && fixtures.TryGetValue(resident.TargetId, out var fixture)
                && (fixture.Kind == FacilityInteractionKind.Bed || fixture.Kind == FacilityInteractionKind.Tap))
            {
                if (fixture.Kind == FacilityInteractionKind.Bed && !AlignSleepingPlace(resident.TargetId, worker.Id, ref fixture))
                {
                    pose = default;
                    return false;
                }
                if (fixture.Kind == FacilityInteractionKind.Bed && activeCharacters != null && drawingCharacter == worker.Id)
                {
                    var bed = fixture.Point(.035f, .015f);
                    var displayed = activeCharacters.ReadBedEntry(worker.Id, position, bed, resident.FacilityUseSeconds,
                        (float)worker.WalkingCellsPerSecond, (float)resident.FacilityUseProgress, out float blend);
                    characterSynchronizedPose = true;
                    pose = GridInteractionArt.WorkerPose.Bed(fixture, displayed, blend, resident);
                    return true;
                }
                pose = GridInteractionArt.WorkerPose.Visitor(fixture, position, resident,
                    WalkingOffset(worker.Cell.X, worker.Cell.Y));
                return true;
            }
            pose = default;
            return false;
        }

        private bool AlignSleepingPlace(string bedId, string residentId, ref GridInteractionArt.Fixture fixture)
        {
            if (fixture.Places <= 1) return true;
            if (host.World.Facilities.TryGetSnapshot(bedId, out var bed))
                for (int slot = 0; slot < bed.Definition.Seats; slot++)
                    if (bed.SeatHolder(slot) == residentId)
                    {
                        fixture = new GridInteractionArt.Fixture(fixture, slot);
                        return true;
                    }
            fixture = default;
            return false;
        }

        private void DrawCustomers()
        {
            using var figures = BeginCharacters(ref visitorCharacters, visitor: true);
            var customers = host.World.Shops.Customers;
            itemsInHands.Clear();
            DrawnCustomerCount = 0;
            if (customers.Count == 0)
            {
                HideGeometry(customersMesh);
                return;
            }
            ClearBatch();
            for (int i = 0; i < customers.Count; i++)
            {
                var customer = customers[i];
                BeginCharacter(customer.CharacterId, characterCounts.crew + i);
                ObserveStairPassage(customer.Cell, customer.NextCell, customer.TravelFraction);
                characterMotionAnchor=customer.WalkingCellsPerSecond>0 ? new Vector2(
                    Mathf.Lerp(customer.Cell.X,customer.NextCell.X,customer.TravelFraction)+customer.ArrivalOffsetX+.5f,
                    Mathf.Lerp(customer.Cell.Y,customer.NextCell.Y,customer.TravelFraction)+GridActorSymbols.StandingHeight+
                    customer.TravelLift+WalkingOffset(customer)) : null;
                ObserveLedgeLanding(customer.Cell,customer.NextCell,customer.TravelFraction,customer.TravelLift);
                characterPoseSpeed=(float)customer.WalkingCellsPerSecond;
                CustomerFixtures(customer, out var fixture, out var tableCenter);
                string target = customer.ShelfId;
                int displaySlot = -1;
                if (fixture.Valid && customer.Phase == ShopPhase.Picking && host.World.Facilities.TryGetServiceSnapshot(target, out var shelf) &&
                    host.World.Facilities.TryReadShelfOffer(target, out string merchandise, out _))
                {
                    itemsInHands.TryGetValue((shelf.Id, merchandise), out int lifted);
                    int remaining = shelf.Inventory.Count(merchandise) - lifted;
                    if (remaining > 0)
                    {
                        displaySlot = Mathf.Clamp(remaining - 1, 0, 5);
                        itemsInHands[(shelf.Id, merchandise)] = lifted + 1;
                    }
                }
                bool watching = false; double watchingElapsed = 0;
                if (customer.ExperienceId != null && host.World.Customs.TryReadObservation(customer.CharacterId, out var observation))
                { watching = true; watchingElapsed = observation.Elapsed; }
                interactionArt.DrawCustomer(customer, fixture, displaySlot, compactCustomers, tableCenter,
                    watching, watchingElapsed);
                DrawnCustomerCount++;
            }
            if (customersMesh == null)
            {
                customersMesh = MakeMesh("World Grid Shoppers", out customersObject);
                customersMesh.MarkDynamic();
            }
            Upload(customersMesh);
        }

        // Connectors end at the midpoint between cell centres. Their color identifies the network.
        private GridInteractionArt.Fixture DrawGroundedFixture(GridInteractionArt.Fixture fixture)
        {
            int start = mixedTopology ? vertices.Count : quadCount;
            interactionArt.DrawFixture(fixture);
            int end = mixedTopology ? vertices.Count : quadCount;
            if (start == end) return fixture;
            float bottom = float.PositiveInfinity;
            for (int i = start; i < end; i++)
                bottom = Mathf.Min(bottom, mixedTopology ? vertices[i].Y : quads[i].Bottom);
            float shift = fixture.FloorY - bottom;
            for (int i = start; i < end; i++)
                if (mixedTopology) vertices[i] = vertices[i].ShiftY(shift);
                else quads[i] = quads[i].ShiftY(shift);
            // Preserve conservative bounds in either direction, including rotated/custom anchors.
            if (mixedTopology)
            {
                boundsMin.y = Mathf.Min(boundsMin.y, fixture.FloorY);
                boundsMax.y += Mathf.Max(0, shift);
            }
            return new GridInteractionArt.Fixture(fixture, shift);
        }

        private void DrawFacility(FacilitySystem facilities, in FacilitySnapshot node)
        {
            var d = node.Definition;
            var center = Center(node);
            if (!node.Ruined && facilitySprites != null && facilitySprites.Contains(d.Id))
            {
                foreach (var interaction in d.Interactions)
                {
                    var fixture = facilitySprites.Pose(node, new GridInteractionArt.Fixture(node, interaction));
                    string station = d.InteractionStationId(node.Id, interaction);
                    fixtures[station] = fixture;
                    if (recordingLayout != null) recordingLayout.Fixtures[station] = fixture;
                    hasCareFixture |= fixture.Kind == FacilityInteractionKind.Bed || fixture.Kind == FacilityInteractionKind.Tap;
                    hasCheckout |= fixture.Kind == FacilityInteractionKind.Checkout;
                }
                return;
            }
            if (node.Ruined) return;
            // The procedural symbols have no texture. Change their structural surfaces only.
            Color32? accent = d.FrameStyle switch
            {
                FacilityFrameStyle.Masonry => new Color32(94, 90, 98, 255),
                FacilityFrameStyle.Metal => new Color32(126, 162, 185, 255),
                _ => null
            };
            Color32 frame = accent ?? Housing, planks = accent ?? Timber;
            if (d.Shape.Count > 1 && host.World.Grid.TryGetPlacement(node.Id, out var placement))
            {
                for (int i = 0; i < placement.Footprint.Count; i++)
                {
                    var cell = placement.GetCell(i);
                    Box(new Vector2(cell.X + .5f, cell.Y + .5f), Vector2.right * .43f, Vector2.up * .29f, frame, .081f);
                }
            }
            for (PortMedium medium = PortMedium.Power; medium <= PortMedium.Belt; medium++)
            {
                Color32 tint = medium == PortMedium.Power ? Power : medium == PortMedium.Pipe ? Water : Conveyor;
                for (int side = 0; side < 4; side++)
                {
                    if (!node.TryGetPortCell(medium, side, out var localPort)) continue;
                    var dir = Sides[(node.Rotation + side) & 3];
                    var port = center + new Vector2(localPort.X - node.Cell.X, localPort.Y - node.Cell.Y);
                    var tip = port + dir * .30f;
                    if (facilities.TryGetConnectedSnapshot(node.Id, medium, side, out var neighbour) &&
                        neighbour.TryGetPortCell(medium, (side + node.Rotation + 2 - neighbour.Rotation) & 3, out var adjacent))
                    {
                        recordingLayout?.Neighbours.Add(neighbour.Id);
                        tip = (port + Center(neighbour) + new Vector2(adjacent.X - neighbour.Cell.X, adjacent.Y - neighbour.Cell.Y)) * .5f;
                    }
                    Strip(port, tip, medium == PortMedium.Power ? .040f : .080f, tint, .083f);
                }
            }
            var facing = Sides[node.Rotation];
            var lateral = new Vector2(-facing.y, facing.x);
            foreach (var interaction in d.Interactions)
            {
                var fixture = DrawGroundedFixture(new GridInteractionArt.Fixture(node, interaction));
                string station = d.InteractionStationId(node.Id, interaction);
                fixtures[station] = fixture;
                if (recordingLayout != null) recordingLayout.Fixtures[station] = fixture;
                hasCareFixture |= fixture.Kind == FacilityInteractionKind.Bed || fixture.Kind == FacilityInteractionKind.Tap;
                hasCheckout |= fixture.Kind == FacilityInteractionKind.Checkout;
            }
            if (d.HasDiningService && d.Interactions.Count > 0)
            {
                Box(center + lateral * .29f, facing * .24f, lateral * .075f, planks, .108f);
                Box(center + lateral * .29f, facing * .09f, lateral * .045f, Mark, .109f);
                for (int slot = 0; slot < d.Seats; slot++)
                    Box(center + lateral * .40f + facing * ((slot - (d.Seats - 1) * .5f) * .26f),
                        facing * .09f, lateral * .065f, planks, .108f);
            }
            var role = d.Transport;
            if (d.PrisonCapacity > 0)
            {
                for (int i = -2; i <= 2; i++)
                    Box(center + Vector2.right * (i * .15f), Vector2.right * .015f, Vector2.up * .30f, Conveyor, .104f);
                Box(center + Vector2.up * .29f, Vector2.right * .34f, Vector2.up * .028f, frame, .105f);
                Box(center - Vector2.up * .29f, Vector2.right * .34f, Vector2.up * .028f, frame, .105f);
            }
            bool pipe = role == TransportRole.Pipe || role == TransportRole.PipeSorter;
            if (d.CoreCapacity > 0)
                Box(center, new Vector2(.16f, .16f), new Vector2(-.16f, .16f), Water, .101f);
            if (d.HasDefense)
            {
                Box(center, Vector2.right * .20f, Vector2.up * .16f, frame, .103f);
                Box(center + facing * .13f, facing * .18f, lateral * .045f, Tracer, .104f);
            }
            if (d.IsConveyor || pipe || d.CanConfigureDispatch)
            {
                var color = pipe ? Water : d.CanConfigureDispatch ? Freight : Conveyor;
                Box(center, facing * .25f, lateral * .11f, color, .091f);
                Arrow(center, Sides[(node.Rotation + d.DefaultOutputSide) & 3], Mark, .100f);
                if (d.FilteredOutputSide is int branch)
                {
                    var direction = Sides[(node.Rotation + branch) & 3];
                    Arrow(center + direction * .19f, direction, color, .101f);
                }
            }
            else if (d.ResearchWorkRate > 0)
            {
                Box(center, facing * .37f, lateral * .19f, planks, .103f);
                Box(center - facing * .10f, facing * .15f, lateral * .11f, Mark, .104f);
                Box(center - facing * .10f, facing * .01f, lateral * .11f, Housing, .105f);
                Box(center + facing * .21f, facing * .055f, lateral * .066f, Water, .104f);
                Box(center + facing * .21f + lateral * .076f, facing * .033f, lateral * .027f, Mark, .105f);
            }
            else if (d.BuffetTarget > 0)
            {
                Box(center, facing * .42f, lateral * .18f, planks, .092f);
                Box(center + lateral * .09f, facing * .43f, lateral * .10f, Mark, .095f);
                for (int pan = -1; pan <= 1; pan++)
                    Box(center + facing * (.25f * pan) + lateral * .09f, facing * .095f, lateral * .063f, Housing, .097f);
            }
            else if (d.IsRestaurantKitchen)
            {
                Box(center, facing * .34f, lateral * .22f, frame, .092f);
                Box(center + lateral * .09f, facing * .37f, lateral * .044f, Mark, .095f);
                Box(center - lateral * .05f, facing * .18f, lateral * .065f, planks, .097f);
                Box(center + lateral * .15f, facing * .12f, lateral * .059f, Conveyor, .099f);
                Box(center + facing * .16f + lateral * .17f, facing * .06f, lateral * .018f, Mark, .098f);
            }
            else if (d.Interaction != null)
            {
                if (d.Generation > 0 || d.Demand > 0)
                    Box(center + lateral * .32f, facing * .060f, lateral * .038f, Power, .101f);
            }
            else if (role == TransportRole.None && d.Generation == 0 && d.Demand == 0 && d.Seats == 0)
            {
                Box(center, facing * .065f, lateral * .065f, Power, .094f);
            }
            else
            {
                Box(center, facing * .27f, lateral * .23f, frame, .089f);
                if (d.Seats > 0)
                {
                    Box(center, facing * .21f, lateral * .105f, accent ?? new Color32(185, 129, 81, 255), .097f);
                    for (int i = 0; i < d.Seats; i++)
                        DrawSeat(center, facing, lateral, i, d.Seats, Mark, .099f);
                }
                else if (d.Generation > 0 || d.Demand > 0 && d.Product == null)
                {
                    Box(center, facing * .133f, lateral * .045f, Power, .097f);
                    Box(center, facing * .045f, lateral * .133f, Power, .098f);
                }
                else if (d.FluidCapacity > 0)
                {
                    Box(center, facing * .17f, lateral * .13f, d.Product == null ? Water : Food, .097f);
                    if (d.Product != null || role == TransportRole.FluidSource) Arrow(center, facing, Housing, .100f);
                }
                else
                    for (int i = -1; i <= 1; i++) Box(center + lateral * (i * .10f), facing * .16f, lateral * .029f, Mark, .097f);
            }
        }

        private void DrawInstalledProps(FacilitySystem facilities)
        {
            installedProps ??= new ItemSpriteBatch(transform, "Installed prop art");
            installedProps.Begin();
            foreach (var node in facilities.Snapshots)
            {
                if (node.Ruined)
                {
                    var shape = node.Definition.ShapeAt(node.Rotation);
                    for (int i=0; i<shape.Count; i++)
                    {
                        var offset=shape.GetOffset(i);
                        var floor=new Vector2(node.Cell.X+offset.X+.5f,node.Cell.Y+offset.Y+WalkingOffset(node.Cell.X+offset.X,node.Cell.Y+offset.Y));
                        GroundSprite(installedProps,PropArt.Read((i&1)==0?WorldPropKind.Rubble0:WorldPropKind.Rubble1),floor,.13f);
                    }
                    continue;
                }
                var furnishing=node.Definition.Furnishing;
                if (furnishing == null || furnishing.Slots.Count == 0) continue;
                var center=facilitySprites.Contains(node.Definition.Id)?facilitySprites.AttachmentCenter(node):Center(node);
                var applied=facilities.ReadAttachments(node.Id);
                for (int i=0;i<furnishing.Slots.Count;i++)
                {
                    var slot=furnishing.Slots[i]; string item=null;
                    foreach(var attachment in applied) if(attachment.SlotId==slot.Id){item=attachment.AppliedItem;break;}
                    if(item==null)continue;
                    var appearance = ItemArt(item);
                    if (!appearance || !appearance.AttachmentSprite)
                        throw new InvalidOperationException("Installed item has no attachment appearance: " + item);
                    var sprite = appearance.AttachmentSprite;
                    float pixelSize = 1 / appearance.AttachmentPixelsPerCell;
                    var anchor = center + new Vector2(slot.OffsetX, slot.OffsetY);
                      var contact = slot.Alignment == AttachmentAlignment.Center ? new Vector2(.5f, .5f) : appearance.AttachmentAnchor;
                      var pivot = sprite.pivot - Vector2.Scale(sprite.rect.size, contact);
                    installedProps.Add(sprite, anchor + pivot * pixelSize, pixelSize, slot.DisplayDepth, Color.white, symbolToLocal);
                }
            }
            installedProps.End();
        }

        private void DrawContents(Indicator state)
        {
            var def = state.Definition;
            DrawFluidTransfer(state);
            if(def.CoreCapacity>0 && state.CoreHealth<def.CoreCapacity)
            {
                var shape=def.ShapeAt(state.Rotation);
                int minX=shape.GetOffset(0).X;
                for(int i=1;i<shape.Count;i++)minX=Math.Min(minX,shape.GetOffset(i).X);
                var bar=state.Position+new Vector2((minX+shape.MaxX)*.5f,shape.MaxY+.15f);
                float halfWidth=Mathf.Max(.32f,(shape.MaxX-minX+1)*.35f);
                float fraction=Mathf.Clamp01((float)state.CoreHealth/def.CoreCapacity);
                Box(bar,Vector2.right*halfWidth,Vector2.up*.04f,Housing,.115f);
                if(fraction>0)Box(bar-Vector2.right*(halfWidth*(1-fraction)),Vector2.right*(halfWidth*fraction),
                    Vector2.up*.04f,fraction<.5f?Invader:Food,.116f);
            }
            if (facilitySprites != null && facilitySprites.Contains(def.Id)) return;
            var fixture = state.Fixture;
            if (fixture.Valid && fixture.Kind != FacilityInteractionKind.Shelf)
                interactionArt.DrawFixtureContents(fixture, state.DisplayStock, state.FlowFrame);
            for (int i = 0; i < state.ShelfOffers.Count; i++)
                if (fixtures.TryGetValue(state.ShelfOffers[i].StationId, out var shelf))
                    interactionArt.DrawFixtureContents(shelf, state.ShelfStocks[i], state.FlowFrame);
            var center = state.Position;
            var facing = Sides[state.Rotation]; var lateral = new Vector2(-facing.y, facing.x);
            if (def.BuffetTarget > 0)
            {
                for (int i = 0; i < state.DisplayStock; i++)
                {
                    var dish = center + facing * ((i % 3 - 1) * .25f) + lateral * (.09f + (i / 3) * .075f);
                    Box(dish, facing * .084f, lateral * .050f, Mark, .115f);
                    Box(dish + lateral * .014f, facing * .060f, lateral * .032f, Freight, .116f);
                }
            }
            if (!fixture.Valid)
            {
                DrawStoredItem(state.FirstStockItem, center - new Vector2(.13f, .18f));
                DrawStoredItem(state.SecondStockItem, center + new Vector2(.13f, -.18f));
            }
            if (state.Units > 0)
            {
                float size = .055f + .12f * state.Units / def.FluidCapacity;
                var fluidColor = Color.Lerp(ItemColor(state.Fluid, Water), new Color(.45f, .31f, .10f), state.FluidMurk);
                Box(center - lateral * .14f, facing * size, lateral * .034f, fluidColor, .115f);
            }
            if (def.Demand > 0 && state.Power > 0)
                Box(center + facing * .18f + lateral * .16f, facing * .040f, lateral * .040f, Power, .116f);
            if (!fixture.Valid)
                for (int i = 0; i < state.Seats.Length; i++)
                    if (state.Seats[i]) DrawSeat(center, facing, lateral, i, state.Seats.Length, Food, .116f);
        }

        private void DrawFluidTransfer(Indicator state)
        {
            var center = state.Position;
            if (state.FluidPulseCount > 0 && state.FluidTravel < 1)
            {
                var direction = Sides[(state.Rotation + state.FluidExit) & 3];
                var cross = new Vector2(-direction.y, direction.x);
                Color32 tint = Color.Lerp(Water, new Color(.55f, .36f, .10f), state.FluidPulseMurk);
                for (int i = 0; i < state.FluidPulseCount; i++)
                {
                    float travel = state.FluidTravel * 1.25f - i * .12f;
                    if (travel < 0 || travel > 1) continue;
                    var point = center + direction * ((travel - .5f) * .72f) - cross * .14f;
                    Box(point, direction * .070f, cross * .038f, tint, .119f);
                    Box(point - direction * .055f, direction * .030f, cross * .020f, Mark, .120f);
                }
            }
        }

        private void DrawStoredItem(string item, Vector2 position)
        {
            if (item == null) return;
            var appearance = ItemArt(item);
            var shape = appearance ? appearance.Shape : WorldSymbolShape.Package;
            var color = appearance ? appearance.Color : Freight;
            var horizontal = shape == WorldSymbolShape.Timber ? new Vector2(.089f, 0) : new Vector2(.054f, .05f);
            var vertical = shape == WorldSymbolShape.Timber ? new Vector2(0, .047f) : new Vector2(-.045f, .047f);
            Box(position, horizontal, vertical, color, .115f);
        }

        private void DrawBeltCargo(Indicator state)
        {
            var center = state.Position;
            var facing = Sides[state.Rotation];
            var lateral = new Vector2(-facing.y, facing.x);
            var dir = Sides[(state.Rotation + state.Exit) & 3];
            var entry = Sides[(state.Rotation + state.Entry) & 3];
            float travel = (float)state.Credit - .5f;
            var point = center + (travel < 0 ? entry * -travel : dir * travel);
            beltProps.Add(ItemSprite(ItemArt(state.Item),1),point+Vector2.up*.08f,PropArt.PixelSize,.115f,Color.white,symbolToLocal);
        }

        private static Vector2 Center(in FacilitySnapshot n)
        {
            var c = new Vector2(n.Cell.X + .5f, n.Cell.Y + .5f);
            if (n.Definition.Shape.Layer != OccupancyLayer.Utility) return c;
            return c + (n.Definition.Transport == TransportRole.None ? new Vector2(.23f, .22f) : new Vector2(-.18f, -.18f));
        }
        private void DrawSeat(Vector2 c, Vector2 forward, Vector2 side, int i, int seats, Color32 color, float depth)
        {
            int row = i & 1, onSide = (seats - row + 1) / 2;
            float x = ((i / 2 + .5f) / onSide - .5f) * .43f;
            var center = c + side * (row == 0 ? .18f : -.18f) + forward * x;
            Box(center, forward * Math.Min(.045f, .16f / onSide), side * .045f, color, depth);
        }

        private void Strip(Vector2 start, Vector2 end, float width, Color32 color, float depth)
        {
            var half = (end - start) * .5f;
            var normal = new Vector2(-half.y, half.x).normalized * (width * .5f);
            Box((start + end) * .5f, half, normal, color, depth);
        }
        private void Arrow(Vector2 center, Vector2 direction, Color32 color, float depth)
        {
            var side = new Vector2(-direction.y, direction.x) * .069f;
            int start = vertices.Count;
            Vertex(center + direction * .095f, color, depth);
            Vertex(center - direction * .055f + side, color, depth);
            Vertex(center - direction * .055f - side, color, depth);
            indices.Add(start); indices.Add(start + 1); indices.Add(start + 2);
        }
        void IGridSymbolCanvas.Box(Vector2 c, Vector2 a, Vector2 b, Color32 color, float depth) => Box(c, a, b, color, depth);

        internal void Box(Vector2 c, Vector2 a, Vector2 b, Color32 color, float depth)
        {
            if (activeCharacters != null && drawingCharacter != null) depth = CharacterDepth(depth);
            var quad = new SymbolQuad(c, a, b, color, depth);
            if (!mixedTopology)
            {
                if (quadCount == quads.Length)
                    Array.Resize(ref quads, Math.Max(16, quads.Length * 2));
                quads[quadCount++] = quad;
                return;
            }
            // Static facilities can interleave triangles and rectangles in the same index stream.
            int start = vertices.Count;
            quad.Expand(out var p0, out var p1, out var p2, out var p3, ref boundsMin, ref boundsMax);
            vertices.Add(p0); vertices.Add(p1); vertices.Add(p2); vertices.Add(p3);
            AddQuadIndices(indices, start);
        }

        internal void CarriedBox(Vector2 center,Vector2 right,Vector2 up,Color32 color,float depth)
        {
            if(activeCharacters!=null && drawingCharacter!=null)
                activeCharacters.DrawCarriedQuad(drawingCharacter,center,right,up,CharacterDepth(depth),color);
            else Box(center,right,up,color,depth);
        }

        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict)]
        private static unsafe void ExpandQuads([NoAlias] SymbolQuad* source, [NoAlias] SymbolVertex* destination,
            int count, ref Vector3 min, ref Vector3 max)
        {
            for (int i = 0; i < count; i++, destination += 4)
                source[i].Expand(out destination[0], out destination[1], out destination[2], out destination[3], ref min, ref max);
        }
        private static void AddQuadIndices(List<int> target, int start)
        {
            target.Add(start); target.Add(start + 1); target.Add(start + 2);
            target.Add(start); target.Add(start + 2); target.Add(start + 3);
        }
        private void Vertex(Vector2 point, Color32 color, float depth)
        {
            if (activeCharacters != null && drawingCharacter != null) depth = CharacterDepth(depth);
            vertices.Add(new SymbolVertex(point.x, point.y, depth, color));
            var position = new Vector3(point.x, point.y, depth);
            boundsMin = Vector3.Min(boundsMin, position);
            boundsMax = Vector3.Max(boundsMax, position);
        }
        private void ClearBatch(bool withTriangles = false)
        {
            mixedTopology = withTriangles;
            quadCount = 0;
            vertices.Clear(); indices.Clear();
            boundsMin = Vector3.positiveInfinity;
            boundsMax = Vector3.negativeInfinity;
        }

        private static void HideGeometry(Mesh mesh)
        {
            if (mesh != null && mesh.subMeshCount > 0 && mesh.GetIndexCount(0) > 0)
                mesh.SetSubMesh(0, new SubMeshDescriptor(0, 0), UploadFlags);
        }

        private unsafe void Upload(Mesh mesh)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var allocationScope = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.SymbolUpload);
#endif
            int count = ActiveVertexCount;
            if (count == 0)
            {
                HideGeometry(mesh);
                return;
            }
            int activeIndices = mixedTopology ? indices.Count : count / 4 * 6;
            if (mesh.vertexCount < count)
            {
                // As health bars, shots and carried items appear/disappear the active range changes.
                // Keep the buffers and reuse the quad winding until more capacity is needed.
                int capacity = Mathf.NextPowerOfTwo(Mathf.Max(4, count));
                int indexCapacity = capacity / 4 * 6;
                mesh.SetVertexBufferParams(capacity, VertexLayout);
                mesh.SetIndexBufferParams(indexCapacity, IndexFormat.UInt32);
                if (!mixedTopology)
                {
                    for (int start = quadIndices.Count / 6 * 4; start < capacity; start += 4)
                        AddQuadIndices(quadIndices, start);
                    mesh.SetIndexBufferData(quadIndices, 0, 0, indexCapacity, UploadFlags);
                }
                mesh.subMeshCount = 1;
            }
            if (mixedTopology)
            {
                mesh.SetVertexBufferData(vertices, 0, 0, count, 0, UploadFlags);
                mesh.SetIndexBufferData(indices, 0, 0, activeIndices, UploadFlags);
            }
            else
            {
                if (quadVertices.Length < count) quadVertices = new SymbolVertex[Mathf.NextPowerOfTwo(count)];
                fixed (SymbolQuad* source = quads)
                fixed (SymbolVertex* destination = quadVertices)
                    ExpandQuads(source, destination, quadCount, ref boundsMin, ref boundsMax);
                mesh.SetVertexBufferData(quadVertices, 0, 0, count, 0, UploadFlags);
            }

            // Vertices are in cells; Unity culls the renderer in object space before the vertex shader runs.
            Vector3 e = (boundsMax - boundsMin) * .5f;
            var localExtents = new Vector3(
                Mathf.Abs(symbolToLocal.m00) * e.x + Mathf.Abs(symbolToLocal.m01) * e.y + Mathf.Abs(symbolToLocal.m02) * e.z,
                Mathf.Abs(symbolToLocal.m10) * e.x + Mathf.Abs(symbolToLocal.m11) * e.y + Mathf.Abs(symbolToLocal.m12) * e.z,
                Mathf.Abs(symbolToLocal.m20) * e.x + Mathf.Abs(symbolToLocal.m21) * e.y + Mathf.Abs(symbolToLocal.m22) * e.z);
            var localBounds = new Bounds(symbolToLocal.MultiplyPoint3x4(boundsMin + e), 2 * localExtents);
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, activeIndices) { vertexCount = count, bounds = localBounds }, UploadFlags);
            mesh.bounds = localBounds;
        }
        private Mesh MakeMesh(string name, out GameObject drawing)
        {
            drawing = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            drawing.transform.SetParent(transform, false);
            var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            drawing.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = drawing.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material; renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            return mesh;
        }
        private void OnEnable()
        {
            constructionRevision = -1;
            deferredCrewFrame = -1;
            defenseRevision = -1;
            deferredDefenseFrame = -1;
            deferredSymbolsFrame = -1; pendingSymbolLayout = pendingSymbolRead = true;
            ShowDrawings(true);
        }
        private void OnDisable() { ClearCoreFracture(); shotEffects?.Suspend(); selectedPath?.Hide(); ShowDrawings(false); }
        private void ShowDrawings(bool show)
        {
            coreFracture?.SetVisible(show);
            groundProps?.SetVisible(show); beltProps?.SetVisible(show); installedProps?.SetVisible(show);
            tableMeals?.Show(show);
            facilitySprites?.SetVisible(show);
            harvestView?.SetVisible(show);
            huntingView?.SetVisible(show);
            crewCharacters?.SetVisible(show);
            visitorCharacters?.SetVisible(show);
            hostileCharacters?.SetVisible(show);
            captiveCharacters?.SetVisible(show);
            if (structuresObject != null) structuresObject.SetActive(show);
            if (contentsObject != null) contentsObject.SetActive(show);
            if (beltCargoObject != null) beltCargoObject.SetActive(show);
            if (constructionObject != null) constructionObject.SetActive(show);
            if (groundObject != null) groundObject.SetActive(show);
            if (defenseObject != null) defenseObject.SetActive(show);
            if (customersObject != null) customersObject.SetActive(show);
            if (prisonersObject != null) prisonersObject.SetActive(show);
            if (cropsObject != null) cropsObject.SetActive(show);
            if (fireObject != null) fireObject.SetActive(show);
        }
        private void OnDestroy()
        {
            ClearCoreFracture();
            selectedPath?.Dispose();
            if (fallingGround != null) fallingGround.ItemSettled -= OnGroundSettled;
            groundProps?.Dispose(); beltProps?.Dispose(); installedProps?.Dispose();
            cropSprites?.Dispose();
            tableMeals?.Dispose();
            facilitySprites?.Dispose();
            harvestView?.Dispose();
            huntingView?.Dispose();
            layoutGeometry.Clear(); layoutNodes.Clear(); recordingLayout = null;
            shotEffects?.Dispose();
            crewCharacters?.Dispose(); visitorCharacters?.Dispose(); hostileCharacters?.Dispose(); captiveCharacters?.Dispose();
            characterAtlas.Dispose();
            if (structuresObject != null) Destroy(structuresObject);
            if (contentsObject != null) Destroy(contentsObject);
            if (beltCargoObject != null) Destroy(beltCargoObject);
            if (constructionObject != null) Destroy(constructionObject);
            if (groundObject != null) Destroy(groundObject);
            if (defenseObject != null) Destroy(defenseObject);
            if (customersObject != null) Destroy(customersObject);
            if (prisonersObject != null) Destroy(prisonersObject);
            if (cropsObject != null) Destroy(cropsObject);
            if (fireObject != null) Destroy(fireObject);
            if (structures != null) Destroy(structures);
            if (contents != null) Destroy(contents);
            if (beltCargo != null) Destroy(beltCargo);
            if (constructionMesh != null) Destroy(constructionMesh);
            if (groundMesh != null) Destroy(groundMesh);
            if (defenseMesh != null) Destroy(defenseMesh);
            if (customersMesh != null) Destroy(customersMesh);
            if (prisonersMesh != null) Destroy(prisonersMesh);
            if (cropsMesh != null) Destroy(cropsMesh);
            if (fireMesh != null) Destroy(fireMesh);
            if (material != null) Destroy(material);
        }
    }
}
