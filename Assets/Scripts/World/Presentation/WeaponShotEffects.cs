using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DungeonStory.World.Combat;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.Profiling;

namespace DungeonStory.World.Presentation
{
    // Transient, read-only presentation. Neither flying tracers nor sparks resolve hits.
    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(Refresh), nameof(Spawn), nameof(Draw), nameof(Upload), nameof(Add), nameof(Strip), nameof(Quad), nameof(Fade))]
    internal sealed class WeaponShotEffects : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] private struct Vertex { internal Vector3 Position; internal Color32 Color; }
        private struct Shot
        {
            internal Vector3 From, To, Direction, Side;
            internal double Born;
            internal float Flight, Height;
            internal WeaponShotStyle Style;
            internal bool Impact, Misfire, Defense;
        }
        private static readonly ProfilerMarker Marker = new("DungeonStory.WeaponEffects");
        private static readonly VertexAttributeDescriptor[] Layout = { new(VertexAttribute.Position), new(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4) };
        private const MeshUpdateFlags Flags = MeshUpdateFlags.DontRecalculateBounds;
        private readonly Transform parent;
        private readonly Dictionary<string, WeaponShotStyle> overrides;
        private readonly WeaponShotStyle fallback;
        private readonly Dictionary<string,string> definitions = new(StringComparer.Ordinal);
        private readonly List<WeaponOutcome> outcomes = new();
        private readonly List<Shot> active = new();
        private readonly List<Vertex> vertices = new();
        private readonly List<int> indices = new();
        private GridWorld world;
        private string site;
        private long sequence, volley;
        private GameObject root;
        private Mesh mesh;
        private MeshRenderer renderer;
        private Material material;
        private Vector3 minimum, maximum;
        internal int DrawnDefenseCount { get; private set; }

        internal WeaponShotEffects(Transform parent, WeaponEffectsSO configuration)
        {
            this.parent = parent;
            overrides = configuration.Compile(out fallback);
            // Prepare engine resources when the view is bound, before the first shot.
            var shader = Resources.Load<Shader>("WeaponEffects");
            if (shader == null) throw new InvalidOperationException("Missing weapon effect shader.");
            root = new GameObject("World projectile effects", typeof(MeshFilter), typeof(MeshRenderer)) { layer = parent.gameObject.layer };
            root.transform.SetParent(parent, false);
            mesh = new Mesh { name = "Batched projectiles", indexFormat = IndexFormat.UInt32 };
            mesh.MarkDynamic(); root.GetComponent<MeshFilter>().sharedMesh = mesh;
            material = new Material(shader);
            renderer = root.GetComponent<MeshRenderer>(); renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            renderer.enabled = false;
        }

        internal void Suspend()
        {
            world = null; active.Clear(); DrawnDefenseCount = 0;
            if (renderer != null) renderer.enabled = false;
        }
        internal void Refresh(GridWorld current, string place, Matrix4x4 mapping, Vector2 bodyOffset, float height, float playbackSpeed, Camera camera, bool defense = false)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var allocationScope = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.ShotEffects);
