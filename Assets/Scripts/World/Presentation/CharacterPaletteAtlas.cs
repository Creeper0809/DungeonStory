using System;
using System.Collections.Generic;
using System.Text;
using DungeonStory.World.Equipment;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // The composer acquires only when an actor's visible inputs change.
    internal sealed class CharacterPaletteAtlas : IDisposable
    {
        private static readonly Unity.Profiling.ProfilerMarker ComposeMarker = new("Character.ComposePixels");
        private static readonly Unity.Profiling.ProfilerMarker PublishMarker = new("Character.PublishAtlas");
        private const int TileSize = 128, PageSize = 1024, Columns = PageSize / TileSize;
        private readonly Dictionary<Key, Entry> entries = new();
        private readonly List<Page> pages = new();
        private readonly Dictionary<Texture, Texture2D> surfaces = new();
        internal bool TrySurface(Texture texture, out Texture2D surface) => surfaces.TryGetValue(texture, out surface);
        private readonly Dictionary<Texture, Texture2D> wetSurfaces = new();
        private readonly Dictionary<Texture, Texture2D> liquids = new();
        internal bool TryLiquid(Texture texture,out Texture2D liquid) => liquids.TryGetValue(texture,out liquid);
        internal bool TryWetSurface(Texture texture,out Texture2D wet) => wetSurfaces.TryGetValue(texture,out wet);
        private bool disposed;

        internal readonly struct Key : IEquatable<Key>
        {
            private readonly CharacterVisualStyleSO.CompiledStyle style;
            private readonly CharacterDyes dyes;
            private readonly uint missing, treated, burden, bandaged, splinted;
            private readonly int residue;
            private readonly string equipment;
            internal Key(CharacterVisualStyleSO.CompiledStyle style, CharacterDyes dyes, uint missing, string equipment, uint treated, uint burden, int residue, uint bandaged, uint splinted)
            { this.style = style; this.dyes = dyes; this.missing = missing; this.equipment = equipment; this.treated = treated; this.burden = burden; this.residue = residue; this.bandaged = bandaged; this.splinted = splinted; }
            public bool Equals(Key other) => ReferenceEquals(style, other.style) && dyes.Equals(other.dyes) &&
                missing == other.missing && treated == other.treated && burden == other.burden && bandaged == other.bandaged && splinted == other.splinted && residue == other.residue && StringComparer.Ordinal.Equals(equipment, other.equipment);
            public override bool Equals(object obj) => obj is Key other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(HashCode.Combine(style, dyes, missing, equipment, treated, burden, residue, bandaged), splinted);
        }

        private sealed class Page
        {
            internal bool Dirty;
            internal readonly Texture2D Liquid = new(PageSize,PageSize,TextureFormat.RGBA32,false,true)
            { name="Character liquid atlas",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave };
            internal readonly Texture2D Texture = new(PageSize, PageSize, TextureFormat.RGBA32, false, false)
            { name = "Character palette atlas", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave };
            internal readonly Texture2D Wet = new(PageSize, PageSize, TextureFormat.RGBA32, false, false)
            { name = "Character wet atlas", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            internal readonly Entry[] Slots = new Entry[Columns * Columns];
            internal readonly Texture2D Surface = new(PageSize, PageSize, TextureFormat.RGBA32, false, true)
            { name = "Character surface atlas", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave };
        }

        internal sealed class Entry
        {
            internal Key Key;
            internal Sprite Sprite;
            internal CharacterSilhouette Silhouette;
            internal int References;
        }

        internal sealed class Lease : IDisposable
        {
            private Entry entry;
            internal Sprite Sprite => entry?.Sprite;
            internal CharacterSilhouette Silhouette => entry?.Silhouette;
            internal Lease(Entry entry) { this.entry = entry; entry.References++; }
            internal void Release()
            {
                if (entry == null) return;
                entry.References--;
                entry = null;
            }
            public void Dispose() => Release();
        }

        internal Lease Acquire(CharacterVisualStyleSO.CompiledStyle style, IReadOnlyList<EquippedItemView> equipment,
            CharacterDyes dyes, uint missingParts, uint treated = 0, uint burden = 0, int residue = 0, uint bandaged = 0, uint splinted = 0, bool deferUpload = false)
        {
            if (disposed) throw new ObjectDisposedException(nameof(CharacterPaletteAtlas));
            if (style == null) throw new ArgumentNullException(nameof(style));
            if (equipment == null) throw new ArgumentNullException(nameof(equipment));
            // Length prefixes preserve order and distinguish IDs containing separators.
            var ids = new StringBuilder();
            foreach (var item in equipment)
            {
                string id = item.Definition?.Id ?? throw new ArgumentException("Missing equipped definition.", nameof(equipment));
                ids.Append(id.Length).Append(':').Append(id).Append('/').Append(CharacterAppearanceComposer.WearTier(item.Condition));
            }
            var key = new Key(style, dyes, missingParts, ids.ToString(), treated, burden, residue, bandaged, splinted);
            if (entries.TryGetValue(key, out var found)) return new Lease(found);
            using var compositionTiming = ComposeMarker.Auto();
            var pixels = style.Compose(equipment, dyes, missingParts, out var surface, out var liquid, treated, burden, residue, bandaged, splinted);
            var wetPixels=style.Compose(equipment,dyes,missingParts,out var wetResponse,out _,treated,burden,residue,bandaged,splinted,wetVariant:true);
            for(int i=0;i<wetPixels.Length;i++) wetPixels[i].a=wetResponse[i].a;
            if (pixels == null || pixels.Length != TileSize * TileSize)
                throw new ArgumentException("Character composition must contain 128 by 128 pixels.", nameof(style));
            Page page = null;
            int slot = -1;
            foreach (var candidate in pages)
            {
                for (int i = 0; i < candidate.Slots.Length; i++)
                    if (candidate.Slots[i] == null || candidate.Slots[i].References == 0)
                    { page = candidate; slot = i; break; }
                if (page != null) break;
            }
            if (page == null) { page = new Page(); pages.Add(page); surfaces.Add(page.Texture, page.Surface); wetSurfaces.Add(page.Texture,page.Wet); liquids.Add(page.Texture,page.Liquid); slot = 0; }
            int x = slot % Columns * TileSize, y = slot / Columns * TileSize;
            var sprite = Sprite.Create(page.Texture, new Rect(x, y, TileSize, TileSize), style.Pivot,
                TileSize, 0, SpriteMeshType.FullRect);
            sprite.name = "Character palette " + style.Key;
            sprite.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                page.Texture.SetPixels32(x, y, TileSize, TileSize, pixels);
                page.Liquid.SetPixels32(x,y,TileSize,TileSize,liquid);
                page.Surface.SetPixels32(x, y, TileSize, TileSize, surface);
                page.Wet.SetPixels32(x,y,TileSize,TileSize,wetPixels);
                page.Dirty = true;
            }
            catch { Destroy(sprite); throw; }
            var previous = page.Slots[slot];
            if (previous != null) { entries.Remove(previous.Key); Destroy(previous.Sprite); }
            var entry = new Entry { Key = key, Sprite = sprite, Silhouette = CharacterSilhouette.Compile(pixels,TileSize,TileSize,sprite.pivot,sprite.pixelsPerUnit) };
            page.Slots[slot] = entry;
            entries.Add(key, entry);
            if (!deferUpload) Publish();
            return new Lease(entry);
        }

        internal void Publish()
        {
            using var timing = PublishMarker.Auto();
            foreach (var page in pages)
            {
                if (!page.Dirty) continue;
                page.Texture.Apply(false, false); page.Liquid.Apply(false, false);
                page.Surface.Apply(false, false); page.Wet.Apply(false, false);
                page.Dirty = false;
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            foreach (var page in pages)
            {
                foreach (var entry in page.Slots)
                    if (entry != null) Destroy(entry.Sprite);
                Destroy(page.Texture);
                Destroy(page.Surface);Destroy(page.Wet);Destroy(page.Liquid);
            }
            entries.Clear(); pages.Clear(); surfaces.Clear();wetSurfaces.Clear();liquids.Clear();
        }

        private static void Destroy(UnityEngine.Object value)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(value);
            else UnityEngine.Object.DestroyImmediate(value);
        }
    }
}
