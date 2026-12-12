using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Liquids;
using DungeonStory.World.Content;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    // Transient surface marks. All quantities come from the existing owners.
    internal sealed class FacilityDetailBatch : IDisposable
    {
        private readonly GameObject root;
        private readonly Mesh mesh;
        private readonly Material material;
        private readonly MeshRenderer renderer;
        private readonly List<Vector3> vertices = new(1024);
        private readonly List<Color32> colors = new(1024);
        private readonly List<int> indices = new(1536);
        private readonly List<Vector3> submittedVertices = new(1024);
        private readonly List<Color32> submittedColors = new(1024);
        private Matrix4x4 mapping;
        private sealed class SurfaceHistory
        {
            internal double Time, Moss, Soot;
            internal bool Seen;
        }
        private readonly Dictionary<string, SurfaceHistory> history = new(StringComparer.Ordinal);
        private readonly List<string> removed = new();
        private FacilitySystem historyOwner;
        private double now;
        internal bool HasCosmeticHistory => history.Count > 0;
        private static readonly Color32 Stock = new(170, 137, 89, 255), Edge = new(79, 66, 59, 255);

        internal FacilityDetailBatch(Transform parent)
        {
            root = new GameObject("Facility surface details");
            root.layer = parent.gameObject.layer; root.transform.SetParent(parent, false);
            mesh = new Mesh { name = "Facility surface details", indexFormat = IndexFormat.UInt32 }; mesh.MarkDynamic();
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = root.AddComponent<MeshRenderer>(); renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.sortingOrder = 11;
            var shader = Resources.Load<Shader>("WorldDetailDecals");
            if (!shader) throw new InvalidOperationException("Missing facility detail shader.");
            material = new Material(shader); renderer.sharedMaterial = material;
        }

        internal void Begin(Matrix4x4 transform, FacilitySystem owner)
        {
            if (!ReferenceEquals(historyOwner, owner) || owner.SimulatedSeconds < now) history.Clear();
            historyOwner = owner; now = owner.SimulatedSeconds;
            foreach (var value in history.Values) value.Seen = false;
            mapping = transform; vertices.Clear(); colors.Clear(); indices.Clear();
        }

        internal void Add(FacilitySystem owner, in FacilitySnapshot node, FacilityArtCatalogSO.Entry art,
            Vector2 foot, EnvironmentQuery environment, ILiquidQuery water, Func<string, WorldSymbolProfileSO> itemArt, bool illustrated)
        {
            if (!art.ShowSurfaceDetails) return;
            Vector2 origin = foot + art.DetailOrigin;
            float width = art.DetailWidth;
            // Discrete occupied slots convey actual quantities without claiming item-specific art.
            int shown = 0;
            for (int stack = 0; art.ShowStoredItems && !illustrated && stack < node.Inventory.StackCount && shown < 6; stack++)
            {
                var entry = node.Inventory.GetStack(stack);
                var appearance = itemArt?.Invoke(entry.Item);
                int share = Math.Max(1,(6-shown)/Math.Min(6-shown,node.Inventory.StackCount-stack));
                for (int unit = 0; unit < entry.Count && unit < share && shown < 6; unit++, shown++)
                {
                    Vector2 p = origin + new Vector2((shown % 3 - 1) * width / 3, shown / 3 * .055f);
                    Item(p, width / 4, appearance);
                }
            }
            if (!illustrated && owner.TryReadProduction(node.Id, out var order) && order.InProgress > 0)
            {
                Item(origin + Vector2.up * .13f, width * .55f, itemArt?.Invoke(order.Product));
                float progress = Mathf.Clamp01((float)node.Progress);
                if (progress >= .5f) Rect(origin + new Vector2(width * .12f, .155f),
                    new Vector2(.025f, .025f), new Color32(206, 180, 119, 255));
            }
            if (node.Definition.Durability != null)
            {
                float damage = 1 - Mathf.Clamp01((float)(node.Durability / node.Definition.Durability.Capacity));
                for (int i = 0; i < Mathf.FloorToInt(damage * 4); i++)
                {
                    Vector2 p = origin + new Vector2(-width * .35f + i * width * .2f, -.10f);
                    Rect(p, new Vector2(.014f, .065f), Edge);
                    Rect(p + new Vector2(.014f, -.028f), new Vector2(.035f, .012f), Edge);
                }
            }
            if (node.Definition.Demand > 0)
                Rect(origin + new Vector2(width * .45f, .13f), new Vector2(.025f, .025f),
                    node.PowerFraction > 0 ? new Color32(238, 192, 72, 255) : new Color32(66, 60, 53, 255));
            if (node.FuelRemaining > 0)
                Rect(origin + new Vector2(-width * .45f, .13f), new Vector2(.035f, .025f), new Color32(194, 101, 49, 255));
            bool wetShade = water != null && environment != null && water.UnitsAt(node.Cell) > 0 &&
                environment.TryGetValue(EnvironmentChannels.Light, node.Cell, out float light) && light < 24;
            bool smoking = node.OperatingFraction > 0 && environment != null &&
                environment.TryGetValue(EnvironmentChannels.Smoke, node.Cell, out float smoke) && smoke > 0;
            if (history.TryGetValue(node.Id, out var surface) || wetShade || smoking)
            {
                if (surface == null) history.Add(node.Id, surface = new SurfaceHistory { Time = now });
                double elapsed = Math.Max(0, now - surface.Time);
                surface.Time = now; surface.Seen = true;
                surface.Moss = Math.Clamp(surface.Moss + elapsed * (wetShade ? 1.0 / 120 : -1.0 / 90), 0, 1);
                surface.Soot = smoking ? 1 : Math.Max(0, surface.Soot - elapsed / 30);
                if (surface.Moss > 0)
                    for (int i = 0; i < 3; i++) Rect(foot + new Vector2(-width * .35f + i * width * .3f, .025f + (i % 2) * .015f),
                        new Vector2(.06f, .025f), new Color32(71, 91, 58, (byte)(Math.Floor(surface.Moss * 7) * 30)));
                if (surface.Soot > 0)
                    for (int i = 0; i < 3; i++) Rect(origin + new Vector2(-width * .2f + i * width * .2f, .21f),
                        new Vector2(.045f, .018f + i * .009f), new Color32(43, 38, 37, (byte)(Math.Floor(surface.Soot * 7) * 24)));
                if (!wetShade && !smoking && surface.Moss == 0 && surface.Soot == 0) surface.Seen = false;
            }
            // Trim exists only at a real connected port, using its rotated side.
            for (PortMedium medium = PortMedium.Power; medium <= PortMedium.Belt; medium++)
                for (int side = 0; side < 4; side++)
                    if (owner.TryGetConnectedSnapshot(node.Id, medium, side, out _))
                    {
                        int direction = (side + node.Rotation) & 3;
                        Vector2 offset = direction == 0 ? Vector2.right : direction == 1 ? Vector2.up : direction == 2 ? Vector2.left : Vector2.down;
                        Rect(origin + offset * width * .5f, direction % 2 == 0 ? new Vector2(.025f, .09f) : new Vector2(.09f, .025f), Edge);
                    }
        }

        private void Item(Vector2 point, float width, WorldSymbolProfileSO appearance)
        {
            var tint = appearance ? appearance.Color : Stock;
            var accent = appearance ? appearance.Accent : Edge;
            var shape = appearance ? appearance.Shape : WorldSymbolShape.Package;
            if (shape == WorldSymbolShape.Timber)
            {
                Rect(point, new Vector2(width, .022f), tint);
                Rect(point + Vector2.up * .022f, new Vector2(width * .85f, .018f), accent);
            }
            else if (shape == WorldSymbolShape.Stone || shape == WorldSymbolShape.Rock)
            {
                Rect(point, new Vector2(width * .85f, .025f), tint);
                Rect(point + Vector2.up * .02f, new Vector2(width * .55f, .018f), accent);
            }
            else if (shape == WorldSymbolShape.Foliage || shape == WorldSymbolShape.Tree)
            {
                Rect(point, new Vector2(width * .3f, .04f), accent);
                Rect(point + Vector2.up * .02f, new Vector2(width * .8f, .025f), tint);
            }
            else
            {
                Rect(point, new Vector2(width, .045f), tint);
                Rect(point + Vector2.up * .018f, new Vector2(width, .009f), accent);
            }
        }

        private void Rect(Vector2 center, Vector2 size, Color32 color)
        {
            int first = vertices.Count;
            if (QualitySettings.activeColorSpace == ColorSpace.Linear) color = (Color32)((Color)color).linear;
            for (int i = 0; i < 4; i++)
            {
                var p = center + new Vector2((i == 0 || i == 3 ? -.5f : .5f) * size.x, (i < 2 ? -.5f : .5f) * size.y);
                vertices.Add(mapping.MultiplyPoint3x4(new Vector3(p.x, p.y, .125f))); colors.Add(color);
            }
            indices.Add(first); indices.Add(first + 1); indices.Add(first + 2);
            indices.Add(first); indices.Add(first + 2); indices.Add(first + 3);
        }
        internal void End()
        {
            removed.Clear();
            foreach (var pair in history) if (!pair.Value.Seen) removed.Add(pair.Key);
            foreach (var id in removed) history.Remove(id);
            renderer.enabled = vertices.Count > 0;
            bool changed = vertices.Count != submittedVertices.Count;
            for (int i = 0; !changed && i < vertices.Count; i++)
            {
                Color32 a = colors[i], b = submittedColors[i];
                changed = vertices[i] != submittedVertices[i] || a.r != b.r || a.g != b.g || a.b != b.b || a.a != b.a;
            }
            if (!changed) return;
            submittedVertices.Clear(); submittedVertices.AddRange(vertices);
            submittedColors.Clear(); submittedColors.AddRange(colors);
            mesh.Clear();
            if (vertices.Count == 0) return;
            mesh.SetVertices(vertices); mesh.SetColors(colors); mesh.SetTriangles(indices, 0, true);
        }
        public void Dispose()
        { UnityEngine.Object.Destroy(root); UnityEngine.Object.Destroy(mesh); UnityEngine.Object.Destroy(material); }
    }
}