#endif
            using var timing = Marker.Auto();
            double now = Time.unscaledTimeAsDouble;
            if (current != world || site != place)
            {
                active.Clear(); definitions.Clear(); world = current; site = place;
                foreach (var definition in current.EquipmentQuery.Definitions) definitions.Add(definition.Item, definition.Id);
                sequence = 0; current.EquipmentQuery.CollectWeaponOutcomes(0, outcomes);
                foreach (var row in outcomes) sequence = Math.Max(sequence, row.Sequence);
                volley = current.Defense.VolleyRevision;
                if (renderer != null) renderer.enabled = false;
                DrawnDefenseCount = 0;
            }
            current.EquipmentQuery.CollectWeaponOutcomes(sequence, outcomes);
            foreach (var row in outcomes)
            {
                sequence = Math.Max(sequence, row.Sequence);
                if (row.Engagement.Site != place || row.ProjectileSpeed <= 0 || row.Kind is not (WeaponOutcomeKind.Hit or WeaponOutcomeKind.Miss or WeaponOutcomeKind.Evaded or WeaponOutcomeKind.Covered or WeaponOutcomeKind.Misfire)) continue;
                var style = fallback;
                if (current.IndividualItems.TryRead(row.Instance, out var item) && definitions.TryGetValue(item.Item, out var definition) && overrides.TryGetValue(definition, out var custom)) style = custom;
                var from = new Vector2(row.Engagement.FromX, row.Engagement.FromY) + bodyOffset;
                var to = new Vector2(row.Engagement.ToX, row.Engagement.ToY) + bodyOffset;
                Spawn(from, to, row.ProjectileSpeed, row.Kind is WeaponOutcomeKind.Hit or WeaponOutcomeKind.Covered,
                    row.Kind == WeaponOutcomeKind.Misfire, false, style, mapping, height, playbackSpeed, camera, now, row.Sequence);
            }
            if (defense && current.Defense.VolleyRevision != volley)
            {
                volley = current.Defense.VolleyRevision;
                for (int i = 0; i < current.Defense.LastVolleyCount; i++)
                {
                    var shot = current.Defense.ReadShot(i);
                    Spawn(new Vector2(shot.Origin.X,shot.Origin.Y)+bodyOffset, new Vector2(shot.TargetX,shot.TargetY)+bodyOffset,
                        45, true, false, true, fallback, mapping, height, playbackSpeed, camera, now, i);
                }
            }
            if (active.Count == 0) { if (renderer != null) renderer.enabled = false; DrawnDefenseCount = 0; return; }
            vertices.Clear(); minimum = Vector3.positiveInfinity; maximum = Vector3.negativeInfinity; DrawnDefenseCount = 0;
            for (int i = active.Count - 1; i >= 0; i--)
            {
                var shot = active[i]; float age = (float)(now - shot.Born);
                if (age >= shot.Flight + shot.Style.ImpactSeconds)
                { active[i] = active[active.Count-1]; active.RemoveAt(active.Count-1); continue; }
                if (shot.Defense) DrawnDefenseCount++;
                Draw(shot, age);
            }
            Upload();
        }
        private void Spawn(Vector2 from, Vector2 to, double speed, bool hit, bool misfire, bool defense, WeaponShotStyle style,
            Matrix4x4 mapping, float height, float playbackSpeed, Camera camera, double now, long variation)
        {
            var origin = mapping.MultiplyPoint3x4(new Vector3(from.x,from.y,.19f));
            var target = mapping.MultiplyPoint3x4(new Vector3(to.x,to.y,.19f));
            var direction = target-origin; float distance = direction.magnitude; if (distance < .001f) return;
            direction /= distance;
            var normal = mapping.MultiplyVector(Vector3.forward).normalized;
            var side = Vector3.Cross(normal,direction).normalized;
            if (!hit && !misfire) target += side * (height*.38f*((variation&1)==0?1:-1));
            direction = (target-origin).normalized;
            side = Vector3.Cross(normal,direction).normalized;
            if (camera != null)
            {
                var a = camera.WorldToViewportPoint(parent.TransformPoint(origin)); var b = camera.WorldToViewportPoint(parent.TransformPoint(target));
                if (a.z < 0 && b.z < 0 || a.x < 0 && b.x < 0 || a.x > 1 && b.x > 1 || a.y < 0 && b.y < 0 || a.y > 1 && b.y > 1) return;
            }
            float logicalDistance = Vector2.Distance(from,to);
            active.Add(new Shot { From = origin+direction*(height*.22f), To = target, Direction = direction, Side = side,
                Born = now, Height = height, Flight = misfire?0:Mathf.Clamp((float)(logicalDistance/speed)/Mathf.Max(1,playbackSpeed),.035f,.18f),
                Impact=hit, Misfire=misfire, Defense=defense, Style=style });
        }
        private static Color32 Fade(Color32 color, float alpha) { color.a = (byte)(color.a*Mathf.Clamp01(alpha)); return color; }
        private void Draw(Shot shot, float age)
        {
            var style = shot.Style; float h = shot.Height;
            if (age < style.FlashSeconds)
            {
                float fade = 1-age/style.FlashSeconds;
                Quad(shot.From,shot.Direction*(h*.16f*fade),shot.Side*(h*.085f*fade),Fade(style.Impact,fade));
                Quad(shot.From,shot.Side*(h*.13f*fade),shot.Direction*(h*.035f*fade),Fade(style.Core,fade));
            }
            if (shot.Misfire) return;
            if (age < shot.Flight)
            {
                var head = Vector3.Lerp(shot.From,shot.To,age/shot.Flight);
                float distance = (head-shot.From).magnitude;
                float trail = Mathf.Min(distance, style.TrailLength*h);
                Strip(head-shot.Direction*trail,head,shot.Side*(style.Width*h*.6f),Fade(style.Trail,0),style.Trail);
                Strip(head-shot.Direction*Mathf.Min(distance,style.Length*h),head,shot.Side*(style.Width*h),style.Core,style.Core);
            }
            else if (shot.Impact)
            {
                float t=(age-shot.Flight)/style.ImpactSeconds, fade=1-t;
                var center=shot.To;
                Quad(center,shot.Direction*h*.045f*fade,shot.Side*h*.045f*fade,Fade(style.Core,fade));
                for(int i=0;i<4;i++) {
                    var direction=(shot.Direction*(i<2?1:-1)+shot.Side*((i&1)==0?1:-1)).normalized;
                    var end=center+direction*(h*(.06f+.18f*t));
                    Strip(end-direction*h*.08f*fade,end,Vector3.Cross(Vector3.Cross(shot.Direction,shot.Side),direction).normalized*h*.014f*fade,Fade(style.Impact,fade),Fade(style.Core,fade));
                }
            }
        }
        private void Strip(Vector3 from,Vector3 to,Vector3 width,Color32 tail,Color32 head)
        { Add(from-width,tail); Add(to-width,head); Add(to+width,head); Add(from+width,tail); }
        private void Quad(Vector3 center,Vector3 x,Vector3 y,Color32 color)
        { Add(center-x-y,color); Add(center+x-y,color); Add(center+x+y,color); Add(center-x+y,color); }
        private void Add(Vector3 point,Color32 color)
        { vertices.Add(new Vertex{Position=point,Color=color});minimum=Vector3.Min(minimum,point);maximum=Vector3.Max(maximum,point); }
        private void Upload()
        {
            if(vertices.Count==0) { if(renderer!=null)renderer.enabled=false;return; }
            if(mesh.vertexCount<vertices.Count) {
                int capacity=Mathf.NextPowerOfTwo(Math.Max(4,vertices.Count));mesh.SetVertexBufferParams(capacity,Layout);mesh.subMeshCount=1;
                for(int i=indices.Count/6*4;i<capacity;i+=4) { indices.Add(i);indices.Add(i+1);indices.Add(i+2);indices.Add(i);indices.Add(i+2);indices.Add(i+3); }
                mesh.SetIndexBufferParams(capacity/4*6,IndexFormat.UInt32);mesh.SetIndexBufferData(indices,0,0,capacity/4*6,Flags);
            }
            var bounds=new Bounds((minimum+maximum)*.5f,maximum-minimum+Vector3.one*.001f);
            mesh.SetVertexBufferData(vertices,0,0,vertices.Count,0,Flags);
            mesh.SetSubMesh(0,new SubMeshDescriptor(0,vertices.Count/4*6){vertexCount=vertices.Count,bounds=bounds},Flags);
            mesh.bounds=bounds;renderer.enabled=true;
        }
        public void Dispose()
        { if(root!=null)UnityEngine.Object.Destroy(root);if(mesh!=null)UnityEngine.Object.Destroy(mesh);if(material!=null)UnityEngine.Object.Destroy(material); }
    }
}
