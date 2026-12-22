using DungeonStory.World.Combat;
using DungeonStory.World.Content;
using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    public sealed class GridView : MonoBehaviour
    {
        [SerializeField] private Material lineMaterial;
        [SerializeField] private Material selectionMaterial;
        private WorldGrid grid;
        private DungeonTerrainView terrain;
        private LocalExplorationView explorationView;
        internal bool TryPickDoor(Vector3 point, out BoundaryCoord edge)
        {
            edge=default;
            if(terrain!=null && terrain.TryPickDoor(point,out edge))return true;
            if(weatherHost==null || coordinates==null || weatherHost.World==null)return false;
            var local=coordinates.CellToWorld.inverse.MultiplyPoint3x4(point);
            int x=Mathf.RoundToInt(local.x),top=Mathf.FloorToInt(local.y);
            if(Mathf.Abs(local.x-x)>.3f)return false;
            var construction=weatherHost.World.Construction;
            for(int y=Math.Max(0,top-grid.OpeningHeightUpperBound+1);y<=Math.Min(top,grid.Height-1);y++)
            {
                var candidate=new BoundaryCoord(x,y,BoundaryAxis.Vertical);
                if(!construction.TryReadBoundaryIntegrity(candidate,out var health) || !health.Broken)continue;
                foreach(var definition in construction.BoundaryDefinitions)
                    if(definition.Id==health.DefinitionId && definition.Kind==BoundaryKind.ClosedDoor && local.y<y+definition.Profile.OpeningHeight)
                    {edge=candidate;return true;}
            }
            return false;
        }
        private DungeonLightingView lighting;
        private FluidSmoke2DView fluidSmoke;
        private RadianceCascades2DView radianceCascades;
        private SurfaceStainBufferView surfaceStains;
        private RuneSkillVfxView skillVfx;
        private CombatStatusBadgeView statusBadges;
        internal FluidSmoke2DView FluidSmoke => fluidSmoke;
        internal RadianceCascades2DView RadianceCascades => radianceCascades;
        internal SurfaceStainBufferView SurfaceStains => surfaceStains;
        internal RuneSkillVfxView SkillVfx => skillVfx;
        internal CombatStatusBadgeView StatusBadges => statusBadges;
        private FacilityAmbientHaloView ambientHalos;
        private FacilityAmbientMotionView ambientMotion;
        internal void HideFacilityAmbience(string id)
        {
            ambientHalos?.HideFacility(id);
            ambientMotion?.HideFacility(id);
        }
        private static readonly int AmbientTimeId = Shader.PropertyToID("_DungeonAmbientTime");
        private static readonly int SeasonWeightsId = Shader.PropertyToID("_DungeonSeasonWeights");
        private static readonly int SeasonTintId = Shader.PropertyToID("_DungeonSeasonTint");
        private DungeonAtmosphereView atmosphere;
        private OutdoorAmbientLifeView outdoorLife;
        private UnderwaterLifeView underwaterLife;
        private WorldAudioController worldAudio;
        private ResidentEmotionBubbleView emotionBubbles;
        private Action<string, DungeonStory.World.Residents.AcquiredTraitView> acquiredTraitObserver;
        private Action<DungeonStory.World.Construction.ConstructionCompletion> constructionCompletedObserver;
        private Action<string, string, int> mealConsumedObserver;
        private Action<string> wetShakeObserver;
        private Action<CombatReactionNotice> combatReactionObserver;
        private Action<LiquidConductionEvent> liquidConductionObserver;
        private Action<CellCoord> liquidPoolIgnitedObserver;
        private Action<LiquidBoilNotice> liquidBoilObserver;
        public WorldAudioController Audio => worldAudio;
        internal ResidentEmotionBubbleView EmotionBubbles => emotionBubbles;
        private DungeonWaterView water;
        private SurfaceDetailView surfaceDetails;
        private SurfaceSceneryView scenery;
        private UndergroundSceneryView undergroundScenery;
        internal DungeonWaterView Water => water;
        internal WorldParticleView Particles { get; private set; }
        private DungeonResourceSiteView naturalSites;
        private GridWorldBehaviour weatherHost;
        private GameObject terrainRoot;
        private long stairsRevision;
        private bool mapToolsVisible;
        private readonly Dictionary<BoundaryCoord, CellBoundary> changedTerrain = new();
        private readonly HashSet<CellCoord> changedCells = new();
        private GridWorld world;
        private Action<GridChange> changeObserver;
        private GridCoordinates coordinates;
        private GameObject linesObject;
        private Mesh linesMesh;
        // Batch static geometry by region. Edits visit occupied cells or dirty wall slots only.
        private const int ChunkSize = 64;
        private sealed class Chunk
        {
            public readonly List<BoundaryCoord> SolidEdges = new List<BoundaryCoord>();
            public readonly Dictionary<BoundaryCoord, int> EdgeSlots = new Dictionary<BoundaryCoord, int>();
            public readonly HashSet<CellCoord> Occupied = new HashSet<CellCoord>();
            public int FirstDirty = int.MaxValue, LastDirty = -1, Capacity;
            public MeshFilter Placements, Boundaries;
            public void MarkSlot(int slot)
            {
                FirstDirty = Math.Min(FirstDirty, slot);
                LastDirty = Math.Max(LastDirty, slot);
            }
        }
        private static readonly VertexAttributeDescriptor[] BoundaryLayout = { new VertexAttributeDescriptor(VertexAttribute.Position) };
        private Chunk[] chunks;
        private int chunkColumns;
        private readonly HashSet<int> dirtyPlacements = new HashSet<int>(), dirtyBoundaries = new HashSet<int>();
        private readonly List<Vector3> contentVertices = new List<Vector3>();
        private readonly List<int> contentTriangles = new List<int>();
        private Matrix4x4 contentWorldToLocal;
        private Matrix4x4 cellToView;
        private Vector3 lineRight, lineUp, depth;
        internal CellCoord? SelectedCell { get; private set; }
#if DUNGEONSTORY_GRID_RENDERED_QA
        internal bool IsBound => grid != null;
#endif

        //////////////////////////////
        // 연결 API 영역
        //////////////////////////////
        internal void ValidateBinding(GridWorld target, GridCoordinates mapping)
        {
            if (target == null || mapping == null) throw new ArgumentNullException();
            if (lineMaterial == null || selectionMaterial == null)
                throw new InvalidOperationException("GridView requires line and selection materials.");
            var size = target.Grid;
            var worldToView = transform.worldToLocalMatrix;
            foreach (var corner in new[] { new CellCoord(0, 0), new CellCoord(size.Width, 0),
                new CellCoord(0, size.Height), new CellCoord(size.Width, size.Height) })
            {
                Vector3 value = worldToView.MultiplyPoint3x4(mapping.GetCellOriginWorld(corner));
                if (!float.IsFinite(value.x) || !float.IsFinite(value.y) || !float.IsFinite(value.z))
                    throw new ArgumentException("World dimensions exceed the grid view's coordinate range.");
            }
        }

        internal void Bind(GridWorld target, GridCoordinates mapping, WorldSiteArtSO appearance = null)
        {
            var palette = WorldSiteArtSO.Resolve(appearance);
            BindGeometry(target.Grid, mapping);
            world = target;
            SurfaceOffset = mapping.CellToWorld.MultiplyVector(Vector3.up *
                (palette.FloorWalkOffset * mapping.CellWidth / mapping.CellHeight));
            if(world.Exploration!=null) mapToolsVisible=false;
            weatherHost = GetComponentInParent<GridWorldBehaviour>();
            terrainRoot = new GameObject("Home Dungeon") { layer = gameObject.layer };
            terrainRoot.transform.SetParent(transform, false);
            var region = world.Campaign.Region;
            int scenerySeed = region == null ? 0 : unchecked(region.Seed ^ region.Home.Q * 73856093 ^ region.Home.R * 19349663);
            terrain = new DungeonTerrainView(terrainRoot, grid, mapping, palette, world.Liquids, scenerySeed,world.Exploration!=null);
            scenery = new SurfaceSceneryView(terrainRoot.transform, grid, mapping, palette, world.Liquids, world.Construction.Ground, weatherHost?.Definition?.Content, world.NaturalResourceSites);
            undergroundScenery=new UndergroundSceneryView(terrainRoot.transform,world,mapping,palette);
            if (weatherHost != null)
            {
                lighting = new DungeonLightingView(weatherHost, grid, world.Environment, mapping, palette);
                // Order matters: Lighting -> Navier-Stokes Fluid (reads _DungeonLightField) -> Radiance Cascades GI (reads both!)
                fluidSmoke = new FluidSmoke2DView(world, weatherHost, terrainRoot.transform, mapping, palette);
                radianceCascades = new RadianceCascades2DView(world, weatherHost, mapping);
            }
            ambientHalos = new FacilityAmbientHaloView(terrainRoot.transform);
            ambientHalos.Sync(world.Facilities, grid, mapping);
            ambientMotion = new FacilityAmbientMotionView(terrainRoot.transform);
            ambientMotion.Sync(world.Facilities, grid, mapping);
            Shader.SetGlobalFloat(AmbientTimeId, (float)world.Facilities.SimulatedSeconds);
            if (world.Liquids != null)
                underwaterLife = new UnderwaterLifeView(terrainRoot.transform, grid, mapping, world.Liquids, palette, world.NaturalResourceSites);
            if (weatherHost != null)
            {
                atmosphere = new DungeonAtmosphereView(weatherHost, terrainRoot.transform, mapping, palette, lighting.Sky);
                outdoorLife = new OutdoorAmbientLifeView(terrainRoot.transform, grid, mapping, palette);
                var audioCatalog = WorldAudioCatalogSO.LoadOptional();
                if (audioCatalog != null)
                {
                    if (weatherHost.WorldCamera != null && UnityEngine.Object.FindFirstObjectByType<AudioListener>() == null)
                        weatherHost.WorldCamera.gameObject.AddComponent<AudioListener>();
                    worldAudio = new WorldAudioController(terrainRoot.transform, audioCatalog);
                }
            }
            if (world.Liquids != null) water = new DungeonWaterView(terrainRoot.transform, grid, mapping, world.Liquids,
                world.SurfacePrecipitation, palette, scenerySeed);
            if (weatherHost != null)
            {
                if(weatherHost.Definition.LivingParticles)
                    Particles=new WorldParticleView(world,weatherHost,terrainRoot.transform,mapping,weatherHost.Definition.LivingParticles);
                surfaceDetails = new SurfaceDetailView(world, weatherHost, terrainRoot.transform, mapping, palette, Particles);
                surfaceStains = new SurfaceStainBufferView(world, weatherHost);
                surfaceDetails.BloodSplatterObserved = surfaceStains.NotifyBloodSplatter;
                skillVfx = new RuneSkillVfxView(terrainRoot.transform, mapping, fluidSmoke, radianceCascades, surfaceStains);
                statusBadges = new CombatStatusBadgeView(world, terrainRoot.transform, mapping);
                if (water != null) water.SurfaceDetails = surfaceDetails;
                emotionBubbles = new ResidentEmotionBubbleView(world, terrainRoot.transform, mapping, palette);
            }
            if (world.NaturalResourceSites.Count != 0)
                naturalSites = new DungeonResourceSiteView(terrainRoot.transform, world, mapping, palette);
            explorationView = new LocalExplorationView(terrainRoot.transform, world, mapping, palette, weatherHost, terrain.BindVisibility);
            terrain.RefreshStairs(world.Navigation.Links);
            stairsRevision = world.Navigation.Revision;
            ShowDrawings(isActiveAndEnabled);
            long boundAt = grid.Revision;
            changeObserver = change => { if (ReferenceEquals(world, target) && change.Revision > boundAt) MarkChange(change); };
            world.Changed += changeObserver;
            acquiredTraitObserver = (actor, _) =>
            {
                worldAudio?.TryPlayUi(WorldAudioEvents.EventTraitAwakened);
                emotionBubbles?.NotifyIcon(actor, "complete", false, world.Facilities.SimulatedSeconds, priority: 4);
            };
            world.Residents.AcquiredTraitAwakened += acquiredTraitObserver;
            mealConsumedObserver = (actor, _, _) =>
                emotionBubbles?.NotifyIcon(actor, "happy", false, world.Facilities.SimulatedSeconds, priority: 3);
            world.Residents.MealConsumed += mealConsumedObserver;
            wetShakeObserver = actor =>
                emotionBubbles?.NotifyIcon(actor, "complete", false, world.Facilities.SimulatedSeconds, priority: 3, duration: 2.0);
            CharacterSpriteBatch.WetShakeTriggered += wetShakeObserver;
            combatReactionObserver = notice =>
            {
                if (ReferenceEquals(world, target)) skillVfx?.HandleCombatReaction(target, in notice);
            };
            world.CombatReactionCommitted += combatReactionObserver;
            liquidConductionObserver = ev =>
            {
                if (ReferenceEquals(world, target)) skillVfx?.HandleLiquidConduction(target, ev);
            };
            world.LiquidConductionObserved += liquidConductionObserver;
            liquidPoolIgnitedObserver = cell =>
            {
                if (ReferenceEquals(world, target)) skillVfx?.HandleLiquidPoolIgnited(cell);
            };
            world.LiquidPoolIgnited += liquidPoolIgnitedObserver;
            liquidBoilObserver = notice =>
            {
                if (ReferenceEquals(world, target)) skillVfx?.HandleLiquidBoil(in notice);
            };
            world.LiquidBoilObserved += liquidBoilObserver;
            constructionCompletedObserver = completion =>
            {
                if (worldAudio != null && weatherHost != null && weatherHost.HomePresentationVisible)
                    worldAudio.ObserveConstructionCompleted(in completion, WorldAudioController.ReadCameraState(weatherHost.WorldCamera, grid, coordinates));
                emotionBubbles?.NotifyConstructionCompleted(in completion, world.Facilities.SimulatedSeconds);
            };
            world.Construction.ProjectCompleted += constructionCompletedObserver;
        }

        private void BindGeometry(WorldGrid target, GridCoordinates mapping)
        {
            Unbind();
            grid = target;
            coordinates = mapping;
            contentWorldToLocal = transform.worldToLocalMatrix;
            UpdateBasis();
        }

        private void BuildMapTools()
        {
            int vertexCount = checked((grid.Width + grid.Height + 2) * 2);
            var indices = new int[vertexCount];
            for (int i = 0; i < indices.Length; i++) indices[i] = i;
            linesMesh = new Mesh { name = "World Grid Lines", indexFormat = IndexFormat.UInt32 };
            RefreshLines(vertexCount);
            linesMesh.SetIndices(indices, MeshTopology.Lines, 0);
            linesMesh.RecalculateBounds();
            linesObject = CreateMeshObject("Grid Lines", linesMesh, lineMaterial);
            chunkColumns = (grid.Width - 1) / ChunkSize + 1;
            int rows = (grid.Height - 1) / ChunkSize + 1;
            chunks = new Chunk[chunkColumns * rows];
            for (int i = 0; i < chunks.Length; i++) chunks[i] = new Chunk();
            foreach (var edge in grid.SolidBoundaries()) SetSolidEdge(edge, true);
            foreach (var placement in grid.Placements) MarkPlacement(placement);
            dirtyPlacements.Add(0); dirtyBoundaries.Add(0);
        }

        private void RefreshLines(int vertexCount)
        {
            var vertices = new Vector3[vertexCount];
            int cursor = 0;
            for (int x = 0; x <= grid.Width; x++)
            {
                vertices[cursor++] = Local(new CellCoord(x, 0));
                vertices[cursor++] = Local(new CellCoord(x, grid.Height));
            }
            for (int y = 0; y <= grid.Height; y++)
            {
                vertices[cursor++] = Local(new CellCoord(0, y));
                vertices[cursor++] = Local(new CellCoord(grid.Width, y));
            }
            linesMesh.vertices = vertices;
            linesMesh.RecalculateBounds();
        }

        // Ground sprites, terrain and water are drawn below the logical grid by the authored floor depth.
        internal Vector3 SurfaceOffset { get; private set; }

        internal bool TryPickGround(Vector3 point, out CellCoord cell)
        {
            cell = coordinates.WorldToCell(point - SurfaceOffset);
            return world != null && grid.Contains(cell) && CanInspect(cell) &&
                world.Construction.Ground.TryReadNode(cell, out _);
        }

        internal bool CanInspect(CellCoord cell) => world?.Exploration == null || world.Exploration.Read(cell) == DungeonStory.World.Exploration.CellKnowledge.Visible;

        internal void ShowSelection(CellCoord? cell)
        {
            if (grid == null) throw new InvalidOperationException("GridView is not bound.");
            if (cell.HasValue && !grid.Contains(cell.Value)) throw new ArgumentOutOfRangeException(nameof(cell));
            if (SelectedCell == cell) return;
            SelectedCell = cell;
        }

        internal void Unbind()
        {
            if (world != null)
            {
                world.Changed -= changeObserver;
                if (acquiredTraitObserver != null) world.Residents.AcquiredTraitAwakened -= acquiredTraitObserver;
                if (mealConsumedObserver != null) world.Residents.MealConsumed -= mealConsumedObserver;
                if (constructionCompletedObserver != null) world.Construction.ProjectCompleted -= constructionCompletedObserver;
                if (combatReactionObserver != null) world.CombatReactionCommitted -= combatReactionObserver;
                if (liquidConductionObserver != null) world.LiquidConductionObserved -= liquidConductionObserver;
                if (liquidPoolIgnitedObserver != null) world.LiquidPoolIgnited -= liquidPoolIgnitedObserver;
                if (liquidBoilObserver != null) world.LiquidBoilObserved -= liquidBoilObserver;
            }
            if (wetShakeObserver != null) CharacterSpriteBatch.WetShakeTriggered -= wetShakeObserver;
            changeObserver = null;
            acquiredTraitObserver = null;
            mealConsumedObserver = null;
            wetShakeObserver = null;
            combatReactionObserver = null;
            liquidConductionObserver = null;
            liquidPoolIgnitedObserver = null;
            liquidBoilObserver = null;
            constructionCompletedObserver = null;
            emotionBubbles?.Dispose(); emotionBubbles = null;
            explorationView?.Dispose(); explorationView = null;
            radianceCascades?.Dispose(); radianceCascades = null;
            fluidSmoke?.Dispose(); fluidSmoke = null;
            surfaceStains?.Dispose(); surfaceStains = null;
            skillVfx?.Dispose(); skillVfx = null;
            statusBadges?.Dispose(); statusBadges = null;
            lighting?.Dispose(); lighting = null;
            ambientHalos?.Dispose(); ambientHalos = null;
            ambientMotion?.Dispose(); ambientMotion = null;
            atmosphere?.Dispose(); atmosphere = null;
            outdoorLife?.Dispose(); outdoorLife = null;
            underwaterLife?.Dispose(); underwaterLife = null;
            worldAudio?.Dispose(); worldAudio = null;
            terrain?.Dispose();
            water?.Dispose(); water = null;
            surfaceDetails?.Dispose(); surfaceDetails = null;
            scenery?.Dispose(); scenery = null;
            undergroundScenery?.Dispose();undergroundScenery=null;
            Particles?.Dispose(); Particles=null;
            naturalSites?.Dispose(); naturalSites = null;
            terrain = null;
            if (terrainRoot != null) { terrainRoot.SetActive(false); DestroyOwned(terrainRoot); }
            terrainRoot = null;
            changedTerrain.Clear();
            changedCells.Clear();
            world = null;
            if (chunks != null)
                foreach (var chunk in chunks)
                {
                    ReleaseContent(chunk.Placements);
                    ReleaseContent(chunk.Boundaries);
                }
            chunks = null;
            dirtyPlacements.Clear();
            dirtyBoundaries.Clear();
            if (linesObject != null) { linesObject.SetActive(false); DestroyOwned(linesObject); }
            if (linesMesh != null) DestroyOwned(linesMesh);
            linesObject = null;
            linesMesh = null;
            grid = null;
            coordinates = null;
            SelectedCell = null;
        }

        private int ChunkAt(int x, int y) =>
            Math.Min(x, grid.Width - 1) / ChunkSize + (Math.Min(y, grid.Height - 1) / ChunkSize) * chunkColumns;

        private void MarkChange(GridChange change)
        {
            explorationView?.MarkChange(change);
            scenery?.MarkChange(change);
            if (worldAudio != null && weatherHost != null && weatherHost.HomePresentationVisible)
                worldAudio.ObserveGridChange(change, WorldAudioController.ReadCameraState(weatherHost.WorldCamera, grid, coordinates));
            if (change.Kind == GridChangeKind.Boundary || change.Kind == GridChangeKind.Cells) lighting?.InvalidateTerrain(change);
            if (change.Kind == GridChangeKind.Boundary) MarkBoundaries(change.Boundaries);
            else if (change.Kind == GridChangeKind.Cells)
            {
                for (int i = 0; i < change.Cells.Count; i++) changedCells.Add(change.Cells[i].Cell);
            }
            else if (chunks != null) MarkPlacement(change.Placement);
        }

        private void MarkPlacement(PlacementRecord placement)
        {
            for (int i = 0; i < placement.Footprint.Count; i++)
            {
                var cell = placement.GetCell(i);
                int index = ChunkAt(cell.X, cell.Y);
                if (grid.GetPlacements(cell).Count == 0) chunks[index].Occupied.Remove(cell);
                else chunks[index].Occupied.Add(cell);
                dirtyPlacements.Add(index);
            }
        }

        private void MarkBoundaries(IReadOnlyList<BoundaryDelta> deltas)
        {
            for (int i = 0; i < deltas.Count; i++)
            {
                var delta = deltas[i];
                // Keep the state last drawn even when several edits arrive before LateUpdate.
                changedTerrain.TryAdd(delta.Edge, delta.Before);
                if (chunks != null && delta.Before.IsSolid != delta.After.IsSolid) SetSolidEdge(delta.Edge, delta.After.IsSolid);
            }
        }

        private void SetSolidEdge(BoundaryCoord edge, bool solid)
        {
            int index = ChunkAt(edge.X, edge.Y);
            var chunk = chunks[index];
            if (solid)
            {
                int slot = chunk.SolidEdges.Count;
                chunk.EdgeSlots.Add(edge, slot);
                chunk.SolidEdges.Add(edge);
                chunk.MarkSlot(slot);
            }
            else
            {
                int slot = chunk.EdgeSlots[edge], last = chunk.SolidEdges.Count - 1;
                if (slot != last)
                {
                    var moved = chunk.SolidEdges[last];
                    chunk.SolidEdges[slot] = moved;
                    chunk.EdgeSlots[moved] = slot;
                    chunk.MarkSlot(slot);
                }
                chunk.SolidEdges.RemoveAt(last);
                chunk.EdgeSlots.Remove(edge);
            }
            dirtyBoundaries.Add(index);
        }

        private void LateUpdate()
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var late = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.GridLateUpdate);
            using (new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.ExplorationView))
