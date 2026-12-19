using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    // A presentation-only replacement of the authored crystal. Its caller supplies the entire clock.
    internal sealed class CoreFractureView : IDisposable
    {
        private const float Burst = 1.10f, Settled = 2.70f;
        private readonly GameObject root;
        private readonly Surface body, light;
        private readonly ItemSpriteBatch sparks;
        private readonly FacilityArtCatalogSO.Entry art;
        private readonly Sprite sprite;
        private readonly Vector2[] complete, pedestal, crystalMask;
        private readonly Shard[] shards;
        private readonly Vector2[][] cracks;
        private readonly float pixel, baseTop;
        private readonly Vector2 center;
        private float shownTime = -1;
        private Vector2 shownFoot;
        private Matrix4x4 shownMapping;
        private uint random = 0x5a31bf27;

        private sealed class Shard
        {
            internal Vector2[] Source;
            internal Vector2 Pivot, Velocity;
            internal float Spin, RestAngle, Flight, RestHeight, Phase;
        }

        private sealed class Surface : IDisposable
        {
            private readonly GameObject root;
            private readonly Mesh mesh;
            private readonly Material material;
            private readonly List<Vector3> positions = new(384);
            private readonly List<Vector2> uv = new(384);
            private readonly List<Color32> colors = new(384);
            private readonly List<int> indices = new(768);
            private readonly Sprite sprite;

            internal Surface(Transform parent, Sprite sprite, bool glowing)
            {
                this.sprite = sprite;
                var shader = Resources.Load<Shader>(glowing ? "FlameGlow" : "LayeredCharacter");
                if (!shader) throw new InvalidOperationException("Missing core fracture surface shader.");
                material = new Material(shader) { mainTexture = sprite.texture, name = glowing ? "Crystal fracture light" : "Crystal fracture fragments" };
                if (!glowing) material.SetFloat("_SurfaceLighting", 1);
                mesh = new Mesh { name = material.name }; mesh.MarkDynamic();
                root = new GameObject(material.name, typeof(MeshFilter), typeof(MeshRenderer)) { layer = parent.gameObject.layer };
                root.transform.SetParent(parent, false);
                root.GetComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = root.GetComponent<MeshRenderer>(); renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            }

            internal void Begin() { positions.Clear(); uv.Clear(); colors.Clear(); indices.Clear(); }

            internal void Polygon(Vector2[] source, Vector2 pivot, Vector2 at, float angle, float pixel, float depth, Color32 tint, Matrix4x4 mapping)
            {
                int first = positions.Count;
                float sine = Mathf.Sin(angle), cosine = Mathf.Cos(angle);
                for (int i = 0; i < source.Length; i++)
                {
                    var offset = (source[i] - pivot) * pixel;
                    var point = at + new Vector2(offset.x * cosine - offset.y * sine, offset.x * sine + offset.y * cosine);
                    Vertex(source[i], point, pixel, depth, tint, mapping);
                }
                for (int i = 1; i + 1 < source.Length; i++)
                { indices.Add(first); indices.Add(first + i); indices.Add(first + i + 1); }
            }

            internal void Pixel(Vector2 source, float halfSize, Vector2 foot, Vector2 floorPixel, float pixel, float depth, Color32 tint, Matrix4x4 mapping)
            {
                int first = positions.Count;
                Write(new Vector2(source.x - halfSize, source.y - halfSize));
                Write(new Vector2(source.x + halfSize, source.y - halfSize));
                Write(new Vector2(source.x + halfSize, source.y + halfSize));
                Write(new Vector2(source.x - halfSize, source.y + halfSize));
                indices.Add(first); indices.Add(first + 1); indices.Add(first + 2);
                indices.Add(first); indices.Add(first + 2); indices.Add(first + 3);
                void Write(Vector2 point) => Vertex(point, foot + (point - floorPixel) * pixel, pixel, depth, tint, mapping);
            }

            private void Vertex(Vector2 source, Vector2 at, float pixel, float depth, Color32 tint, Matrix4x4 mapping)
            {
                at = new Vector2(Mathf.Round(at.x / pixel) * pixel, Mathf.Round(at.y / pixel) * pixel);
                positions.Add(mapping.MultiplyPoint3x4(new Vector3(at.x, at.y, depth)));
                uv.Add(new Vector2((sprite.rect.x + source.x) / sprite.texture.width, (sprite.rect.y + source.y) / sprite.texture.height));
                colors.Add(tint);
            }

            internal void End()
            {
                mesh.Clear(); mesh.SetVertices(positions); mesh.SetUVs(0, uv); mesh.SetColors(colors);
                mesh.SetTriangles(indices, 0, true);
            }
            public void Dispose() { Destroy(root); Destroy(mesh); Destroy(material); }
        }

        internal CoreFractureView(Transform parent, FacilityArtCatalogSO.Entry art)
        {
            this.art = art; sprite = art.Body; pixel = 1 / art.PixelsPerCell;
            root = new GameObject("Dungeon crystal fracture") { layer = parent.gameObject.layer };
            root.transform.SetParent(parent, false);
            body = new Surface(root.transform, sprite, false); light = new Surface(root.transform, sprite, true);
            sparks = new ItemSpriteBatch(root.transform, "Crystal sparks", emissive: true, additive: true);
            float width = sprite.rect.width, height = sprite.rect.height;
            // The existing 128x192 crystal artwork keeps its stone plinth in the bottom 38 rows.
            baseTop = Mathf.Round(height * .20f);
            complete = Rectangle(0, 0, width, height);
            pedestal = Rectangle(0, 0, width, baseTop);
            var crystal = new Rect(width * .27f, baseTop, width * .46f, height * .43f);
            crystalMask = Rectangle(crystal.xMin, crystal.yMin, crystal.xMax, crystal.yMax);
            center = new Vector2(width * .50f, baseTop + crystal.height * .44f);
            cracks = new[]
            {
                Path(new Vector2(.49f,.04f),new Vector2(.56f,.20f),new Vector2(.45f,.37f),new Vector2(.54f,.53f),new Vector2(.46f,.72f),new Vector2(.50f,.96f)),
                Path(new Vector2(.48f,.36f),new Vector2(.31f,.42f),new Vector2(.38f,.57f),new Vector2(.25f,.68f)),
                Path(new Vector2(.52f,.52f),new Vector2(.69f,.59f),new Vector2(.64f,.73f),new Vector2(.77f,.81f)),
                Path(new Vector2(.54f,.20f),new Vector2(.72f,.15f),new Vector2(.81f,.07f))
            };
            var seeds = new Vector2[28];
            for (int row = 0; row < 7; row++) for (int column = 0; column < 4; column++)
                seeds[row * 4 + column] = new Vector2(
                    Mathf.Lerp(crystal.xMin, crystal.xMax, (column + .22f + Next() * .56f) / 4),
                    Mathf.Lerp(crystal.yMin, crystal.yMax, (row + .22f + Next() * .56f) / 7));
            shards = new Shard[seeds.Length];
            for (int i = 0; i < seeds.Length; i++)
            {
                var polygon = new List<Vector2>(Rectangle(crystal.xMin, crystal.yMin, crystal.xMax, crystal.yMax));
                for (int other = 0; other < seeds.Length && polygon.Count > 0; other++)
                    if (other != i) polygon = Clip(polygon, (seeds[i] + seeds[other]) * .5f, seeds[other] - seeds[i]);
                var shard = new Shard { Source = polygon.ToArray(), Pivot = seeds[i], Phase = Next() * Mathf.PI * 2 };
                Vector2 radial = new Vector2((seeds[i].x - center.x) * 1.6f, seeds[i].y - center.y).normalized;
                shard.Velocity = new Vector2(radial.x * (1.1f + Next() * 1.6f), 1.1f + Next() * 2.2f + Mathf.Max(0, radial.y));
                shard.Spin = (Next() - .5f) * 9;
                shard.RestAngle = (Next() - .5f) * 2.5f;
                float bottom = 0;
                foreach (var point in shard.Source)
                {
                    var delta = (point - shard.Pivot) * pixel;
                    bottom = Mathf.Min(bottom, delta.x * Mathf.Sin(shard.RestAngle) + delta.y * Mathf.Cos(shard.RestAngle));
                }
                shard.RestHeight = -bottom + pixel;
                float fall = Mathf.Max(0, (shard.Pivot.y - art.FloorPixel.y) * pixel - shard.RestHeight);
                shard.Flight = (shard.Velocity.y + Mathf.Sqrt(shard.Velocity.y * shard.Velocity.y + 20 * fall)) / 10;
                shards[i] = shard;
            }

            Vector2[] Path(params Vector2[] points)
            {
                for (int i = 0; i < points.Length; i++)
                    points[i] = new Vector2(width * (.30f + points[i].x * .40f), baseTop + points[i].y * crystal.height);
                return points;
            }
        }

        internal void Show(float elapsed, Vector2 foot, Matrix4x4 mapping)
        {
            elapsed = Mathf.Min(elapsed, Settled);
            if (elapsed == shownTime && foot == shownFoot && mapping == shownMapping) return;
            shownTime = elapsed; shownFoot = foot; shownMapping = mapping;
            body.Begin(); light.Begin(); sparks.Begin();
            float depth = .10f + art.DepthOffset;
            if (elapsed < Burst)
            {
                body.Polygon(complete, art.FloorPixel, foot, 0, pixel, depth, Color.white, mapping);
                float charge = Mathf.SmoothStep(0, 1, elapsed / Burst);
                float crescendo = Mathf.InverseLerp(.75f, Burst, elapsed);
                light.Polygon(crystalMask, art.FloorPixel, foot, 0, pixel, depth + .002f,
                    new Color(0.66f, .27f + .34f * crescendo, 1, charge * charge * .24f), mapping);
                for (int i = 0; i < cracks.Length; i++) DrawCrack(cracks[i], Mathf.Clamp01((elapsed - i * .09f) / .78f), charge, foot, depth, mapping);
                DrawCharge(elapsed, charge, foot, mapping);
            }
            else
            {
                body.Polygon(pedestal, art.FloorPixel, foot, 0, pixel, depth, Color.white, mapping);
                float age = elapsed - Burst;
                for (int i = 0; i < shards.Length; i++)
                {
                    var shard = shards[i];
                    float flight = Mathf.Min(age, shard.Flight);
                    float after = Mathf.Max(0, age - shard.Flight);
                    var offset = new Vector2(shard.Velocity.x * flight, shard.Velocity.y * flight - 5 * flight * flight);
                    float angle = shard.Spin * flight;
                    if (after > 0)
                    {
                        float settle = Mathf.Clamp01(after / .18f);
                        offset.x += shard.Velocity.x * .06f * Mathf.SmoothStep(0, 1, settle);
                        offset.y = shard.RestHeight - (shard.Pivot.y - art.FloorPixel.y) * pixel + Mathf.Sin(settle * Mathf.PI) * .045f;
                        angle = Mathf.Lerp(angle, shard.RestAngle, Mathf.SmoothStep(0, 1, settle));
                    }
                    var at = foot + (shard.Pivot - art.FloorPixel) * pixel + offset;
                    var tint = Color.Lerp(Color.white, new Color(.65f, .56f, .72f), Mathf.InverseLerp(.55f, 1.6f, age));
                    body.Polygon(shard.Source, shard.Pivot, at, angle, pixel, depth + .035f + i * .00005f, tint, mapping);
                    float glow = Mathf.Pow(Mathf.Clamp01(1 - age / .95f), 2);
                    if (glow > 0) light.Polygon(shard.Source, shard.Pivot, at, angle, pixel, depth + .038f + i * .00005f,
                        new Color(.90f, .38f, 1, glow * .85f), mapping);
                }
                DrawBurst(age, foot, mapping);
            }
            body.End(); light.End(); sparks.End();
        }

        private void DrawCrack(Vector2[] path, float growth, float charge, Vector2 foot, float depth, Matrix4x4 mapping)
        {
            for (int segment = 0; segment + 1 < path.Length; segment++)
            {
                float visible = Mathf.Clamp01(growth * (path.Length - 1) - segment);
                int steps = Mathf.CeilToInt(Vector2.Distance(path[segment], path[segment + 1]) * visible);
                for (int i = 0; i <= steps && visible > 0; i++)
                {
                    var point = Vector2.Lerp(path[segment], path[segment + 1], visible * i / Mathf.Max(1, steps));
                    point = new Vector2(Mathf.Round(point.x), Mathf.Round(point.y));
                    light.Pixel(point, 1.5f, foot, art.FloorPixel, pixel, depth + .003f, new Color(.67f, .24f, 1, charge * .17f), mapping);
                    light.Pixel(point, .5f, foot, art.FloorPixel, pixel, depth + .004f, new Color(1, .78f, .96f, charge * .83f), mapping);
                }
            }
        }

        private void DrawCharge(float elapsed, float charge, Vector2 foot, Matrix4x4 mapping)
        {
            Vector2 origin = foot + (center - art.FloorPixel) * pixel;
            for (int i = 0; i < 22; i++)
            {
                float phase = i * 2.399963f;
                float inward = Mathf.Repeat(elapsed * .75f + i * .137f, 1);
                float radius = (1 - inward) * (.45f + (i % 4) * .14f);
                var point = origin + new Vector2(Mathf.Cos(phase + elapsed * .4f) * radius, Mathf.Sin(phase + elapsed * .4f) * radius * 1.25f);
                float alpha = charge * Mathf.Sin(inward * Mathf.PI) * .8f;
                Spark(point, i % 5 == 0 ? 2 : 1, new Color(.91f, .50f, 1, alpha), mapping, i % 5 == 0);
            }
        }

        private void DrawBurst(float age, Vector2 foot, Matrix4x4 mapping)
        {
            Vector2 origin = foot + (center - art.FloorPixel) * pixel;
            float flash = Mathf.Clamp01(1 - age / .18f);
            if (flash > 0)
            {
                Spark(origin, 7, new Color(1, .88f, 1, flash), mapping, true);
                Spark(origin, 14, new Color(.75f, .28f, 1, flash * .28f), mapping, true);
            }
            float ring = Mathf.Clamp01(1 - age / .48f);
            for (int i = 0; i < 48 && ring > 0; i++)
            {
                float angle = i * Mathf.PI * 2 / 48;
                var at = origin + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle) * .68f) * (.12f + age * 4.8f);
                Spark(at, 1, new Color(.86f, .37f, 1, ring * .65f), mapping, false);
            }
            for (int i = 0; i < 68; i++)
            {
                float lifetime = .55f + (i % 11) * .075f;
                if (age >= lifetime) continue;
                float angle = i * 2.399963f;
                float speed = 1.4f + (i % 7) * .46f;
                var at = origin + new Vector2(Mathf.Cos(angle) * speed * age, Mathf.Sin(angle) * speed * age + age * .6f - 2.5f * age * age);
                float alpha = Mathf.Pow(1 - age / lifetime, 1.3f);
                var color = (i & 1) == 0 ? new Color(1, .58f, .85f, alpha) : new Color(.65f, .39f, 1, alpha);
                Spark(at, i % 9 == 0 ? 2 : 1, color, mapping, i % 9 == 0);
            }
        }

        private void Spark(Vector2 point, int size, Color32 color, Matrix4x4 mapping, bool cross)
        {
            point = new Vector2(Mathf.Round(point.x / pixel) * pixel, Mathf.Round(point.y / pixel) * pixel);
            float half = pixel * size * .5f;
            sparks.AddQuad(point, Vector2.right * half, Vector2.up * half, .16f + art.DepthOffset, color, mapping);
            if (!cross) return;
            sparks.AddQuad(point, Vector2.right * (half + pixel * 2), Vector2.up * pixel * .5f, .1601f + art.DepthOffset, color, mapping);
            sparks.AddQuad(point, Vector2.right * pixel * .5f, Vector2.up * (half + pixel * 2), .1602f + art.DepthOffset, color, mapping);
        }

        private float Next()
        { random ^= random << 13; random ^= random >> 17; random ^= random << 5; return (random & 65535) / 65535f; }

        private static Vector2[] Rectangle(float left, float bottom, float right, float top) => new[]
        { new Vector2(left, bottom), new Vector2(right, bottom), new Vector2(right, top), new Vector2(left, top) };

        private static List<Vector2> Clip(List<Vector2> polygon, Vector2 midpoint, Vector2 normal)
        {
            var result = new List<Vector2>(polygon.Count + 1);
            if (polygon.Count == 0) return result;
            Vector2 previous = polygon[polygon.Count - 1];
            float before = Vector2.Dot(previous - midpoint, normal);
            foreach (var current in polygon)
            {
                float after = Vector2.Dot(current - midpoint, normal);
                if ((before <= 0) != (after <= 0)) result.Add(Vector2.Lerp(previous, current, before / (before - after)));
                if (after <= 0) result.Add(current);
                previous = current; before = after;
            }
            return result;
        }

        internal void SetVisible(bool visible) => root.SetActive(visible);
        public void Dispose() { sparks.Dispose(); body.Dispose(); light.Dispose(); Destroy(root); }
        private static void Destroy(UnityEngine.Object value)
        { if (Application.isPlaying) UnityEngine.Object.Destroy(value); else UnityEngine.Object.DestroyImmediate(value); }
    }
}
