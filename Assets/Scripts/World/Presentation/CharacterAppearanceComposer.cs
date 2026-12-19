using System;
using System.Collections.Generic;
using DungeonStory.World.Equipment;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    internal readonly struct CharacterDrawPiece
    {
        internal Sprite Sprite { get; }
        internal Vector2 Position { get; }
        internal Vector2 Scale { get; }
        internal int Order { get; }
        internal CharacterVisualStyleSO.AppendageKind Appendage { get; }
        internal CharacterDrawPiece(Sprite sprite, Vector2 position, Vector2 scale, int order,
            CharacterVisualStyleSO.AppendageKind appendage = CharacterVisualStyleSO.AppendageKind.None)
        { Sprite = sprite; Position = position; Scale = scale; Order = order; Appendage = appendage; }
    }

    internal sealed class CharacterDrawPlan
    {
        internal IReadOnlyList<CharacterDrawPiece> Pieces { get; }
        internal float WorldScale { get; }
        internal bool NativePixelScale { get; }
        internal CharacterSilhouette Silhouette { get; }
        internal CharacterDrawPlan(CharacterDrawPiece[] pieces, float worldScale = 1, bool nativePixelScale = false, CharacterSilhouette silhouette = null)
        {
            if (nativePixelScale && pieces.Length > 0 && silhouette == null) throw new ArgumentException("Native character plan requires source silhouette metadata.");
            Silhouette = silhouette;
            Pieces = Array.AsReadOnly((CharacterDrawPiece[])pieces.Clone());
            WorldScale = worldScale; NativePixelScale = nativePixelScale;
        }
    }

    internal sealed class CharacterAppearanceComposer : IDisposable
    {
        private static readonly Unity.Profiling.ProfilerMarker StyledMarker = new("Character.StyledPlan");
        private readonly CharacterAppearanceCatalogSO.CompiledCatalog catalog;
        private readonly CharacterPaletteAtlas atlas;
        private readonly bool ownsAtlas;
        private readonly bool batchUploads;
        internal void Publish() => atlas.Publish();
        internal bool TryLiquid(Texture texture,out Texture2D liquid) => atlas.TryLiquid(texture,out liquid);
        internal bool TrySurface(Texture texture, out Texture2D surface) => atlas.TrySurface(texture, out surface);
        internal bool TryWetSurface(Texture texture,out Texture2D wet) => atlas.TryWetSurface(texture,out wet);
        internal CharacterWetnessSO Wetness(CharacterAppearanceView appearance) => appearance.Form==null?null:catalog.RequireStyle(appearance.Species,appearance.Form).Wetness;
        private readonly Dictionary<string, CachedPlan> cache = new(StringComparer.Ordinal);
        // Synchronous composition scratch. Published plans never refer to this list.
        private readonly List<OrderedPiece> pieces = new();
        private readonly List<(string slot, bool present)> observedParts = new();
        private static readonly IComparer<OrderedPiece> PieceOrder = Comparer<OrderedPiece>.Create(ComparePieces);
        private sealed class CachedPlan
        {
            internal string Body;
            internal long AnatomyRevision;
            internal IReadOnlyList<EquippedItemView> Equipped;
            internal CharacterDrawPlan Plan;
            internal CharacterAppearanceView Appearance;
            internal uint Missing, Treated, Burden, Bandaged, Splinted;
            internal int Residue;
            internal CharacterPaletteAtlas.Lease Lease;
            internal readonly List<(string slot, bool present)> Parts = new();
            internal CachedPlan(string body, long anatomyRevision, IReadOnlyList<EquippedItemView> equipped, CharacterDrawPlan plan)
                => Refresh(body, anatomyRevision, equipped, plan);
            internal void Refresh(string body, long anatomyRevision, IReadOnlyList<EquippedItemView> equipped, CharacterDrawPlan plan)
            { Body = body; AnatomyRevision = anatomyRevision; Equipped = equipped; Plan = plan; }
        }
        private readonly struct OrderedPiece
        {
            internal readonly Sprite Sprite;
            internal readonly Vector2 Position, Scale;
            internal readonly int Band, Layer, Sequence;
            internal OrderedPiece(Sprite sprite, Vector2 position, Vector2 scale, int band, int layer, int sequence)
            { Sprite = sprite; Position = position; Scale = scale; Band = band; Layer = layer; Sequence = sequence; }
        }

        internal CharacterAppearanceComposer(CharacterAppearanceCatalogSO catalog, bool batchUploads = false, CharacterPaletteAtlas sharedAtlas = null)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            this.catalog = catalog.Compile();
            this.batchUploads = batchUploads;
            ownsAtlas = sharedAtlas == null;
            atlas = sharedAtlas ?? new CharacterPaletteAtlas();
        }
        internal CharacterDrawPlan GetPlan(string actor, string bodyPlan, IReadOnlyList<EquippedItemView> equipped,
            Func<string, string, bool> partPresent, long anatomyRevision, CharacterAppearanceView appearance = default, ResidentBodySystem bodies = null, int residue = 0)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var allocationScope = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.CharacterComposition);