#endif
                explorationView?.Refresh();
            if (SelectedCell.HasValue && !CanInspect(SelectedCell.Value)) ShowSelection(null);
#if DUNGEONSTORY_GRID_RENDERED_QA
            using (new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.Scenery))
#endif
            {
                scenery?.Refresh();
                undergroundScenery?.Refresh();
            }
            Particles?.Tick(weatherHost!=null && weatherHost.HomePresentationVisible);
            skillVfx?.Tick(world, weatherHost != null && weatherHost.HomePresentationVisible);
            statusBadges?.Tick(weatherHost != null && weatherHost.HomePresentationVisible);
            if (world != null)
            {
                Shader.SetGlobalFloat(AmbientTimeId, (float)world.Facilities.SimulatedSeconds);
                ambientHalos?.Sync(world.Facilities, grid, coordinates);
                ambientMotion?.Sync(world.Facilities, grid, coordinates);
            }
            if (terrain != null)
            {
                var time = world.Calendar;
                ResolveSeasonVisuals(time.Enabled ? time.SeasonId : null, world.Weather, water?.BackdropSnowCoverage ?? 0f,
                    out var seasonWeights, out var seasonSkyTint, out var snowCoverage);
                Shader.SetGlobalVector(SeasonWeightsId, seasonWeights);
                Shader.SetGlobalVector(SeasonTintId, new Vector4(seasonSkyTint.r, seasonSkyTint.g, seasonSkyTint.b, snowCoverage));
                terrain.ShowDaylight((time.Enabled ? time.Daylight : 1) * world.Weather.LightMultiplier, seasonSkyTint);
                if (changedCells.Count != 0)
                {
                    terrain.RefreshCells(changedCells);
                    changedCells.Clear();
                }
                if (changedTerrain.Count != 0)
                {
                    terrain.RefreshBoundaries(changedTerrain);
                    changedTerrain.Clear();
                }
                if (world.Navigation.Revision != stairsRevision)
                {
                    terrain.RefreshStairs(world.Navigation.Links);
                    stairsRevision = world.Navigation.Revision;
                }
                if (weatherHost != null && weatherHost.HomePresentationVisible)
                {
                    water?.Refresh();
                    terrain.RefreshWetBanks();
                    naturalSites?.Refresh();
                    terrain.ShowWeather(world.Weather, weatherHost.WorldCamera, weatherHost.SimulationSpeed, water,
                        (float)world.Facilities.SimulatedSeconds, snowCoverage);
                    outdoorLife?.Show(time.Enabled ? time.Daylight : 1f, world.Weather.Intensity, true);
                    underwaterLife?.Show(time.Enabled ? time.Daylight : 1f, world.Weather.Intensity, true);
                    emotionBubbles?.Tick(weatherHost.WorldCamera, true);
                    if (worldAudio != null)
                    {
                        var camState = WorldAudioController.ReadCameraState(weatherHost.WorldCamera, grid, coordinates);
                        bool nearCaveWater = IsNearUndergroundWater(in camState, out var waterCenter);
                        worldAudio.UpdateAmbience(time.Enabled ? time.Daylight : 1f, world.Weather.Kind,
                            world.Weather.PrecipitationIntensity, in camState, null, 0f, Time.unscaledDeltaTime);
                        worldAudio.UpdateCaveDrips(nearCaveWater, waterCenter, in camState, Time.unscaledDeltaTime);
                        worldAudio.ObserveConstructionWork(world.Construction.SiteSnapshots, in camState, Time.unscaledDeltaTime);
                    }
                    water?.Show(time.Enabled ? time.Daylight : 1, weatherHost.SimulationSpeed, (float)world.Facilities.SimulatedSeconds);
                }
                else if (weatherHost != null) { underwaterLife?.Show(1f, 0f, false); emotionBubbles?.Tick(weatherHost.WorldCamera, false); }
                else { water?.Refresh(); terrain.RefreshWetBanks(); naturalSites?.Refresh(); underwaterLife?.Show(1f, 0f, true); }
            }
            if (grid != null && ((mapToolsVisible && (dirtyPlacements.Count != 0 || dirtyBoundaries.Count != 0)) || transform.worldToLocalMatrix != contentWorldToLocal))
            {
#if DUNGEONSTORY_GRID_RENDERED_QA
                using var cpu = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.GridViewRebuild);
