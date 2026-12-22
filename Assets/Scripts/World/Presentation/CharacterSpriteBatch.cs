using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DungeonStory.World.Runtime;
using Unity.Burst;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    // The same ordered geometry and upload path serves home, fortress and field figures.
    [BurstCompile]
    internal sealed class CharacterSpriteBatch : IDisposable
    {
        private static readonly Unity.Profiling.ProfilerMarker WeatherMarker = new("Character.Weather");
        private static readonly Unity.Profiling.ProfilerMarker DrawMarker = new("Character.Draw");
        private static readonly Unity.Profiling.ProfilerMarker CompileMarker = new("Character.CompileGeometry");
        private static readonly Unity.Profiling.ProfilerMarker SettleMarker = new("Character.SettleMotion");
        private static readonly Unity.Profiling.ProfilerMarker InterpolateMarker = new("Character.Interpolate");
        private static readonly Unity.Profiling.ProfilerMarker EndMarker = new("Character.EndBatch");
        private static readonly Unity.Profiling.ProfilerMarker WaterMarker = new("Character.WaterDetails");
        [StructLayout(LayoutKind.Sequential)]
        private readonly struct LocalVertex
        {
            internal readonly Vector3 Position;
            internal readonly Vector2 Uv;
            internal readonly float UvPerX;
            internal readonly Vector2 UvLimits;
            internal readonly Vector2 Pivot;
            internal readonly byte Appendage;
            internal LocalVertex(Vector3 position, Vector2 uv, float uvPerX = 0, Vector2 uvLimits = default, Vector2 pivot = default, byte appendage = 0)
            { Position = position; Uv = uv; UvPerX = uvPerX; UvLimits = uvLimits; Pivot = pivot; Appendage = appendage; }
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Vertex
        {
            internal Vector3 Position;
            internal Color32 Color;
            internal Vector2 Uv;
            internal Vector4 ClipDistance;
            internal Vector4 Wetness;
            internal Vector4 LiquidMotion;
            internal Vector4 DigestionRegion, SwimData;
            internal Vector3 SwimRange;
            internal Vector4 AffiliationAndAnchor;
        }
        // Shader codes: 0 = ordinary, 1 = hostile, 2 = visitor. The caller owns the display group.
        private readonly bool visitorOutline;
        private struct Pose
        {
            internal Vector3 Origin, Right, Up, Normal, WalkOffset;
            internal Vector4 ClipPlane, ClipPlaneX, CoverPlaneX, CoverPlaneY;
            internal Color32 Tint;
            internal Vector4 Wetness;
            internal Vector4 LiquidMotion;
            internal Vector4 DigestionRegion, Swim;
            // x = tail lift rad (+ lifts up), y = tail vertical lift (local units),
            // z = far ear droop rad (+ droops forward/down), w = near ear droop rad (+ droops back/down)
            internal Vector4 AppendageAngles;
            internal float AffiliationOutline;
            internal float WarmBlush;
            internal int Start, Count;
            internal bool Matches(in Pose other) => AffiliationOutline == other.AffiliationOutline && WarmBlush == other.WarmBlush && Start == other.Start && Count == other.Count &&
                Origin.Equals(other.Origin) && Right.Equals(other.Right) && Up.Equals(other.Up) && Normal.Equals(other.Normal) && ClipPlane.Equals(other.ClipPlane) && ClipPlaneX.Equals(other.ClipPlaneX) && CoverPlaneX.Equals(other.CoverPlaneX) && CoverPlaneY.Equals(other.CoverPlaneY) &&
                Swim.Equals(other.Swim) && AppendageAngles.Equals(other.AppendageAngles) && DigestionRegion.Equals(other.DigestionRegion) && LiquidMotion.Equals(other.LiquidMotion) && Wetness.Equals(other.Wetness) && Tint.r == other.Tint.r && Tint.g == other.Tint.g && Tint.b == other.Tint.b && Tint.a == other.Tint.a;
        }
        private sealed class Geometry
        {
            internal readonly Vector2[] Vertices, Uv;
            internal readonly ushort[] Triangles;
            internal readonly Material Material;
            internal Geometry(Sprite sprite, Material material)
            { Vertices = sprite.vertices; Uv = sprite.uv; Triangles = sprite.triangles; Material = material; }
        }
        private readonly struct Segment
        {
            internal readonly Material Material;
            internal readonly int[] Indices;
            internal Segment(Material material, int[] indices) { Material = material; Indices = indices; }
        }
        private sealed class Figure
        {
            internal readonly CharacterConditionDetails Conditions = new();
            internal CharacterWetnessSO WetProfile;
            internal float WetRefreshSeconds=1f/30;
            internal double NextWetRefresh;
            internal Vector4 WetValue;
            internal CharacterClothingWetness.Row WetRow;
            internal string Actor;
            internal DungeonStory.World.Spatial.CellCoord WeatherCell;
            internal Vector2[] DripPoints = Array.Empty<Vector2>();
            internal double NextDrip;
            internal uint DripSequence;
            internal bool CanDrip;
            internal float PassageOpacity = 1;
            internal Vector4? PassageWindows;
            internal Vector4 PassageFullWindows;
            internal double PassageExitAt = double.PositiveInfinity;
            internal float PassageSpeed;
            internal float DripFloor, SwimBodyBottom, SwimBodyHeight;
            internal CharacterDrawPlan Plan;
            internal LocalVertex[] Vertices;
            internal Segment[] Segments;
            internal Vector2 MouthPosition;
            internal long Seen;
            internal int DrawIndex;
            internal Vector2 PreviousCenter;
            internal float WalkPhase, PixelSize;
            internal bool HasObservedCenter;
            internal double LastMotionStep; internal long ObservedGeneration;
            internal Vector2 WalkTranslation;
            internal Vector2 CarriedItemPosition;
            internal Vector2 LastFoot;
            internal float FootDistance;
            internal bool HasFoot;
            internal bool WasAirborne;
            internal bool PendingLanding;
            internal Vector2 LandingFoot;
            internal Vector2? FlightLanding;
            internal float FlightDirection;
            internal double LandingAt;
            internal CharacterMotion Motion;
            internal CharacterPoseOffset PoseMotion;
            internal CharacterBedEntry BedEntry;
            internal long BedGeneration;
            internal Vector2 InputCenter;
            internal Vector2 DisplayOffset, DisplayAnchor, ShadowFoot, ShadowSize;
            internal Vector3 TargetOrigin;
            internal float MotionPixelSize;
            internal bool ShadowVisible, Swimming;
            internal CharacterSwimmingMotion SwimMotion;

            internal long MotionGeneration;
            internal Vector2 MotionUp;
            internal Vector2 MotionTarget;
            internal bool PoseAnchored, FeetPlanted;
            internal Vector3 BaseRight, BaseUp;
            internal float ShadowHopFactor;
            internal CharacterWalkBounce.State WalkBounce;
            internal bool WasWetExposed;
            internal double EnteredDryAt = -100;
            internal double ShakeStart = -100, ShakeUntil = -100, NextShakeAllowed = -100, NextShakeSplash = -100;
            internal bool HasAppendages;
            internal float Mood = 0.55f;
            internal float SmoothedMood = 0.55f;
            internal bool MoodInitialized;
            internal bool Evacuating;
            internal double LastAppendageTime = double.NaN;
            internal float TailWagPhase;
            internal bool InHotSpring;
            internal float WarmSoak;
            internal double LastWarmSoakTime = double.NaN;
            internal double NextWarmSteam;
        }
        internal static event Action<string> WetShakeTriggered;
        private static readonly Dictionary<string, Vector2> visualCells = new(64, StringComparer.Ordinal);
        internal static bool TryReadVisualCell(string actorId, out Vector2 cellPos)
        {
            if (!string.IsNullOrEmpty(actorId) && visualCells.TryGetValue(actorId, out cellPos)) return true;
            cellPos = default;
            return false;
        }
        private readonly struct CarriedVisual
        {
            internal readonly Figure Owner;
            internal readonly Sprite Sprite;
            internal readonly Vector2 Center;
            internal readonly float PixelSize, Depth;
            internal readonly Color32 Tint;
            internal readonly Vector2 Right, Up;
            internal CarriedVisual(Figure owner, Sprite sprite, Vector2 center, float pixelSize, float depth, Color32 tint)
            { Owner=owner; Sprite=sprite; Center=center; PixelSize=pixelSize; Depth=depth; Tint=tint; Right=Up=default; }
            internal CarriedVisual(Figure owner, Vector2 center, Vector2 right, Vector2 up, float depth, Color32 tint)
            { Owner=owner; Sprite=null; Center=center; PixelSize=0; Depth=depth; Tint=tint; Right=right; Up=up; }
        }
        private sealed class Run
        {
            internal Material Material;
            internal int Start, Count;
        }
        private static readonly VertexAttributeDescriptor[] Layout = {
            new(VertexAttribute.Position), new(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
            new(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4),
            new(VertexAttribute.TexCoord2, VertexAttributeFormat.Float32, 4),
            new(VertexAttribute.TexCoord3, VertexAttributeFormat.Float32, 4),
            new(VertexAttribute.TexCoord4, VertexAttributeFormat.Float32, 4),
            new(VertexAttribute.TexCoord5, VertexAttributeFormat.Float32, 4),
            new(VertexAttribute.TexCoord6, VertexAttributeFormat.Float32, 3),
            new(VertexAttribute.TexCoord7, VertexAttributeFormat.Float32, 4) };
        // Indices come from the validated sprite geometry and are offset by the same
        // contiguous vertex ranges used by RebuildTopology, never from a caller.
        private const MeshUpdateFlags UploadFlags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
        private readonly GameObject root;
        private readonly Mesh mesh;
        private readonly MeshRenderer renderer;
        private readonly CharacterAppearanceComposer composer;
        private readonly CharacterDigestionView digestion;
        private readonly bool pixelWalkEnabled;
        private readonly float stepLength;
        private readonly float stopGraceSeconds;
        private readonly int heightPixels, swayPixels, swimLeanPixels, swimDipPixels;
        private readonly float swimStrokeSeconds;
        private readonly Vector2 carriedItemPixelOffset;
        private readonly Dictionary<Sprite, Geometry> geometry = new();
        private readonly Dictionary<Texture, Material> materials = new();
        private Texture boundGarmentWetness, boundDigestionMeals;
        private readonly Dictionary<string, Figure> figures = new(StringComparer.Ordinal);
        private readonly List<Figure> drawing = new();
        private readonly List<CarriedVisual> cargo = new();
        private readonly List<string> removed = new();
        private readonly List<int> indices = new();
        private readonly List<Run> runs = new();
        private readonly List<DungeonStory.World.Spatial.CellCoord> hotSpringAnchors = new();
        private long hotSpringLayoutRevision = -1;
        private GridWorld hotSpringWorld;
        private readonly Func<string, string, bool> partPresent;
        private LocalVertex[] local = Array.Empty<LocalVertex>();
        private Vertex[] vertices = Array.Empty<Vertex>();
        private Pose[] poses = Array.Empty<Pose>();
        private Material[] submitted = Array.Empty<Material>();
        private GridWorld world;
        private DungeonWaterView water;
        private Matrix4x4 mapping;
        private Vector3 normal;
        private Vector4 verticalPlane, horizontalPlane;
        private float cellWidth = 1;
        private long generation;
        private int drawingCount, vertexCount, runCount;
        private bool topologyDirty, posesDirty;
        private Bounds submittedBounds;
        private int lastDrawFrame = -1;
        private double lastDrawStep;
        private double lastAnimationSeconds=double.NaN;
        private string selectedActor;
        private readonly ContactShadowBatch contactShadows;
        private readonly ProjectedSilhouetteBatch projectedShadows;
        private readonly CharacterWaterDrops waterDrops;
        private readonly ItemSpriteBatch carriedItems;
        private readonly CharacterClothingWetness clothingWetness = new();
        private double lastWaterDetailTime = double.NaN;
        private static readonly int GarmentWetnessId = Shader.PropertyToID("_GarmentWetness");
        private static readonly int DigestionMealsId = Shader.PropertyToID("_DigestionMeals");
        private static readonly int WetTimeId = Shader.PropertyToID("_CharacterWetTime");
        private static readonly int LiquidTimeId = Shader.PropertyToID("_CharacterLiquidTime");
        private readonly Vector2 contactShadowSize;
        private readonly byte contactShadowOpacity;
        private Mesh outlineMesh;
        private MeshRenderer outlineRenderer;
        private Vertex[] outlineVertices = Array.Empty<Vertex>();
        private readonly List<int> outlineIndices = new();
        private readonly Dictionary<Material, Material> outlineMaterials = new();
        private Figure outlinedFigure;
        private LocalVertex[] outlinedGeometry;
        private Pose outlinedPose;
        private bool outlineValid;

        internal void Select(string actor)
        {
            if (selectedActor == actor) return;
            selectedActor = actor; outlineValid = false;
            RefreshOutline();
        }

        private void RefreshOutline()
        {
            if (selectedActor == null || !figures.TryGetValue(selectedActor, out var figure) ||
                figure.Seen != generation || figure.DrawIndex >= drawingCount || figure.Vertices.Length == 0)
            { if (outlineRenderer != null) outlineRenderer.enabled = false; outlineValid = false; return; }
            var pose = poses[figure.DrawIndex];
            if (outlineValid && outlinedFigure == figure && outlinedGeometry == figure.Vertices && outlinedPose.Matches(pose)) return;
            if (outlineMesh == null)
            {
                var child = new GameObject("Selected character outline") { layer = root.layer };
                child.transform.SetParent(root.transform, false);
                outlineMesh = new Mesh { name = "Selected character outline", indexFormat = IndexFormat.UInt32 };
                outlineMesh.MarkDynamic(); child.AddComponent<MeshFilter>().sharedMesh = outlineMesh;
                outlineRenderer = child.AddComponent<MeshRenderer>();
                outlineRenderer.shadowCastingMode = ShadowCastingMode.Off; outlineRenderer.receiveShadows = false;
            }
            bool geometryChanged = outlinedGeometry != figure.Vertices;
            int count = figure.Vertices.Length * 8;
            if (outlineVertices.Length < count) Array.Resize(ref outlineVertices, Mathf.NextPowerOfTwo(count));
            if (outlineMesh.vertexCount < count)
            { outlineMesh.SetVertexBufferParams(Mathf.NextPowerOfTwo(count), Layout); geometryChanged = true; }
            var min = Vector3.positiveInfinity; var max = Vector3.negativeInfinity;
            int copy = 0;
            for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++)
            {
                if (x == 0 && y == 0) continue;
                var offset = (pose.Right * x + pose.Up * y) * figure.PixelSize;
                // All pieces' silhouettes sit behind the complete body, so internal seams stay unlit.
                var origin = pose.Origin - pose.Normal * (Math.Max(1, figure.Plan.Pieces.Count) * .000001f * .5f);
                for (int i = 0; i < figure.Vertices.Length; i++)
                {
                    var localPoint = figure.Vertices[i];
                    var p=SwimPoint(localPoint,pose,out var swim,out var swimRange);
                    var v = origin + pose.Right * p.x + pose.Up * p.y + offset;
                    outlineVertices[copy * figure.Vertices.Length + i] = new Vertex { Position = v,
                        Color = new Color32(255, 232, 151, pose.Tint.a), Uv = localPoint.Uv,
                        AffiliationAndAnchor = new Vector4(pose.AffiliationOutline, pose.Origin.x, pose.Origin.y, 0f),
                        ClipDistance = ClipDistances(pose,v), Wetness=pose.Wetness, LiquidMotion=pose.LiquidMotion, DigestionRegion=pose.DigestionRegion, SwimData=swim, SwimRange=swimRange };
                    min = Vector3.Min(min,v); max = Vector3.Max(max,v);
                }
                copy++;
            }
            outlineMesh.SetVertexBufferData(outlineVertices,0,0,count,0,UploadFlags);
            if (geometryChanged)
            {
                outlineIndices.Clear();
                var selectionMaterials = new Material[figure.Segments.Length];
                foreach (var segment in figure.Segments)
                    for (int c = 0; c < 8; c++) foreach (int index in segment.Indices)
                        outlineIndices.Add(c * figure.Vertices.Length + index);
                outlineMesh.subMeshCount = figure.Segments.Length;
                outlineMesh.SetIndexBufferParams(outlineIndices.Count,IndexFormat.UInt32);
                outlineMesh.SetIndexBufferData(outlineIndices,0,0,outlineIndices.Count,UploadFlags);
                for (int i = 0; i < figure.Segments.Length; i++)
                {
                    var material = figure.Segments[i].Material;
                    if (!outlineMaterials.TryGetValue(material,out var silhouette))
                    {
                        silhouette = new Material(material) { name = "Selection silhouette", renderQueue = material.renderQueue - 1 };
                        silhouette.SetFloat("_Silhouette",1); outlineMaterials.Add(material,silhouette);
                    }
                    selectionMaterials[i] = silhouette;
                }
                outlineRenderer.sharedMaterials = selectionMaterials;
            }
            var bounds = new Bounds((min+max)*.5f,max-min);
            int first = 0;
            for (int i = 0; i < figure.Segments.Length; i++)
            {
                int length = figure.Segments[i].Indices.Length * 8;
                outlineMesh.SetSubMesh(i,new SubMeshDescriptor(first,length) { vertexCount = count, bounds = bounds },UploadFlags);
                first += length;
            }
            outlineMesh.bounds = bounds; outlineRenderer.enabled = true;
            outlinedFigure = figure; outlinedGeometry = figure.Vertices; outlinedPose = pose; outlineValid = true;
        }

        internal CharacterSpriteBatch(Transform parent, string name, CharacterAppearanceCatalogSO catalog, CharacterPaletteAtlas sharedAtlas = null, bool visitorOutline = false)
        {
            this.visitorOutline = visitorOutline;
            catalog.ValidatePixelWalk();
            pixelWalkEnabled = catalog.PixelWalkEnabled;
            stepLength = catalog.StepLengthCell;
            stopGraceSeconds = catalog.StopGraceSeconds;
            heightPixels = catalog.HeightPixels; swayPixels = catalog.SwayPixels;
            swimStrokeSeconds=catalog.SwimStrokeSeconds;swimLeanPixels=catalog.SwimLeanPixels;swimDipPixels=catalog.SwimDipPixels;
            carriedItemPixelOffset = catalog.CarriedItemPixelOffset;
            composer = new CharacterAppearanceComposer(catalog, batchUploads: true, sharedAtlas: sharedAtlas);
            digestion = new CharacterDigestionView(composer);
            root = new GameObject(name) { layer = parent.gameObject.layer };
            root.transform.SetParent(parent, false);
            contactShadows=new ContactShadowBatch(root.transform,"Character contact shadows");
            projectedShadows=new ProjectedSilhouetteBatch(root.transform,"Character projected silhouettes");
            waterDrops=new CharacterWaterDrops(root.transform);
            carriedItems=new ItemSpriteBatch(root.transform);
            contactShadowSize=catalog.ContactShadowSize;contactShadowOpacity=catalog.ContactShadowOpacity;
            mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 }; mesh.MarkDynamic();
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = root.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            partPresent = (actor, slot) => world.Bodies.TryReadPart(actor, slot, out var part) && !part.Missing;
        }

        internal void SetVisible(bool visible)
        {
            if (root.activeSelf != visible)
                foreach (var figure in figures.Values) { figure.HasObservedCenter = false; figure.Motion.Reset(); figure.PoseMotion.Reset(); }
            root.SetActive(visible);
        }
        internal bool TryReadCarriedItemPosition(string actor,out Vector2 position)
        {
            if(actor != null && figures.TryGetValue(actor,out var figure) && figure.Seen==generation && figure.Plan.NativePixelScale)
            {position=figure.CarriedItemPosition;return true;}
            position=default;return false;
        }
        internal bool TryReadMouthPosition(string actor, out Vector2 position)
        {
            if (actor != null && figures.TryGetValue(actor, out var figure) && figure.Seen == generation && figure.Plan.NativePixelScale)
            { position = figure.MouthPosition; return true; }
            position = default; return false;
        }
        internal void DrawCarriedItem(string actor,Sprite sprite,Vector2 center,float depth,float scale,Color32 tint,Vector2 anchorPixels = default)
        {
            float pixelSize=figures.TryGetValue(actor,out var figure)&&figure.PixelSize>0?figure.PixelSize:1/sprite.pixelsPerUnit;
            if (figure == null) throw new InvalidOperationException("Cargo requires a drawn character.");
            cargo.Add(new CarriedVisual(figure,sprite,center-anchorPixels*(pixelSize*scale)-figure.WalkTranslation,pixelSize*scale,depth,tint));
        }

        internal Vector2 ReadBedEntry(string actor, Vector2 navigation, Vector2 bed, double elapsed,
            float speed, float progress, out float blend)
        {
            if (!figures.TryGetValue(actor, out var figure))
                figures.Add(actor, figure = new Figure { Actor = actor, WetRow = clothingWetness.Allocate() });
            bool observed = figure.HasObservedCenter && (figure.MotionGeneration == generation - 1 || figure.MotionGeneration == generation);
            var current = observed ? figure.InputCenter + figure.DisplayOffset : bed;
            var position = figure.BedEntry.Read(current, navigation, bed, world.Facilities.SimulatedSeconds,
                elapsed, speed, observed && (figure.BedGeneration == generation - 1 || figure.BedGeneration == generation),
                Mathf.SmoothStep(0, 1, Mathf.Clamp01((1 - progress) / .15f)), out blend);
            figure.BedGeneration = generation;
            return position;
        }

        internal bool TryReadDisplayPosition(GridWorld current, string actor, out Vector2 position)
        {
            if (ReferenceEquals(world,current) && actor != null && figures.TryGetValue(actor,out var figure) && figure.Seen==generation)
            { position=figure.DisplayAnchor+figure.DisplayOffset; return true; }
            position=default; return false;
        }

        internal bool TryReadBodyCenter(GridWorld current, string actor, out Vector2 position, out float standingHeight)
        {
            if (ReferenceEquals(world,current) && actor != null && figures.TryGetValue(actor,out var figure) && figure.Seen==generation)
            {
                float center = figure.SwimBodyBottom + figure.SwimBodyHeight * .5f;
                position = figure.DisplayAnchor + figure.DisplayOffset + figure.WalkTranslation + figure.MotionUp * center;
                standingHeight = figure.MotionUp.magnitude * (center + GridActorSymbols.PivotHeight);
                return true;
            }
            position=default; standingHeight=0; return false;
        }
#if UNITY_EDITOR
        internal double RenderedSeconds => lastAnimationSeconds;
        internal bool TryReadRenderedFacing(string actor, out float facing)
        {
            for (int i=0;i<drawingCount;i++)
                if (drawing[i].Actor==actor) { facing=mapping.inverse.MultiplyVector(poses[i].Right).x; return true; }
            facing=0;return false;
        }
#endif

        internal void DrawCarriedQuad(string actor,Vector2 center,Vector2 right,Vector2 up,float depth,Color32 tint)
        {
            if(!figures.TryGetValue(actor,out var figure))throw new InvalidOperationException("Cargo requires a drawn character.");
            cargo.Add(new CarriedVisual(figure,center-figure.WalkTranslation,right,up,depth,tint));
        }

        // Also runs between simulation ticks. Reuses geometry/materials and only uploads changed poses.
        internal void Animate()
        {
            if (world == null || !root.activeSelf || lastDrawFrame==Time.frameCount || lastAnimationSeconds==world.Facilities.SimulatedSeconds) return;
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var timing = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.CharacterAnimation);
#endif
            SettleMotionIfStopped();
            End();
        }

        private void Interpolate()
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var allocationScope = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.CharacterInterpolate);
#endif
            using var timing = InterpolateMarker.Auto();
            double now=world.Facilities.SimulatedSeconds;
            for(int i=0;i<drawingCount;i++)
            {
                var figure=drawing[i];
                var offset=figure.Motion.Offset(now,0)+figure.PoseMotion.Offset(now);
                if(figure.Swimming)
                {
                    figure.SwimMotion.Animate(now,swimStrokeSeconds,swimLeanPixels,swimDipPixels,
                        StringComparer.Ordinal.GetHashCode(figure.Actor),out float bob,out float lean,out bool splash,out bool strong);
                    // Calm the swim bobbing when soaking blissfully in a warm hot spring
                    float calm = 1f - figure.WarmSoak * 0.72f;
                    offset+=figure.MotionUp*((bob*calm - figure.WarmSoak * 1.8f)*figure.PixelSize);
                    float localLean=lean*calm*Mathf.Sign(poses[i].Right.x);
                    if(poses[i].Swim.w!=localLean){poses[i].Swim.w=localLean;posesDirty=true;}
                    if(splash && figure.WarmSoak < 0.35f && water!=null)
                    {
                        float x=figure.DisplayAnchor.x+offset.x+figure.SwimMotion.Direction*(strong?.25f:.18f);
                        water.SwimContact(figure.SwimMotion.Cell,x,figure.SwimMotion.Direction,strong);
                    }
                }
                // Update smooth thermal soak ramp (warms over ~3.2s in hot spring, lingers gently ~9s after exit)
                float soakDt = double.IsNaN(figure.LastWarmSoakTime) ? 0f : Mathf.Clamp((float)(now - figure.LastWarmSoakTime), 0f, 0.25f);
                figure.LastWarmSoakTime = now;
                if (soakDt > 0f)
                {
                    float targetSoak = figure.InHotSpring ? 1f : 0f;
                    float rate = figure.InHotSpring ? (1f / 3.2f) : (1f / 9.0f);
                    figure.WarmSoak = Mathf.MoveTowards(figure.WarmSoak, targetSoak, soakDt * rate);
                }
                if(figure.MotionPixelSize>0)
                    offset = new Vector2(Mathf.Round((figure.MotionTarget.x+offset.x)/figure.MotionPixelSize),
                        Mathf.Round((figure.MotionTarget.y+offset.y)/figure.MotionPixelSize))*figure.MotionPixelSize-figure.MotionTarget;
                figure.DisplayOffset=offset;
                if (!string.IsNullOrEmpty(figure.Actor))
                    visualCells[figure.Actor] = figure.ShadowFoot + offset;
                if(figure.PendingLanding && now>=figure.LandingAt)
                {
                    water?.Footstep(figure.LandingFoot/cellWidth,figure.Actor,true);
                    figure.PendingLanding=false;figure.ShadowVisible=!figure.WasAirborne;
                }
                var origin=figure.TargetOrigin+mapping.MultiplyVector(offset);
                // A stationary work pose owns the displayed offset. It must not feed
                // its pixel shifts back into footsteps, tilt or squash and stretch.
                bool canBreathe = !figure.FeetPlanted && !figure.Swimming && !figure.WasAirborne && !figure.PendingLanding
                    && figure.MotionUp.y > 0.5f && Mathf.Abs(figure.MotionUp.x) < 0.25f;
                CharacterWalkBounce.Evaluate(
                    ref figure.WalkBounce,
                    figure.MotionTarget + offset,
                    figure.Motion.Direction(now),
                    pixelWalkEnabled && canBreathe,
                    canBreathe,
                    now,
                    stepLength,
                    out float hopCells,
                    out float tiltRad,
                    out float scaleX,
                    out float scaleY,
                    out float shadowFactor);
                if (figure.WarmSoak > 0.01f && !figure.WasAirborne && !figure.PendingLanding && figure.MotionUp.y > 0.5f)
                {
                    // Drowsy warm hot-spring relaxation: slow deep breathing + gentle dreamy lean
                    float seed = (StringComparer.Ordinal.GetHashCode(figure.Actor ?? string.Empty) & 1023) * 0.006135923f;
                    float t = (float)(now % 4096.0);
                    float s = figure.WarmSoak;
                    tiltRad += Mathf.Sin(t * 0.72f + seed) * (2.6f * Mathf.Deg2Rad) * s;
                    scaleY *= 1f - 0.024f * s + Mathf.Sin(t * 0.92f + seed) * 0.014f * s;
                    scaleX *= 1f + 0.012f * s - Mathf.Sin(t * 0.92f + seed) * 0.007f * s;
                }
                if (now >= figure.ShakeStart && now < figure.ShakeUntil && !figure.Swimming)
                {
                    // Wet beastfolk fur shake-off micro-animation (rapid side-to-side waddle + fluff stretch)
                    float dur = Mathf.Max(0.05f, (float)(figure.ShakeUntil - figure.ShakeStart));
                    float t = Mathf.Clamp01((float)(now - figure.ShakeStart) / dur);
                    float env = Mathf.Sin(t * Mathf.PI);
                    float osc = Mathf.Sin((float)(now - figure.ShakeStart) * 44f);
                    tiltRad += osc * (10.5f * Mathf.Deg2Rad) * env;
                    scaleX *= 1f + (0.065f + 0.03f * Mathf.Abs(osc)) * env;
                    scaleY *= 1f - 0.04f * env;
                    hopCells += 0.045f * Mathf.Abs(osc) * env;
                }
                figure.ShadowHopFactor = shadowFactor;
                figure.WalkTranslation = figure.MotionUp * hopCells;
                CharacterWalkBounce.ApplyFootPivot(
                    origin, figure.BaseRight, figure.BaseUp, GridActorSymbols.PivotHeight,
                    hopCells, tiltRad, scaleX, scaleY,
                    out var finalOrigin, out var finalRight, out var finalUp);
                var previousWindows=figure.PassageWindows;
                ApplyPassageClip(figure,ref poses[i],now);
                if(previousWindows!=figure.PassageWindows)posesDirty=true;
                var appAngles = figure.HasAppendages ? EvaluateAppendages(figure, now, hopCells) : Vector4.zero;
                float warmBlush = Mathf.Round(figure.WarmSoak * 40f) * 0.025f;
                if(poses[i].Origin==finalOrigin && poses[i].Right==finalRight && poses[i].Up==finalUp && poses[i].AppendageAngles==appAngles && poses[i].WarmBlush==warmBlush)continue;
                poses[i].Origin=finalOrigin; poses[i].Right=finalRight; poses[i].Up=finalUp; poses[i].AppendageAngles=appAngles; poses[i].WarmBlush=warmBlush; posesDirty=true;
            }
            contactShadows.Begin(); carriedItems.Begin();
            for(int i=0;i<drawingCount;i++)
            {
                var figure=drawing[i];
                if(figure.ShadowVisible)
                {
                    float sf = figure.ShadowHopFactor > 0f ? figure.ShadowHopFactor : 1f;
                    contactShadows.Add(mapping, figure.ShadowFoot + figure.DisplayOffset, figure.ShadowSize * sf, (byte)(contactShadowOpacity * figure.PassageOpacity * sf));
                }
            }
            for(int i=0;i<cargo.Count;i++)
            {
                var item=cargo[i];
                var center=item.Center+item.Owner.DisplayOffset+item.Owner.WalkTranslation;
                var tint=item.Tint; tint.a=(byte)Mathf.RoundToInt(tint.a*item.Owner.PassageOpacity);
                if(item.Sprite)carriedItems.Add(item.Sprite,center,item.PixelSize,item.Depth,tint,mapping,item.Owner.PassageWindows);
                else carriedItems.AddQuad(center,item.Right,item.Up,item.Depth,tint,mapping,item.Owner.PassageWindows);
            }
        }

        // Views may retain their mesh while stationary without calling Begin/Draw.
        // Remove the previous draw's translation before rendering that retained mesh.
        internal void SettleMotionIfStopped()
        {
            if (world == null || lastDrawFrame == Time.frameCount || world.Facilities.SimulatedSeconds == lastDrawStep) return;
            using var timing = SettleMarker.Auto();
            bool changed = false;
            double seconds = world.Facilities.SimulatedSeconds;
            digestion.Prepare();
            for (int i = 0; i < drawingCount; i++)
            {
                var figure = drawing[i];
                if (!string.IsNullOrEmpty(figure.Actor))
                    visualCells[figure.Actor] = figure.ShadowFoot + figure.DisplayOffset;
                var pose = poses[i];
                var meal=digestion.Read(figure.Actor,out var stomach);
                if(pose.LiquidMotion.z!=meal.x||pose.LiquidMotion.w!=meal.y||!pose.DigestionRegion.Equals(stomach))
                {pose.LiquidMotion.z=meal.x;pose.LiquidMotion.w=meal.y;pose.DigestionRegion=stomach;changed=true;}
                var wet=ObserveWeather(figure);
                if(!pose.Wetness.Equals(wet))
                { pose.Wetness=wet;changed=true; }
                ObserveMood(figure);
                ObserveWarmSoak(figure);
                if(seconds-figure.LastMotionStep>stopGraceSeconds)
                {
                    ResetWalk(figure);
                    if(pose.WalkOffset!=Vector3.zero)
                    {figure.TargetOrigin-=pose.WalkOffset;pose.Origin-=pose.WalkOffset;pose.WalkOffset=Vector3.zero;changed=true;}
                }
                poses[i]=pose;
            }
            lastDrawStep = seconds;
            if (changed)
            {
                posesDirty = true;
            }
        }

        internal void Begin(GridWorld current, Matrix4x4 transform, float centerCellWidth = 1, DungeonWaterView water = null)
        {
            this.water = water;
            if (!float.IsFinite(centerCellWidth) || centerCellWidth <= 0)
                throw new ArgumentOutOfRangeException(nameof(centerCellWidth));
            if (!ReferenceEquals(world, current))
            {
                foreach (var actor in figures.Keys) composer.Release(actor);
                figures.Clear(); drawing.Clear(); world = current; topologyDirty = true;
                digestion.Bind(current);
                waterDrops.Clear();clothingWetness.Clear();lastWaterDetailTime=double.NaN;
            }
            if (mapping != transform || cellWidth != centerCellWidth)
                foreach (var figure in figures.Values) { figure.HasObservedCenter = false; figure.Motion.Reset(); figure.PoseMotion.Reset(); }
            cellWidth = centerCellWidth;
            if (mapping != transform)
            { var inverse = transform.inverse; verticalPlane = inverse.GetRow(1); horizontalPlane = -inverse.GetRow(0); }
            mapping = transform; normal = transform.MultiplyVector(Vector3.forward);
            generation++; drawingCount = vertexCount = 0;
            cargo.Clear();
            digestion.Prepare();
            contactShadows.Begin();
            carriedItems.Begin();
            posesDirty = false;
        }

        internal void Draw(string actor, Vector2 center, Vector2 right, Vector2 up, Color32 tint, float depth = .144f, float nativeAxisMultiplier = 1, Vector2? visibleCorner = null, float? partDepthRange = null, bool groundContact = true, Vector2? coveredUpperRight = null, Vector2? locomotionAnchor = null, float poseSpeed = 0, float passageOpacity = 1, Vector4? passageWindows = null, Vector2? flightLanding = null, bool synchronizedPose = false, bool feetPlanted = false)
        {
            using var timing = DrawMarker.Auto();
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var allocationScope = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.CharacterDrawing);
#endif
            if (!float.IsFinite(nativeAxisMultiplier) || nativeAxisMultiplier <= 0)
                throw new ArgumentOutOfRangeException(nameof(nativeAxisMultiplier));
            if (string.IsNullOrEmpty(actor)) throw new ArgumentException("Missing displayed character.");
            if (!figures.TryGetValue(actor, out var figure))
            {
                figure = new Figure { Actor = actor, WetRow = clothingWetness.Allocate(), ShadowHopFactor = 1f };
                figure.WalkBounce.Reset(actor);
                figures.Add(actor, figure);
            }
            figure.Seen = generation;
            bool onOpenStair = passageWindows.HasValue;
            // Open staircases keep characters 100% visible along the wooden treads without recessed tunnel slicing/fading.
            figure.PassageWindows = null;
            figure.PassageExitAt = double.PositiveInfinity;
            figure.PassageSpeed = poseSpeed;
            bool forcedMoving=world.Construction.Workforce.TryReadMotion(actor,out var forcedWorker) && forcedWorker.Active ||
                world.Shops.TryReadMotion(actor,out var forcedCustomer) && forcedCustomer.Active ||
                world.Defense.TryReadMotion(actor,out var forcedInvader) && forcedInvader.Active;
            if(forcedMoving){groundContact=false;poseSpeed=0;flightLanding=null;figure.FlightLanding=null;}
            figure.PassageOpacity = 1f;
            groundContact &= !onOpenStair;
            lastDrawFrame = Time.frameCount; lastDrawStep = world.Facilities.SimulatedSeconds;
            world.Appearance.TryRead(actor, out var appearance);
            var wetProfile=composer.Wetness(appearance);
            if(figure.WetProfile!=wetProfile)
            {
                figure.WetProfile=wetProfile;
                figure.WetRefreshSeconds=wetProfile?wetProfile.RefreshSeconds:1f/30;
            }
            // Lift by cutaway floor offset so standing actors on outdoor terraces/floors sample their true logical cell.
            figure.WeatherCell=new DungeonStory.World.Spatial.CellCoord(Mathf.FloorToInt(center.x),Mathf.FloorToInt(center.y+.25f));
            var equipment=world.EquipmentQuery.ReadLoadout(actor);
            var visualStyle = composer.Style(appearance);
            ObserveMood(figure);
            Vector4 wet;
            using (WeatherMarker.Auto()) wet=ObserveWeather(figure,equipment,visualStyle);
            var plan = composer.GetPlan(actor, world.Bodies.ReadBodyPlan(actor), equipment,
                partPresent, world.Bodies.AttachmentRevision(actor), appearance, world.Bodies, figure.Conditions.Read(world, actor, water));
            if (!ReferenceEquals(figure.Plan, plan)) { Compile(figure, plan); topologyDirty = true; }
            if (drawingCount == drawing.Count) { drawing.Add(figure); topologyDirty = true; }
            else if (!ReferenceEquals(drawing[drawingCount], figure)) { drawing[drawingCount] = figure; topologyDirty = true; }
            if (drawingCount == poses.Length) Array.Resize(ref poses, Math.Max(16, poses.Length * 2));
            // Styled source pixels use the caller's cell scale; age remains in its
            // incoming axes. Preserve the original common foot pivot when removing
            // legacy symbol sizing. Fallback rig geometry keeps its existing scale.
            var motionCenter = center;
            figure.InputCenter = center;
            if (plan.NativePixelScale)
            {
                var originalUp = up;
                float size=(Mathf.Abs(right.x)+Mathf.Abs(right.y))*nativeAxisMultiplier;
                // Bed entry has already completed its standing approach. Keep the
                // native artwork on orthogonal pixel axes during the reclining pose.
                if(Mathf.Abs(up.x)>Mathf.Abs(up.y))
                {
                    up=new Vector2(Mathf.Sign(up.x)*size,0);
                    right=new Vector2(0,Mathf.Sign(right.y)*size);
                }
                else
                {
                    up=new Vector2(0,Mathf.Sign(up.y)*size);
                    right=new Vector2(Mathf.Sign(right.x)*size,0);
                }
                center += (up - originalUp) * GridActorSymbols.PivotHeight;
            }
            figure.SwimMotion.Observe(world,water,actor,motionCenter,groundContact && visibleCorner==null && up.y>0);
            if(!forcedMoving && figure.SwimMotion.HasBank)center.y=figure.SwimMotion.BankY+up.y*GridActorSymbols.PivotHeight;
            bool swimming=!forcedMoving && figure.SwimMotion.Amount>.001f;
            float swimSurface=figure.SwimMotion.Surface;
            figure.Swimming=swimming;
            ObserveWarmSoak(figure);
            if(swimming)
            {
                float floating=swimSurface-up.y*(figure.SwimBodyBottom+figure.SwimBodyHeight*figure.SwimMotion.BodyDepth);
                center.y=Mathf.Lerp(center.y,floating,figure.SwimMotion.Amount);
            }
            // One pose per draw, so multiple views of the same actor retain distinct positions.
            bool footContact = !swimming && !flightLanding.HasValue && groundContact && visibleCorner==null && up.y>0 && Mathf.Abs(up.x)<Mathf.Abs(up.y) &&
                !(world.Construction.Workforce.TryReadWorker(actor,out var shadowWorker) && (shadowWorker.IsCarried || shadowWorker.TravelLift>0));
            figure.CanDrip=footContact;
            figure.ShadowVisible=footContact;
            figure.ShadowFoot=center-up*GridActorSymbols.PivotHeight;
            figure.ShadowSize=contactShadowSize*up.magnitude;
            figure.FeetPlanted = feetPlanted;
            synchronizedPose |= feetPlanted;
            bool continuous=!synchronizedPose && figure.MotionGeneration==generation-1;
            if(synchronizedPose) locomotionAnchor=null;
            var logicalAnchor = locomotionAnchor ?? center;
            // A cancelled traversal returns toward its departure, never through an unreached landing.
            bool reachedLanding = figure.FlightLanding.HasValue && figure.FlightDirection != 0 &&
                (logicalAnchor.x-figure.FlightLanding.Value.x)*figure.FlightDirection >= -.001f;
            Vector2? landing = continuous && reachedLanding && figure.FlightLanding.HasValue &&
                (!flightLanding.HasValue || Vector2.SqrMagnitude(flightLanding.Value-figure.FlightLanding.Value)>.01f)
                ? figure.FlightLanding : null;
            bool airborne = flightLanding.HasValue || figure.WasAirborne;
            figure.WasAirborne=flightLanding.HasValue;
            figure.FlightLanding=flightLanding;
            if(flightLanding.HasValue)figure.FlightDirection=Mathf.Sign(flightLanding.Value.x-logicalAnchor.x);
            if(!groundContact || visibleCorner!=null || !continuous)
                figure.PendingLanding=false;
            if(landing.HasValue)
            {
                figure.PendingLanding=true;figure.LandingFoot=landing.Value-up*GridActorSymbols.PivotHeight;
                figure.HasFoot=false;
            }
            if(figure.PendingLanding)figure.ShadowVisible=false;
            ObserveFoot(figure, actor, center-up*GridActorSymbols.PivotHeight, footContact && !figure.PendingLanding);
            figure.DisplayAnchor=center;
            figure.MotionGeneration=generation; figure.MotionUp=up; figure.MotionTarget=center;
            figure.MotionPixelSize=plan.NativePixelScale?figure.PixelSize*up.magnitude:0;
            var anchor = locomotionAnchor ?? center;
            double motionSeconds=world.Facilities.SimulatedSeconds;
            if(continuous && figure.PoseAnchored!=locomotionAnchor.HasValue)
            {
                // Carrying/incapacitation can change the source of the anchor. Preserve
                // the submitted combined position when moving the local pose into it.
                figure.Motion.Rebase(figure.PoseMotion.Read(motionSeconds));
                figure.PoseMotion.Reset();
                figure.PoseMotion.Observe(Vector2.zero,motionSeconds,poseSpeed,false);
            }
            figure.Motion.Observe(anchor,motionSeconds,world.WorkStepDurationSeconds,continuous,poseSpeed,airborne,landing);
            if(landing.HasValue)figure.LandingAt=figure.Motion.WaypointAt;
            if (!passageWindows.HasValue && figure.PassageWindows.HasValue && double.IsPositiveInfinity(figure.PassageExitAt))
                figure.PassageExitAt = Math.Max(motionSeconds,figure.Motion.CompletesAt());
            // Finish the observed logical stride before changing the local furniture
            // alignment. Adding both velocities would accelerate the character on exit.
            figure.PoseMotion.Observe(center-anchor,motionSeconds,poseSpeed,
                continuous,
                figure.Motion.CompletesAt());
            figure.PoseAnchored=locomotionAnchor.HasValue;
            // Keep all body/clothing and hand attachments on the current rendered
            // travel direction. Reclining and stationary interaction poses retain
            // their authored axes; direction does not change simulation state.
            if (locomotionAnchor.HasValue && visibleCorner==null && up.y>0 && Mathf.Abs(right.y)<.001f)
            {
                var movement=figure.Motion.Direction(motionSeconds);
                if (Mathf.Abs(movement.x)>.001f) right.x=Mathf.Abs(right.x)*Mathf.Sign(movement.x);
            }
            if(forcedMoving || feetPlanted)ResetWalk(figure);
            var walk = Vector3.zero;
            figure.CarriedItemPosition = center + right*(carriedItemPixelOffset.x*figure.PixelSize) +
                up*(carriedItemPixelOffset.y*figure.PixelSize-GridActorSymbols.PivotHeight) + figure.WalkTranslation;
            figure.MouthPosition = center + up * (figure.SwimBodyBottom + figure.SwimBodyHeight * (visualStyle?.MouthHeight ?? .75f)) +
                right * ((visualStyle?.MouthForwardPixels ?? 14) * figure.PixelSize) + figure.WalkTranslation;
            if(swimming)figure.CarriedItemPosition.y=Mathf.Max(figure.CarriedItemPosition.y,swimSurface+.08f);
            var meal=digestion.Read(actor,out var stomach);
            var pose = new Pose {
                AffiliationOutline = world.Residents.TryReadAllegiance(actor,out var side) && side==DungeonStory.World.Residents.CharacterAllegiance.Hostile ? 1 : visitorOutline ? 2 : 0,
                Origin = mapping.MultiplyPoint3x4(new Vector3(center.x, center.y, depth)) + walk, WalkOffset = walk,
                Right = mapping.MultiplyVector(new Vector3(right.x, right.y, 0)),
                Up = mapping.MultiplyVector(new Vector3(up.x, up.y, 0)),
                Normal = partDepthRange.HasValue ? normal * (partDepthRange.Value / (Math.Max(1, plan.Pieces.Count) * .000001f)) : normal, Tint = tint,
                Start = vertexCount, Count = figure.Vertices.Length, Wetness=wet,
                LiquidMotion=new Vector4((float)figure.LastMotionStep,(StringComparer.Ordinal.GetHashCode(actor)&1023)/1024f,meal.x,meal.y), DigestionRegion=stomach, Swim=swimming && plan.NativePixelScale?new Vector4(figure.SwimBodyBottom,1/Mathf.Max(.001f,figure.SwimBodyHeight),figure.PixelSize,0):Vector4.zero };
            // Authored furniture exposes the head-side region: x <= edge, y >= surface.
            // Evaluate in cell coordinates even when the whole grid is transformed.
            // Translucent water renders in front of characters (z = -0.312), so let submerged bodies stay softly
            // visible underwater, while clipping cleanly at the solid basin floor below so legs/tails never poke through floors.
            if (swimming && water != null)
            {
                float floorY = water.WaterFloorSurface(figure.SwimMotion.Cell);
                pose.ClipPlane = verticalPlane;
                pose.ClipPlane.w -= floorY;
            }
            if (visibleCorner is Vector2 corner)
            {
                pose.ClipPlane = verticalPlane;
                pose.ClipPlane.w -= corner.y;
                pose.ClipPlaneX = horizontalPlane;
                pose.ClipPlaneX.w += corner.x;
            }
            if(coveredUpperRight is Vector2 cover)
            {
                pose.CoverPlaneX=horizontalPlane;pose.CoverPlaneX.w+=cover.x;
                // Hide the raised far arm above the cover, while retaining the neck
                // below this corner. The foreground cloth supplies the visible edge.
                pose.CoverPlaneY=-verticalPlane;pose.CoverPlaneY.w+=cover.y;
            }
            figure.TargetOrigin=pose.Origin;
            figure.BaseRight=pose.Right;
            figure.BaseUp=pose.Up;
            // Compare final snapped positions, not a raw target against last frame's display.
            // A redraw at the same source pixel must not force a complete vertex upload.
            figure.DisplayOffset=figure.Motion.Offset(motionSeconds,0)+figure.PoseMotion.Offset(motionSeconds);
            if(figure.MotionPixelSize>0)
                figure.DisplayOffset=new Vector2(Mathf.Round((center.x+figure.DisplayOffset.x)/figure.MotionPixelSize),
                    Mathf.Round((center.y+figure.DisplayOffset.y)/figure.MotionPixelSize))*figure.MotionPixelSize-center;
            if (!string.IsNullOrEmpty(actor))
                visualCells[actor] = figure.ShadowFoot + figure.DisplayOffset;
            pose.Origin+=mapping.MultiplyVector(figure.DisplayOffset);
            ApplyPassageClip(figure,ref pose,motionSeconds);
            if (!posesDirty && !poses[drawingCount].Matches(pose)) posesDirty = true;
            figure.DrawIndex = drawingCount;
            poses[drawingCount++] = pose;
            vertexCount += figure.Vertices.Length;
        }
        private void ApplyPassageClip(Figure figure, ref Pose pose, double now)
        {
            if (!figure.PassageWindows.HasValue) return;
            var windows = figure.PassageFullWindows;
            if (!double.IsPositiveInfinity(figure.PassageExitAt))
            {
                // Stepping from the recessed doorway onto the floor reveals the legs
                // at walking speed. Logical arrival never removes the mask in one frame.
                float foot = figure.ShadowFoot.y + figure.DisplayOffset.y - figure.MotionPixelSize;
                float travel = figure.PassageSpeed * Mathf.Max(0,(float)(now-figure.PassageExitAt));
                bool upper = Mathf.Abs(foot-windows.z) < Mathf.Abs(foot-windows.x);
                float edge = Mathf.MoveTowards(upper ? windows.z : windows.x,foot,travel);
                if (upper) windows.z=edge; else windows.x=edge;
                if (edge==foot)
                {
                    figure.PassageWindows=null;
                    pose.ClipPlane=pose.ClipPlaneX=pose.CoverPlaneX=pose.CoverPlaneY=Vector4.zero;
                    return;
                }
            }
            figure.PassageWindows=windows;
            pose.ClipPlane=verticalPlane; pose.ClipPlane.w-=windows.x;
            pose.ClipPlaneX=-verticalPlane; pose.ClipPlaneX.w+=windows.w;
            pose.CoverPlaneX=-verticalPlane; pose.CoverPlaneX.w+=windows.y;
            pose.CoverPlaneY=verticalPlane; pose.CoverPlaneY.w-=windows.z;
        }

        private void ObserveFoot(Figure figure, string actor, Vector2 foot, bool contact)
        {
            if (water == null || !contact) { figure.HasFoot = false; figure.FootDistance = 0; return; }
            // Rebinds, hidden actors and large jumps establish a new observation without an impact.
            bool consecutive = figure.HasFoot && figure.HasObservedCenter && figure.ObservedGeneration == generation - 1;
            float distance = consecutive ? Vector2.Distance(figure.LastFoot, foot) / cellWidth : 0;
            if (!consecutive) figure.FootDistance = 0;
            figure.LastFoot = foot; figure.HasFoot = true;
            if (distance > stepLength * 2) { figure.FootDistance = 0; return; }
            figure.FootDistance += distance;
            if (figure.FootDistance < stepLength) return;
            figure.FootDistance %= stepLength;
            water.Footstep(foot / cellWidth, actor);
        }

        private Vector3 WalkOffset(Figure figure, Vector2 center, Vector2 right, Vector2 up)
        {
            float distance = Vector2.Distance(center, figure.PreviousCenter) / cellWidth;
            bool consecutive = figure.HasObservedCenter && figure.ObservedGeneration == generation - 1;
            double seconds = world.Facilities.SimulatedSeconds;
            figure.PreviousCenter = center; figure.HasObservedCenter = true;
            figure.ObservedGeneration = generation;
            // Horizontal up means lying/carried. Rebinds, skipped observation and
            // jumps beyond a full stride begin from contact instead of adding motion.
            if (!pixelWalkEnabled || !consecutive || figure.Swimming || figure.WasAirborne || up.y <= 0 || Mathf.Abs(up.x) > Mathf.Abs(up.y) ||
                distance > stepLength * 2)
            { ResetWalk(figure); figure.LastMotionStep = seconds; return Vector3.zero; }
            if (distance <= .000001f)
            {
                // Brief gaps between movement updates retain the same footstep.
                if (seconds - figure.LastMotionStep > stopGraceSeconds) ResetWalk(figure);
                return mapping.MultiplyVector(new Vector3(figure.WalkTranslation.x, figure.WalkTranslation.y, 0));
            }
            figure.LastMotionStep = seconds;
            figure.WalkPhase = Mathf.Repeat(figure.WalkPhase + distance / stepLength, 2);
            float weight = Mathf.Sin(Mathf.PI * figure.WalkPhase);
            // A shorter lift leaves more of each step at ground contact.
            float liftWeight = weight * weight;
            int lift = Mathf.RoundToInt(heightPixels * liftWeight * liftWeight);
            int sway = Mathf.RoundToInt(swayPixels * weight);
            Vector2 offset = (right * sway + up * lift) * figure.PixelSize;
            figure.WalkTranslation = offset;
            return mapping.MultiplyVector(new Vector3(offset.x, offset.y, 0));
        }

        private static void ResetWalk(Figure figure)
        {
            figure.CarriedItemPosition -= figure.WalkTranslation;
            figure.WalkPhase = 0;
            figure.WalkTranslation = Vector2.zero;
        }

        private Geometry ReadGeometry(Sprite sprite)
        {
            if (geometry.TryGetValue(sprite, out var shape)) return shape;
            var texture = sprite.texture;
            if (!materials.TryGetValue(texture, out var material))
            {
                var shader = Resources.Load<Shader>("LayeredCharacter");
                if (shader == null) throw new InvalidOperationException("Missing LayeredCharacter shader.");
                material = new Material(shader) { name = "Character atlas " + texture.name, mainTexture = texture };
                material.SetFloat("_CharacterGeometry", 1);
                if (composer.TrySurface(texture, out var surface))
                {
                    material.SetTexture("_SurfaceMap", surface);
                    material.SetFloat("_HasSurfaceMap", 1);
                    material.SetFloat("_SurfaceLighting", 1);
                }
                if(composer.TryWetSurface(texture,out var wet))
                { material.SetTexture("_WetMap",wet);material.SetFloat("_HasWetMap",1); }
                if(composer.TryLiquid(texture,out var liquid)) material.SetTexture("_LiquidMap",liquid);
                material.SetTexture(GarmentWetnessId, boundGarmentWetness);
                material.SetTexture(DigestionMealsId, boundDigestionMeals);
                materials.Add(texture, material);
            }
            shape = new Geometry(sprite, material);
            // Palette tiles have bounded lifetimes; their geometry belongs to the figure.
            // Keeping destroyed tiles here would retain arrays after every dye change.
            if ((sprite.hideFlags & HideFlags.DontSave) == 0) geometry.Add(sprite, shape);
            return shape;
        }
        private void Compile(Figure figure, CharacterDrawPlan plan)
        {
            using var timing = CompileMarker.Auto();
            figure.DripPoints=Array.Empty<Vector2>();
            figure.HasAppendages = false;
            var points = new List<LocalVertex>();
            var segments = new Segment[plan.Pieces.Count];
            int primaryIndex = 0;
            for (int p = 0; p < plan.Pieces.Count; p++)
                if (plan.Pieces[p].Appendage == CharacterVisualStyleSO.AppendageKind.None) { primaryIndex = p; break; }
            for (int p = 0; p < plan.Pieces.Count; p++)
            {
                var piece = plan.Pieces[p]; var shape = ReadGeometry(piece.Sprite);
                byte appKind = (byte)piece.Appendage;
                if (appKind != 0) figure.HasAppendages = true;
                if(p==primaryIndex && plan.NativePixelScale)
                {
                    var silhouette = plan.Silhouette;
                    if (figure.WetProfile && silhouette.EdgeCount > 0)
                    {
                        var edges = new Vector2[silhouette.EdgeCount];
                        for(int i=0;i<edges.Length;i++) edges[i]=(piece.Position+Vector2.Scale(silhouette.EdgeAt(i),piece.Scale))*plan.WorldScale-new Vector2(0,GridActorSymbols.PivotHeight);
                        figure.DripPoints=edges;
                    }
                    figure.DripFloor=(piece.Position.y+silhouette.Floor*piece.Scale.y)*plan.WorldScale-GridActorSymbols.PivotHeight;
                    figure.SwimBodyBottom=figure.DripFloor;
                    figure.SwimBodyHeight=silhouette.BodyHeight*Mathf.Abs(piece.Scale.y)*plan.WorldScale;
                }
                if(p==primaryIndex && !plan.NativePixelScale)
                {
                    float low=piece.Sprite.bounds.min.y,high=piece.Sprite.bounds.max.y;
                    figure.SwimBodyBottom=(piece.Position.y+low*piece.Scale.y)*plan.WorldScale-GridActorSymbols.PivotHeight;
                    figure.SwimBodyHeight=(high-low)*Mathf.Abs(piece.Scale.y)*plan.WorldScale;
                }
                var pivotLocal = piece.Position * plan.WorldScale - new Vector2(0, GridActorSymbols.PivotHeight);
                int start = points.Count;
                for (int i = 0; i < shape.Vertices.Length; i++)
                {
                    var v = (piece.Position + Vector2.Scale(shape.Vertices[i], piece.Scale)) * plan.WorldScale - new Vector2(0, GridActorSymbols.PivotHeight);
                    points.Add(new LocalVertex(new Vector3(v.x, v.y, piece.Order * .000001f), shape.Uv[i],
                        plan.NativePixelScale?piece.Sprite.pixelsPerUnit/(piece.Sprite.texture.width*piece.Scale.x*plan.WorldScale):0,
                        new Vector2(piece.Sprite.textureRect.xMin/piece.Sprite.texture.width,piece.Sprite.textureRect.xMax/piece.Sprite.texture.width),
                        pivotLocal, appKind));
                }
                var triangles = new int[shape.Triangles.Length];
                for (int i = 0; i < triangles.Length; i++) triangles[i] = start + shape.Triangles[i];
                segments[p] = new Segment(shape.Material, triangles);
            }
            // Compiled styled plans preserve the source PPU in their atlas sprite.
            // Translation uses the same authored display scale as body geometry.
            figure.PixelSize = plan.Pieces.Count == 0 ? 0 :
                plan.WorldScale / plan.Pieces[primaryIndex].Sprite.pixelsPerUnit;
            figure.HasObservedCenter = false;
            figure.Plan = plan; figure.Vertices = points.ToArray(); figure.Segments = segments;
        }

        private void RebuildTopology()
        {
            if (local.Length < vertexCount) Array.Resize(ref local, Mathf.NextPowerOfTwo(vertexCount));
            indices.Clear(); runCount = 0;
            for (int f = 0; f < drawingCount; f++)
            {
                var figure = drawing[f]; int start = poses[f].Start;
                Array.Copy(figure.Vertices, 0, local, start, figure.Vertices.Length);
                foreach (var segment in figure.Segments)
                {
                    if (runCount == 0 || runs[runCount - 1].Material != segment.Material)
                    {
                        if (runCount == runs.Count) runs.Add(new Run());
                        var run = runs[runCount++]; run.Material = segment.Material; run.Start = indices.Count; run.Count = 0;
                    }
                    foreach (int index in segment.Indices) indices.Add(start + index);
                    runs[runCount - 1].Count += segment.Indices.Length;
                }
            }
        }

        private static Vector4 ClipDistances(in Pose pose,Vector3 vertex)
        {
            if(pose.ClipPlane==Vector4.zero)return Vector4.one;
            var point=new Vector4(vertex.x,vertex.y,vertex.z,1);
            return new Vector4(Vector4.Dot(pose.ClipPlane,point),Vector4.Dot(pose.ClipPlaneX,point),
                Vector4.Dot(pose.CoverPlaneX,point),Vector4.Dot(pose.CoverPlaneY,point));
        }

        private static Vector3 SwimPoint(in LocalVertex vertex,in Pose pose,out Vector4 swim,out Vector3 range)
        {
            var p=vertex.Position;swim=Vector4.zero;range=Vector3.zero;
            if(vertex.Appendage!=0)
            {
                float angle = vertex.Appendage == 1 ? -pose.AppendageAngles.x
                    : vertex.Appendage == 2 ? -pose.AppendageAngles.z
                    : pose.AppendageAngles.w;
                float liftY = vertex.Appendage == 1 ? pose.AppendageAngles.y : 0f;
                if(angle != 0f || liftY != 0f)
                {
                    float dx = p.x - vertex.Pivot.x;
                    float dy = p.y - vertex.Pivot.y;
                    float c = Mathf.Cos(angle);
                    float s = Mathf.Sin(angle);
                    p.x = vertex.Pivot.x + dx * c - dy * s;
                    p.y = vertex.Pivot.y + dx * s + dy * c + liftY;
                }
            }
            if(pose.Swim.z<=0 || vertex.UvPerX==0)return p;
            range=new Vector3(pose.Swim.w,vertex.UvLimits.x,vertex.UvLimits.y);
            float height=(p.y-pose.Swim.x)*pose.Swim.y;
            float shift=Mathf.Clamp01(height)*pose.Swim.w;
            float uvPixel=pose.Swim.z*vertex.UvPerX;
            swim=new Vector4(height,shift*uvPixel,uvPixel,1/(pose.Swim.y*pose.Swim.z));
            p.x+=shift*pose.Swim.z;
            return p;
        }

        private void ObserveMood(Figure figure)
        {
            if (world == null || string.IsNullOrEmpty(figure.Actor)) return;
            if (world.Residents.TryRead(figure.Actor, out var resident))
            {
                figure.Mood = Mathf.Clamp01((float)resident.Mood);
                figure.Evacuating = resident.Evacuating;
            }
            else
            {
                figure.Mood = 0.55f;
                figure.Evacuating = false;
            }
            if (!figure.MoodInitialized)
            {
                figure.SmoothedMood = figure.Mood;
                figure.MoodInitialized = true;
            }
        }

        private void RefreshHotSpringZones()
        {
            if (world == null) return;
            long rev = world.Facilities.LayoutRevision;
            if (ReferenceEquals(hotSpringWorld, world) && hotSpringLayoutRevision == rev) return;
            hotSpringWorld = world;
            hotSpringLayoutRevision = rev;
            hotSpringAnchors.Clear();
            foreach (var node in world.Facilities.Snapshots)
            {
                if (node.Ruined || node.Definition == null) continue;
                string id = node.Definition.Id;
                if (string.IsNullOrEmpty(id)) continue;
                if (id.IndexOf("hot-spring", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    id.IndexOf("onsen", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    id.IndexOf("spring-spout", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    id.IndexOf("cave-waterfall", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    id.IndexOf("sauna", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    hotSpringAnchors.Add(node.Cell);
                }
            }
        }

        private void ObserveWarmSoak(Figure figure)
        {
            if (world == null || string.IsNullOrEmpty(figure.Actor)) { figure.InHotSpring = false; return; }
            bool warm = false;
            if (world.Residents.TryRead(figure.Actor, out var res) && res.UsingFacility)
            {
                string aid = res.ActivityId ?? string.Empty;
                string alb = res.ActivityLabel ?? string.Empty;
                if (aid.IndexOf("spring", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    aid.IndexOf("onsen", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    aid.IndexOf("bath", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    alb.IndexOf("온천", StringComparison.Ordinal) >= 0 ||
                    alb.IndexOf("목욕", StringComparison.Ordinal) >= 0)
                {
                    warm = true;
                }
            }
            if (!warm && figure.Swimming)
            {
                RefreshHotSpringZones();
                var c = figure.WeatherCell;
                for (int i = 0; i < hotSpringAnchors.Count; i++)
                {
                    var a = hotSpringAnchors[i];
                    if (Mathf.Abs(c.X - a.X) <= 5 && Mathf.Abs(c.Y - a.Y) <= 3) { warm = true; break; }
                }
            }
            figure.InHotSpring = warm;
        }

        private static Vector4 EvaluateAppendages(Figure figure, double now, float walkHopCells)
        {
            float dt = double.IsNaN(figure.LastAppendageTime) ? 0f : Mathf.Clamp((float)(now - figure.LastAppendageTime), 0f, 0.25f);
            figure.LastAppendageTime = now;
            if (!figure.MoodInitialized) { figure.SmoothedMood = figure.Mood; figure.MoodInitialized = true; }
            else if (dt > 0f) figure.SmoothedMood = Mathf.MoveTowards(figure.SmoothedMood, figure.Mood, dt * 1.4f);

            float seed = (StringComparer.Ordinal.GetHashCode(figure.Actor ?? string.Empty) & 1023) * 0.006135923f;
            float moodSigned = Mathf.Clamp((figure.SmoothedMood - 0.50f) * 2.5f, -1f, 1f);
            float wet = Mathf.Max(figure.WetValue.x, figure.WetValue.z);
            float wetDrag = Mathf.Clamp01((wet - 0.25f) * 1.4f);
            float fearPull = figure.Evacuating ? 1f : 0f;

            // Calm, graceful weighted tail sway ("느긋하게 살랑살랑") rather than hyperactive wagging
            bool walking = walkHopCells > 0.002f;
            float mood01 = (moodSigned + 1f) * 0.5f;
            float soak = figure.WarmSoak;
            float wagSpeed = Mathf.Lerp(Mathf.Lerp(0.75f, 2.15f, mood01) + (walking ? 0.85f : 0f), 0.65f, soak);
            figure.TailWagPhase = (figure.TailWagPhase + dt * wagSpeed) % (Mathf.PI * 20f);
            float wagPhase = figure.TailWagPhase + seed;
            float wagWave = Mathf.Sin(wagPhase);
            float wagAmpDeg = Mathf.Lerp(Mathf.Lerp(1.3f, 4.2f, mood01) + (walking ? 1.2f : 0f), 2.2f, soak);

            // Base tail height responds clearly to mood, rain soak, fear, and cozy warm hot-spring relaxation
            float tailBaseDeg = Mathf.Lerp(moodSigned * 18.5f - wetDrag * 8.5f - fearPull * 13f, -3.5f, soak * 0.85f);
            float tailDeg = tailBaseDeg + wagWave * wagAmpDeg;
            float tailLiftY = (Mathf.Lerp(moodSigned * 1.3f - wetDrag * 0.6f - fearPull * 0.9f, -0.3f, soak)) * figure.PixelSize;

            // Ears: calm perk when happy, gentle droop when sad/soaked, drowsy relaxed bliss in hot spring
            float earBaseDroopDeg = (moodSigned < 0f ? -moodSigned * 14.5f : -moodSigned * 4.0f) + wetDrag * 6.5f + fearPull * 11f + soak * 10.5f;
            float t = (float)(now % 4096.0);
            float earFreq = Mathf.Lerp(1.05f, 0.72f, soak);
            float farEarDeg = earBaseDroopDeg + Mathf.Sin(t * earFreq + seed) * 1.4f;
            float nearEarDeg = earBaseDroopDeg + Mathf.Sin(t * earFreq + seed + 0.9f) * 1.7f;

            // Occasional cute independent ear flick every ~7.5 seconds (paused while drowsy in hot spring)
            float period = 7.5f + (seed * 0.45f);
            float cyc = (t + seed * 2.3f) % period;
            if (cyc < 0.28f && soak < 0.45f)
            {
                float u = cyc / 0.28f;
                float flick = Mathf.Sin(u * Mathf.PI) * 9.5f;
                int which = ((int)((t + seed * 2.3f) / period)) & 1;
                if (which == 0) nearEarDeg += flick;
                else farEarDeg += flick;
            }

            // Brisk ear & tail shake burst synchronized with wet shake-off droplets
            if (now >= figure.ShakeStart && now < figure.ShakeUntil && !figure.Swimming)
            {
                float dur = Mathf.Max(0.05f, (float)(figure.ShakeUntil - figure.ShakeStart));
                float u = Mathf.Clamp01((float)(now - figure.ShakeStart) / dur);
                float env = Mathf.Sin(u * Mathf.PI);
                float osc = Mathf.Sin((float)(now - figure.ShakeStart) * 38f);
                tailDeg += osc * 14f * env;
                farEarDeg += osc * 15f * env;
                nearEarDeg -= osc * 15f * env;
            }

            // Quantize gently (~0.45 deg) so stationary frames avoid unnecessary mesh churn
            const float step = 0.008f;
            float tailRad = Mathf.Round((tailDeg * Mathf.Deg2Rad) / step) * step;
            float farRad = Mathf.Round((farEarDeg * Mathf.Deg2Rad) / step) * step;
            float nearRad = Mathf.Round((nearEarDeg * Mathf.Deg2Rad) / step) * step;
            float liftQ = Mathf.Round(tailLiftY * 1000f) * 0.001f;
            return new Vector4(tailRad, liftQ, farRad, nearRad);
        }

        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict)]
        private static unsafe void TransformVertices([NoAlias] LocalVertex* source, [NoAlias] Pose* actors,
            [NoAlias] Vertex* destination, int count, ref Vector3 min, ref Vector3 max)
        {
            for (int a = 0; a < count; a++)
            {
                var pose = actors[a]; int end = pose.Start + pose.Count;
                for (int i = pose.Start; i < end; i++)
                {
                    var p = SwimPoint(source[i],pose,out var swim,out var swimRange);
                    var v = pose.Origin + pose.Right * p.x + pose.Up * p.y + pose.Normal * p.z;
                    destination[i] = new Vertex { Position = v, Color = pose.Tint, Uv = source[i].Uv, AffiliationAndAnchor = new Vector4(pose.AffiliationOutline, pose.Origin.x, pose.Origin.y, pose.WarmBlush),
                        ClipDistance = ClipDistances(pose,v), Wetness=pose.Wetness, LiquidMotion=pose.LiquidMotion, DigestionRegion=pose.DigestionRegion, SwimData=swim, SwimRange=swimRange };
                    min = Vector3.Min(min, v); max = Vector3.Max(max, v);
                }
            }
        }

        internal unsafe void End()
        {
            if(world==null)return;
            using var timing = EndMarker.Auto();
            composer.Publish();
            Interpolate();
            lastAnimationSeconds=world.Facilities.SimulatedSeconds;
#if DUNGEONSTORY_GRID_RENDERED_QA
            using (new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.CharacterShadowEnd))
#endif
                contactShadows.End();
#if DUNGEONSTORY_GRID_RENDERED_QA
            using (new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.CharacterCarriedEnd))
#endif
                carriedItems.End();
            UpdateWaterDetails();
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var allocationScope = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.CharacterUpload);
#endif
            // Draw detects additions, replacements and order changes. Only a changed
            // draw list can leave an unseen actor; movement alone needs no sweep.
            if (topologyDirty || drawing.Count != drawingCount)
            {
                removed.Clear();
                foreach (var pair in figures) if (pair.Value.Seen != generation) removed.Add(pair.Key);
                foreach (var actor in removed) { composer.Release(actor); clothingWetness.Release(figures[actor].WetRow); figures.Remove(actor); }
                if (drawing.Count != drawingCount) { drawing.RemoveRange(drawingCount, drawing.Count - drawingCount); topologyDirty = true; }
            }
            renderer.enabled = vertexCount > 0;
            if (vertexCount == 0) { projectedShadows.Begin(mapping);projectedShadows.End();RefreshOutline(); return; } // Retain capacity; no stale indices are drawn.
            // The existing mesh already represents these exact inputs. Camera movement alone
            // does not change its vertices; appearance/order changes still rebuild topology.
            if (!topologyDirty && !posesDirty) { RefreshOutline(); return; }
            if (topologyDirty) RebuildTopology();
            if (mesh.vertexCount < vertexCount)
            {
                mesh.SetVertexBufferParams(Mathf.NextPowerOfTwo(Math.Max(4, vertexCount)), Layout);
                topologyDirty = true;
            }
            if (vertices.Length < vertexCount) Array.Resize(ref vertices, Mathf.NextPowerOfTwo(vertexCount));
            var min = Vector3.positiveInfinity; var max = Vector3.negativeInfinity;
            fixed (LocalVertex* source = local)
            fixed (Pose* actors = poses)
            fixed (Vertex* destination = vertices)
                TransformVertices(source, actors, destination, drawingCount, ref min, ref max);
            mesh.SetVertexBufferData(vertices, 0, 0, vertexCount, 0, UploadFlags);
            RefreshProjectedShadows();
            if (topologyDirty)
            {
                // Reducing subMeshCount can truncate Unity's native index buffer. Re-establish it
                // after changing the material runs; cached capacity is not the native buffer's authority.
                mesh.subMeshCount = runCount;
                int indexCapacity = Mathf.NextPowerOfTwo(Math.Max(4, indices.Count));
                mesh.SetIndexBufferParams(indexCapacity, IndexFormat.UInt32);
                mesh.SetIndexBufferData(indices, 0, 0, indices.Count, UploadFlags);
                bool changed = submitted.Length != runCount;
                if (changed) submitted = new Material[runCount];
                for (int i = 0; i < runCount; i++) { changed |= submitted[i] != runs[i].Material; submitted[i] = runs[i].Material; }
                if (changed) renderer.sharedMaterials = submitted;
            }
            var bounds = new Bounds((min + max) * .5f, max - min);
            // Most actors move inside the same outer extent. The native submesh
            // descriptors already describe these exact ranges and bounds.
            if (topologyDirty || !submittedBounds.Equals(bounds))
            {
                for (int i = 0; i < runCount; i++)
                    mesh.SetSubMesh(i, new SubMeshDescriptor(runs[i].Start, runs[i].Count) { vertexCount = vertexCount, bounds = bounds }, UploadFlags);
                mesh.bounds = bounds;
                submittedBounds = bounds;
            }
            topologyDirty = false;
            posesDirty = false;
            RefreshOutline();
        }
        private void RefreshProjectedShadows()
        {
            projectedShadows.Begin(mapping);
            var inverse=mapping.inverse;
            for(int f=0;f<drawingCount;f++)
            {
                var figure=drawing[f];
                if(!figure.ShadowVisible)continue;
                int start=poses[f].Start;
                var foot=figure.ShadowFoot+figure.DisplayOffset;
                foreach(var segment in figure.Segments)
                    for(int i=0;i<segment.Indices.Length;i+=3)
                    {
                        var a=vertices[start+segment.Indices[i]];var b=vertices[start+segment.Indices[i+1]];var c=vertices[start+segment.Indices[i+2]];
                        projectedShadows.AddTriangle(segment.Material.mainTexture,
                            inverse.MultiplyPoint3x4(a.Position),inverse.MultiplyPoint3x4(b.Position),inverse.MultiplyPoint3x4(c.Position),
                            a.Uv,b.Uv,c.Uv,foot,a.Color.a,a.ClipDistance,b.ClipDistance,c.ClipDistance);
                    }
            }
            projectedShadows.End();
        }
        public void Dispose()
        {
            digestion.Dispose();composer.Dispose();
            contactShadows.Dispose();
            projectedShadows.Dispose();
            carriedItems.Dispose();
            waterDrops.Dispose();clothingWetness.Dispose();
            if (outlineMesh != null) UnityEngine.Object.Destroy(outlineMesh);
            foreach (var material in outlineMaterials.Values) UnityEngine.Object.Destroy(material);
            UnityEngine.Object.Destroy(root); UnityEngine.Object.Destroy(mesh);
            foreach (var material in materials.Values) UnityEngine.Object.Destroy(material);
        }
        private Vector4 ObserveWeather(Figure figure)
        {
            double now=world.Facilities.SimulatedSeconds;
            if(now<figure.NextWetRefresh)return figure.WetValue;
            using var timing = WeatherMarker.Auto();
            world.Appearance.TryRead(figure.Actor,out var appearance);
            return ObserveWeather(figure,world.EquipmentQuery.ReadLoadout(figure.Actor),composer.Style(appearance));
        }
        private Vector4 ObserveWeather(Figure figure,
            IReadOnlyList<DungeonStory.World.Equipment.EquippedItemView> equipment,
            CharacterVisualStyleSO.CompiledStyle style)
        {
            double now=world.Facilities.SimulatedSeconds;
            figure.Conditions.ObserveWeather(world,figure.WeatherCell,water,figure.WetProfile,figure.Actor);
            var body=figure.Conditions.Wetness;
            float cloth=clothingWetness.Observe(figure.WetRow,equipment,style,now,
                figure.Conditions.Elapsed,figure.Conditions.Rain,body);
            figure.NextWetRefresh=now+figure.WetRefreshSeconds;
            return figure.WetValue=new Vector4(body.x,cloth,body.z,figure.WetRow.Index+.5f);
        }
        private void UpdateWaterDetails()
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var allocationScope = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.CharacterWaterDetails);
#endif
            if(world==null)return;
            using var timing = WaterMarker.Auto();
            double now=world.Facilities.SimulatedSeconds;
            clothingWetness.Publish(now);
            var garmentTexture=clothingWetness.Texture;
            var digestionTexture=digestion.Texture;
            if(!ReferenceEquals(boundGarmentWetness,garmentTexture) || !ReferenceEquals(boundDigestionMeals,digestionTexture))
            {
                bool garmentChanged=!ReferenceEquals(boundGarmentWetness,garmentTexture);
                bool digestionChanged=!ReferenceEquals(boundDigestionMeals,digestionTexture);
                boundGarmentWetness=garmentTexture;boundDigestionMeals=digestionTexture;
                foreach(var material in materials.Values)
                {
                    if(garmentChanged)material.SetTexture(GarmentWetnessId,garmentTexture);
                    if(digestionChanged)material.SetTexture(DigestionMealsId,digestionTexture);
                }
            }
            if(now==lastWaterDetailTime)return;
            lastWaterDetailTime=now;
            foreach(var material in materials.Values)
            { material.SetFloat(WetTimeId,(float)(now%4096));material.SetFloat(LiquidTimeId,(float)now); }
            for(int i=0;i<drawingCount;i++)
            {
                var figure=drawing[i];var profile=figure.WetProfile;var pose=poses[i];
                float wet=Mathf.Max(pose.Wetness.x,Mathf.Max(pose.Wetness.y,pose.Wetness.z));
                // Detect soaked actor stepping indoors (or rain clearing) -> trigger rapid fur shake-off + droplet burst!
                if (world.Grid.TryGetCell(figure.WeatherCell, out var cell))
                {
                    bool inRainOrWetOut = (cell.Area == DungeonStory.World.Spatial.CellArea.Exterior && (figure.Conditions.Rain > 0.05f || wet >= 0.25f)) || figure.Swimming;
                    if (inRainOrWetOut && wet >= 0.22f)
                    {
                        figure.WasWetExposed = true;
                        figure.EnteredDryAt = -100;
                    }
                    bool dryNow = !figure.Swimming && (cell.Area == DungeonStory.World.Spatial.CellArea.Interior || world.Weather.PrecipitationIntensity <= 0.05f);
                    if (figure.WasWetExposed && dryNow)
                    {
                        if (figure.EnteredDryAt < 0) figure.EnteredDryAt = now;
                        if (wet >= 0.18f && now >= figure.EnteredDryAt + 0.35 && now >= figure.NextShakeAllowed)
                        {
                            figure.WasWetExposed = false;
                            figure.EnteredDryAt = -100;
                            figure.ShakeStart = now;
                            figure.ShakeUntil = now + 0.62;
                            figure.NextShakeAllowed = now + 9.0;
                            figure.NextShakeSplash = now;
                            WetShakeTriggered?.Invoke(figure.Actor);
                        }
                    }
                }
                if (now >= figure.ShakeStart && now < figure.ShakeUntil && now >= figure.NextShakeSplash && figure.PixelSize > 0f)
                {
                    figure.NextShakeSplash = now + 0.045;
                    float shakePx = figure.PixelSize;
                    // Crisp base32 sky-blue water splash color (#609dcc) so droplets pop cleanly against warm indoor wood!
                    Color splashColor = new Color(0.38f, 0.68f, 0.88f, 1.0f);
                    for (int s = 0; s < 4; s++)
                    {
                        figure.DripSequence = figure.DripSequence * 1664525u + 1013904223u;
                        float side = (s % 2 == 0) ? 1f : -1f;
                        float r0 = (figure.DripSequence % 100u) * 0.01f;
                        figure.DripSequence = figure.DripSequence * 1664525u + 1013904223u;
                        float r1 = (figure.DripSequence % 100u) * 0.01f;
                        float localY = figure.DripFloor + (0.45f + r0 * 1.15f);
                        float localX = side * (0.14f + r1 * 0.22f);
                        var splashOrigin = pose.Origin + pose.Right * localX + pose.Up * localY + normal * 0.04f;
                        float vx = side * (36f + r1 * 56f);
                        float vy = 32f + r0 * 52f;
                        float floorPx = Mathf.Max(10f, (localY - figure.DripFloor) / shakePx);
                        waterDrops.EmitSplash(splashOrigin, pose.Right * shakePx, pose.Up * shakePx, vx, vy, floorPx, splashColor, now);
                    }
                }
                // Rising cozy warm steam wisps from shoulders & head while soaking in (or freshly exiting) a hot spring
                if (figure.WarmSoak > 0.18f && figure.PixelSize > 0f && now >= figure.NextWarmSteam)
                {
                    float interval = Mathf.Lerp(0.55f, 0.24f, figure.WarmSoak);
                    figure.NextWarmSteam = now + interval;
                    figure.DripSequence = figure.DripSequence * 1664525u + 1013904223u;
                    float r0 = (figure.DripSequence % 100u) * 0.01f;
                    figure.DripSequence = figure.DripSequence * 1664525u + 1013904223u;
                    float r1 = (figure.DripSequence % 100u) * 0.01f;
                    float steamPx = figure.PixelSize;
                    float localX = (r0 - 0.5f) * 0.42f;
                    float localY = figure.SwimBodyBottom + figure.SwimBodyHeight * (0.72f + r1 * 0.26f);
                    var steamOrigin = pose.Origin + pose.Right * localX + pose.Up * localY + normal * 0.04f;
                    float risePx = 22f + r1 * 16f;
                    float alpha = Mathf.Lerp(0.42f, 0.78f, figure.WarmSoak);
                    Color steamColor = new Color(0.98f, 0.96f, 0.94f, alpha);
                    waterDrops.EmitSteam(steamOrigin, pose.Right * steamPx, pose.Up * steamPx, risePx, r0 * 6.283f, steamColor, now);
                }
                if(!profile||!figure.CanDrip||figure.DripPoints.Length==0)continue;
                if(wet<=profile.DripThreshold){figure.NextDrip=0;continue;}
                if(figure.NextDrip==0)
                {figure.NextDrip=now+profile.DripInterval*(.3f+Mathf.Repeat(figure.WeatherCell.X*.618f,.8f));continue;}
                if(now<figure.NextDrip)continue;
                figure.DripSequence=figure.DripSequence*1664525u+1013904223u;
                var point=figure.DripPoints[(int)(figure.DripSequence%(uint)figure.DripPoints.Length)];
                float pixel=figure.PixelSize;
                var origin=pose.Origin+pose.Right*point.x+pose.Up*point.y-pose.Normal*.0001f;
                waterDrops.Emit(origin,pose.Right*pixel,pose.Up*pixel,(point.y-figure.DripFloor)/pixel,profile.DripColor,now);
                figure.NextDrip=now+profile.DripInterval*(.8f+(figure.DripSequence%100)*.004f)/Mathf.Max(.25f,wet);
            }
            waterDrops.Show(now);
        }
    }
}
