using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // Camera coverage is derived presentation state. Native artwork never changes scale with zoom.
    internal sealed class BackdropCoverageView : IDisposable
    {
        private sealed class Layer
        {
            internal Sprite Sprite;
            internal Material Material;
            internal float Width, Height, Scale, Parallax, SeedOffset;
            internal int Order;
            internal BackdropScatterLayer Scatter;
            internal int SeedSalt;
            internal readonly List<SpriteRenderer> Views = new();
        }

        private readonly Transform root, fill;
        private readonly SeededBackdropLandscape landscape;
        private readonly WorldSiteArtSO art;
        private readonly float cellWidth, cellHeight;
        private readonly Material[] treeMaterials, treeCrownMaterials;
        private readonly List<(SpriteRenderer trunk, SpriteRenderer crown, int depth)> trees = new();
        private readonly Mesh mesh;
        private readonly Material material, darkness;
        private readonly List<Layer> layers = new();
        private readonly float pixel, horizon, center;
        private readonly float treeGroundOffset;
        private readonly bool[] dryLand;
        private Color tint = Color.white;
        private float lastSnowCoverage = -1f;
        private Rect lastBounds;
        private float lastShift = float.NaN;
        private Matrix4x4 lastRootMatrix;
        private bool hazeDirty = true, landscapeBound;
        private static readonly int BoundsId = Shader.PropertyToID("_Bounds");
        private static readonly int TintId = Shader.PropertyToID("_Tint");
        private static readonly int SnowCoverageId = Shader.PropertyToID("_SnowCoverage");
        internal void BindVisibility(UnityEngine.Rendering.CommandBuffer commands)
        {
            var lookup=landscape?.Lookup ?? Vector4.zero;
            commands.SetGlobalTexture("_DungeonVisibilityHeights",landscape?.Heights ?? Texture2D.blackTexture);
            commands.SetGlobalVector("_DungeonVisibilityLandscape",new Vector4(
                lookup.x/cellWidth,lookup.y*cellWidth,horizon/cellHeight,1/cellHeight));
        }

        internal BackdropCoverageView(Transform parent, WorldSiteArtSO art, IReadOnlyList<Material> materials,
            float cellWidth, float cellHeight, float horizon, float center, int seed, int mapColumns, int[] mapSurface, bool[] dryLand)
        {
            root = parent; this.horizon = horizon; this.center = center; this.dryLand = dryLand;
            this.art = art; this.cellWidth = cellWidth; this.cellHeight = cellHeight;
            treeGroundOffset = art.FloorWalkOffset * cellWidth;
            pixel = cellWidth / art.NativePixelsPerCell;
            var shader = Resources.Load<Shader>("DungeonBackdropCoverage");
            if (!shader) throw new InvalidOperationException("Missing backdrop coverage shader.");
            material = new Material(shader) { name = "Continuous distant landscape" };
            material.SetColor("_Sky", art.SkyColor);
            material.SetVector("_Landscape", new Vector4(pixel, horizon, cellWidth * 32, cellWidth * 64));
            var clouds = Resources.Load<Texture2D>("DungeonClouds");
            if (clouds)
            {
                clouds.wrapModeU = TextureWrapMode.Repeat;
                clouds.wrapModeV = TextureWrapMode.Clamp;
                clouds.filterMode = FilterMode.Point;
                material.SetTexture("_Clouds", clouds);
                material.SetFloat("_HasClouds", 1);
            }
            if (art.BackdropTrees)
            {
                if (art.BackdropTrees.GroundTreeVariantCount == 0 || !float.IsFinite(art.BackdropTreeSpacingCells) || art.BackdropTreeSpacingCells <= 0)
                    throw new InvalidOperationException("Background trees require artwork and positive spacing on " + art.name);
                landscape = new SeededBackdropLandscape(seed, mapColumns, horizon, art, cellWidth, cellHeight,mapSurface);
                material.SetFloat("_Seeded", 1);
                material.SetTexture("_Heights", landscape.Heights); material.SetVector("_HeightLookup", landscape.Lookup);
                material.SetFloat("_ScenerySeed", (uint)seed % 65521);
                var turf = art.Surface.sprite; var turfRect = turf.textureRect;
                material.SetTexture("_Turf", turf.texture);
                material.SetVector("_TurfRect", new Vector4(turfRect.x/turf.texture.width, turfRect.y/turf.texture.height,
                    turfRect.width/turf.texture.width, turfRect.height/turf.texture.height));
                material.SetVector("_TurfSize", new Vector4(turfRect.width, turfRect.height, cellWidth, cellHeight));
                var playableBounds = new Vector4(0, mapColumns * cellWidth, 0, cellHeight);
                material.SetVector("_PlayableMapBounds", playableBounds);
                treeMaterials = new[] { new Material(materials[1]), new Material(materials[materials.Count-1]) };
                treeCrownMaterials = new[] { new Material(materials[1]), new Material(materials[materials.Count-1]) };
                foreach (var tm in treeMaterials) tm.SetVector("_PlayableMapBounds", playableBounds);
                foreach (var crownMat in treeCrownMaterials) { crownMat.SetFloat(SnowCoverageId, 0); crownMat.SetVector("_PlayableMapBounds", playableBounds); }
            }
            var soil = art.Soil.sprite;
            material.SetTexture("_Soil", soil.texture);
            var rect = ContinuousSoilRegion(art, soil);
            material.SetVector("_SoilRect", new Vector4(rect.x / soil.texture.width, rect.y / soil.texture.height,
                rect.width / soil.texture.width, rect.height / soil.texture.height));
            material.SetVector("_SoilSize", new Vector4(rect.width, rect.height,
                rect.width / soil.rect.width * cellWidth, rect.height / soil.rect.height * cellHeight));
            var obj = new GameObject("Continuous sky and deep earth") { layer = root.gameObject.layer };
            fill = obj.transform; fill.SetParent(parent, false);
            mesh = new Mesh { name = "Background coverage quad" };
            // Keep every vertex in the same 2D plane.
            mesh.vertices = new[] { Vector3.zero, Vector3.right, new Vector3(1, 1, 0), Vector3.up };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 }; mesh.RecalculateBounds();
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = obj.AddComponent<MeshRenderer>(); renderer.sharedMaterial = material; renderer.sortingOrder = -110;
            // Share the coverage quad, but occlude scenery and VFX in the final world layer.
            darkness = new Material(material) { name = "Surrounding underground darkness", renderQueue = 4900 };
            darkness.SetFloat("_DarknessOverlay", 1);
            // Shader uniforms absent from Properties are not retained by the material copy.
            darkness.SetVector("_Landscape", new Vector4(pixel, horizon, cellWidth * 32, cellWidth * 64));
            darkness.SetFloat("_Seeded", landscape != null ? 1 : 0);
            var veil = new GameObject("Surrounding underground veil") { layer = root.gameObject.layer };
            veil.transform.SetParent(fill, false);
            veil.AddComponent<MeshFilter>().sharedMesh = mesh;
            var veilRenderer = veil.AddComponent<MeshRenderer>();
            veilRenderer.sharedMaterial = darkness; veilRenderer.sortingOrder = 32750;
            veilRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            veilRenderer.receiveShadows = false;
            // Layer zero is the old finite sky card; continuous sky replaces it.
            for (int i = 1; i < art.BackdropCount; i++)
            {
                var sprite = art.Backdrop(i);
                var scatter = landscape != null ? art.BackdropScatter(i) : null;
                var canopy = landscape != null ? art.BackdropCanopyRelief(i) : Vector2.zero;
                materials[i].SetVector("_Canopy", new Vector4(canopy.x * cellHeight, Mathf.Max(1, canopy.y) * cellWidth,
                    (uint)seed % 65521, pixel));
                if (scatter != null && (scatter.Count == 0 || !float.IsFinite(scatter.SpacingCells) || scatter.SpacingCells <= 0))
                    throw new InvalidOperationException("Scattered backdrop requires sprites and positive spacing: " + art.name);
                materials[i].SetFloat("_TopFade", scatter == null && canopy.x <= 0 ? .16f : 0);
                if (landscape != null)
                {
                    materials[i].SetFloat("_SeededClip", 1);
                    materials[i].SetVector("_PlayableMapBounds", new Vector4(0, mapColumns * cellWidth, 0, cellHeight));
                    materials[i].SetVector("_NativeLayer", scatter == null ? new Vector4(horizon, sprite.rect.height * pixel,
                        (art.BackdropReliefCells * 3 + 8) * cellHeight, i == art.BackdropCount - 1 ? 1 : 0) : Vector4.zero);
                }
                int salt = 400 + i * 13;
                float layerWidth = sprite.rect.width * pixel;
                float seedOffset = landscape != null
                    ? Mathf.Round(landscape.Random(salt, 907) * layerWidth / pixel) * pixel
                    : 0f;
                layers.Add(new Layer { Sprite = sprite, Material = materials[i],
                    Width = layerWidth, Height = sprite.rect.height * pixel,
                    Scale = sprite.pixelsPerUnit * pixel, Parallax = art.BackdropParallax(i), Order = -100 + i,
                    Scatter = scatter, SeedSalt = salt, SeedOffset = seedOffset });
            }
        }

        // Reuse a complete authored sheet only when its cells agree with the existing SoilAt contract.
        // Independent or packed artwork retains the original base sprite representation.
        private static Rect ContinuousSoilRegion(WorldSiteArtSO art, Sprite soil)
        {
            var own = soil.textureRect;
            if (soil.packed || soil.texture.width % (int)own.width != 0 || soil.texture.height % (int)own.height != 0)
                return own;
            int columns = soil.texture.width / (int)own.width, rows = soil.texture.height / (int)own.height;
            for (int y = -1; y <= rows; y++)
                for (int x = -1; x <= columns; x++)
                {
                    var part = art.SoilAt(x, y).sprite;
                    int column = (x % columns + columns) % columns, row = (y % rows + rows) % rows;
                    var expected = new Rect(column * own.width, row * own.height, own.width, own.height);
                    if (part.packed || part.texture != soil.texture || part.textureRect != expected) return own;
                }
            return new Rect(0, 0, soil.texture.width, soil.texture.height);
        }

        internal void SetSnowCoverage(float coverage)
        {
            if (treeCrownMaterials == null) return;
            float clamped = float.IsFinite(coverage) ? Mathf.Clamp01(coverage) : 0;
            if (Mathf.Abs(clamped - lastSnowCoverage) < .005f) return;
            lastSnowCoverage = clamped;
            for (int i = 0; i < treeCrownMaterials.Length; i++) treeCrownMaterials[i].SetFloat(SnowCoverageId, clamped);
        }

        internal void SetTint(Color value)
        {
            tint = value; material.SetColor(TintId, value);
            hazeDirty = true;
            foreach (var layer in layers) foreach (var view in layer.Views) view.color = value;
            foreach (var tree in trees) tree.trunk.color = tree.crown.color = TreeTint(tree.depth);
        }

        internal void Show(Camera camera)
        {
            var plane = new Plane(root.forward, root.position);
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            for (int i = 0; i < 4; i++)
            {
                var ray = camera.ViewportPointToRay(new Vector3(i % 2, i / 2, 0));
                if (!plane.Raycast(ray, out float distance)) return;
                var point = (Vector2)root.InverseTransformPoint(ray.GetPoint(distance));
                min = Vector2.Min(min, point); max = Vector2.Max(max, point);
            }
            min = new Vector2(Mathf.Floor(min.x / pixel) - 2, Mathf.Floor(min.y / pixel) - 2) * pixel;
            max = new Vector2(Mathf.Ceil(max.x / pixel) + 2, Mathf.Ceil(max.y / pixel) + 2) * pixel;
            var bounds = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            float shift = Mathf.Round((root.InverseTransformPoint(camera.transform.position).x - center) / pixel) * pixel;
            var rootMatrix = root.localToWorldMatrix;
            bool transformChanged = rootMatrix != lastRootMatrix;
            if (landscape != null && hazeDirty)
            {
                // The owner writes haze after SetTint; consume those final values on the next Show.
                for (int i = 0; i < treeMaterials.Length; i++)
                {
                    var haze = layers[i == 0 ? 0 : layers.Count - 1].Material.GetVector("_Haze");
                    treeMaterials[i].SetVector("_Haze", haze);
                    treeCrownMaterials[i].SetVector("_Haze", haze);
                }
                hazeDirty = false;
            }
            if (bounds == lastBounds && shift == lastShift && !transformChanged) return;
            lastRootMatrix = rootMatrix;
            lastBounds = bounds; lastShift = shift;
            fill.localPosition = new Vector3(min.x, min.y, 0);
            fill.localScale = new Vector3(bounds.width, bounds.height, 1);
            var coverageBounds = new Vector4(min.x, min.y, bounds.width, bounds.height);
            material.SetVector(BoundsId, coverageBounds);
            darkness.SetVector(BoundsId, coverageBounds);
            if (landscape != null)
            {
                bool rangeChanged = landscape.EnsureRange(min.x, max.x);
                if (rangeChanged || !landscapeBound || transformChanged)
                {
                    material.SetTexture("_Heights", landscape.Heights); material.SetVector("_HeightLookup", landscape.Lookup);
                    darkness.SetTexture("_Heights", landscape.Heights); darkness.SetVector("_HeightLookup", landscape.Lookup);
                    foreach (var layer in layers) SetLandscape(layer.Material);
                    foreach (var treeMaterial in treeMaterials) SetLandscape(treeMaterial);
                    foreach (var crownMaterial in treeCrownMaterials) SetLandscape(crownMaterial);
                    landscapeBound = true;
                }
                ShowTrees(min, max);
            }
            foreach (var layer in layers)
            {
                if (layer.Scatter != null) { ShowScatter(layer, min, max, shift); continue; }
                float offset = center + layer.SeedOffset + Mathf.Round(shift * (1 - layer.Parallax) / pixel) * pixel;
                layer.Material.SetFloat("_CanopyOffset", offset);
                int first = Mathf.FloorToInt((min.x - offset) / layer.Width + .5f);
                int last = Mathf.CeilToInt((max.x - offset) / layer.Width - .5f);
                int count = landscape != null || max.y >= horizon && min.y <= horizon + layer.Height ? last - first + 1 : 0;
                while (layer.Views.Count < count)
                {
                    var obj = new GameObject("Native backdrop " + layer.Sprite.name) { layer = root.gameObject.layer };
                    obj.transform.SetParent(root, false);
                    var view = obj.AddComponent<SpriteRenderer>();
                    view.sprite = layer.Sprite; view.sharedMaterial = layer.Material; view.sortingOrder = layer.Order;
                    view.color = tint; view.transform.localScale = new Vector3(layer.Scale, layer.Scale, 1);
                    if (landscape != null)
                    {
                        var expanded = layer.Sprite.bounds;
                        expanded.Expand(new Vector3(0, 2 * layer.Material.GetVector("_NativeLayer").z / layer.Scale, 0));
                        view.localBounds = expanded;
                    }
                    layer.Views.Add(view);
                }
                for (int i = 0; i < layer.Views.Count; i++)
                {
                    var view = layer.Views[i]; view.enabled = i < count;
                    if (i >= count) continue;
                    view.transform.localPosition = new Vector3(offset + (first + i) * layer.Width, horizon + layer.Height * .5f, 0)
                        - Vector3.Scale(layer.Sprite.bounds.center, view.transform.localScale);
                }
            }
        }

        private void ShowScatter(Layer layer, Vector2 min, Vector2 max, float shift)
        {
            var config = layer.Scatter;
            float spacing = config.SpacingCells * cellWidth;
            float offset = center + Mathf.Round(shift * (1 - layer.Parallax) / pixel) * pixel;
            float margin = 0;
            for (int i = 0; i < config.Count; i++)
            {
                var sprite = config.Sprite(i);
                if (!sprite) throw new InvalidOperationException("Missing scattered backdrop sprite: " + art.name);
                margin = Mathf.Max(margin, sprite.rect.width * pixel);
            }
            int first = Mathf.FloorToInt((min.x - offset - margin) / spacing);
            int last = Mathf.CeilToInt((max.x - offset + margin) / spacing);
            int used = 0;
            for (int slot = first; slot <= last; slot++)
            {
                int group = Mathf.FloorToInt(slot / 5f);
                float t = slot / 5f - group;
                float grove = Mathf.Lerp(landscape.Random(group, layer.SeedSalt), landscape.Random(group + 1, layer.SeedSalt), t*t*(3-2*t));
                float density = config.Density * Mathf.Clamp01(.15f + 1.4f * grove);
                if (landscape.Random(slot, layer.SeedSalt + 1) > density) continue;
                var sprite = config.Sprite((int)(landscape.Random(slot, layer.SeedSalt + 2) * config.Count));
                float x = offset + (slot + .1f + .8f * landscape.Random(slot, layer.SeedSalt + 3)) * spacing;
                float y = horizon - (1.5f + config.HeightVariationCells * landscape.Random(slot, layer.SeedSalt + 4)) * cellWidth;
                x = Mathf.Round(x/pixel)*pixel; y = Mathf.Round(y/pixel)*pixel;
                if (y > max.y || y + sprite.rect.height*pixel < min.y) continue;
                if (used == layer.Views.Count)
                {
                    var obj = new GameObject("Native backdrop grove") { layer = root.gameObject.layer };
                    obj.transform.SetParent(root, false);
                    var created = obj.AddComponent<SpriteRenderer>(); created.sharedMaterial = layer.Material;
                    created.sortingOrder = layer.Order; layer.Views.Add(created);
                }
                var view = layer.Views[used++]; view.enabled = true; view.sprite = sprite;
                view.color = tint; view.flipX = landscape.Random(slot, layer.SeedSalt + 5) > .5f;
                float scale = sprite.pixelsPerUnit * pixel;
                view.transform.localScale = new Vector3(scale, scale, 1);
                view.transform.localPosition = new Vector3(x, y, 0) - new Vector3(0, sprite.bounds.min.y * scale, 0);
            }
            for (int i = used; i < layer.Views.Count; i++) layer.Views[i].enabled = false;
        }

        private void SetLandscape(Material target)
        {
            target.SetFloat("_SeededClip", 1);
            target.SetTexture("_Heights", landscape.Heights);
            target.SetVector("_HeightLookup", landscape.Lookup);
            target.SetMatrix("_BackdropWorldToLocal", root.worldToLocalMatrix);
            target.SetMatrix("_BackdropLocalToWorld", root.localToWorldMatrix);
            target.SetFloat("_GroundInset", -treeGroundOffset);
        }

        private Color TreeTint(int depth) => tint * Color.Lerp(Color.white, art.SkyColor, depth == 0 ? .58f : .38f);

        private void ShowTrees(Vector2 min, Vector2 max)
        {
            float margin = 0;
            for (int i = 0; i < art.BackdropTrees.GroundTreeVariantCount; i++)
                margin = Mathf.Max(margin, art.BackdropTrees.ReadGroundTreeVariant(i).Trunk.rect.width *
                    cellWidth / art.BackdropTrees.GroundPixelsPerCell);
            int used = 0;
            for (int depth = 0; depth < 2; depth++)
            {
                float spacing = art.BackdropTreeSpacingCells * cellWidth * (depth == 0 ? .58f : .85f);
                int first = Mathf.FloorToInt((min.x - margin) / spacing);
                int last = Mathf.CeilToInt((max.x + margin) / spacing);
                for (int slot = first; slot <= last; slot++)
                {
                    int group = Mathf.FloorToInt(slot / 5f);
                    float blend = Mathf.SmoothStep(0, 1, slot / 5f - group);
                    float cluster = Mathf.Lerp(landscape.Random(group, depth + 100),
                        landscape.Random(group + 1, depth + 100), blend);
                    float density = art.BackdropTreeDensity * Mathf.Lerp(.10f, 1.65f, cluster);
                    if (landscape.Random(slot, depth + 120) >= Mathf.Clamp01(density)) continue;
                    float x = (slot + .15f + .7f * landscape.Random(slot, depth + 140)) * spacing;
                    x = Mathf.Round(x / pixel) * pixel;
                    // Only the quiet rear ridge continues behind the playable surface.
                    // Near trunks remain outside the ground owned by harvestable resources.
                    if (depth != 0 && landscape.IsPlayableColumn(x)) continue;
                    bool behindMap = landscape.IsPlayableColumn(x);
                    float scaleFactor = 1;
                    float y;
                    if (behindMap)
                    {
                        // RearSurface is the skyline, not ground. Tuck the roots behind
                        // the actual terrain and leave cave mouths and steep cliff faces clear.
                        int column = Mathf.FloorToInt(x / cellWidth);
                        if (!dryLand[column]) continue;
                        x = (column + .5f) * cellWidth;
                        float centre = landscape.Surface(x);
                        float low = Mathf.Min(centre, Mathf.Min(landscape.Surface(x - cellWidth), landscape.Surface(x + cellWidth)));
                        float high = Mathf.Max(centre, Mathf.Max(landscape.Surface(x - cellWidth), landscape.Surface(x + cellWidth)));
                        if (high - low > cellHeight * 1.6f) continue;
                        y = low - cellHeight * .32f;
                        scaleFactor = .72f + landscape.Random(slot, depth + 202) * .48f;
                    }
                    else y = depth == 0 ? landscape.RearSurface(x) : landscape.Surface(x);
                    y = Mathf.Round((y + treeGroundOffset) / pixel) * pixel;
                    int variant = (int)(landscape.Random(slot, depth + 160) * art.BackdropTrees.GroundTreeVariantCount);
                    var artwork = art.BackdropTrees.ReadGroundTreeVariant(variant);
                    float height = artwork.Trunk.rect.height * cellWidth / art.BackdropTrees.GroundPixelsPerCell;
                    if (y > max.y || y + height < min.y) continue;
                    if (used == trees.Count)
                    {
                        SpriteRenderer Create(string suffix)
                        {
                            var obj = new GameObject("Seeded backdrop tree " + suffix) { layer = root.gameObject.layer }; obj.transform.SetParent(root, false);
                            return obj.AddComponent<SpriteRenderer>();
                        }
                        trees.Add((Create("trunk"), Create("crown"), depth));
                    }
                    var pair = trees[used]; pair.depth = depth; trees[used++] = pair;
                    bool flip = landscape.Random(slot, depth + 180) > .5f;
                    Place(pair.trunk, artwork.Trunk, artwork.Crown ? treeMaterials[depth] : treeCrownMaterials[depth]);
                    Place(pair.crown, artwork.Crown, treeCrownMaterials[depth]);
                    void Place(SpriteRenderer view, Sprite sprite, Material mat)
                    {
                        view.enabled = sprite != null; view.sprite = sprite; if (!sprite) return;
                        view.sharedMaterial = mat; view.sortingOrder = -94 + depth;
                        view.color = TreeTint(depth); view.flipX = flip;
                        float scale = scaleFactor * cellWidth * sprite.pixelsPerUnit / art.BackdropTrees.GroundPixelsPerCell;
                        view.transform.localScale = new Vector3(scale, scale, 1);
                        view.transform.localPosition = new Vector3(x, y, 0) -
                            new Vector3((sprite.rect.width * .5f - sprite.pivot.x) / sprite.pixelsPerUnit * (flip ? -1 : 1),
                                -sprite.pivot.y / sprite.pixelsPerUnit, 0) * scale;
                    }
                }
            }
            for (int i = used; i < trees.Count; i++) trees[i].trunk.enabled = trees[i].crown.enabled = false;
        }

        public void Dispose()
        {
            landscape?.Dispose();
            if (treeMaterials != null) foreach (var treeMaterial in treeMaterials) UnityEngine.Object.Destroy(treeMaterial);
            if (treeCrownMaterials != null) foreach (var crownMaterial in treeCrownMaterials) UnityEngine.Object.Destroy(crownMaterial);
            UnityEngine.Object.Destroy(mesh); UnityEngine.Object.Destroy(material); UnityEngine.Object.Destroy(darkness);
            // The terrain owner destroys the shared parent and native-layer materials.
        }
    }
}