#endif
                RefreshContents();
            }
        }

        private void RefreshContents()
        {
            var worldToLocal = transform.worldToLocalMatrix;
            if (worldToLocal != contentWorldToLocal)
            {
                contentWorldToLocal = worldToLocal;
                UpdateBasis();
                if (linesMesh) RefreshLines(linesMesh.vertexCount);
                if (SelectedCell.HasValue)
                {
                    var selected = SelectedCell;
                    SelectedCell = null;
                    ShowSelection(selected);
                }
                if (chunks == null) return;
                for (int i = 0; i < chunks.Length; i++)
                {
                    if (chunks[i].Placements != null) dirtyPlacements.Add(i);
                    if (chunks[i].Boundaries != null)
                    {
                        chunks[i].FirstDirty = 0;
                        chunks[i].LastDirty = chunks[i].SolidEdges.Count - 1;
                        chunks[i].Boundaries.sharedMesh.bounds = BoundaryBounds(i);
                        dirtyBoundaries.Add(i);
                    }
                }
            }
            if (!mapToolsVisible) return;
            foreach (int index in dirtyPlacements) RefreshPlacements(index);
            foreach (int index in dirtyBoundaries) RefreshBoundaries(index);
            dirtyPlacements.Clear();
            dirtyBoundaries.Clear();
        }

        private Vector3 ContentPoint(int x, int y) =>
            cellToView.MultiplyPoint3x4(new Vector3(x, y, 0));

        private void UpdateBasis()
        {
            var basis = coordinates.CellToWorld;
            cellToView = contentWorldToLocal * basis;
            lineRight = contentWorldToLocal.MultiplyVector(basis.MultiplyVector(Vector3.right).normalized) * .045f;
            lineUp = contentWorldToLocal.MultiplyVector(basis.MultiplyVector(Vector3.up).normalized) * .045f;
            depth = contentWorldToLocal.MultiplyVector(coordinates.Normal);
        }

        private void RefreshPlacements(int index)
        {
            contentVertices.Clear();
            Vector3 right = cellToView.MultiplyVector(Vector3.right), up = cellToView.MultiplyVector(Vector3.up);
            foreach (var cell in chunks[index].Occupied)
            {
                var occupants = grid.GetPlacements(cell);
                Vector3 a = ContentPoint(cell.X, cell.Y) + depth * .02f;
                for (int i = 0; i < occupants.Count; i++)
                {
                    float inset = occupants[i].Footprint.Layer == OccupancyLayer.Utility ? .35f : .12f;
                    float span = 1 - inset * 2;
                    AddQuad(a + (right + up) * inset, right * span, up * span);
                }
            }
            UploadContent(ref chunks[index].Placements, "Placements", index, lineMaterial);
        }

        private void RefreshBoundaries(int index)
        {
            var chunk = chunks[index];
            int count = chunk.SolidEdges.Count;
            if (chunk.Boundaries == null)
            {
                if (count == 0 && index != 0) return;
                chunk.Boundaries = CreateContentMesh("Boundaries", index, selectionMaterial);
            }
            var mesh = chunk.Boundaries.sharedMesh;
            if (count > chunk.Capacity || chunk.Capacity == 0)
            {
                chunk.Capacity = Mathf.NextPowerOfTwo(Math.Max(1, count));
                mesh.SetVertexBufferParams(chunk.Capacity * 4, BoundaryLayout);
                int indices = chunk.Capacity * 6;
                EnsureQuadIndices(indices);
                mesh.SetIndexBufferParams(indices, IndexFormat.UInt32);
                mesh.SetIndexBufferData(contentTriangles, 0, 0, indices);
                mesh.subMeshCount = 1;
                mesh.bounds = BoundaryBounds(index);
                chunk.FirstDirty = 0; chunk.LastDirty = count - 1;
            }
            contentVertices.Clear();
            int last = Math.Min(count - 1, chunk.LastDirty);
            for (int i = chunk.FirstDirty; i <= last; i++)
            {
                var edge = chunk.SolidEdges[i];
                bool horizontal = edge.Axis == BoundaryAxis.Horizontal;
                Vector3 a = ContentPoint(edge.X, edge.Y);
                Vector3 b = horizontal ? ContentPoint(edge.X + 1, edge.Y) : ContentPoint(edge.X, edge.Y + 1);
                Vector3 width = horizontal ? lineUp : lineRight;
                AddQuad(a - width - depth * .03f, horizontal ? b - a : width * 2, horizontal ? width * 2 : b - a);
            }
            if (contentVertices.Count > 0)
                mesh.SetVertexBufferData(contentVertices, 0, chunk.FirstDirty * 4, contentVertices.Count);
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, count * 6) { bounds = mesh.bounds, vertexCount = count * 4 },
                MeshUpdateFlags.DontRecalculateBounds);
            chunk.FirstDirty = int.MaxValue; chunk.LastDirty = -1;
        }

        private Bounds BoundaryBounds(int index)
        {
            int x = index % chunkColumns * ChunkSize, y = index / chunkColumns * ChunkSize;
            int right = Math.Min(x + ChunkSize, grid.Width), top = Math.Min(y + ChunkSize, grid.Height);
            var bounds = new Bounds(ContentPoint(x, y), Vector3.zero);
            bounds.Encapsulate(ContentPoint(right, y)); bounds.Encapsulate(ContentPoint(x, top));
            bounds.Encapsulate(ContentPoint(right, top));
            bounds.center -= depth * .03f;
            bounds.Expand(new Vector3(Math.Max(Math.Abs(lineRight.x), Math.Abs(lineUp.x)),
                Math.Max(Math.Abs(lineRight.y), Math.Abs(lineUp.y)), Math.Max(Math.Abs(lineRight.z), Math.Abs(lineUp.z))) * 2);
            return bounds;
        }

        private MeshFilter CreateContentMesh(string label, int index, Material material)
        {
            string name = index == 0 ? label : label + " " + index;
            var mesh = new Mesh { name = "World Grid " + name, indexFormat = IndexFormat.UInt32 };
            mesh.MarkDynamic();
            var obj = CreateMeshObject(name, mesh, material);
            obj.SetActive(mapToolsVisible && isActiveAndEnabled);
            return obj.GetComponent<MeshFilter>();
        }

        private void UploadContent(ref MeshFilter filter, string label, int index, Material material)
        {
            if (filter == null)
            {
                if (index != 0 && contentVertices.Count == 0) return;
                filter = CreateContentMesh(label, index, material);
            }
            var target = filter.sharedMesh;
            target.Clear();
            target.SetVertices(contentVertices);
            // The same two triangles describe a quad in every chunk. Grow this shared index prefix only as needed.
            int indexCount = contentVertices.Count / 4 * 6;
            EnsureQuadIndices(indexCount);
            target.SetTriangles(contentTriangles, 0, indexCount, 0);
        }

        private void EnsureQuadIndices(int indexCount)
        {
            while (contentTriangles.Count < indexCount)
            {
                int first = contentTriangles.Count / 6 * 4;
                contentTriangles.Add(first); contentTriangles.Add(first + 2); contentTriangles.Add(first + 1);
                contentTriangles.Add(first); contentTriangles.Add(first + 3); contentTriangles.Add(first + 2);
            }
        }

        private static void ReleaseContent(MeshFilter filter)
        {
            if (filter == null) return;
            filter.gameObject.SetActive(false);
            DestroyOwned(filter.sharedMesh);
            DestroyOwned(filter.gameObject);
        }

        private void AddQuad(Vector3 start, Vector3 right, Vector3 up)
        {
            contentVertices.Add(start); contentVertices.Add(start + right);
            contentVertices.Add(start + right + up); contentVertices.Add(start + up);
        }

        private Vector3 Local(CellCoord p) => transform.InverseTransformPoint(coordinates.GetCellOriginWorld(p));
        private GameObject CreateMeshObject(string objectName, Mesh mesh, Material material)
        {
            var child = new GameObject(objectName, typeof(MeshFilter), typeof(MeshRenderer));
            child.layer = gameObject.layer;
            child.transform.SetParent(transform, false);
            child.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = child.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return child;
        }
        private static void DestroyOwned(UnityEngine.Object value)
        {
            if (Application.isPlaying) Destroy(value); else DestroyImmediate(value);
        }
        private void OnEnable() => ShowDrawings(true);
        private void OnDisable() => ShowDrawings(false);
        internal void ShowMapTools(bool visible)
        {
            mapToolsVisible = visible && world?.Exploration==null;
            ShowDrawings(isActiveAndEnabled);
        }

        private void ShowDrawings(bool show)
        {
            if (show && mapToolsVisible && grid != null)
            {
                if (chunks == null) BuildMapTools();
                RefreshContents();
            }
            if (terrainRoot != null) terrainRoot.SetActive(show);
            if (linesObject != null) linesObject.SetActive(show && mapToolsVisible);
            if (chunks == null) return;
            foreach (var chunk in chunks)
            {
                if (chunk.Placements != null) chunk.Placements.gameObject.SetActive(show && mapToolsVisible);
                if (chunk.Boundaries != null) chunk.Boundaries.gameObject.SetActive(show && mapToolsVisible);
            }
        }
        private static void ResolveSeasonVisuals(string seasonId, DungeonStory.World.Environment.WeatherReading weather,
            float backdropSnow, out Vector4 weights, out Color skyTint, out float snowCoverage)
        {
            weights = Vector4.zero;
            skyTint = Color.white;
            if (!string.IsNullOrEmpty(seasonId))
            {
                switch (seasonId.ToLowerInvariant())
                {
                    case "spring":
                        weights = new Vector4(1f, 0f, 0f, 0f);
                        skyTint = new Color(1.06f, 1.04f, 1.08f, 1f);
                        break;
                    case "summer":
                        weights = new Vector4(0f, 1f, 0f, 0f);
                        skyTint = new Color(0.94f, 1.08f, 1.14f, 1f);
                        break;
                    case "autumn":
                    case "fall":
                        weights = new Vector4(0f, 0f, 1f, 0f);
                        skyTint = new Color(1.18f, 0.94f, 0.78f, 1f);
                        break;
                    case "winter":
                        weights = new Vector4(0f, 0f, 0f, 1f);
                        skyTint = new Color(0.90f, 0.96f, 1.08f, 1f);
                        break;
                }
            }
            if (weather.Kind == DungeonStory.World.Environment.WeatherKind.Rain && weather.Intensity > 0f)
                skyTint = Color.Lerp(skyTint, new Color(0.74f, 0.80f, 0.90f, 1f), Mathf.Clamp01(weather.Intensity) * 0.65f);
            else if (weather.Kind == DungeonStory.World.Environment.WeatherKind.Snow && weather.Intensity > 0f)
                skyTint = Color.Lerp(skyTint, new Color(0.92f, 0.96f, 1.04f, 1f), Mathf.Clamp01(weather.Intensity) * 0.60f);
            snowCoverage = Mathf.Clamp01(Mathf.Max(backdropSnow, weights.w * 0.48f));
        }

        private bool IsNearUndergroundWater(in WorldAudioCameraState cam, out Vector2 waterCenter)
        {
            waterCenter = cam.CenterCell;
            if (world?.Liquids == null || grid == null || cam.OrthoSizeCells > 14f) return false;
            int cx = Mathf.Clamp(Mathf.FloorToInt(cam.CenterCell.x), 0, grid.Width - 1);
            int cy = Mathf.Clamp(Mathf.FloorToInt(cam.CenterCell.y), 0, grid.Height - 1);
            int waterCells = 0;
            float sx = 0f, sy = 0f;
            for (int dy = -4; dy <= 4; dy++)
            for (int dx = -6; dx <= 6; dx++)
            {
                var p = new CellCoord(cx + dx, cy + dy);
                if (!grid.Contains(p)) continue;
                if (grid.TryGetCell(p, out var c) && c.Area != CellArea.Exterior && world.Liquids.DepthAt(p) > 0.35f)
                {
                    waterCells++;
                    sx += p.X + 0.5f;
                    sy += p.Y + 0.5f;
                }
            }
            if (waterCells < 3) return false;
            waterCenter = new Vector2(sx / waterCells, sy / waterCells);
            return true;
        }

        private void OnDestroy() => Unbind();
    }
}


