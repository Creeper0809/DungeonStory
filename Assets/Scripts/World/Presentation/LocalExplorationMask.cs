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
        // Geometry and adjacent light are sampled by the shared GPU field.
        private const int StagingSize=16;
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
            texture.SetPixels(new Color[world.Grid.Width*world.Grid.Height]);texture.Apply(false,false);
            staging=new Texture2D(StagingSize,StagingSize,TextureFormat.RGBAFloat,false,true)
            {name="Knowledge dirty block",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            RenderPipelineManager.beginCameraRendering+=BeginCamera;
            RenderPipelineManager.endCameraRendering+=EndCamera;
        }
        internal void UpdateChunk(int x,int y)
        {
            int left=x,bottom=y;
            int width=Math.Min(StagingSize,world.Grid.Width-x),height=Math.Min(StagingSize,world.Grid.Height-y);
            for(int row=0;row<StagingSize;row++)
            for(int col=0;col<StagingSize;col++)
            {
                var cell=new CellCoord(left+col,bottom+row);
                var state=row<height && col<width ? world.Exploration.Read(cell) : Exploration.CellKnowledge.Unknown;
                bool exterior=state!=Exploration.CellKnowledge.Unknown &&
                    world.Exploration.TryReadRemembered(cell,out var remembered) && remembered.Data.Area==CellArea.Exterior;
                byte visible=state==Exploration.CellKnowledge.Visible ? (exterior ? (byte)224 : (byte)255) :
                        state==Exploration.CellKnowledge.Remembered ? (exterior ? (byte)96 : (byte)127) : (byte)0;
                pixels[row*StagingSize+col]=new Color(visible/255f,row<height && col<width?SurfaceDepth(cell):0,0,0);
            }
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
                    pixels*coordinates.CellHeight/coordinates.CellWidth,art.DarknessEdgeCells,art.DarknessClearLight/100f));
                commands.SetGlobalVector("_DungeonVisibilityOutside",new Vector4(outdoor/100f,
                    (world.Exploration.Definition?.VisibilityThreshold ?? 1)/100f,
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
