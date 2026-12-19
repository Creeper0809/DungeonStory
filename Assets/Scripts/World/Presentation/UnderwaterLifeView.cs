using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    // Grid-aligned aquatic flora (swaying kelp, pebbles, shells, sunken driftwood, cave glow kelp,
    // floating lily pads) plus GPU-animated underwater life (minnow schools, rising bubbles, sunbeams).
    // Rebuilt only on terrain/liquid revision changes; zero per-frame CPU allocations.
    internal sealed class UnderwaterLifeView : IDisposable
    {
        private static readonly int SceneryCellToWorldId = Shader.PropertyToID("_AquaticCellToWorld");
        private static readonly int SceneryPixelsId = Shader.PropertyToID("_AquaticPixelsPerCell");
        private static readonly int LifeCellToWorldId = Shader.PropertyToID("_UnderCellToWorld");
        private static readonly int LifeStateId = Shader.PropertyToID("_UnderState");

        // Official base32.json minnow colors: silver-grey (#cdd1d2), bright azure (#609dcc), golden (#e3ad60), cave rose (#db93a9)
        private static readonly Color[] SurfaceMinnowColors =
        {
            new Color(205f / 255f, 209f / 255f, 210f / 255f, 1f),
            new Color( 96f / 255f, 157f / 255f, 204f / 255f, 1f),
            new Color(227f / 255f, 173f / 255f,  96f / 255f, 1f),
        };
        private static readonly Color[] CaveMinnowColors =
        {
            new Color( 96f / 255f, 157f / 255f, 204f / 255f, 1f),
            new Color(219f / 255f, 147f / 255f, 169f / 255f, 1f),
            new Color(132f / 255f, 106f / 255f, 169f / 255f, 1f),
        };

        // Atlas rects in AquaticScenery.png (512x128, Unity bottom-left UV origin!)
        // Top row (y=64..128): 1x1 sprites (64x64)
        // Bottom row (y=0..64): 2x1 sprites (128x64)
        private readonly struct AtlasEntry
        {
            internal readonly float U0, V0, U1, V1;
            internal readonly int SpanCells;
            internal readonly float MinWaterDepth;
            internal readonly float SwayPixels;
            internal readonly float GlowStrength;
            internal readonly bool IsFloater;
            internal AtlasEntry(int x, int y, int w, int h, int span, float minDepth, float sway, float glow, bool floater)
            {
                U0 = x / 512f; V0 = y / 128f; U1 = (x + w) / 512f; V1 = (y + h) / 128f;
                SpanCells = span; MinWaterDepth = minDepth; SwayPixels = sway; GlowStrength = glow; IsFloater = floater;
            }
        }

        private static readonly AtlasEntry KelpShort    = new(  0, 64,  64, 64, 1, 0.38f, 1.8f, 0.00f, false);
        private static readonly AtlasEntry KelpTall     = new( 64, 64,  64, 64, 1, 0.85f, 2.2f, 0.00f, false);
        private static readonly AtlasEntry Pebbles1     = new(128, 64,  64, 64, 1, 0.26f, 0.0f, 0.00f, false);
        private static readonly AtlasEntry CaveKelp1    = new(192, 64,  64, 64, 1, 0.45f, 1.8f, 0.65f, false);
        private static readonly AtlasEntry KelpBed2     = new(  0,  0, 128, 64, 2, 0.45f, 2.0f, 0.00f, false);
        private static readonly AtlasEntry Driftwood2   = new(128,  0, 128, 64, 2, 0.40f, 0.7f, 0.00f, false);
        private static readonly AtlasEntry LilyPads2    = new(256,  0, 128, 64, 2, 0.25f, 0.0f, 0.00f, true);
        private static readonly AtlasEntry CaveGlowBed2 = new(384,  0, 128, 64, 2, 0.45f, 1.8f, 0.70f, false);

        private readonly WorldGrid grid;
        private readonly GridCoordinates mapping;
        private readonly ILiquidQuery liquid;
        private readonly WorldSiteArtSO art;
        private readonly IReadOnlyList<ResourceSiteView> resourceSites;
        private readonly float pixelsPerCell;

        // Layer 1: Submerged seabed flora (sortingOrder = 3, behind water glaze 12)
        private readonly GameObject seabedRoot;
        private readonly Mesh seabedMesh;
        private readonly MeshRenderer seabedRenderer;
        // Layer 2: Surface-floating lily pads (sortingOrder = 13, cleanly on top of water surface 12)
        private readonly GameObject surfaceRoot;
        private readonly Mesh surfaceMesh;
        private readonly MeshRenderer surfaceRenderer;
        private readonly Material sceneryMaterial;

        // Layer 3: Underwater minnows, rising bubbles & daytime sunbeams (sortingOrder = 11)
        private readonly GameObject lifeRoot;
        private readonly Mesh lifeMesh;
        private readonly MeshRenderer lifeRenderer;
        private readonly Material lifeMaterial;

        private readonly List<Vector3> verts = new(512);
        private readonly List<Vector4> uv0 = new(512), uv1 = new(512), uv2 = new(512);
        private readonly List<Color> cols = new(512);
        private readonly List<int> tris = new(768);

        private readonly List<Vector3> surfVerts = new(128);
        private readonly List<Vector4> surfUv0 = new(128), surfUv1 = new(128), surfUv2 = new(128);
        private readonly List<int> surfTris = new(192);

        private readonly List<Vector3> lifeVerts = new(512);
        private readonly List<Vector4> lifeUv0 = new(512), lifeUv1 = new(512);
        private readonly List<Color> lifeCols = new(512);
        private readonly List<int> lifeTris = new(768);

        private long terrainRevision = long.MinValue;
        private long liquidRevision = long.MinValue;

        internal UnderwaterLifeView(Transform parent, WorldGrid grid, GridCoordinates mapping,
            ILiquidQuery liquid, WorldSiteArtSO art, IReadOnlyList<ResourceSiteView> resourceSites = null)
        {
            this.grid = grid;
            this.mapping = mapping;
            this.liquid = liquid;
            this.art = art;
            this.resourceSites = resourceSites;
            pixelsPerCell = art.NativePixelsPerCell > 0 ? art.NativePixelsPerCell : 64f;

            var atlas = Resources.Load<Texture2D>("AquaticScenery");
            var sceneryShader = Resources.Load<Shader>("UnderwaterScenery");
            var lifeShader = Resources.Load<Shader>("UnderwaterAmbientLife");

            if (atlas && sceneryShader)
            {
                sceneryMaterial = new Material(sceneryShader) { name = "Aquatic scenery flora", mainTexture = atlas };
                sceneryMaterial.SetMatrix(SceneryCellToWorldId, mapping.CellToWorld);
                sceneryMaterial.SetFloat(SceneryPixelsId, pixelsPerCell);

                seabedRoot = new GameObject("Underwater seabed flora", typeof(MeshFilter), typeof(MeshRenderer)) { layer = parent.gameObject.layer };
                seabedRoot.transform.SetParent(parent, false);
                seabedMesh = new Mesh { name = "Underwater seabed mesh", indexFormat = IndexFormat.UInt32 };
                seabedRoot.GetComponent<MeshFilter>().sharedMesh = seabedMesh;
                seabedRenderer = seabedRoot.GetComponent<MeshRenderer>();
                seabedRenderer.sharedMaterial = sceneryMaterial;
                // Render crisply inside the water body (just above water fill 12, below surface ripples 13 & lily pads 14)
                // with dedicated underwater teal tint & strict water-surface clipping so aquatic flora stays vivid and legible!
                seabedRenderer.sortingOrder = 13;
                seabedRenderer.shadowCastingMode = ShadowCastingMode.Off;
                seabedRenderer.receiveShadows = false;

                surfaceRoot = new GameObject("Water surface lily pads", typeof(MeshFilter), typeof(MeshRenderer)) { layer = parent.gameObject.layer };
                surfaceRoot.transform.SetParent(parent, false);
                surfaceMesh = new Mesh { name = "Water surface floaters mesh", indexFormat = IndexFormat.UInt32 };
                surfaceRoot.GetComponent<MeshFilter>().sharedMesh = surfaceMesh;
                surfaceRenderer = surfaceRoot.GetComponent<MeshRenderer>();
                surfaceRenderer.sharedMaterial = sceneryMaterial;
                surfaceRenderer.sortingOrder = 14;
                surfaceRenderer.shadowCastingMode = ShadowCastingMode.Off;
                surfaceRenderer.receiveShadows = false;
            }

            if (lifeShader)
            {
                lifeMaterial = new Material(lifeShader) { name = "Underwater ambient life" };
                lifeMaterial.SetMatrix(LifeCellToWorldId, mapping.CellToWorld);
                lifeRoot = new GameObject("Underwater ambient life", typeof(MeshFilter), typeof(MeshRenderer)) { layer = parent.gameObject.layer };
                lifeRoot.transform.SetParent(parent, false);
                lifeMesh = new Mesh { name = "Underwater life quads", indexFormat = IndexFormat.UInt32 };
                lifeRoot.GetComponent<MeshFilter>().sharedMesh = lifeMesh;
                lifeRenderer = lifeRoot.GetComponent<MeshRenderer>();
                lifeRenderer.sharedMaterial = lifeMaterial;
                lifeRenderer.sortingOrder = 13;
                lifeRenderer.shadowCastingMode = ShadowCastingMode.Off;
                lifeRenderer.receiveShadows = false;
            }

            Rebuild();
        }

        internal void Show(float daylight, float precipitationIntensity, bool visible)
        {
            if (liquid == null) return;
            if (terrainRevision != grid.TerrainRevision || liquidRevision != liquid.Revision)
                Rebuild();

            if (seabedRenderer) seabedRenderer.enabled = visible && verts.Count > 0;
            if (surfaceRenderer) surfaceRenderer.enabled = visible && surfVerts.Count > 0;
            if (lifeRenderer)
            {
                bool active = visible && lifeVerts.Count > 0;
                lifeRenderer.enabled = active;
                if (active)
                {
                    float clearWx = Mathf.Clamp01(1f - precipitationIntensity * 2.2f);
                    lifeMaterial.SetVector(LifeStateId, new Vector4(Mathf.Clamp01(daylight), clearWx, pixelsPerCell, 0f));
                }
            }
        }

        private float ColumnWaterHeight(int x, int floorY, out int topY, out bool isCave)
        {
            topY = floorY;
            isCave = true;
            float total = 0f;
            for (int y = floorY; y < grid.Height; y++)
            {
                var c = new CellCoord(x, y);
                if (!grid.TryGetCell(c, out var data) || data.Area == CellArea.Blocked) break;
                float d = liquid.DepthAt(c);
                if (d <= 0.04f) break;
                total += Mathf.Clamp01(d);
                topY = y;
                if (data.Area == CellArea.Exterior) isCave = false;
                if (d < 0.92f) break;
            }
            return total;
        }

        private bool IsResourceSite(int x, int y)
        {
            if (resourceSites == null) return false;
            for (int i = 0; i < resourceSites.Count; i++)
            {
                var sc = resourceSites[i].Cell;
                if (sc.X == x && (sc.Y == y || sc.Y + 1 == y)) return true;
            }
            return false;
        }

        private void Rebuild()
        {
            terrainRevision = grid.TerrainRevision;
            liquidRevision = liquid?.Revision ?? 0;

            verts.Clear(); uv0.Clear(); uv1.Clear(); uv2.Clear(); cols.Clear(); tris.Clear();
            surfVerts.Clear(); surfUv0.Clear(); surfUv1.Clear(); surfUv2.Clear(); surfTris.Clear();
            lifeVerts.Clear(); lifeUv0.Clear(); lifeUv1.Clear(); lifeCols.Clear(); lifeTris.Clear();

            if (liquid == null || !seabedMesh) return;

            var toLocal = seabedRoot.transform.worldToLocalMatrix * mapping.CellToWorld;
            float px = 1f / pixelsPerCell;
            float aspect = mapping.CellWidth / mapping.CellHeight;
            float waterOffset = art.FloorWalkOffset * aspect;
            int width = grid.Width;
            int height = grid.Height;

            // Scan row by row so multi-level ponds & underground cave lakes BOTH get rich aquatic flora!
            for (int y = 1; y < height - 1; y++)
            {
                int x = 1;
                while (x < width - 1)
                {
                    if (!IsSubmergedSeabed(x, y, out float d0, out int top0, out bool cave0))
                    {
                        x++;
                        continue;
                    }

                    // Walk maximal contiguous flat submerged seabed run of matching cave/exterior type!
                    int runStart = x;
                    int runEnd = x;
                    while (runEnd + 1 < width - 1 &&
                           IsSubmergedSeabed(runEnd + 1, y, out _, out _, out bool caveNext) &&
                           caveNext == cave0)
                    {
                        runEnd++;
                    }

                    // 1. Place grid-aligned 1x1 and 2x1 seabed flora strictly inside [runStart..runEnd]
                    int cursor = runStart;
                    int lastKind = -1;
                    while (cursor <= runEnd)
                    {
                        int rem = runEnd - cursor + 1;
                        float hCur = ColumnWaterHeight(cursor, y, out int topCur, out _);
                        uint hash = Hash(cursor, y, 31u);
                        float roll = (hash & 1023u) / 1024f;

                        // Natural underwater spacing (~74% coverage so seabed feels lush yet organic)
                        if (roll > 0.76f)
                        {
                            cursor++;
                            lastKind = -1;
                            continue;
                        }

                        bool flip = ((hash >> 20) & 1u) != 0u;
                        float phase = ((hash >> 10) & 1023u) / 1024f;

                        // Prefer 2x1 wide beds when 2 flat submerged columns are available and deep enough
                        float hNext = rem >= 2 ? ColumnWaterHeight(cursor + 1, y, out _, out _) : 0f;
                        bool canTwo = rem >= 2 && hNext >= 0.40f && hCur >= 0.40f;
                        AtlasEntry chosen;
                        int kindId;

                        if (cave0)
                        {
                            if (canTwo && ((hash >> 14) % 100u) < 62u && lastKind != 10)
                            {
                                chosen = CaveGlowBed2; kindId = 10;
                            }
                            else if (hCur >= CaveKelp1.MinWaterDepth && ((hash >> 14) % 100u) < 78u && lastKind != 11)
                            {
                                chosen = CaveKelp1; kindId = 11;
                            }
                            else
                            {
                                chosen = Pebbles1; kindId = 12;
                            }
                        }
                        else
                        {
                            uint pick = (hash >> 14) % 100u;
                            if (canTwo && pick < 68u)
                            {
                                if (hCur >= KelpBed2.MinWaterDepth && hNext >= KelpBed2.MinWaterDepth && (pick < 40u || lastKind == 2))
                                {
                                    chosen = KelpBed2; kindId = 1;
                                }
                                else if (lastKind != 2)
                                {
                                    chosen = Driftwood2; kindId = 2;
                                }
                                else
                                {
                                    chosen = Pebbles1; kindId = 3;
                                }
                            }
                            else
                            {
                                if (hCur >= KelpTall.MinWaterDepth && pick < 78u && lastKind != 4)
                                {
                                    chosen = KelpTall; kindId = 4;
                                }
                                else if (hCur >= KelpShort.MinWaterDepth && pick < 92u && lastKind != 5)
                                {
                                    chosen = KelpShort; kindId = 5;
                                }
                                else
                                {
                                    chosen = Pebbles1; kindId = 3;
                                }
                            }
                        }

                        float spanMinH = chosen.SpanCells >= 2 ? Mathf.Min(hCur, hNext) : hCur;
                        float waterSurfaceY = y + spanMinH + waterOffset - 2f * px;
                        AddSceneryQuad(verts, uv0, uv1, uv2, tris, toLocal,
                            cursor, y + waterOffset - px, chosen, flip, phase, submergeTint: cave0 ? 0.30f : 0.44f, waterSurfaceY: waterSurfaceY);

                        // Spawn subtle rising air bubbles above kelp / driftwood / cave glow beds!
                        if (lifeMesh && chosen.SwayPixels > 0.5f && spanMinH >= 0.42f && ((hash >> 22) % 2u) == 0u)
                        {
                            float bx = cursor + chosen.SpanCells * 0.5f + (flip ? -0.18f : 0.18f);
                            float bFloor = y + waterOffset + 0.16f;
                            float rise = Mathf.Max(0.22f, spanMinH - 0.24f);
                            AddLifeQuad(toLocal, new Vector2(bx, bFloor), 3f * px, 3f * px,
                                1f, phase, 0f, rise, cave0 ? 1f : 0f, Color.white);
                        }

                        lastKind = kindId;
                        cursor += chosen.SpanCells;
                    }

                    // 2. Populate bounded underwater minnow schools & daytime sunbeams inside this lake run!
                    int runLen = runEnd - runStart + 1;
                    if (lifeMesh && runLen >= 2)
                    {
                        float minH = 999f;
                        for (int rx = runStart; rx <= runEnd; rx++)
                            minH = Mathf.Min(minH, ColumnWaterHeight(rx, y, out _, out _));

                        // Tiny school of 2-4 pixel minnows swimming strictly inside [runStart + 0.35 .. runEnd + 0.65]
                        if (minH >= 0.40f)
                        {
                            int schoolCount = Mathf.Min(4, 2 + runLen / 3);
                            float swimSpan = Mathf.Max(0.4f, runLen - 0.85f);
                            float swimCenterX = (runStart + runEnd + 1) * 0.5f;
                            var pal = cave0 ? CaveMinnowColors : SurfaceMinnowColors;
                            for (int m = 0; m < schoolCount; m++)
                            {
                                uint mh = Hash(runStart + m * 7, y, 97u);
                                float mSeed = (mh & 1023u) / 1024f;
                                float depthFrac = 0.28f + 0.44f * ((m + 0.5f) / schoolCount);
                                float my = y + waterOffset + Mathf.Clamp(minH * depthFrac, 0.15f, minH - 0.14f);
                                Color mCol = pal[(int)((mh >> 12) % (uint)pal.Length)];
                                AddLifeQuad(toLocal, new Vector2(swimCenterX, my), 5f * px, 3f * px,
                                    0f, mSeed, swimSpan * (0.68f + 0.26f * (m % 2)), Mathf.Max(0.12f, minH - 0.28f),
                                    cave0 ? 1f : 0f, mCol);
                            }
                        }

                        // Soft daytime underwater sunbeam shafts on exterior surface lakes!
                        if (!cave0 && minH >= 0.42f)
                        {
                            for (int sx = runStart + 1; sx <= runEnd - 1; sx += 3)
                            {
                                float sh = ColumnWaterHeight(sx, y, out _, out _);
                                if (sh < 0.42f) continue;
                                uint bh = Hash(sx, y, 149u);
                                float bSeed = (bh & 1023u) / 1024f;
                                AddLifeQuad(toLocal, new Vector2(sx + 0.5f, y + waterOffset + sh * 0.5f), 1.4f, sh,
                                    2f, bSeed, 0f, sh, 0f, Color.white);
                            }
                        }
                    }

                    // 3. Place floating 2x1 lily pads & lotus blossoms FLUSH ON calm exterior lake surfaces!
                    if (!cave0 && surfaceMesh && runLen >= 2)
                    {
                        int lx = runStart;
                        while (lx + 1 <= runEnd)
                        {
                            float hA = ColumnWaterHeight(lx, y, out int topA, out bool cA);
                            float hB = ColumnWaterHeight(lx + 1, y, out int topB, out bool cB);
                            float surfA = y + hA + waterOffset;
                            float surfB = y + hB + waterOffset;
                            bool openSky = !cA && !cB &&
                                (!grid.TryGetCell(new CellCoord(lx, topA + 1), out var upA) || upA.Area == CellArea.Exterior) &&
                                (!grid.TryGetCell(new CellCoord(lx + 1, topB + 1), out var upB) || upB.Area == CellArea.Exterior);

                            uint lh = Hash(lx, y, 211u);
                            if (openSky && hA >= 0.35f && hB >= 0.35f && Mathf.Abs(surfA - surfB) <= 0.14f &&
                                ((lh & 1023u) / 1024f) < 0.46f)
                            {
                                bool flip = ((lh >> 16) & 1u) != 0u;
                                float phase = ((lh >> 8) & 255u) / 256f;
                                // Sit 3px recessed into the rendered water surface so lily pads rest flush ON the water!
                                float surfY = Mathf.Min(surfA, surfB) - 3f * px;
                                AddSceneryQuad(surfVerts, surfUv0, surfUv1, surfUv2, surfTris, toLocal,
                                    lx, surfY, LilyPads2, flip, phase, submergeTint: 0f, waterSurfaceY: surfY + 2f);
                                lx += 3; // leave natural open water gap between lily pad clusters
                            }
                            else
                            {
                                lx++;
                            }
                        }
                    }

                    x = runEnd + 1;
                }
            }

            UploadScenery(seabedMesh, verts, uv0, uv1, uv2, tris);
            UploadScenery(surfaceMesh, surfVerts, surfUv0, surfUv1, surfUv2, surfTris);
            if (lifeMesh)
            {
                lifeMesh.Clear();
                if (lifeVerts.Count > 0)
                {
                    lifeMesh.SetVertices(lifeVerts);
                    lifeMesh.SetUVs(0, lifeUv0);
                    lifeMesh.SetUVs(1, lifeUv1);
                    lifeMesh.SetColors(lifeCols);
                    lifeMesh.SetTriangles(lifeTris, 0);
                    lifeMesh.RecalculateBounds();
                }
            }
        }

        private bool IsSubmergedSeabed(int x, int y, out float depth, out int topY, out bool isCave)
        {
            depth = 0f; topY = y; isCave = true;
            var cell = new CellCoord(x, y);
            if (!grid.TryGetCell(cell, out var cur) || cur.Area == CellArea.Blocked) return false;
            if (!grid.TryGetCell(new CellCoord(x, y - 1), out var below) || below.Area != CellArea.Blocked) return false;
            if (grid.GetPlacements(cell).Count != 0) return false;
            if (IsResourceSite(x, y)) return false;
            depth = liquid.DepthAt(cell);
            if (depth <= 0.30f) return false;
            ColumnWaterHeight(x, y, out topY, out isCave);
            return true;
        }

        private static void AddSceneryQuad(List<Vector3> v, List<Vector4> u0, List<Vector4> u1, List<Vector4> u2, List<int> idx,
            Matrix4x4 toLocal, float leftX, float bottomY, in AtlasEntry entry, bool flip, float phase, float submergeTint, float waterSurfaceY)
        {
            float w = entry.SpanCells;
            float h = 1f;
            float z = entry.IsFloater ? -.04f : .01f;
            int b = v.Count;
            v.Add(toLocal.MultiplyPoint3x4(new Vector3(leftX, bottomY, z)));
            v.Add(toLocal.MultiplyPoint3x4(new Vector3(leftX + w, bottomY, z)));
            v.Add(toLocal.MultiplyPoint3x4(new Vector3(leftX + w, bottomY + h, z)));
            v.Add(toLocal.MultiplyPoint3x4(new Vector3(leftX, bottomY + h, z)));

            float ua = flip ? entry.U1 : entry.U0;
            float ub = flip ? entry.U0 : entry.U1;
            u0.Add(new Vector4(ua, entry.V0, 0f, 0f));
            u0.Add(new Vector4(ub, entry.V0, 1f, 0f));
            u0.Add(new Vector4(ub, entry.V1, 1f, 1f));
            u0.Add(new Vector4(ua, entry.V1, 0f, 1f));

            float signedSway = entry.SwayPixels * (flip ? -1f : 1f);
            var data1 = new Vector4(entry.U0, entry.U1, signedSway, phase);
            var data2 = new Vector4(entry.GlowStrength, entry.IsFloater ? 1f : 0f, submergeTint, waterSurfaceY);
            for (int i = 0; i < 4; i++) { u1.Add(data1); u2.Add(data2); }

            idx.Add(b); idx.Add(b + 1); idx.Add(b + 2);
            idx.Add(b); idx.Add(b + 2); idx.Add(b + 3);
        }

        private void AddLifeQuad(Matrix4x4 toLocal, Vector2 center, float w, float h,
            float kind, float seed, float travelSpan, float riseSpan, float isCave, Color color)
        {
            int b = lifeVerts.Count;
            float hx = w * 0.5f, hy = h * 0.5f;
            const float z = .02f;
            lifeVerts.Add(toLocal.MultiplyPoint3x4(new Vector3(center.x - hx, center.y - hy, z)));
            lifeVerts.Add(toLocal.MultiplyPoint3x4(new Vector3(center.x + hx, center.y - hy, z)));
            lifeVerts.Add(toLocal.MultiplyPoint3x4(new Vector3(center.x + hx, center.y + hy, z)));
            lifeVerts.Add(toLocal.MultiplyPoint3x4(new Vector3(center.x - hx, center.y + hy, z)));

            lifeUv0.Add(new Vector4(0f, 0f, kind, seed));
            lifeUv0.Add(new Vector4(1f, 0f, kind, seed));
            lifeUv0.Add(new Vector4(1f, 1f, kind, seed));
            lifeUv0.Add(new Vector4(0f, 1f, kind, seed));

            var d1 = new Vector4(travelSpan, riseSpan, isCave, 0f);
            for (int i = 0; i < 4; i++) { lifeUv1.Add(d1); lifeCols.Add(color); }

            lifeTris.Add(b); lifeTris.Add(b + 1); lifeTris.Add(b + 2);
            lifeTris.Add(b); lifeTris.Add(b + 2); lifeTris.Add(b + 3);
        }

        private static void UploadScenery(Mesh mesh, List<Vector3> v, List<Vector4> u0, List<Vector4> u1, List<Vector4> u2, List<int> idx)
        {
            if (!mesh) return;
            mesh.Clear();
            if (v.Count == 0) return;
            mesh.SetVertices(v);
            mesh.SetUVs(0, u0);
            mesh.SetUVs(1, u1);
            mesh.SetUVs(2, u2);
            mesh.SetTriangles(idx, 0);
            mesh.RecalculateBounds();
        }

        private static uint Hash(int x, int y, uint salt)
        {
            uint h = unchecked((uint)(x * 73856093 ^ y * 19349663) ^ (salt * 2654435761u));
            h ^= h >> 13;
            h *= 1274126177u;
            h ^= h >> 16;
            return h;
        }

        public void Dispose()
        {
            if (seabedRoot) UnityEngine.Object.Destroy(seabedRoot);
            if (seabedMesh) UnityEngine.Object.Destroy(seabedMesh);
            if (surfaceRoot) UnityEngine.Object.Destroy(surfaceRoot);
            if (surfaceMesh) UnityEngine.Object.Destroy(surfaceMesh);
            if (sceneryMaterial) UnityEngine.Object.Destroy(sceneryMaterial);
            if (lifeRoot) UnityEngine.Object.Destroy(lifeRoot);
            if (lifeMesh) UnityEngine.Object.Destroy(lifeMesh);
            if (lifeMaterial) UnityEngine.Object.Destroy(lifeMaterial);
        }
    }
}
