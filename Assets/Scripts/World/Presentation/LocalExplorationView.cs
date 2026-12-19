using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Exploration;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    // Only exterior air can expose the backdrop. Memory and visibility are sampled by the mask.
    internal sealed class LocalExplorationView : IDisposable
    {
        private const int ChunkSize = LocalExploration.ChunkSize;
        private readonly GridWorld world;
        private readonly GridCoordinates coordinates;
        private readonly WorldSiteArtSO art;
        private readonly GameObject root;
        private readonly Page[] pages;
        private readonly bool[] opaque;
        private readonly ChunkUpdates updates;
        private readonly LocalExplorationMask mask;
        private readonly LocalExcavationPlanView plans;
        private sealed class Page : IDisposable
        {
            internal readonly GameObject Root;
            internal readonly Mesh Mesh;
            internal readonly Material Material;
            internal readonly List<Vector3> Vertices=new();
            internal readonly List<Vector2> Uvs=new();
            internal readonly List<Color32> Colors=new();
            internal readonly List<int> Indices=new();
            internal Page(Transform parent, WorldSiteArtSO art)
            {
                Root=new GameObject("Opaque knowledge mask");
                Root.layer=parent.gameObject.layer; Root.transform.SetParent(parent,false);
                Mesh=new Mesh { name="Local knowledge chunk" }; Mesh.MarkDynamic();
                Root.AddComponent<MeshFilter>().sharedMesh=Mesh;
                Material=new Material(Resources.Load<Shader>("LocalExploration")) { mainTexture=Texture2D.whiteTexture };
                Material.renderQueue=4900;
                BindMemoryTexture("_SurveyStone",art.Soil.sprite);
                BindMemoryTexture("_SurveyWall",art.WallpaperColumn(0));
                void BindMemoryTexture(string name, Sprite sprite)
                {
                    var rect = sprite.textureRect;
                    var texture = sprite.texture;
                    Material.SetTexture(name,texture);
                    Material.SetVector(name+"Rect",new Vector4((rect.x+.5f)/texture.width,(rect.y+.5f)/texture.height,
                        (rect.width-1)/texture.width,(rect.height-1)/texture.height));
                }
                var renderer=Root.AddComponent<MeshRenderer>(); renderer.sharedMaterial=Material;
                renderer.sortingOrder=32750;
                renderer.shadowCastingMode=ShadowCastingMode.Off; renderer.receiveShadows=false;
            }
            internal void Clear() { Vertices.Clear(); Uvs.Clear(); Colors.Clear(); Indices.Clear(); }
            internal void Upload() { Mesh.Clear(); Mesh.SetVertices(Vertices); Mesh.SetUVs(0,Uvs); Mesh.SetColors(Colors); Mesh.SetTriangles(Indices,0); Mesh.RecalculateBounds(); }
            public void Dispose() { UnityEngine.Object.Destroy(Root); UnityEngine.Object.Destroy(Mesh); UnityEngine.Object.Destroy(Material); }
        }
        // Track live terrain inputs separately from remembered facts. Neither a wall edit
        // nor a placement changes the exterior silhouette or the depth of a floor lip.
        internal sealed class ChunkUpdates
        {
            private readonly int width, height;
            private readonly long[] revisions, visibilityRevisions;
            private readonly int[] pending;
            private long topology = -1, knowledgeRevision = -1;
            internal int Columns { get; }
            internal int Count => revisions.Length;

            internal ChunkUpdates(int width, int height)
            {
                this.width = width;
                this.height = height;
                Columns = (width + ChunkSize - 1) / ChunkSize;
                revisions = new long[Columns * ((height + ChunkSize - 1) / ChunkSize)];
                visibilityRevisions = new long[revisions.Length];
                pending = new int[revisions.Length];
            }

            internal void MarkChange(GridChange change)
            {
                if (change.Revision != topology + 1) return; // Collect detects a gap and rebuilds from the grid.
                topology = change.Revision;
                for (int i = 0; i < change.Cells.Count; i++)
                {
                    var cell = change.Cells[i].Cell;
                    Mark(cell.X, cell.Y);
                    Mark(cell.X, cell.Y + 1); // SurfaceDepth also reads the terrain below the rendered cell.
                }
                for (int i = 0; i < change.Boundaries.Count; i++)
                {
                    var delta = change.Boundaries[i];
                    if (delta.Edge.Axis == BoundaryAxis.Horizontal &&
                        (delta.Before.Kind == BoundaryKind.Floor) != (delta.After.Kind == BoundaryKind.Floor))
                        Mark(delta.Edge.X, delta.Edge.Y);
                }
            }

            private void Mark(int x, int y)
            {
                if ((uint)x >= width || (uint)y >= height) return;
                int index = y / ChunkSize * Columns + x / ChunkSize;
                revisions[index] = visibilityRevisions[index] = -1;
                knowledgeRevision = -1;
            }

            // Boundary and inventory memories can change without affecting the visibility mask.
            internal bool NeedsMaskUpdate(LocalExploration knowledge, int index)
            {
                long current = knowledge.ReadVisibilityChunkRevision(index % Columns, index / Columns);
                if (visibilityRevisions[index] == current) return false;
                visibilityRevisions[index] = current;
                return true;
            }

            internal ReadOnlySpan<int> Collect(ILocalKnowledgeQuery knowledge, long gridRevision)
            {
                bool all = topology != gridRevision;
                if (!all && knowledgeRevision == knowledge.Revision) return ReadOnlySpan<int>.Empty;
                if (all) Array.Fill(visibilityRevisions, -1L);
                topology = gridRevision;
                knowledgeRevision = knowledge.Revision;
                int count = 0;
                for (int i = 0; i < revisions.Length; i++)
                {
                    long current = knowledge.ReadChunkRevision(i % Columns, i / Columns);
                    if (!all && revisions[i] == current) continue;
                    revisions[i] = current;
                    pending[count++] = i;
                }
                return pending.AsSpan(0, count);
            }
        }

        internal LocalExplorationView(Transform parent,GridWorld world,GridCoordinates coordinates,WorldSiteArtSO palette,GridWorldBehaviour host,Action<CommandBuffer,Camera> bindTerrain)
        {
            this.world=world; this.coordinates=coordinates; art=WorldSiteArtSO.Resolve(palette);
            if(world.Exploration!=null && host!=null) mask=new LocalExplorationMask(host,world,coordinates,art,bindTerrain);
            root=new GameObject("Local exploration memory") { layer=parent.gameObject.layer };
            root.transform.SetParent(parent,false);
            plans=new LocalExcavationPlanView(root.transform,world.Construction.Ground,coordinates);
            if (world.Exploration == null)
            {
                pages = Array.Empty<Page>();
                root.SetActive(false);
                return;
            }
            updates = new ChunkUpdates(world.Grid.Width, world.Grid.Height);
            pages = new Page[updates.Count];
            opaque = new bool[world.Grid.CellCount];
            Refresh();
        }

        internal void MarkChange(GridChange change) => updates?.MarkChange(change);

        internal void Refresh()
        {
            plans.Refresh();
            if (updates == null) return;
            var knowledge = world.Exploration;
            var changed = updates.Collect(knowledge, world.Grid.Revision);
            if (changed.IsEmpty) return;
            var mapping = root.transform.worldToLocalMatrix * coordinates.CellToWorld;
            foreach (int index in changed)
            {
                if (!updates.NeedsMaskUpdate(knowledge, index)) continue;
                int x0 = index % updates.Columns * ChunkSize, y0 = index / updates.Columns * ChunkSize;
                bool depthChanged = mask != null && mask.DepthChanged(index);
                bool pixelsChanged = false, geometryChanged = false;
                for (int y = y0; y < y0 + ChunkSize && y < world.Grid.Height; y++)
                for (int x = x0; x < x0 + ChunkSize && x < world.Grid.Width; x++)
                {
                    var cell = new CellCoord(x, y);
                    // The only live value used for an unknown cell is its exterior silhouette.
                    bool known = knowledge.TryReadRemembered(cell, out var memory);
                    bool sky = known ? memory.Data.Area == CellArea.Exterior
                        : world.Grid.TryGetCell(cell, out var data) && data.Area == CellArea.Exterior;
                    int slot = y * world.Grid.Width + x;
                    if (mask != null)
                        pixelsChanged |= mask.UpdatePixel(cell, slot, (y - y0) * ChunkSize + x - x0, known, sky, known ? memory.Data : default, depthChanged);
                    if (opaque[slot] == !sky) continue;
                    opaque[slot] = !sky;
                    geometryChanged = true;
                }
                mask?.SubmitChunk(index, x0, y0, pixelsChanged);
                if (!geometryChanged) continue;
                var page = pages[index];
                page?.Clear();
                for (int y = y0; y < y0 + ChunkSize && y < world.Grid.Height; y++)
                for (int x = x0; x < x0 + ChunkSize && x < world.Grid.Width; x++)
                {
                    if (!opaque[y * world.Grid.Width + x]) continue;
                    page ??= pages[index] = new Page(root.transform, art);
                    Quad(page, mapping, x, y);
                }
                page?.Upload();
            }
        }

        private static void Quad(Page page, Matrix4x4 mapping, int x, int y)
        {
            int start = page.Vertices.Count;
            page.Vertices.Add(mapping.MultiplyPoint3x4(new Vector3(x, y, 0)));
            page.Vertices.Add(mapping.MultiplyPoint3x4(new Vector3(x + 1, y, 0)));
            page.Vertices.Add(mapping.MultiplyPoint3x4(new Vector3(x + 1, y + 1, 0)));
            page.Vertices.Add(mapping.MultiplyPoint3x4(new Vector3(x, y + 1, 0)));
            page.Uvs.Add(Vector2.zero); page.Uvs.Add(Vector2.right); page.Uvs.Add(Vector2.one); page.Uvs.Add(Vector2.up);
            for (int i = 0; i < 4; i++) page.Colors.Add(new Color32(0, 0, 0, 255));
            page.Indices.Add(start); page.Indices.Add(start+1); page.Indices.Add(start+2); page.Indices.Add(start); page.Indices.Add(start+2); page.Indices.Add(start+3);
        }
        public void Dispose() { plans.Dispose(); mask?.Dispose(); foreach(var page in pages) page?.Dispose(); UnityEngine.Object.Destroy(root); }
    }
}