#endif
            if (string.IsNullOrWhiteSpace(actor)) throw new ArgumentException("Missing appearance actor.", nameof(actor));
            if (equipped == null) throw new ArgumentNullException(nameof(equipped));
            if (partPresent == null) throw new ArgumentNullException(nameof(partPresent));
            if (appearance.Form != null) return GetStyledPlan(actor, bodyPlan, equipped, partPresent, anatomyRevision, appearance, bodies, residue);
            if (cache.TryGetValue(actor, out var existing) && existing.Body == bodyPlan && existing.AnatomyRevision == anatomyRevision && ReferenceEquals(existing.Equipped, equipped))
                return existing.Plan;
            // Capacity and item condition change much more often than their picture.
            // Compare only inputs this renderer actually consumes before rebuilding it.
            if (existing != null && existing.Body == bodyPlan && SameEquipment(existing.Equipped, equipped) &&
                (existing.AnatomyRevision == anatomyRevision || PartsUnchanged(existing, actor, partPresent)))
            {
                existing.Refresh(bodyPlan, anatomyRevision, equipped, existing.Plan);
                return existing.Plan;
            }
            var rig = catalog.RequireRig(bodyPlan);
            pieces.Clear();
            observedParts.Clear();
            for (int i = 0; i < rig.Pieces.Count; i++)
            {
                var piece = rig.Pieces[i];
                if (ObservePart(actor, piece.Slot, partPresent))
                    pieces.Add(new OrderedPiece(piece.Sprite, piece.Position, piece.Scale, piece.Band, int.MinValue, pieces.Count));
            }
            for (int w = 0; w < equipped.Count; w++)
            {
                var worn = equipped[w];
                if (worn.Definition == null || worn.Bindings == null)
                    throw new ArgumentException("Incomplete equipped item for appearance actor " + actor);
                var equipmentAppearance = catalog.RequireAppearance(bodyPlan, worn.Definition.Id);
                for (int p = 0; p < equipmentAppearance.Count; p++)
                {
                    var piece = equipmentAppearance[p];
                    string slot = piece.Slot;
                    var position = piece.Position;
                    if (piece.MountIndex >= 0)
                    {
                        if (piece.MountIndex >= worn.Bindings.Count)
                            throw new ArgumentException($"Appearance mount index {piece.MountIndex} is unavailable on {worn.Definition.Id} for {actor}.");
                        slot = worn.Bindings[piece.MountIndex].Slot;
                        position += rig.RequireAnchor(slot, worn.Definition.Id);
                    }
                    if (!ObservePart(actor, slot, partPresent) || (piece.SelectedMountOnly && !Bound(worn.Bindings, slot))) continue;
                    pieces.Add(new OrderedPiece(piece.Sprite, position, piece.Scale, piece.Band, worn.Definition.Layer.Order, pieces.Count));
                }
            }
            pieces.Sort(PieceOrder);
            // Functional capacity and durability revisions need not change the picture.
            // Retain the same immutable plan if the actual ordered geometry is unchanged.
            CharacterDrawPlan plan;
            if (existing != null && SameGeometry(existing.Plan, pieces)) plan = existing.Plan;
            else
            {
                var result = new CharacterDrawPiece[pieces.Count];
                for (int i = 0; i < result.Length; i++)
                    result[i] = new CharacterDrawPiece(pieces[i].Sprite, pieces[i].Position, pieces[i].Scale, i);
                plan = new CharacterDrawPlan(result);
            }
            if (existing == null) cache.Add(actor, existing = new CachedPlan(bodyPlan, anatomyRevision, equipped, plan));
            else existing.Refresh(bodyPlan, anatomyRevision, equipped, plan);
            existing.Parts.Clear(); existing.Parts.AddRange(observedParts);
            pieces.Clear();
            return plan;
        }
        private bool ObservePart(string actor, string slot, Func<string, string, bool> present)
        {
            bool value = present(actor, slot);
            observedParts.Add((slot, value));
            return value;
        }
        private static bool PartsUnchanged(CachedPlan before, string actor, Func<string, string, bool> present)
        {
            foreach (var part in before.Parts)
                if (present(actor, part.slot) != part.present) return false;
            return true;
        }
        private static bool SameEquipment(IReadOnlyList<EquippedItemView> before, IReadOnlyList<EquippedItemView> after)
        {
            if (ReferenceEquals(before, after)) return true;
            if (before.Count != after.Count) return false;
            for (int i = 0; i < before.Count; i++)
            {
                var a = before[i]; var b = after[i];
                int tierA = WearTier(a.Condition), tierB = WearTier(b.Condition);
                if (tierA != tierB) return false;
                if (tierA > 0 && CharacterGarmentDamage.PatternVariant(a.Instance) != CharacterGarmentDamage.PatternVariant(b.Instance)) return false;
                if (!ReferenceEquals(a.Definition, b.Definition) || b.Bindings == null || a.Bindings.Count != b.Bindings.Count) return false;
                // Binding kind/function affects usability, while the selected slot
                // determines the render anchor and SelectedMountOnly filter.
                for (int m = 0; m < a.Bindings.Count; m++)
                    if (!StringComparer.Ordinal.Equals(a.Bindings[m].Slot, b.Bindings[m].Slot)) return false;
            }
            return true;
        }
        internal static int WearTier(double condition) => CharacterGarmentDamage.WearTier(condition);
        private static int ComparePieces(OrderedPiece a, OrderedPiece b)
        {
            int order = a.Band.CompareTo(b.Band);
            if (order == 0) order = a.Layer.CompareTo(b.Layer);
            return order == 0 ? a.Sequence.CompareTo(b.Sequence) : order;
        }
        private static bool SameGeometry(CharacterDrawPlan plan, List<OrderedPiece> pieces)
        {
            if (plan.Pieces.Count != pieces.Count) return false;
            for (int i = 0; i < pieces.Count; i++)
            {
                var before = plan.Pieces[i]; var after = pieces[i];
                if (!ReferenceEquals(before.Sprite, after.Sprite) || !before.Position.Equals(after.Position) ||
                    !before.Scale.Equals(after.Scale)) return false;
            }
            return true;
        }
        internal CharacterVisualStyleSO.CompiledStyle Style(CharacterAppearanceView appearance) =>
            string.IsNullOrEmpty(appearance.Form) ? null : catalog.RequireStyle(appearance.Species,appearance.Form);
        private CharacterDrawPlan GetStyledPlan(string actor, string bodyPlan, IReadOnlyList<EquippedItemView> equipped,
            Func<string, string, bool> present, long revision, CharacterAppearanceView appearance, ResidentBodySystem bodies, int residue)
        {
            using var timing = StyledMarker.Auto();
            cache.TryGetValue(actor, out var old);
            var style = catalog.RequireStyle(appearance.Species, appearance.Form);
            style.ReadConditions(actor, bodies, out uint treated, out uint burden, out uint bandaged, out uint splinted);
            bool same = old != null && old.Appearance.Species == appearance.Species && old.Appearance.Form == appearance.Form &&
                old.Appearance.Dyes.Equals(appearance.Dyes) && SameEquipment(old.Equipped, equipped) &&
                old.Treated == treated && old.Burden == burden && old.Bandaged == bandaged && old.Splinted == splinted && old.Residue == residue;
            if (same && old.AnatomyRevision == revision) return old.Plan;
            if (style.BodyPlan != bodyPlan) throw new ArgumentException("Character style belongs to another anatomy.");
            uint missing = style.Missing(actor, present);
            if (same && old.Missing == missing)
            { old.Refresh(bodyPlan, revision, equipped, old.Plan); old.Appearance = appearance; return old.Plan; }
            foreach (var item in equipped)
                if (!style.ContainsEquipment(item.Definition.Id)) throw new ArgumentException("Unmapped equipment in character style: " + item.Definition.Id);
            var lease = atlas.Acquire(style, equipped, appearance.Dyes, missing, treated, burden, residue, bandaged, splinted, batchUploads);
            // Normalize authored facing once when building the cached geometry. The
            // caller's axes still express actual travel/facing and hand attachments.
            var sourceScale = new Vector2(style.SourceFacesLeft ? -1 : 1, 1);
            CharacterDrawPiece[] drawPieces;
            var appendages = lease.Appendages;
            if (appendages.Length == 0)
            {
                drawPieces = new[] { new CharacterDrawPiece(lease.Sprite, Vector2.zero, sourceScale, 0) };
            }
            else
            {
                drawPieces = new CharacterDrawPiece[1 + appendages.Length];
                int order = 0;
                for (int i = 0; i < appendages.Length; i++)
                {
                    var app = appendages[i];
                    if (!app.BehindBody) continue;
                    var pos = Vector2.Scale(app.LocalOffset, sourceScale);
                    drawPieces[order] = new CharacterDrawPiece(app.Sprite, pos, sourceScale, order, app.Kind);
                    order++;
                }
                drawPieces[order] = new CharacterDrawPiece(lease.Sprite, Vector2.zero, sourceScale, order);
                order++;
                for (int i = 0; i < appendages.Length; i++)
                {
                    var app = appendages[i];
                    if (app.BehindBody) continue;
                    var pos = Vector2.Scale(app.LocalOffset, sourceScale);
                    drawPieces[order] = new CharacterDrawPiece(app.Sprite, pos, sourceScale, order, app.Kind);
                    order++;
                }
            }
            var plan = new CharacterDrawPlan(drawPieces, style.DisplayScale, nativePixelScale: true, silhouette: lease.Silhouette);
            if (old == null) cache.Add(actor, old = new CachedPlan(bodyPlan, revision, equipped, plan));
            else { old.Lease?.Release(); old.Refresh(bodyPlan, revision, equipped, plan); }
            old.Lease = lease; old.Appearance = appearance; old.Missing = missing;
            old.Treated = treated; old.Burden = burden; old.Residue = residue; old.Bandaged = bandaged; old.Splinted = splinted;
            return plan;
        }
        internal void Reset()
        {
            foreach (var value in cache.Values) value.Lease?.Release();
            cache.Clear();
        }
        public void Dispose() { Reset(); if (ownsAtlas) atlas.Dispose(); }
        internal void Release(string actor)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            if (cache.Remove(actor, out var value)) value.Lease?.Release();
        }
        private static bool Bound(IReadOnlyList<EquipmentBinding> bindings, string slot)
        {
            for (int i = 0; i < bindings.Count; i++)
                if (StringComparer.Ordinal.Equals(bindings[i].Slot, slot)) return true;
            return false;
        }
    }
}
