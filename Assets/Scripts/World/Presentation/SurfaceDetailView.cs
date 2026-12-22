using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Runtime;
using DungeonStory.World.Liquids;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    // Cosmetic contact history. Rebuilt on world binding; never owns water, soil or actor state.
    internal sealed class SurfaceDetailView : IDisposable
    {
        private static readonly Unity.Profiling.ProfilerMarker RefreshMarker = new("SurfaceDetails.Refresh");
        private static readonly Unity.Profiling.ProfilerMarker CellsMarker = new("SurfaceDetails.Cells");
        private static readonly Unity.Profiling.ProfilerMarker UploadMarker = new("SurfaceDetails.Upload");
        private readonly GridWorld world;
        private readonly Spatial.Grid grid;
        private readonly GridWorldBehaviour host;
        private readonly GridCoordinates coordinates;
        private readonly WorldSiteArtSO art;
        private readonly WorldParticleView particles;
        private readonly GameObject root;
        private readonly Mesh mesh;
        private readonly Material material;
        private readonly MeshRenderer renderer;
        private readonly Texture2D field;
        private readonly Color32[] pixels;
        private readonly float[] wet, traffic, highWater, waterline;
        private readonly List<int> activeCells = new();
        private readonly bool[] active;
        private long liquidRevision = -1, rainTopology = -1;
        private bool rainCovered;
        private readonly int[] exposedRow;
        private readonly List<Vector3> vertices = new(4096);
        private readonly List<Color32> colors = new(4096);
        private readonly List<int> indices = new(6144);
        private struct Print { internal Vector2 Position; internal double Born; internal float Strength, Direction; internal bool Snow, Blood, Wet, FarFoot; }
        private struct BodyObservation
        {
            internal long Injury;
            internal double BloodLoss, Seen, ShoeTime;
            internal float ShoeWetness;
            internal Vector2 LastFoot;
            internal bool FarFoot;
        }
        private readonly Dictionary<string,BodyObservation> bodies = new(StringComparer.Ordinal);
        private readonly List<string> retiredBodies = new();
        private readonly Print[] prints = new Print[256];
        private int cursor;
        private long topology = -1;
        private double minute = -1;
        private float nextUpdate;
        private bool dirty = true;
        internal void SwimSplash(Vector2 point,float direction,bool strong) => particles?.Footstep(point,3,direction,strong);
        internal Action<Vector2, float> BloodSplatterObserved;
        internal Texture Texture => field;
        internal float WetnessAt(CellCoord cell) => grid.Contains(cell) ? wet[cell.Y*grid.Width+cell.X] : 0;
        internal bool IsRainExposed(CellCoord cell)
        {
            EnsureExposure();
            return grid.Contains(cell) && cell.Y>=exposedRow[cell.X];
        }

        private void EnsureExposure()
        {
            var grid=this.grid;
            if(topology==grid.Revision) return;
            for(int x=0;x<grid.Width;x++)
            {
                exposedRow[x]=0;
                for(int y=grid.Height;y>0;y--)
                    if(grid.GetBoundary(new BoundaryCoord(x,y,BoundaryAxis.Horizontal)).IsSolid ||
                        grid.TryGetCell(new CellCoord(x,y-1),out var below) && below.Area==CellArea.Blocked)
                    { exposedRow[x]=y; break; }
            }
            topology=grid.Revision;
            dirty=true;
        }

        private SurfaceDetailView(Spatial.Grid grid, WorldSiteArtSO art)
        {
            this.grid=grid; this.art=art;
            int count=grid.CellCount;
            pixels=new Color32[count]; wet=new float[count]; traffic=new float[count]; highWater=new float[count]; waterline=new float[count];
            active=new bool[count];
            Array.Fill(pixels,new Color32(0,0,0,255));
            exposedRow=new int[grid.Width];
        }

        internal SurfaceDetailView(GridWorld world, GridWorldBehaviour host, Transform parent, GridCoordinates coordinates, WorldSiteArtSO art, WorldParticleView particles)
            : this(world.Grid, art)
        {
            this.particles=particles;
            this.world=world; this.host=host; this.coordinates=coordinates;
            field=new Texture2D(grid.Width,grid.Height,TextureFormat.RGBA32,false,true)
                { name="Cosmetic surface contacts",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp };
            field.SetPixels32(pixels);field.Apply(false,false);
            var shader=Resources.Load<Shader>("WorldDetailDecals");
            if(!shader) throw new InvalidOperationException("Missing world detail decal shader.");
            material=new Material(shader);
            root=new GameObject("Surface contact traces",typeof(MeshFilter),typeof(MeshRenderer)) { layer=parent.gameObject.layer };
            root.transform.SetParent(parent,false);
            mesh=new Mesh { name="Bounded surface traces",indexFormat=IndexFormat.UInt32 }; mesh.MarkDynamic();
            root.GetComponent<MeshFilter>().sharedMesh=mesh;
            renderer=root.GetComponent<MeshRenderer>(); renderer.sharedMaterial=material; renderer.sortingOrder=9;
            renderer.shadowCastingMode=ShadowCastingMode.Off; renderer.receiveShadows=false;
            RenderPipelineManager.beginCameraRendering+=BeginCamera;
            RenderPipelineManager.endCameraRendering+=EndCamera;
        }

        private void BeginCamera(ScriptableRenderContext context,Camera camera)
        {
            if(camera!=host.WorldCamera) return;
            Refresh();
            Shader.SetGlobalTexture("_DungeonSurfaceDetails",field);
            Shader.SetGlobalFloat("_DungeonSurfaceDetailsEnabled",host.HomePresentationVisible?1:0);
        }
        private void EndCamera(ScriptableRenderContext context,Camera camera)
        { if(camera==host.WorldCamera) Shader.SetGlobalFloat("_DungeonSurfaceDetailsEnabled",0); }

        internal void Footstep(Vector2 foot,string actor,bool landing=false)
        {
            double now=world.Facilities.SimulatedSeconds;
            BodyObservation observation=default;
            bool tracked=actor!=null && bodies.TryGetValue(actor,out observation);
            bool freshBlood=false;
            if(actor!=null && world.Bodies.TryReadVitals(actor,out var vitals))
            {
                long injury=world.Bodies.InjuryRevision(actor);
                freshBlood=tracked && injury>observation.Injury && vitals.BloodLoss>observation.BloodLoss;
                observation.Injury=injury; observation.BloodLoss=vitals.BloodLoss;
            }
            var grid=this.grid;
            int x=Mathf.FloorToInt(foot.x),y=Mathf.FloorToInt(foot.y-art.FloorWalkOffset+.05f);
            var cell=new CellCoord(x,y);
            if(!HasContact(foot,cell)) return;
            foot.y=y+art.FloorWalkOffset;
            bool ground=!grid.GetBoundary(new BoundaryCoord(x,y,BoundaryAxis.Horizontal)).IsSolid &&
                y>0 && grid.TryGetCell(new CellCoord(x,y-1),out var below) && below.IsNaturalTerrain && below.Area==CellArea.Blocked;
            bool snow=world.SurfacePrecipitation!=null && world.SurfacePrecipitation.SnowDepthAt(cell)>.005f;
            float contactWetness=WetnessAt(cell);
            if(world.Liquids!=null && world.Liquids.DepthAt(cell)>.005f) contactWetness=1;
            if(world.Weather.Kind==WeatherKind.Rain && IsRainExposed(cell))
                contactWetness=Mathf.Max(contactWetness,world.Weather.PrecipitationIntensity);
            // Shoes carry a finite residue across dry floors; both walking and time remove it.
            observation.ShoeWetness=Mathf.Max(contactWetness,
                Mathf.Max(0,observation.ShoeWetness-(float)Math.Max(0,now-observation.ShoeTime)/30));
            float carriedWetness=observation.ShoeWetness;
            float direction=tracked && foot.x<observation.LastFoot.x?-1:1;
            var particleFoot=foot;
            if(world.Liquids!=null)particleFoot.y+=Mathf.Clamp01(world.Liquids.DepthAt(cell));
            particles?.Footstep(particleFoot,snow?2:contactWetness>.3f?3:ground?0:1,direction,landing);
            observation.FarFoot=!observation.FarFoot;
            observation.LastFoot=foot;
            observation.ShoeWetness=Mathf.Max(0,carriedWetness-.14f);
            observation.ShoeTime=now; observation.Seen=now;
            if(actor!=null && (tracked || bodies.Count<2048)) bodies[actor]=observation;
            if(ground)
            {
                int index=y*grid.Width+x;
                RecordTraffic(index);
            }
            if(freshBlood) BloodSplatterObserved?.Invoke(foot, 0.85f);
            if(freshBlood || snow || carriedWetness>.12f)
            {
                prints[cursor]=new Print { Position=foot,Born=world.Calendar.Minute+1,Snow=snow && !freshBlood,
                    Blood=freshBlood,Wet=!ground,Strength=freshBlood || snow?1:carriedWetness,
                    Direction=direction,FarFoot=observation.FarFoot };
                cursor=(cursor+1)%prints.Length;
            }
            dirty=true;
        }

        private bool HasContact(Vector2 foot,CellCoord cell)
        {
            var grid=this.grid;
            return grid.TryGetCell(cell,out var current) && current.Area!=CellArea.Blocked &&
                Mathf.Abs(foot.y-(cell.Y+art.FloorWalkOffset))<.15f &&
                (grid.GetBoundary(new BoundaryCoord(cell.X,cell.Y,BoundaryAxis.Horizontal)).IsSolid ||
                cell.Y>0 && grid.TryGetCell(new CellCoord(cell.X,cell.Y-1),out var below) && below.Area==CellArea.Blocked);
        }

        internal void Refresh()
        {
            using var timing = RefreshMarker.Auto();
            var grid=this.grid;
            double now=world.Calendar.Minute;
            if(!dirty && now==minute && topology==grid.Revision) return;
            if(Time.unscaledTime<nextUpdate && topology==grid.Revision) return;
            nextUpdate=Time.unscaledTime+.2f;
            EnsureExposure();
            double elapsed=minute<0?1:Math.Max(0,now-minute);
            minute=now;
            retiredBodies.Clear();
            foreach(var pair in bodies)
                if(world.Facilities.SimulatedSeconds-pair.Value.Seen>180 || !world.Bodies.TryReadVitals(pair.Key,out _)) retiredBodies.Add(pair.Key);
            foreach(string id in retiredBodies) bodies.Remove(id);
            float dt=(float)Math.Min(elapsed,1440);
            var weather=world.Weather;
            bool raining=weather.Kind==WeatherKind.Rain;

            vertices.Clear();colors.Clear();indices.Clear();
            var transform=root.transform.worldToLocalMatrix*coordinates.CellToWorld;
            bool changed=UpdateCells(world.Liquids,raining,weather.PrecipitationIntensity,dt,transform);
            for(int i=0;i<prints.Length;i++)
            {
                var p=prints[i]; if(p.Born==0) continue;
                float age=(float)(now+1-p.Born),life=p.Blood?art.SurfaceDetails.BloodPrintMinutes:p.Snow?art.SurfaceDetails.SnowPrintMinutes:art.SurfaceDetails.MudPrintMinutes;
                if(age<0 || age>=life) { prints[i]=default;continue; }
                var cell=new CellCoord(Mathf.FloorToInt(p.Position.x),Mathf.FloorToInt(p.Position.y-art.FloorWalkOffset+.05f));
                if(!HasContact(p.Position,cell)) { prints[i]=default;continue; }
                if(p.Snow && (world.SurfacePrecipitation==null || world.SurfacePrecipitation.SnowDepthAt(cell)<=.005f)) { prints[i]=default;continue; }
                var tint=p.Blood?art.SurfaceDetails.BloodPrint:p.Snow?art.SurfaceDetails.SnowPrint:
                    p.Wet?Color.Lerp(art.SurfaceDetails.MudPrint,art.Water.WetFootprintTint,.35f):art.SurfaceDetails.MudPrint;
                tint.a*=p.Strength*(1-age/life);
                // One sole per real footfall, alternating depth; heel/toe follow travel direction.
                float pixel=1/Mathf.Max(1,art.NativePixelsPerCell);
                float pixelY=pixel*coordinates.CellWidth/coordinates.CellHeight;
                float px=Mathf.Round(p.Position.x/pixel)*pixel;
                float py=p.Position.y+(p.FarFoot?pixelY:-pixelY);
                float heel=px-p.Direction*3*pixel;
                float toe=px+p.Direction*pixel;
                Rect(heel-pixel,py,2*pixel,pixelY,tint,transform);
                Rect(toe-2*pixel,py,4*pixel,pixelY,tint,transform);
            }
            using (UploadMarker.Auto())
            {
                if(changed) { field.SetPixels32(pixels);field.Apply(false,false); }
                mesh.Clear();mesh.SetVertices(vertices);mesh.SetColors(colors);mesh.SetTriangles(indices,0);mesh.RecalculateBounds();
            }
            renderer.enabled=vertices.Count>0; dirty=false;
        }
        private bool UpdateCells(ILiquidQuery liquid,bool raining,float intensity,float dt,Matrix4x4 transform)
        {
            EnsureExposure();
            TrackInputs(liquid,raining && intensity>0);
            bool changed=false;
            using (CellsMarker.Auto())
            for(int slot=0;slot<activeCells.Count;)
            {
                int i=activeCells[slot], x=i%grid.Width, y=i/grid.Width;
                var cell=new CellCoord(x,y);
                float water=liquid==null?0:Mathf.Clamp01(liquid.DepthAt(cell));
                float target=water>0?1:raining && y>=exposedRow[x]?intensity:0;
                wet[i]=target>0?Mathf.Max(wet[i],target):Mathf.Max(0,wet[i]-dt/art.SurfaceDetails.DryMinutes);
                traffic[i]=Mathf.Max(0,traffic[i]-dt/art.SurfaceDetails.PathRecoveryMinutes);
                if(water>0) { highWater[i]=Mathf.Max(water,highWater[i]); waterline[i]=1; }
                else { waterline[i]=Mathf.Max(0,waterline[i]-dt/art.SurfaceDetails.WaterlineMinutes); if(waterline[i]==0)highWater[i]=0; }
                var color=new Color32((byte)(wet[i]*255),(byte)(traffic[i]*255),0,255);
                if(!pixels[i].Equals(color)) { pixels[i]=color;changed=true; }
                if(highWater[i]>.03f)
                {
                    // Only wet banks/real walls get a waterline, never a floating line across open air.
                    for(int side=0;side<2;side++)
                    {
                        int neighbour=x+(side==0?-1:1);
                        bool bank=grid.TryGetCell(new CellCoord(neighbour,y),out var n) && n.Area==CellArea.Blocked ||
                            grid.GetBoundary(new BoundaryCoord(x+side,y,BoundaryAxis.Vertical)).IsSolid;
                        if(bank) Rect(x+side-.025f,y+highWater[i]-.08f,.05f,.08f,
                            new Color(.25f,.23f,.19f,.35f*waterline[i]),transform);
                    }
                }
                if(traffic[i]>.08f && y>0 && grid.TryGetCell(new CellCoord(x,y-1),out var support) && support.IsNaturalTerrain && support.Area==CellArea.Blocked)
                {
                    float py=y+art.FloorWalkOffset;
                    for(int k=0;k<5;k++) Rect(x+.08f+k*.18f,py-.018f+(k%2)*.025f,.12f,.035f,
                        new Color(.38f,.30f,.23f,traffic[i]*.6f),transform);
                }
                if(wet[i]==0 && traffic[i]==0 && waterline[i]==0)
                {
                    active[i]=false;
                    int last=activeCells.Count-1;
                    activeCells[slot]=activeCells[last];activeCells.RemoveAt(last);
                }
                else slot++;
            }
            return changed;
        }
        private void RecordTraffic(int index)
        {
            traffic[index]=Mathf.Min(1,traffic[index]+art.SurfaceDetails.WearPerStep);
            Track(index);
        }
        private void Track(int index)
        {
            if(active[index])return;
            active[index]=true;activeCells.Add(index);
        }
        private void TrackInputs(ILiquidQuery liquid,bool raining)
        {
            // Keep dried-out water cells until their wetness, traffic and tide mark all recover.
            // Current liquid occupancy only discovers newly wetted cells; it cannot retire history.
            if(liquid!=null && liquid.Revision!=liquidRevision)
            {
                var occupied=liquid.OccupiedCells;
                for(int i=0;i<occupied.Count;i++)
                {
                    var cell=occupied[i];Track(cell.Y*grid.Width+cell.X);
                }
                liquidRevision=liquid.Revision;
            }
            if(raining && (!rainCovered || rainTopology!=topology))
            {
                for(int x=0;x<grid.Width;x++)
                    for(int y=exposedRow[x];y<grid.Height;y++) Track(y*grid.Width+x);
                rainTopology=topology;
            }
            rainCovered=raining;
        }
        private void Rect(float x,float y,float w,float h,Color tint,Matrix4x4 transform)
        {
            int v=vertices.Count; if(v>=32000)return;
            if(QualitySettings.activeColorSpace==ColorSpace.Linear) tint=tint.linear;
            vertices.Add(transform.MultiplyPoint3x4(new Vector3(x,y,-.015f)));
            vertices.Add(transform.MultiplyPoint3x4(new Vector3(x+w,y,-.015f)));
            vertices.Add(transform.MultiplyPoint3x4(new Vector3(x+w,y+h,-.015f)));
            vertices.Add(transform.MultiplyPoint3x4(new Vector3(x,y+h,-.015f)));
            for(int k=0;k<4;k++)colors.Add(tint);
            indices.Add(v);indices.Add(v+1);indices.Add(v+2);indices.Add(v);indices.Add(v+2);indices.Add(v+3);
        }
#if UNITY_EDITOR
        internal static void VerifySparseCells(string output)
        {
            const int width=5,height=4;
            var art=WorldSiteArtSO.Resolve(Resources.Load<WorldSiteArtSO>("DungeonSiteArt")); // verification fixture palette
            var cells=new CellData[width*height];
            for(int i=0;i<cells.Length;i++)cells[i]=new CellData(TerrainKind.Ground,
                i<width?CellArea.Blocked:CellArea.Exterior,isNaturalTerrain:i<width);
            var space=new WorldGridSimulation(width,height,cells,Array.Empty<BoundaryEdit>(),
                Array.Empty<PlacementRequest>(),System.Array.Empty<DungeonStory.World.Environment.GasDefinition>());
            var liquid=new LiquidSimulation(space.Grid,new LiquidDefinition("water"));
            // This constructor allocates only the same cosmetic cell state, without render objects.
            var view=new SurfaceDetailView(space.Grid,art);
            var expectedWet=new float[cells.Length];var expectedTraffic=new float[cells.Length];
            var expectedHigh=new float[cells.Length];var expectedLine=new float[cells.Length];
            var log=new List<string>();
            var waterCell=new CellCoord(2,1);int waterIndex=width+2;
            float dry=Mathf.Max(art.SurfaceDetails.DryMinutes,
                Mathf.Max(art.SurfaceDetails.PathRecoveryMinutes,art.SurfaceDetails.WaterlineMinutes))+1;
            Require(liquid.TryDeposit(waterCell,"water",500),"deposit");Check("water-in",false,0,1);
            Require(liquid.TryWithdraw(waterCell,"water",500,()=>true),"withdraw");Check("water-out",false,0,.5f);
            Check("dry-retire",false,0,dry);
            Require(!view.active[waterIndex],"dry cell retires");
            Require(liquid.TryDeposit(waterCell,"water",250),"redeposit");Check("water-reentry",false,0,1);
            Require(view.active[waterIndex],"water cell reactivates");
            Require(liquid.TryWithdraw(waterCell,"water",250,()=>true),"second withdraw");
            Check("rain-start",true,.7f,1);
            var roof=new BoundaryCoord(1,3,BoundaryAxis.Horizontal);
            Require(space.TryChangeBoundaries(new[]{new BoundaryEdit(roof,new CellBoundary(BoundaryKind.Roof))},out _,out _),"roof installation");
            Check("rain-roof-installed",true,.7f,2);
            Require(space.TryChangeBoundaries(new[]{new BoundaryEdit(roof,new CellBoundary(BoundaryKind.Open))},out _,out _),"roof removal");
            Check("rain-roof-removed",true,.9f,1);
            Check("rain-end",false,0,1);Check("rain-dry-retire",false,0,dry);
            Require(view.activeCells.Count==0,"all rain history retires");
            int path=width+3;
            view.RecordTraffic(path);
            expectedTraffic[path]=Mathf.Min(1,expectedTraffic[path]+art.SurfaceDetails.WearPerStep);
            Check("traffic",false,0,0);Check("traffic-decay",false,0,1);
            Check("traffic-retire",false,0,dry);
            Require(view.activeCells.Count==0,"traffic retires");
            Check("rain-restart",true,.4f,1);
            string parent=System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(output));
            System.IO.Directory.CreateDirectory(parent);
            log.Insert(0,"PASS sparse surface cells match dense reference");
            System.IO.File.WriteAllLines(output,log);

            void Check(string name,bool raining,float intensity,float dt)
            {
                view.vertices.Clear();view.colors.Clear();view.indices.Clear();
                view.UpdateCells(liquid.Query,raining,intensity,dt,Matrix4x4.identity);
                for(int x=0;x<width;x++)
                {
                    int exposure=0;
                    for(int y=height;y>0;y--)
                        if(space.Grid.GetBoundary(new BoundaryCoord(x,y,BoundaryAxis.Horizontal)).IsSolid ||
                            space.Grid.TryGetCell(new CellCoord(x,y-1),out var below) && below.Area==CellArea.Blocked)
                        { exposure=y;break; }
                    for(int y=0;y<height;y++)
                    {
                        int i=y*width+x;float water=Mathf.Clamp01(liquid.DepthAt(new CellCoord(x,y)));
                        float target=water>0?1:raining && y>=exposure?intensity:0;
                        expectedWet[i]=target>0?Mathf.Max(expectedWet[i],target):Mathf.Max(0,expectedWet[i]-dt/art.SurfaceDetails.DryMinutes);
                        expectedTraffic[i]=Mathf.Max(0,expectedTraffic[i]-dt/art.SurfaceDetails.PathRecoveryMinutes);
                        if(water>0){expectedHigh[i]=Mathf.Max(water,expectedHigh[i]);expectedLine[i]=1;}
                        else {expectedLine[i]=Mathf.Max(0,expectedLine[i]-dt/art.SurfaceDetails.WaterlineMinutes);if(expectedLine[i]==0)expectedHigh[i]=0;}
                        Require(Mathf.Abs(view.wet[i]-expectedWet[i])<1e-6f && Mathf.Abs(view.traffic[i]-expectedTraffic[i])<1e-6f &&
                            Mathf.Abs(view.highWater[i]-expectedHigh[i])<1e-6f && Mathf.Abs(view.waterline[i]-expectedLine[i])<1e-6f,
                            name+" cell "+i);
                        Require(view.pixels[i].Equals(new Color32((byte)(expectedWet[i]*255),(byte)(expectedTraffic[i]*255),0,255)),name+" pixel "+i);
                    }
                }
                log.Add(name+" active="+view.activeCells.Count);
            }
            static void Require(bool condition,string message)
            {if(!condition)throw new InvalidOperationException("Surface regression: "+message);}
        }
#endif
        public void Dispose()
        {
            RenderPipelineManager.beginCameraRendering-=BeginCamera;
            RenderPipelineManager.endCameraRendering-=EndCamera;
            root.SetActive(false); Destroy(root);Destroy(mesh);Destroy(material);Destroy(field);
        }
        private static void Destroy(UnityEngine.Object value)
        { if(Application.isPlaying) UnityEngine.Object.Destroy(value);else UnityEngine.Object.DestroyImmediate(value); }
    }
}
