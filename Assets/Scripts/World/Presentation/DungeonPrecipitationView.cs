using System;
using System.Runtime.InteropServices;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    // One draw, reusable geometry. Mist shares the outdoor roof mask with precipitation.
    internal sealed class DungeonPrecipitationView : IDisposable
    {
        private const int CalmParticleCapacity = 768, ParticleCapacity = CalmParticleCapacity * 3, MistCapacity = 256, SplashCapacity = 64;
        private const int Capacity = ParticleCapacity + MistCapacity + SplashCapacity;
        private const float DisplayDepth = -.02f;
        private static readonly ProfilerMarker DrawMarker = new("DungeonStory.WeatherPresentation");
        private static readonly ProfilerMarker WallImpact = new("DungeonStory.WeatherWallImpact");
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private static readonly ProfilerMarker ParticlesMarker = new("DungeonStory.WeatherParticles");
        private static readonly ProfilerMarker OcclusionMarker = new("DungeonStory.WeatherOcclusion");
        private static readonly ProfilerMarker QuadMarker = new("DungeonStory.WeatherQuads");
        private static readonly ProfilerMarker UploadMarker = new("DungeonStory.WeatherUpload");
#endif
        private static readonly int WeatherTime = Shader.PropertyToID("_WeatherTime");
        private static readonly int MistPixelsPerCell = Shader.PropertyToID("_MistPixelsPerCell");
        private static readonly int MistHeight = Shader.PropertyToID("_MistHeight");
        private static readonly int WindOffset = Shader.PropertyToID("_WindOffset");
        private static readonly int MistDensity = Shader.PropertyToID("_MistDensity");
        [StructLayout(LayoutKind.Sequential)]
        private struct Vertex
        {
            internal Vector3 Position;
            internal Color32 Color;
            internal Vector3 Shape;
            internal Vector4 Field;
        }
        private static readonly VertexAttributeDescriptor[] Layout = {
            new(VertexAttribute.Position), new(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 3),
            new(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4) };
        private readonly WeatherOcclusion occlusion;
        private readonly GridCoordinates mapping;
        private readonly WorldSiteArtSO art;
        private readonly Transform parent;
        private readonly GameObject root;
        private readonly Mesh mesh;
        private readonly MeshRenderer renderer;
        private readonly Material material;
        private readonly Vertex[] vertices = new Vertex[Capacity * 4];
        // View-local particles never consume the gameplay random stream or create per-drop objects.
        private struct Particle
        {
            internal float X, Y, Depth, Fall, Size, Opacity, Phase, Frequency, Sway, WindScale, Age;
        }
        private struct SurfaceSplash
        {
            internal float X, Y, Size, Opacity, Age, Lifetime;
        }
        private readonly Particle[] particles = new Particle[ParticleCapacity];
        private readonly SurfaceSplash[] splashes = new SurfaceSplash[SplashCapacity];
        private uint randomState = 0x9e3779b9;
        private int particleCount, splashCursor;
        private WeatherKind particleKind;
        private double elapsed, submittedTime = -1;
        private double windOffset;
        private int lastFrame = -1, submittedRoof = -1;
        private float lastSimSeconds = -1f;
        private Vector2 submittedLow, submittedHigh;
        private Matrix4x4 submittedTransform;
        private WeatherKind submittedKind;
        private string submittedWeather;
        private float submittedIntensity;
        private int submittedWidth;

        internal DungeonPrecipitationView(Transform parent, WorldGrid grid, GridCoordinates mapping, WorldSiteArtSO art, float mistPixelsPerCell)
        {
            this.parent = parent; this.mapping = mapping; this.art = art;
            occlusion = new WeatherOcclusion(grid, x => DungeonTerrainView.LandscapeSurface(grid, art, x));
            var shader = Resources.Load<Shader>("DungeonWeather");
            if (!shader) throw new InvalidOperationException("Missing DungeonWeather shader.");
            material = new Material(shader) { name = "Dungeon precipitation" };
            material.SetFloat(MistPixelsPerCell, mistPixelsPerCell);
            root = new GameObject("Rain and snow", typeof(MeshFilter), typeof(MeshRenderer)) { layer = parent.gameObject.layer };
            root.transform.SetParent(parent, false);
            mesh = new Mesh { name = "Bounded rain, snow and mist" }; mesh.MarkDynamic();
            mesh.SetVertexBufferParams(Capacity * 4, Layout);
            var indices = new ushort[Capacity * 6];
            for (int i = 0; i < Capacity; i++)
            {
                int p = i * 6, v = i * 4;
                indices[p] = (ushort)v; indices[p+1] = (ushort)(v+1); indices[p+2] = (ushort)(v+2);
                indices[p+3] = (ushort)v; indices[p+4] = (ushort)(v+2); indices[p+5] = (ushort)(v+3);
            }
            mesh.SetIndexBufferParams(indices.Length, IndexFormat.UInt16);
            mesh.SetIndexBufferData(indices, 0, 0, indices.Length);
            mesh.subMeshCount = 1;
            root.GetComponent<MeshFilter>().sharedMesh = mesh;
            renderer = root.GetComponent<MeshRenderer>(); renderer.sharedMaterial = material;
            renderer.sortingOrder = 35; renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false; renderer.enabled = false;
        }

        internal void InvalidateBoundary(BoundaryCoord edge) => occlusion.Invalidate(edge);

        internal void Show(WeatherReading weather, Camera camera, float speed, DungeonWaterView water = null, float simulatedSeconds = -1f)
        {
            using var sample = DrawMarker.Auto();
            if (!camera || weather.PrecipitationIntensity <= 0 && weather.FogOpacity <= 0 || !root.activeInHierarchy)
            {
                renderer.enabled = false; submittedTime = -1;
                if (particleCount > 0) { particleCount = 0; Array.Clear(splashes, 0, splashes.Length); }
                if (simulatedSeconds >= 0f) lastSimSeconds = simulatedSeconds;
                return;
            }
            float step = 0;
            if (lastFrame != Time.frameCount)
            {
                if (speed > 0f) step = Time.unscaledDeltaTime * speed;
                else if (simulatedSeconds >= 0f && lastSimSeconds >= 0f && simulatedSeconds > lastSimSeconds)
                    step = Mathf.Min(simulatedSeconds - lastSimSeconds, 0.25f);
                if (simulatedSeconds >= 0f) lastSimSeconds = simulatedSeconds;
                elapsed += step;
                lastFrame = Time.frameCount;
            }
            var inverse = mapping.CellToWorld.inverse;
            var plane = new Plane(mapping.Normal, mapping.CellToWorld.MultiplyPoint3x4(new Vector3(0, 0, DisplayDepth)));
            Vector2 low = new(float.PositiveInfinity, float.PositiveInfinity), high = new(float.NegativeInfinity, float.NegativeInfinity);
            for (int i = 0; i < 4; i++)
            {
                var ray = camera.ViewportPointToRay(new Vector3(i % 2, i / 2, 0));
                if (!plane.Raycast(ray, out float distance)) { renderer.enabled = false; submittedTime = -1; return; }
                Vector2 point = inverse.MultiplyPoint3x4(ray.GetPoint(distance));
                low = Vector2.Min(low, point); high = Vector2.Max(high, point);
            }
            Vector2 screenOrigin = low;
            low.y = Mathf.Max(0, low.y);
            if (high.y <= low.y || high.x <= low.x) { renderer.enabled = false; submittedTime = -1; return; }
            var toLocal = parent.worldToLocalMatrix * mapping.CellToWorld;
            if (submittedTime == elapsed && submittedRoof == occlusion.Revision && submittedLow == low && submittedHigh == high &&
                submittedKind == weather.Kind && submittedWeather == weather.Id && submittedIntensity == weather.Intensity && submittedTransform == toLocal &&
                submittedWidth == camera.pixelWidth) return;
            bool reset = particleKind != weather.Kind || low.x > submittedHigh.x || high.x < submittedLow.x ||
                low.y > submittedHigh.y || high.y < submittedLow.y;
            submittedTime = elapsed; submittedRoof = occlusion.Revision; submittedLow = low; submittedHigh = high;
            submittedKind = weather.Kind; submittedWeather = weather.Id; submittedIntensity = weather.Intensity; submittedTransform = toLocal;
            submittedWidth = camera.pixelWidth;

            bool snow = weather.Kind == WeatherKind.Snow;
            var style = snow ? art.SnowAppearance : art.RainAppearance;
            float time = (float)elapsed, width = high.x-low.x, height = high.y-low.y;
            float aspect = mapping.CellWidth / mapping.CellHeight;
            float floorOffset = art.FloorWalkOffset * aspect;
            float pixel = width / Mathf.Max(1, camera.pixelWidth);
            float pixelY = (high.y-screenOrigin.y) / Mathf.Max(1, camera.pixelHeight);
            float storm = style.StormBlend(weather.Intensity);
            float gustTime = time / style.GustSeconds;
            float gust = SmoothWind(gustTime, 0x51633e2d) * .7f + SmoothWind(gustTime / .43f, 0x68bc21eb) * .3f;
            float wind = Mathf.Lerp(style.Wind * (snow ? .25f : 1.7f), style.StormWind, storm) +
                gust * Mathf.Lerp(style.Wind * (snow ? .8f : 1.1f), style.GustStrength, storm);
            wind *= weather.WindMultiplier;
            float flurryOpacity = Mathf.Lerp(1, style.StormParticleOpacity, storm*(.85f+.15f*(gust*.5f+.5f)));
            float trailTime = snow ? style.StormTrailSeconds * storm : 0;
            // Per-frame appearance values are invariant across the particle loop.
            float trailScaleX = -trailTime/pixel, trailScaleY = trailTime*aspect/pixelY;
            float flakeWidth = style.ParticleCellWidth, fallSpeed = style.FallSpeed;
            float swayScale = snow ? style.Wind*(1-storm*.8f) : 0;
            float fadeSpeed = snow ? 2 : 12, halfPixel = pixel*.5f, halfPixelY = pixelY*.5f;
            var particleTint = style.ParticleTint;
            Color32 particleColor = particleTint;
            float particleOpacity = particleTint.a*Mathf.Min(1,weather.PrecipitationIntensity*2)*flurryOpacity;
            windOffset += wind * step;
            float mistScale = Mathf.Lerp(1, style.StormMistHeight, storm);
            material.SetFloat(WeatherTime, time * style.Wind);
            material.SetFloat(WindOffset, (float)windOffset);
            material.SetFloat(MistHeight, style.MistHeight * mistScale);
            material.SetFloat(MistDensity, Mathf.Lerp(1, style.StormMistDensity, storm));
            int drawn = 0;
            // Every quad uses the same affine cell-to-mesh transform. Share its basis and
            // accumulate the logical bounds instead of transforming/reducing every corner.
            Vector3 origin = toLocal.MultiplyPoint3x4(new Vector3(0, 0, DisplayDepth));
            Vector3 axisX = toLocal.MultiplyVector(Vector3.right), axisY = toLocal.MultiplyVector(Vector3.up);
            float minimumX = float.PositiveInfinity, minimumY = float.PositiveInfinity;
            float maximumX = float.NegativeInfinity, maximumY = float.NegativeInfinity;

            // Strips stop at actual roofs. Wide zoom conservatively uses the highest intersected roof.
            int first = Mathf.FloorToInt(low.x), columns = Mathf.CeilToInt(high.x) - first;
            int stride = Mathf.Max(1, Mathf.CeilToInt(columns / (float)MistCapacity));
            float mistHeight = style.MistHeight * mistScale * aspect;
            var mist = weather.FogOpacity > 0 ? (Color)weather.FogColor : style.MistTint;
            mist.a *= weather.FogOpacity > 0 ? weather.FogOpacity : weather.PrecipitationIntensity;
            if (mistHeight > 0 && mist.a > 0)
                for (int column = first; column < first + columns; column += stride)
                {
                    float bottom = occlusion.VisualRoofBetween(column, Math.Min(first+columns, column+stride)-.001f, floorOffset);
                    // The natural ground anchors the envelope. Buildings only occlude it.
                    float surface = occlusion.Surface(column) + floorOffset;
                    float y0 = Mathf.Max(low.y, bottom + .001f), y1 = Mathf.Min(high.y, surface + mistHeight * 3);
                    if (y1 <= y0) continue;
                    float x0 = Mathf.Max(low.x, column), x1 = Mathf.Min(high.x, column+stride);
                    Quad(x0, x1, y0, y1, 0, 1, 0, 1, 1, mist, mistGround: surface);
                }

            int ordinaryCount = Mathf.Clamp(Mathf.CeilToInt(width * height * weather.PrecipitationIntensity * style.ParticleDensity), 0, CalmParticleCapacity);
            int count = Mathf.Min(ParticleCapacity, Mathf.CeilToInt(ordinaryCount * Mathf.Lerp(1, style.StormDensityMultiplier, storm)));
            if (reset) { particleCount = 0; Array.Clear(splashes, 0, splashes.Length); }
            particleKind = weather.Kind;
            for (int i = particleCount; i < count; i++) Spawn(ref particles[i], low, high, aspect, floorOffset, true, wind, fallSpeed);
            particleCount = count;
            if (step > 0)
                for (int i = 0; i < splashes.Length; i++) splashes[i].Age += step;
            float margin = Mathf.Max(1, width * .06f);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            ParticlesMarker.Begin();
#endif
            for (int i = 0; i < count; i++)
            {
                ref var p = ref particles[i];
                float previousX = p.X, previousY = p.Y;
                p.Age += step; p.Phase += step * p.Frequency;
                float sideways = p.WindScale * p.Depth * (wind +
                    (snow ? Mathf.Sin(p.Phase) * p.Sway * swayScale : 0));
                float falling = fallSpeed * p.Fall * p.Depth;
                p.X += sideways * step; p.Y -= falling * aspect * step;
                // Integrate continuously, but draw solid pixel clusters/short stepped streaks.
                // Quantising only geometry preserves the independent speeds and wind response.
                float apparentWidth = flakeWidth * p.Size * p.Depth / pixel;
                int widthPixels = Mathf.Max(1, Mathf.RoundToInt(apparentWidth));
                int heightPixels = snow ? widthPixels : Mathf.Max(5, Mathf.RoundToInt((4 + widthPixels * 4) * p.Fall));
                float size = pixel * widthPixels * .5f, length = pixelY * heightPixels;
                float left = p.X-size;
                float right = left + widthPixels*pixel;
                float top = p.Y;
                float lean = snow ? 0 : Mathf.Round(sideways / falling * length / (aspect*pixel))*pixel;
                // A short discrete exposure preserves each flake's diameter while making its
                // direction readable. It shares this quad and cannot enlarge the particle pool.
                Vector2 trail = Vector2.zero;
                float radius = size + Mathf.Abs(lean) + halfPixel;
                float wallTop = top, wallPreviousY = previousY, wallLength = length+halfPixelY;
                if (trailTime > 0)
                {
                    trail = new Vector2(sideways*trailScaleX, falling*trailScaleY);
                    float longest = Mathf.Max(Mathf.Abs(trail.x), Mathf.Abs(trail.y));
                    if (longest > 8) trail *= 8/longest;
                    trail.x = Mathf.Round(trail.x); trail.y = Mathf.Round(trail.y);
                    radius += pixel*Mathf.Abs(trail.x);
                    // Falling is nonnegative: its exposure always extends above the head.
                    float tailHeight = trail.y*pixelY;
                    wallTop += tailHeight; wallPreviousY += tailHeight; wallLength += tailHeight;
                }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                OcclusionMarker.Begin();
#endif
                float spanLeft = Mathf.Min(previousX, p.X) - radius;
                float spanRight = Mathf.Max(previousX, p.X) + radius;
                int logicalRoof = occlusion.RoofBetween(spanLeft, spanRight);
                float bottom = occlusion.VisualRoofBetween(spanLeft, spanRight, floorOffset);
                float waterTop = 0;
                bool waterHit = !snow && water != null && water.TryRainSurface(p.X, logicalRoof, out waterTop);
                if (waterHit) bottom = waterTop;
                // Final vertex snapping can move a lower edge by half a pixel.
                bool roofHit = top-length-halfPixelY <= bottom;
                bool wallHit = !roofHit && occlusion.HitsWall(previousX, wallPreviousY, p.X, wallTop, radius, wallLength);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                OcclusionMarker.End();
#endif
                if (wallHit) { using var impact = WallImpact.Auto(); }
                bool hit = roofHit || wallHit;
                bool outside = p.X < low.x-margin || p.X > high.x+margin || p.Y < low.y-margin*aspect;
                if (hit || outside || p.Y > high.y+margin*aspect*2)
                {
                    if (!snow && roofHit && previousY-length > bottom && step > 0 &&
                        p.X >= low.x && p.X <= high.x && bottom >= low.y && bottom <= high.y)
                    {
                        if (waterHit) water.RainImpact(p.X);
                        else if (RandomUnit() < .22f)
                        {
                        // Impacts follow actual drops. There is no second periodic splash pattern.
                        splashes[splashCursor] = new SurfaceSplash {
                            X = p.X, Y = bottom+.002f, Size = .7f+RandomUnit()*.9f,
                            Opacity = p.Opacity, Lifetime = .12f+RandomUnit()*.12f, Age = 0 };
                        splashCursor = (splashCursor+1) % SplashCapacity;
                        }
                    }
                    Spawn(ref p, low, high, aspect, floorOffset, false, wind, fallSpeed);
                    continue;
                }
                float alpha = particleOpacity*(.4f+p.Depth*.35f)*p.Opacity*Mathf.Min(1,p.Age*fadeSpeed)*Mathf.Min(1,apparentWidth);
                particleColor.a = (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha)*255);
                Quad(left, right, top-length, top, 0, 1, 0, 1, snow ? 2 : 0, particleColor, lean,
                    new Vector4(widthPixels, heightPixels, trail.x, trail.y));
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            ParticlesMarker.End();
#endif
            if (!snow)
                for (int i = 0; i < SplashCapacity; i++)
                {
                    ref var splash = ref splashes[i];
                    if (splash.Lifetime <= 0 || splash.Age >= splash.Lifetime) continue;
                    float phase = splash.Age / splash.Lifetime;
                    float radius = pixel * (2+phase*5) * splash.Size;
                    if (splash.Y < occlusion.VisualRoofBetween(splash.X-radius, splash.X+radius, floorOffset)) continue;
                    var tint = style.ParticleTint;
                    tint.a *= (1-phase) * weather.PrecipitationIntensity * splash.Opacity * .7f;
                    Quad(splash.X-radius, splash.X+radius, splash.Y, splash.Y+radius*aspect*.7f, 0, 1, 0, 1, 3, tint);
                }
            renderer.enabled = drawn > 0;
            if (drawn == 0) return;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            using var uploadSample = UploadMarker.Auto();
#endif
            mesh.SetVertexBufferData(vertices, 0, 0, drawn * 4, 0, MeshUpdateFlags.DontRecalculateBounds);
            var center = origin + axisX*((minimumX+maximumX)*.5f) + axisY*((minimumY+maximumY)*.5f);
            float extentX = (maximumX-minimumX)*.5f, extentY = (maximumY-minimumY)*.5f;
            var extents = new Vector3(Mathf.Abs(axisX.x)*extentX+Mathf.Abs(axisY.x)*extentY,
                Mathf.Abs(axisX.y)*extentX+Mathf.Abs(axisY.y)*extentY,
                Mathf.Abs(axisX.z)*extentX+Mathf.Abs(axisY.z)*extentY);
            mesh.bounds = new Bounds(center, extents*2 + Vector3.one*.01f);
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, drawn*6) { bounds = mesh.bounds, vertexCount = drawn*4 }, MeshUpdateFlags.DontRecalculateBounds);

            void Quad(float x0, float x1, float y0, float y1, float u0, float u1, float v0, float v1, float kind, Color32 packed,
                float lean = 0, Vector4 pixelSize = default, float mistGround = 0)
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                using var quadSample = QuadMarker.Auto();
#endif
                int v = drawn++ * 4;
                // Particle dimensions are already quantised by the simulation loop. Only splashes
                // need this conversion here; mist carries world coordinates instead.
                if (kind != 1 && pixelSize.x == 0)
                    pixelSize = new Vector4(Mathf.Max(1, Mathf.Round((x1-x0)/pixel)),
                        Mathf.Max(1, Mathf.Round((y1-y0)/pixelY)), 0, 0);
                if (pixelSize.z < 0) x0 += pixelSize.z*pixel; else x1 += pixelSize.z*pixel;
                y1 += pixelSize.w*pixelY;
                // Write the existing interleaved buffer in place. Scalar affine arithmetic avoids
                // temporary Vector3 chains and repeated whole-Vertex initialisation for every flake.
                float x = x0+lean, dx = x1-x0, dy = y1-y0;
                float px = origin.x+axisX.x*x+axisY.x*y0, py = origin.y+axisX.y*x+axisY.y*y0;
                float pz = origin.z+axisX.z*x+axisY.z*y0;
                float ax = axisX.x*dx, ay = axisX.y*dx, az = axisX.z*dx;
                float ux = axisY.x*dy-axisX.x*lean, uy = axisY.y*dy-axisX.y*lean, uz = axisY.z*dy-axisX.z*lean;
                ref var a = ref vertices[v]; ref var b = ref vertices[v+1];
                ref var c = ref vertices[v+2]; ref var d = ref vertices[v+3];
                a.Position.x=px; a.Position.y=py; a.Position.z=pz;
                b.Position.x=px+ax; b.Position.y=py+ay; b.Position.z=pz+az;
                c.Position.x=px+ax+ux; c.Position.y=py+ay+uy; c.Position.z=pz+az+uz;
                d.Position.x=px+ux; d.Position.y=py+uy; d.Position.z=pz+uz;
                a.Color=b.Color=c.Color=d.Color=packed;
                a.Shape=new Vector3(u0,v0,kind); b.Shape=new Vector3(u1,v0,kind);
                c.Shape=new Vector3(u1,v1,kind); d.Shape=new Vector3(u0,v1,kind);
                a.Field=b.Field=c.Field=d.Field=pixelSize;
                if (kind == 1)
                {
                    a.Field=new Vector4(x0+lean,y0/aspect,mistGround/aspect,0); b.Field=new Vector4(x1+lean,y0/aspect,mistGround/aspect,0);
                    c.Field=new Vector4(x1,y1/aspect,mistGround/aspect,0); d.Field=new Vector4(x0,y1/aspect,mistGround/aspect,0);
                }
                minimumX = Mathf.Min(minimumX, x0+Mathf.Min(0,lean)); minimumY = Mathf.Min(minimumY,y0);
                maximumX = Mathf.Max(maximumX, x1+Mathf.Max(0,lean)); maximumY = Mathf.Max(maximumY,y1);
            }
        }

        private void Spawn(ref Particle particle, Vector2 low, Vector2 high, float aspect, float floorOffset, bool prewarm, float wind, float fall)
        {
            float margin = Mathf.Max(1, (high.x-low.x)*.06f);
            float x = Mathf.Lerp(low.x-margin, high.x+margin, RandomUnit());
            float top = high.y + margin*aspect;
            particle = new Particle {
                X = x, Y = prewarm ? Mathf.Lerp(low.y, top, RandomUnit()) : top+RandomUnit()*margin*aspect,
                Depth = .45f+RandomUnit()*1.2f, Fall = .65f+RandomUnit()*.85f,
                Size = .65f+RandomUnit()*.75f, Opacity = .65f+RandomUnit()*.35f,
                Phase = RandomUnit()*Mathf.PI*2, Frequency = .4f+RandomUnit()*1.7f,
                Sway = .35f+RandomUnit()*.9f, WindScale = .7f+RandomUnit()*.6f, Age = prewarm ? 10 : 0 };
            // Leave unroofed volume available even if the grid classifies it as Interior.
            if (prewarm)
            {
                float bottom = Mathf.Max(low.y, occlusion.VisualRoof(Mathf.FloorToInt(x), floorOffset)+.2f*aspect);
                particle.Y = Mathf.Lerp(bottom, Mathf.Max(bottom, top), RandomUnit());
            }
            else
            {
                // Horizontal storms enter through the windward edge as well as the top.
                float sideFlux = Mathf.Abs(wind) * (high.y-low.y);
                float topFlux = fall * aspect * (high.x-low.x);
                if (RandomUnit() * (sideFlux+topFlux) < sideFlux)
                {
                    particle.X = wind > 0 ? low.x-margin*.5f : high.x+margin*.5f;
                    particle.Y = Mathf.Lerp(low.y, top, RandomUnit());
                }
            }
        }

        private float RandomUnit()
        {
            randomState ^= randomState << 13; randomState ^= randomState >> 17; randomState ^= randomState << 5;
            return (randomState >> 8) * (1f/16777216f);
        }

        private static float SmoothWind(float time, uint salt)
        {
            int interval = Mathf.FloorToInt(time); float fraction = time-interval;
            fraction = fraction*fraction*(3-2*fraction);
            return Mathf.Lerp(Value(unchecked((uint)interval)^salt), Value(unchecked((uint)(interval+1))^salt), fraction)*2-1;
            static float Value(uint value)
            {
                value ^= value >> 16; value = unchecked(value*0x7feb352d); value ^= value >> 15;
                value = unchecked(value*0x846ca68b); value ^= value >> 16;
                return (value >> 8) * (1f/16777216f);
            }
        }

        public void Dispose() { root.SetActive(false); Destroy(root); Destroy(mesh); Destroy(material); }
        private static void Destroy(UnityEngine.Object value)
        { if (Application.isPlaying) UnityEngine.Object.Destroy(value); else UnityEngine.Object.DestroyImmediate(value); }
    }
}
