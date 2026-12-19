using System;
using DungeonStory.World.Runtime;
using DungeonStory.World.Content;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    internal static class LocalExplorationVisibility
    {
        internal static bool CanInspect(GridWorld world,CellCoord cell) => world?.Exploration==null ||
            world.Exploration.Read(cell)==Exploration.CellKnowledge.Visible;
    }

    // Copies only changed 16x16 blocks to the GPU mask. No second scene render is needed.
    internal sealed class LocalExplorationMask : IDisposable
    {
        private readonly GridWorldBehaviour host;
        private readonly GridWorld world;
        private readonly GridCoordinates coordinates;
        private readonly Texture2D texture,staging;
        private readonly Color[] lastPixels;
        private readonly long[] depthRevisions;
        // Geometry and adjacent light are sampled by the shared GPU field.
        private const int StagingSize = Exploration.LocalExploration.ChunkSize;
        private readonly Color[] pixels=new Color[StagingSize*StagingSize];
        private readonly WorldSiteArtSO art;
        private readonly Action<CommandBuffer,Camera> bindTerrain;
        private static readonly int Enabled=Shader.PropertyToID("_DungeonLocalKnowledgeEnabled");
        internal LocalExplorationMask(GridWorldBehaviour host,GridWorld world,GridCoordinates coordinates,WorldSiteArtSO art,Action<CommandBuffer,Camera> bindTerrain)
        {
            this.host=host;this.world=world;this.coordinates=coordinates;this.art=art;
            this.bindTerrain=bindTerrain ?? throw new ArgumentNullException(nameof(bindTerrain));
            texture=new Texture2D(world.Grid.Width,world.Grid.Height,TextureFormat.RGBAFloat,false,true)
            {name="Local knowledge visibility",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            lastPixels=new Color[world.Grid.CellCount];
            int columns=(world.Grid.Width+StagingSize-1)/StagingSize;
            depthRevisions=new long[columns*((world.Grid.Height+StagingSize-1)/StagingSize)];
            Array.Fill(depthRevisions,-1L);
            texture.SetPixels(lastPixels);texture.Apply(false,false);
            staging=new Texture2D(StagingSize,StagingSize,TextureFormat.RGBAFloat,false,true)
            {name="Knowledge dirty block",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            RenderPipelineManager.beginCameraRendering+=BeginCamera;
            RenderPipelineManager.endCameraRendering+=EndCamera;
        }
        internal bool DepthChanged(int block) => depthRevisions[block] != world.Grid.TerrainRevision;

        internal bool UpdatePixel(CellCoord cell, int index, int offset, bool known, bool exterior, CellData observed, bool depthChanged)
        {
            var state = known ? world.Exploration.Read(cell) : Exploration.CellKnowledge.Unknown;
            byte visible = state == Exploration.CellKnowledge.Visible ? (exterior ? (byte)224 : (byte)255) :
                state == Exploration.CellKnowledge.Remembered ? (exterior ? (byte)96 : (byte)127) : (byte)0;
            // Memory silhouettes use only previously observed cells and boundaries.
            bool solid = known && observed.Area == CellArea.Blocked;
            float relief = solid ? 1 : known && (observed.IsExcavated || observed.IsNaturalCavity) ? .5f : 0;
            int edges = state == Exploration.CellKnowledge.Remembered && !exterior && !solid ? RememberedEdges(cell) : 0;
            var pixel = new Color(visible / 255f, depthChanged ? SurfaceDepth(cell) : lastPixels[index].g, relief, edges / 255f);
            pixels[offset] = pixel;
            if (lastPixels[index].Equals(pixel)) return false;
            lastPixels[index] = pixel;
            return true;
        }

        private int RememberedEdges(CellCoord cell)
        {
            int mask = 0;
            if (Solid(cell.X, cell.Y, BoundaryAxis.Vertical)) mask |= 1;
            if (Solid(cell.X + 1, cell.Y, BoundaryAxis.Vertical)) mask |= 2;
            if (Solid(cell.X, cell.Y, BoundaryAxis.Horizontal)) mask |= 4;
            if (Solid(cell.X, cell.Y + 1, BoundaryAxis.Horizontal)) mask |= 8;
            return mask;

            bool Solid(int x, int y, BoundaryAxis axis) =>
                world.Exploration.TryReadRememberedBoundary(new BoundaryCoord(x,y,axis), out var edge) && edge.Boundary.IsSolid;
        }

        internal void SubmitChunk(int block, int left, int bottom, bool changed)
        {
            depthRevisions[block]=world.Grid.TerrainRevision;
            if(!changed) return;
            int width=Math.Min(StagingSize,world.Grid.Width-left),height=Math.Min(StagingSize,world.Grid.Height-bottom);
            staging.SetPixels(pixels);staging.Apply(false,false);
            Graphics.CopyTexture(staging,0,0,0,0,width,height,texture,0,0,left,bottom);
        }
        // The rendered lip belongs to the supported air cell, not to the hidden cell below it.
        private float SurfaceDepth(CellCoord cell)
        {
            if(!world.Grid.TryGetCell(cell,out var data) || data.Area==CellArea.Blocked)return 0;
            float density=art.NativePixelsPerCell;
            if(density<=0)return 0;
            float depth=0;
            if(world.Grid.GetBoundary(new BoundaryCoord(cell.X,cell.Y,BoundaryAxis.Horizontal)).Kind==BoundaryKind.Floor)
                depth=art.Floor.sprite.rect.height/density;
            else if(world.Grid.TryGetCell(new CellCoord(cell.X,cell.Y-1),out var below) && below.Area==CellArea.Blocked && below.IsNaturalTerrain)
                depth=art.UndergroundScenery && art.UndergroundScenery.HasTerrain
                    ? art.UndergroundScenery.FloorAt(cell.X).sprite.rect.height/art.UndergroundScenery.PixelsPerCell
                    : art.SurfaceDepth;
            return depth*coordinates.CellWidth/coordinates.CellHeight;
        }
        private void BeginCamera(ScriptableRenderContext context,Camera camera)
        {
            bool active=host!=null && host.World==world && host.HomePresentationVisible && camera==host.WorldCamera;
            var commands=CommandBufferPool.Get("Local exploration camera mask");
            commands.SetGlobalFloat(Enabled,active ? 1 : 0);
            if(active)
            {
                commands.SetGlobalTexture("_DungeonLocalKnowledge",texture);
                commands.SetGlobalMatrix("_DungeonLocalWorldToCell",coordinates.CellToWorld.inverse);
                commands.SetGlobalVector("_DungeonLocalKnowledgeSize",new Vector4(world.Grid.Width,world.Grid.Height,1f/world.Grid.Width,1f/world.Grid.Height));
                float outdoor=world.Calendar.Enabled ? world.Calendar.OutdoorLight*world.Weather.LightMultiplier : host.EnvironmentInputs.OutdoorLight;
                bindTerrain(commands,camera);
                float pixels=art.NativePixelsPerCell>0?art.NativePixelsPerCell:art.Soil.sprite.rect.width;
                commands.SetGlobalVector("_DungeonVisibilityStyle",new Vector4(pixels,
                    pixels*coordinates.CellHeight/coordinates.CellWidth,art.DarknessEdgeCells,art.DarknessClearLight/DungeonLightingView.LightScale));
                commands.SetGlobalVector("_DungeonVisibilityOutside",new Vector4(Mathf.Clamp01(outdoor/DungeonLightingView.LightScale),
                    (world.Exploration.Definition?.VisibilityThreshold ?? 1)/DungeonLightingView.LightScale,
                    art.SurfaceDepth*coordinates.CellWidth/coordinates.CellHeight,0));
            }
            context.ExecuteCommandBuffer(commands);
            CommandBufferPool.Release(commands);
        }
        private void EndCamera(ScriptableRenderContext context,Camera camera)
        {
            var commands=CommandBufferPool.Get("End local exploration camera mask");
            commands.SetGlobalFloat(Enabled,0);
            context.ExecuteCommandBuffer(commands);
            CommandBufferPool.Release(commands);
        }
        public void Dispose()
        {
            RenderPipelineManager.beginCameraRendering-=BeginCamera;RenderPipelineManager.endCameraRendering-=EndCamera;
            Shader.SetGlobalFloat(Enabled,0);UnityEngine.Object.Destroy(texture);UnityEngine.Object.Destroy(staging);
        }
    }
}
