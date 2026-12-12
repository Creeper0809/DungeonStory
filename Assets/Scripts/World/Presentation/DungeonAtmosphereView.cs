using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Spatial;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    // Cosmetic sky shafts stop at real boundaries. No light sources or simulation state are created here.
    internal sealed class DungeonAtmosphereView : IDisposable
    {
        private static readonly ProfilerMarker Marker = new("DungeonAtmosphere.Show");
        private static readonly int Clock = Shader.PropertyToID("_AtmosphereTime"), Tint = Shader.PropertyToID("_AtmosphereTint"),
            Settings = Shader.PropertyToID("_AtmosphereSettings"), Dust = Shader.PropertyToID("_AtmosphereDust"),
            CellMapping = Shader.PropertyToID("_AtmosphereCellToWorld"), Pixels = Shader.PropertyToID("_AtmospherePixels"),
            Irregularity = Shader.PropertyToID("_AtmosphereIrregularity");
        private readonly GridWorldBehaviour host;
        private readonly GridCoordinates mapping;
        private readonly WorldSiteArtSO art;
        private readonly CelestialLightProjection sky;
        private int skyRevision = -1;
        private readonly GameObject root;
        private readonly Mesh mesh;
        private readonly MeshRenderer renderer;
        private readonly Material material;
        private readonly List<Vector3> vertices = new(4096), uv = new(4096);
        private readonly List<int> indices = new(6144);
        private RectInt bounds;
        private bool dirty = true;
        private float elapsed;
        private int lastFrame = -1;
        private Matrix4x4 localMapping;

        internal DungeonAtmosphereView(GridWorldBehaviour host, Transform parent, GridCoordinates mapping, WorldSiteArtSO art, CelestialLightProjection sky)
        {
            this.host = host; this.mapping = mapping; this.art = art; this.sky = sky;
            var shader = Resources.Load<Shader>("DungeonAtmosphere");
            if (!shader) throw new InvalidOperationException("Missing DungeonAtmosphere shader.");
            material = new Material(shader) { name = "Sky shafts and suspended dust" };
            root = new GameObject("Sky shafts and dust", typeof(MeshFilter), typeof(MeshRenderer)) { layer = parent.gameObject.layer };
            root.transform.SetParent(parent, false);
            mesh = new Mesh { name = "Occluded sky shafts", indexFormat = IndexFormat.UInt32 }; mesh.MarkDynamic();
            root.GetComponent<MeshFilter>().sharedMesh = mesh;
            // Same transparent queue as the backdrop and terrain: after backdrop (-100...), before terrain (0...).
            renderer = root.GetComponent<MeshRenderer>(); renderer.sharedMaterial = material; renderer.sortingOrder = -50;
            renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false; renderer.enabled = false;
            material.SetMatrix(CellMapping, mapping.CellToWorld);
            material.SetFloat(Pixels, art.NativePixelsPerCell > 0 ? art.NativePixelsPerCell : art.Hallway.sprite.pixelsPerUnit);
            RenderPipelineManager.beginCameraRendering += BeginCamera;
        }

        private void BeginCamera(ScriptableRenderContext context, Camera camera)
        {
            if (host == null || camera != host.WorldCamera) return;
            var clock=host.World.Calendar;
            // Lighting publishes the shared projection before this camera callback.
            // Atmosphere only reads that completed field and its matching direction.
            Show(camera,clock.Enabled?clock.Daylight:1,host.World.Weather.LightMultiplier,host.SimulationSpeed,
                host.isActiveAndEnabled && host.HomePresentationVisible);
        }

        private void Show(Camera camera, float daylight, float weatherLight, float speed, bool visible)
        {
            using var marker = Marker.Auto();
            renderer.enabled = visible && camera && root.activeInHierarchy && art.Atmosphere.Enabled;
            if (!renderer.enabled) return;
            if (lastFrame != Time.frameCount)
            { elapsed += Time.unscaledDeltaTime * Mathf.Min(speed, 1); lastFrame = Time.frameCount; }
            var plane = new Plane(mapping.Normal, mapping.CellToWorld.MultiplyPoint3x4(Vector3.zero));
            Vector2 low = new(float.PositiveInfinity,float.PositiveInfinity), high = new(float.NegativeInfinity,float.NegativeInfinity);
            var inverse = mapping.CellToWorld.inverse;
            for (int i = 0; i < 4; i++)
            {
                var ray = camera.ViewportPointToRay(new Vector3(i%2,i/2,0));
                if (!plane.Raycast(ray, out float distance)) { renderer.enabled = false; return; }
                Vector2 p = inverse.MultiplyPoint3x4(ray.GetPoint(distance)); low = Vector2.Min(low,p); high = Vector2.Max(high,p);
            }
            int left=Mathf.FloorToInt(low.x)-1, bottom=Mathf.FloorToInt(low.y)-1;
            var next = new RectInt(left,bottom,Mathf.CeilToInt(high.x)+1-left,Mathf.CeilToInt(high.y)+1-bottom);
            var transform = root.transform.worldToLocalMatrix * mapping.CellToWorld;
            if (sky.Revision != skyRevision) { dirty = true; skyRevision = sky.Revision; }
            if (dirty || next != bounds || transform != localMapping)
            { bounds = next; localMapping = transform; Rebuild(); dirty = false; }
            var style = art.Atmosphere;
            float sun = Mathf.Clamp01(daylight), weather = Mathf.Clamp01(weatherLight);
            material.SetFloat(Clock, elapsed);
            material.SetFloat(Irregularity, style.Irregularity);
            material.SetColor(Tint, Color.Lerp(style.Moonlight,style.Sunlight,sun).linear);
            material.SetVector(Settings, new Vector4(Mathf.Lerp(style.MoonOpacity,style.SunOpacity,sun)*weather*weather
                *Mathf.SmoothStep(0,1,Mathf.Clamp01(sky.Direction.y*4)),
                style.LeafBreakup*Mathf.Lerp(.8f,1,sun),Mathf.Atan2(sky.Direction.y,sky.Direction.x),style.DriftSpeed));
            material.SetVector(Dust, new Vector4(style.DustDensity,style.DustOpacity*weather, sun, art.LandscapeSurfaceRow));
        }

        private void Rebuild()
        {
            vertices.Clear(); uv.Clear(); indices.Clear();
            var style = art.Atmosphere;
            // The authored backdrop horizon is not the floor of the simulation grid.
            float bottom = Mathf.Max(bounds.yMin, 0);
            float top = Mathf.Max(bottom, bounds.yMax);
            Vector2 along = sky.Direction, across = sky.Across;
            float lowAnchor = float.PositiveInfinity, highAnchor = float.NegativeInfinity;
            float near = float.PositiveInfinity, far = float.NegativeInfinity;
            for (int corner = 0; corner < 4; corner++)
            {
                var point = new Vector2(corner % 2 == 0 ? bounds.xMin : bounds.xMax, corner < 2 ? bottom : top);
                float anchor = Vector2.Dot(point, across), depth = Vector2.Dot(point, along);
                lowAnchor = Mathf.Min(lowAnchor, anchor); highAnchor = Mathf.Max(highAnchor, anchor);
                near = Mathf.Min(near, depth); far = Mathf.Max(far, depth);
            }
            float maxHalfWidth = style.Width*.725f;
            int first = Mathf.FloorToInt((lowAnchor-maxHalfWidth)/style.Spacing)-2;
            int last = Mathf.CeilToInt((highAnchor+maxHalfWidth)/style.Spacing)+2;
            for (int id = first; id <= last; id++)
            {
                // World-anchored canopy openings leave unlit space between small asymmetric bundles.
                float opening = (id + .5f + (Hash(id)-.5f)*.6f*style.Irregularity)*style.Spacing;
                for (int ray = 0; ray < 2; ray++)
                {
                    float seed = Hash(unchecked(id*2+ray));
                    float center = opening + (ray == 0 ? 0 : style.Width*Mathf.Lerp(.8f,1.4f,seed));
                    float width = style.Width*Mathf.Lerp(.75f,1.25f,Hash(id+107))*(ray == 0 ? 1 : .3f);
                    if (center+width*.5f < lowAnchor || center-width*.5f > highAnchor) continue;
                    int slices = Mathf.CeilToInt(width * 8);
                    for (int s = 0; s < slices; s++)
                    {
                        float u0 = s/(float)slices*2-1, u1=(s+1)/(float)slices*2-1;
                        float x0=center+width*.5f*u0, x1=center+width*.5f*u1;
                        float hit = Mathf.Max(StopHeight(x0),Mathf.Max(StopHeight(x1),StopHeight((x0+x1)*.5f)));
                        float y0 = Mathf.Max(near,hit+.025f), y1=far;
                        if (y1<=y0) continue;
                        Quad(across*x0+along*y0,across*x1+along*y0,
                            across*x1+along*y1,across*x0+along*y1,u0,u1,seed,0);
                    }
                }
            }
            // A sparse batch of tiny quads, not a fullscreen noise shader. Coarse zoom reduces density.
            int stride=Mathf.Max(1,Mathf.CeilToInt(Mathf.Sqrt(bounds.width*(float)bounds.height/2048)));
            float pixels=art.NativePixelsPerCell>0?art.NativePixelsPerCell:art.Hallway.sprite.pixelsPerUnit;
            for(int y=Mathf.FloorToInt(bottom/stride)*stride;y<top;y+=stride)
                for(int x=Mathf.FloorToInt(bounds.xMin/(float)stride)*stride;x<bounds.xMax;x+=stride)
                {
                    int key=unchecked(x*73856093 ^ y*19349663); float seed=Hash(key);
                    if(seed>style.DustDensity) continue;
                    float cx=x+.5f,cy=y+.5f;
                    float size=(Hash(key+61)>.8f?2:1)/pixels;
                    var point = new Vector2(cx,cy);
                    float kind=Vector2.Dot(point,along)>StopHeight(Vector2.Dot(point,across))+.04f?2:1;
                    Quad(new Vector2(cx,cy),new Vector2(cx+size,cy),new Vector2(cx+size,cy+size),
                        new Vector2(cx,cy+size),0,1,Hash(key+79),kind);
                }
            mesh.Clear(); mesh.SetVertices(vertices); mesh.SetUVs(0,uv); mesh.SetTriangles(indices,0); mesh.RecalculateBounds();
        }

        private float StopHeight(float anchor) => sky.ObstructionAt(anchor);

        private static float Hash(int i) { uint n=unchecked((uint)i*747796405u+2891336453u); n=((n>>((int)(n>>28)+4))^n)*277803737u; return ((n>>22)^n)/(float)uint.MaxValue; }
        private void Quad(Vector2 a,Vector2 b,Vector2 c,Vector2 d,float u0,float u1,float seed,float kind)
        {
            int v=vertices.Count;
            vertices.Add(Point(a)); vertices.Add(Point(b)); vertices.Add(Point(c)); vertices.Add(Point(d));
            uv.Add(new Vector3(u0,seed,kind)); uv.Add(new Vector3(u1,seed,kind)); uv.Add(new Vector3(u1,seed,kind)); uv.Add(new Vector3(u0,seed,kind));
            indices.Add(v); indices.Add(v+1); indices.Add(v+2); indices.Add(v); indices.Add(v+2); indices.Add(v+3);
        }
        // Behind opaque character/furniture geometry; depth testing keeps their palette intact.
        private Vector3 Point(Vector2 p) => localMapping.MultiplyPoint3x4(new Vector3(p.x,p.y,1f));
        public void Dispose()
        {
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
            root.SetActive(false); Destroy(root); Destroy(mesh); Destroy(material);
        }
        private static void Destroy(UnityEngine.Object o) { if(Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o); }
    }
}
