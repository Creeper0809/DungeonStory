using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Construction;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace DungeonStory.World.Presentation
{
    // Resource geometry stays cached; authored tree crowns move by whole source pixels.
    internal sealed class GroundHarvestView : IDisposable
    {
        private readonly GameObject root;
        private readonly Material material, embeddedMaterial;
        private readonly ItemSpriteBatch glow, veins, swimmers, wildlifeSigns;
        private readonly ProjectedSilhouetteBatch projectedShadows;
        private readonly ProjectedSilhouetteBatch wildlifeShadows;
        private sealed class Wildlife
        {
            internal SpriteRenderer View;
            internal Vector2 From, To, Foot;
            internal double MovedAt, SwimDuration;
            internal int PreviousHeading;
            internal float Scale;
            internal bool Flip, Swimming;
            internal WildlifeSnapshot State;
        }
        private readonly List<Wildlife> wildlife = new();
        private int wildlifeUsed;
        private double wildlifeSeconds;
        private bool wildlifeDirty, wildlifeMoving;
        private readonly Dictionary<Vector3Int,Vector2> shadowFeet=new();
        private readonly Tilemap map, embeddedMap;
        private readonly HashSet<Vector3Int> embeddedKeys = new();
        private bool drawingEmbedded;
        private readonly Dictionary<Sprite, Tile> tiles = new();
        private readonly Dictionary<Vector3Int, TileChangeData> drawn = new();
        private readonly HashSet<Vector3Int> seen = new();
        private readonly List<Vector3Int> removed = new();
        private sealed class Crown
        {
            internal Matrix4x4 BasePlacement;
            internal Vector3 PixelStep;
            internal int Offset;
            internal double Phase;
        }
        private readonly Dictionary<Vector3Int, Crown> crowns = new();
        private double motionSeconds;
        private Matrix4x4 toLocal;
        private readonly Sprite surface, soil;

        internal GroundHarvestView(Transform parent, WorldSiteArtSO art)
        {
            surface = art.Surface.sprite;
            soil = art.Soil.sprite;
            root = new GameObject("Natural resources", typeof(UnityEngine.Grid));
            root.transform.SetParent(parent, false);
            projectedShadows=new ProjectedSilhouetteBatch(root.transform,"Natural resource projected silhouettes");
            wildlifeShadows=new ProjectedSilhouetteBatch(root.transform,"Wildlife projected silhouettes");
            var child = new GameObject("Harvest sprites", typeof(Tilemap), typeof(TilemapRenderer));
            child.transform.SetParent(root.transform, false);
            map = child.GetComponent<Tilemap>(); map.tileAnchor = Vector3.zero;
            var renderer = child.GetComponent<TilemapRenderer>();
            renderer.mode = TilemapRenderer.Mode.SRPBatch;
            // Standing resources sit on the terrain face, behind built walls and actors.
            renderer.sortingOrder = 2;
            // Transparent tilemap order takes precedence over the shader queue.
            glow = new ItemSpriteBatch(root.transform, "Harvest mineral glow", "OreGlow", renderer.sortingOrder + 1);
            wildlifeSigns = new ItemSpriteBatch(root.transform, "Wildlife alert and movement", "LocalWorldSprite", 14);
            swimmers = new ItemSpriteBatch(root.transform, "Swimming wildlife", "LocalWorldSprite", renderer.sortingOrder);
            veins = new ItemSpriteBatch(root.transform, "Embedded mineral seams", "EmbeddedOre", renderer.sortingOrder);
            material=new Material(art.Material) { shader=Resources.Load<Shader>("LocalWorldSprite") };
            renderer.sharedMaterial=material;
            embeddedMaterial = new Material(art.Material) { shader = Resources.Load<Shader>("LitTerrain"), name = "Embedded mineral overlays" };
            embeddedMaterial.SetFloat("_EarthSurface", 2f);
            var embedded = new GameObject("Embedded resource sprites", typeof(Tilemap), typeof(TilemapRenderer));
            embedded.transform.SetParent(root.transform, false);
            embeddedMap = embedded.GetComponent<Tilemap>(); embeddedMap.tileAnchor = Vector3.zero;
            var embeddedRenderer = embedded.GetComponent<TilemapRenderer>();
            embeddedRenderer.mode = TilemapRenderer.Mode.SRPBatch;
            embeddedRenderer.sortingOrder = 2;
            embeddedRenderer.sharedMaterial = embeddedMaterial;
        }

        internal void Begin(Matrix4x4 transform, double workSeconds)
        { toLocal = transform; wildlifeSeconds = workSeconds; wildlifeUsed = 0; wildlifeDirty = true; seen.Clear(); glow.Begin(); veins.Begin(); }
        internal void DrawWildlife(int x, int y, int previousX, int previousY, double movedAt,
            WorldSymbolProfileSO appearance, float walkOffset, float previousWalkOffset, bool swimming, double swimDuration, int previousHeading, WildlifeSnapshot state)
        {
            var sprite = appearance.GroundSprite;
            if (!sprite) throw new InvalidOperationException("Roaming wildlife requires ground artwork: " + appearance.name);
            if (wildlifeUsed == wildlife.Count)
            {
                var obj = new GameObject("Roaming wildlife") { layer = root.layer };
                obj.transform.SetParent(root.transform, false);
                var renderer = obj.AddComponent<SpriteRenderer>();
                renderer.sharedMaterial = material; renderer.sortingOrder = 4;
                wildlife.Add(new Wildlife { View = renderer });
            }
            var actor = wildlife[wildlifeUsed++];
            actor.View.enabled = !swimming; actor.View.sprite = sprite;
            actor.SwimDuration = swimDuration; actor.PreviousHeading = previousHeading; actor.State = state;
            actor.Swimming = swimming;
            actor.From = new Vector2(previousX + .5f, previousY + previousWalkOffset);
            actor.To = new Vector2(x + .5f, y + walkOffset);
            actor.MovedAt = movedAt;
            actor.Scale = appearance.GroundHeight * sprite.pixelsPerUnit / sprite.rect.height;
            actor.Flip = state.Id > 0 ? state.Heading < 0 : movedAt >= 0 && x < previousX;
        }
        internal void Draw(int x, int y, WorldSymbolProfileSO appearance, bool mineral, bool excavatesTerrain, bool exposedTop, bool terrainBackgroundPresent = false, float walkOffset = 0)
        {
            drawingEmbedded = excavatesTerrain;
            var sprite = appearance ? appearance.GroundSprite : null;
            if (excavatesTerrain)
            {
                if (!terrainBackgroundPresent) DrawSprite(x, y, 0, soil, 1, true, 0);
                if (appearance && appearance.EmbeddedVeinVariantCount > 0)
                {
                    uint choice = unchecked((uint)x * 73856093u ^ (uint)y * 19349663u);
                    var veinSprite = appearance.ReadEmbeddedVeinSprite((int)(choice % (uint)appearance.EmbeddedVeinVariantCount));
                    DrawSprite(x, y, 1, veinSprite, 1, true, 0);
                }
                else if (mineral)
                    veins.AddQuad(new Vector2(x + .5f, y + .5f), Vector2.right * .5f, Vector2.up * .5f,
                        .10f, appearance ? appearance.Color : new Color32(255,255,255,255), toLocal);
                // The terrain renderer owns natural rock. A standalone resource icon
                // would paint an opaque square over the turf and the receiving surface.
                else if (!terrainBackgroundPresent && sprite && sprite != soil)
                    DrawSprite(x, y, 1, sprite, .7f, false, .15f);
                if (!terrainBackgroundPresent && exposedTop && surface) DrawSprite(x, y, 2, surface, 1f / 3, true, 2f / 3);
            }
            else if (appearance && appearance.GroundTreeVariantCount > 0)
            {
                uint choice = unchecked((uint)x * 73856093u ^ (uint)y * 19349663u);
                choice ^= choice >> 13;
                choice = unchecked(choice * 1274126177u);
                choice ^= choice >> 16;
                var variant = appearance.ReadGroundTreeVariant((int)(choice % (uint)appearance.GroundTreeVariantCount));
                float pixelsPerCell = appearance.GroundPixelsPerCell;
                DrawSprite(x, y, 0, variant.Trunk, variant.Trunk.rect.height / pixelsPerCell, false, walkOffset);
                if (variant.Crown)
                    DrawSprite(x, y, 1, variant.Crown, variant.Crown.rect.height / pixelsPerCell, false, walkOffset, pixelsPerCell);
            }
            else if (sprite)
            {
                float height = appearance.GroundHeight;
                float centerX = appearance.GroundCenterOffsetX;
                DrawSprite(x, y, 0, sprite, height, false, walkOffset, 0, centerX);
                if (mineral)
                    glow.AddPaddedEffect(sprite, new Vector2(x + centerX, y + walkOffset + height * .5f),
                        height / sprite.rect.height, .10f, toLocal, new Vector2(x + centerX, y + .5f));
            }
        }
        private void DrawSprite(int x, int y, int layer, Sprite sprite, float height, bool fillWidth, float bottom, float crownPixelsPerCell = 0, float centerOffsetX = .5f)
        {
            if (!tiles.TryGetValue(sprite, out var tile))
            {
                tile = ScriptableObject.CreateInstance<Tile>();
                tile.sprite = sprite; tile.colliderType = Tile.ColliderType.None; tile.flags = TileFlags.None;
                tiles.Add(sprite, tile);
            }
            var cell = new Vector3Int(x, y, layer); seen.Add(cell);
            if(!drawingEmbedded)shadowFeet[cell]=new Vector2(x+centerOffsetX,y+bottom);
            else shadowFeet.Remove(cell);
            bool wasEmbedded = embeddedKeys.Contains(cell);
            var target = drawingEmbedded ? embeddedMap : map;
            if (wasEmbedded != drawingEmbedded)
            {
                (wasEmbedded ? embeddedMap : map).SetTile(cell, null);
                if (drawingEmbedded) embeddedKeys.Add(cell); else embeddedKeys.Remove(cell);
            }
            float scale = height * sprite.pixelsPerUnit / sprite.rect.height;
            float widthScale = fillWidth ? sprite.pixelsPerUnit / sprite.rect.width : scale;
            var offset = new Vector3(x + centerOffsetX, y + bottom, .10f - .001f * layer) +
                new Vector3((sprite.pivot.x - sprite.rect.width * .5f) * widthScale, sprite.pivot.y * scale, 0) / sprite.pixelsPerUnit;
            var placement = Matrix4x4.Translate(-(Vector3)cell) * toLocal *
                Matrix4x4.TRS(offset, Quaternion.identity, new Vector3(widthScale, scale, 1));
            if (crownPixelsPerCell > 0)
            {
                if (!crowns.TryGetValue(cell, out var crown))
                {
                    uint phase = unchecked((uint)x * 83492791u ^ (uint)y * 2971215073u);
                    crown = new Crown { Phase = (phase % 1024) * (Math.PI * 2 / 1024) };
                    crowns.Add(cell, crown);
                }
                crown.BasePlacement = placement;
                crown.PixelStep = toLocal.MultiplyVector(Vector3.right / crownPixelsPerCell);
                crown.Offset = CrownOffset(crown);
                placement = ShiftCrown(crown);
            }
            else crowns.Remove(cell);
            if (wasEmbedded == drawingEmbedded && drawn.TryGetValue(cell, out var prior) && prior.tile == tile && prior.transform == placement) return;
            var change = new TileChangeData(cell, tile, Color.white, placement);
            target.SetTile(change, true); drawn[cell] = change;
        }
        private int CrownOffset(Crown crown) => (int)Math.Round(Math.Sin(motionSeconds * (Math.PI * 2 / 3) + crown.Phase));
        private static Matrix4x4 ShiftCrown(Crown crown)
        {
            var placement = crown.BasePlacement;
            var shift = crown.PixelStep * crown.Offset;
            placement.m03 += shift.x; placement.m13 += shift.y; placement.m23 += shift.z;
            return placement;
        }
        internal void UpdateMotion(double simulationSeconds)
        {
            if (!double.IsFinite(simulationSeconds) || simulationSeconds < 0)
                throw new ArgumentOutOfRangeException(nameof(simulationSeconds));
            UpdateWildlife(simulationSeconds);
            if (motionSeconds == simulationSeconds) return;
            motionSeconds = simulationSeconds;
            bool changed=false;
            foreach (var pair in crowns)
            {
                var crown = pair.Value; int offset = CrownOffset(crown);
                if (offset == crown.Offset) continue;
                crown.Offset = offset;
                changed=true;
                var placement = ShiftCrown(crown);
                map.SetTransformMatrix(pair.Key, placement);
                var previous = drawn[pair.Key];
                drawn[pair.Key] = new TileChangeData(pair.Key, previous.tile, previous.color, placement);
            }
            if(changed)RefreshProjectedShadows();
        }

        internal void End()
        {
            for (int i = wildlifeUsed; i < wildlife.Count; i++) wildlife[i].View.enabled = false;
            UpdateWildlife(wildlifeSeconds);
            glow.End(); veins.End();
            removed.Clear();
            foreach (var pair in drawn) if (!seen.Contains(pair.Key)) removed.Add(pair.Key);
            foreach (var cell in removed) { (embeddedKeys.Remove(cell) ? embeddedMap : map).SetTile(cell, null); drawn.Remove(cell); crowns.Remove(cell); }
            foreach(var cell in removed)shadowFeet.Remove(cell);
            RefreshProjectedShadows();
        }
        private void UpdateWildlife(double workSeconds)
        {
            if (!wildlifeDirty && (!wildlifeMoving || workSeconds == wildlifeSeconds)) return;
            wildlifeDirty = false; wildlifeMoving = false; wildlifeSeconds = workSeconds;
            swimmers.Begin(); wildlifeSigns.Begin();
            wildlifeShadows.Begin(toLocal);
            for (int i = 0; i < wildlifeUsed; i++)
            {
                var actor = wildlife[i];
                if (actor.State.Mood == WildlifeMood.Hooked) { actor.View.enabled = false; continue; }
                if (actor.Swimming)
                {
                    wildlifeMoving = true;
                    Swim(actor, workSeconds, i);
                    continue;
                }
                float t = actor.MovedAt < 0 ? 1 : Mathf.Clamp01((float)((workSeconds - actor.MovedAt) / (actor.SwimDuration > 0 ? actor.SwimDuration : .8)));
                wildlifeMoving |= t < 1 || actor.State.Mood is WildlifeMood.Alert or WildlifeMood.Threat or WildlifeMood.Flee or WildlifeMood.Charge;
                actor.Foot = Vector2.Lerp(actor.From, actor.To, Mathf.SmoothStep(0, 1, t));
                var sprite = actor.View.sprite;
                bool dead = actor.State.Mood == WildlifeMood.Dead;
                float fall = dead ? Mathf.SmoothStep(0, 1, (float)actor.State.CorpseAge / .34f) : 0;
                float posture = 1 - .54f * fall;
                wildlifeMoving |= dead && fall < 1;
                float stride = Mathf.Sin(t * Mathf.PI * (actor.State.Mood == WildlifeMood.Flee ? 2 : 1));
                float hop = !dead && t < 1 ? Mathf.Abs(stride) * (actor.State.Mood == WildlifeMood.Flee ? .075f : .018f) : 0;
                actor.Foot.y += hop;
                var pivot = actor.Foot + new Vector2((sprite.pivot.x - sprite.rect.width * .5f) * (actor.Flip ? -1 : 1),
                    sprite.pivot.y) * (actor.Scale / sprite.pixelsPerUnit);
                var placement = toLocal * Matrix4x4.TRS(new Vector3(pivot.x, Mathf.Lerp(actor.Foot.y, pivot.y, posture) + .025f * fall, .12f),
                    Quaternion.Euler(0, 0, dead ? (actor.Flip ? 8 : -8) * fall : actor.State.Mood == WildlifeMood.Charge ? (actor.Flip ? 6 : -6) : 0),
                    new Vector3(actor.Scale, actor.Scale * posture, actor.Scale));
                actor.View.transform.localPosition = placement.GetColumn(3);
                // The sprite batch uses a reversed depth axis. Build the transform from
                // the visible axes so decomposing that reflection never flips a swimmer.
                Vector3 right = placement.GetColumn(0), up = placement.GetColumn(1);
                actor.View.transform.localRotation = Quaternion.LookRotation(Vector3.Cross(right, up), up);
                actor.View.transform.localScale = new Vector3(right.magnitude, up.magnitude, 1);
                actor.View.flipX = actor.Flip;
                actor.View.color = dead ? new Color32(174, 150, 139, 255) : Color.white;
                DrawWildlifeSigns(actor, workSeconds, t, sprite.rect.height * actor.Scale / sprite.pixelsPerUnit);
                var shadowPlacement = toLocal.inverse * placement;
                if (actor.Flip) shadowPlacement *= Matrix4x4.Scale(new Vector3(-1, 1, 1));
                wildlifeShadows.AddSprite(sprite, shadowPlacement, actor.Foot);
            }
            wildlifeShadows.End();
            swimmers.End(); wildlifeSigns.End();
        }

        private void DrawWildlifeSigns(Wildlife actor, double seconds, float motion, float height)
        {
            const float pixel = 1f / 96;
            var mood = actor.State.Mood;
            if (mood is WildlifeMood.Alert or WildlifeMood.Threat or WildlifeMood.Charge)
            {
                var mark = actor.Foot + new Vector2((actor.Flip ? -1 : 1) * .08f, height + .10f);
                mark.y += pixel * Mathf.Round(Mathf.Sin((float)(seconds % 10) * 8));
                var color = mood == WildlifeMood.Alert ? new Color32(240, 213, 132, 255) : new Color32(234, 121, 86, 255);
                wildlifeSigns.AddQuad(mark, Vector2.right * pixel * 2, Vector2.up * pixel * 5, .15f, new Color32(41,31,29,255), toLocal);
                wildlifeSigns.AddQuad(mark + Vector2.up * pixel, Vector2.right * pixel, Vector2.up * pixel * 3, .151f, color, toLocal);
                wildlifeSigns.AddQuad(mark - Vector2.up * pixel * 7, Vector2.right * pixel, Vector2.up * pixel, .151f, color, toLocal);
            }
            if (mood is not (WildlifeMood.Flee or WildlifeMood.Charge) || motion >= 1) return;
            for (int i = 0; i < 3; i++)
            {
                float t = Mathf.Repeat(motion * 2 + i * .28f, 1);
                var point = actor.Foot + new Vector2((actor.Flip ? 1 : -1) * (.15f + .23f * t), .015f + .06f * Mathf.Sin(t * Mathf.PI));
                wildlifeSigns.AddQuad(point, Vector2.right * pixel * (3 - 2 * t), Vector2.up * pixel * (2 - t),
                    .13f, new Color32(173, 154, 121, (byte)(160 * (1 - t))), toLocal);
            }
        }

        private void Swim(Wildlife actor, double seconds, int phaseIndex)
        {
            var sprite = actor.View.sprite;
            float pixel = actor.Scale / sprite.pixelsPerUnit;
            float t = actor.MovedAt < 0 || actor.SwimDuration <= 0 ? 1 :
                Mathf.Clamp01((float)((seconds - actor.MovedAt) / actor.SwimDuration));
            var delta = actor.To - actor.From;
            int heading = delta.x == 0 ? (actor.PreviousHeading == 0 ? 1 : actor.PreviousHeading) : Math.Sign(delta.x);
            bool turn = heading * actor.PreviousHeading < 0;
            float angle = turn ? Mathf.Min(1, t * 3.5f) * Mathf.PI : Mathf.PI;
            float facing = -heading * Mathf.Cos(angle);
            float stride = turn && t < 1f / 3.5f ? t * Mathf.SmoothStep(0, 1, t * 3.5f) : t;
            float phase = (float)(seconds % 60) * Mathf.PI * 2 + phaseIndex * 2.4f;
            var center = actor.From + new Vector2(delta.x * stride, delta.y * Mathf.SmoothStep(0, 1, t));
            var rect = sprite.rect;
            actor.Foot = center;
            center.y += rect.height * pixel * .5f + .026f * Mathf.Sin(phase * .5f) + .009f * Mathf.Sin(phase * 2);
            float pitch = 19 * delta.y * Mathf.Sin(Mathf.PI * t) + 1.8f * Mathf.Sin(phase);
            var frame = toLocal * Matrix4x4.TRS(center, Quaternion.Euler(0, 0, pitch * heading),
                new Vector3(Mathf.Sign(facing) * (.23f + .77f * Mathf.Abs(facing)), 1, 1));
            FishSprite.Draw(swimmers, sprite, pixel, .12f, frame, Mathf.Sin(phase * 2));
        }

        private void RefreshProjectedShadows()
        {
            projectedShadows.Begin(toLocal);
            var inverse=toLocal.inverse;
            foreach(var pair in drawn)
                if(!embeddedKeys.Contains(pair.Key) && shadowFeet.TryGetValue(pair.Key,out var foot))
                {
                    var sprite=((Tile)pair.Value.tile).sprite;
                    var placement=inverse*Matrix4x4.Translate((Vector3)pair.Key)*pair.Value.transform;
                    projectedShadows.AddSprite(sprite,placement,foot);
                }
            projectedShadows.End();
        }
        internal bool TryPickWildlife(Vector2 point, out long id)
        {
            id = 0;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < wildlifeUsed; i++)
            {
                var actor = wildlife[i];
                if (actor.State.Id <= 0 || actor.State.Mood == WildlifeMood.Hooked) continue;
                var sprite = actor.View.sprite;
                float pixel = actor.Scale / sprite.pixelsPerUnit;
                float height = sprite.rect.height * pixel * (actor.State.Mood == WildlifeMood.Dead ? .46f : 1);
                float width = sprite.rect.width * pixel;
                var center = actor.Foot + Vector2.up * (height * .5f);
                var delta = point - center;
                if (Mathf.Abs(delta.x) > width * .5f || Mathf.Abs(delta.y) > height * .5f) continue;
                float distance = delta.sqrMagnitude;
                if (distance >= nearest) continue;
                nearest = distance; id = actor.State.Id;
            }
            return id > 0;
        }

        internal void SetVisible(bool visible) => root.SetActive(visible);
        public void Dispose()
        {
            glow.Dispose(); veins.Dispose(); swimmers.Dispose(); wildlifeSigns.Dispose();
            projectedShadows.Dispose();
            wildlifeShadows.Dispose();
            UnityEngine.Object.Destroy(root); UnityEngine.Object.Destroy(material); UnityEngine.Object.Destroy(embeddedMaterial);
            foreach (var tile in tiles.Values) UnityEngine.Object.Destroy(tile);
            tiles.Clear(); crowns.Clear(); drawn.Clear(); seen.Clear(); removed.Clear(); embeddedKeys.Clear();
        }
    }
}
