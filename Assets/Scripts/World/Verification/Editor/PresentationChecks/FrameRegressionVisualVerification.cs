#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Calendar;
using DungeonStory.World.Content;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // Offline Editor verification: the reference rebuilds every obstruction from geometry.
    public static class FrameRegressionVisualVerification
    {
        public static void RunSurface(string output) => SurfaceDetailView.VerifySparseCells(output);

        public static void RunItemBuffers(string output)
        {
            var root = new GameObject("item-buffer-contract");
            try
            {
                using var batch = new ItemSpriteBatch(root.transform);
                int capacity = 0;
                foreach (int quads in new[] { 16, 1, 12, 0, 8 })
                {
                    batch.Begin();
                    var color = new Color32(31, 87, 143, 211);
                    for (int i = 0; i < quads; i++)
                        batch.AddQuad(new Vector2(10 + i, 20), Vector2.right * .25f, Vector2.up * .5f,
                            .15f, color, Matrix4x4.identity, new Vector4(18, 19, 21, 22));
                    batch.End();
                    var filter = root.GetComponentInChildren<MeshFilter>(true);
                    var mesh = filter.sharedMesh;
                    if (capacity == 0) capacity = mesh.vertexCount;
                    Require(mesh.vertexCount == capacity, "item buffer must retain capacity across shrinking cargo counts");
                    Require(filter.GetComponent<MeshRenderer>().enabled == (quads > 0), "empty item range must not draw stale cargo");
                    if (quads == 0) continue;
                    var range = mesh.GetSubMesh(0);
                    Require(range.indexCount == quads * 6 && range.vertexCount == quads * 4, "only current item quads may be submitted");
                    Require(mesh.colors32[0].Equals(color), "item vertex color must retain the pixel palette");
                    Require(mesh.vertices[0] == new Vector3(9.75f, 19.5f, .15f), "item position and depth must remain unchanged");
                    var clip = new List<Vector4>(); mesh.GetUVs(1, clip);
                    Require(clip[0] == new Vector4(1.5f, 2.5f, -.5f, -1.5f), "stairway clipping windows must retain all four distances");
                    Require(mesh.bounds.min.x >= 9.75f && mesh.bounds.max.x <= 10 + quads, "bounds must exclude unused vertex capacity");
                }
                File.WriteAllText(output, "PASS retained native capacity, changing draw range, empty cargo, palette/UV clipping, depth and active bounds.\n");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        public static void RunSliced(string output)
        {
            const int width = 96, height = 64;
            var cells = new CellData[width * height];
            for (int i = 0; i < cells.Length; i++) cells[i] = new CellData(TerrainKind.Ground, CellArea.Exterior);
            var edges = new List<BoundaryEdit>();
            for (int y = 1; y < height; y++) for (int x = 0; x < width; x++)
                edges.Add(new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            var door = new BoundaryCoord(4, height - 1, BoundaryAxis.Vertical);
            edges.Add(new BoundaryEdit(door, new CellBoundary(BoundaryKind.OpenDoor)));
            var space = new WorldGridSimulation(width, height, cells, edges, Array.Empty<PlacementRequest>(), System.Array.Empty<DungeonStory.World.Environment.GasDefinition>());
            var calendar = new WorldCalendar(-100, 100);
            calendar.Configure(new CalendarDefinition(1440, 9, 0, 0, 100, new[] { new SeasonDefinition("slice", "Slice", 30, 20, 12) }));
            var art = WorldSiteArtSO.Resolve(Resources.Load<WorldSiteArtSO>("DungeonSiteArt")); // QA fixture palette
            using var sliced = new CelestialLightProjection(space.Grid, art);
            using var full = new CelestialLightProjection(space.Grid, art);
            sliced.Refresh(calendar.Read(), 1, true); full.Refresh(calendar.Read(), 1);
            var oldDirection = sliced.Direction; int oldRevision = sliced.Revision;
            calendar.Advance(37);
            sliced.Refresh(calendar.Read(), 1, true);
            Require(sliced.IsProjecting && sliced.Direction == oldDirection && sliced.Revision == oldRevision, "pending field must retain published direction and revision");
            Compare();
            var coveredFloor = new BoundaryCoord(8, 2, BoundaryAxis.Horizontal);
            Require(space.TryChangeBoundaries(new[] { new BoundaryEdit(coveredFloor, new CellBoundary(BoundaryKind.Open)) },
                out var coveredChange, out var coveredFailure), "covered change: " + coveredFailure);
            sliced.Invalidate(coveredChange); full.Invalidate(coveredChange);
            sliced.Refresh(calendar.Read(), 1, true);
            Require(sliced.IsProjecting && sliced.Direction == oldDirection && sliced.Revision == oldRevision,
                "covered geometry refresh keeps the published field while restarting the pending angle");
            Compare();
            Require(space.TryChangeBoundaries(new[] { new BoundaryEdit(door, new CellBoundary(BoundaryKind.ClosedDoor)) }, out var doorChange, out var failure), "door change: " + failure);
            sliced.Invalidate(doorChange); full.Invalidate(doorChange);
            // Door changes update the published field immediately while the new sun field is unfinished.
            var oldCalendar = new WorldCalendar(-100, 100);
            oldCalendar.Configure(new CalendarDefinition(1440, 9, 0, 0, 100, new[] { new SeasonDefinition("slice", "Slice", 30, 20, 12) }));
            full.Refresh(oldCalendar.Read(), 1); sliced.Refresh(calendar.Read(), 1, true);
            Require(sliced.IsProjecting && sliced.Direction == oldDirection, "door change preserves the in-flight angle"); Compare();
            int frames = 2;
            while (sliced.IsProjecting && frames++ < 100) sliced.Refresh(calendar.Read(), 1, true);
            Require(!sliced.IsProjecting && frames > 2 && frames < 100, "projection is bounded and completes across renders");
            full.Refresh(calendar.Read(), 1); Compare();
            calendar.Advance(37); sliced.Refresh(calendar.Read(), 1, true);
            Require(sliced.IsProjecting, "second angle starts another incremental field");
            var roof = new BoundaryCoord(2, height, BoundaryAxis.Horizontal);
            Require(space.TryChangeBoundaries(new[] { new BoundaryEdit(roof, new CellBoundary(BoundaryKind.Roof)) }, out var roofChange, out failure), "roof change: " + failure);
            sliced.Invalidate(roofChange); full.Invalidate(roofChange);
            sliced.Refresh(calendar.Read(), 1, true); full.Refresh(calendar.Read(), 1);
            Require(!sliced.IsProjecting, "changed geometry discards the old pending result"); Compare();
            calendar.Advance(37); sliced.Refresh(calendar.Read(), 1, true); calendar.Advance(37);
            for (int i = 0; i < 20; i++) sliced.Refresh(calendar.Read(), 1, true);
            full.Refresh(calendar.Read(), 1); Require(!sliced.IsProjecting, "newest angle catches up without restarting every partial frame"); Compare();
            File.WriteAllText(output, $"PASS sliced sunlight, atomic publication, immediate doors, topology cancellation, newer-angle catch-up; first completion renders={frames}\n");
            RunCoveredChanges(output + ".covered.txt");
            Run(output + ".reference.txt");

            void Compare()
            {
                Require(sliced.Direction == full.Direction, "published light basis must match its field");
                float density = art.NativePixelsPerCell;
                for (float a = -height - 1; a < width + height; a += 1 / density)
                    Require(Mathf.Abs(sliced.ObstructionAt(a) - full.ObstructionAt(a)) * density < .01f, "sliced field differs from complete projection");
            }
        }

        private static void RunCoveredChanges(string output)
        {
            const int width = 24, height = 16;
            var cells = new CellData[width * height];
            for (int i = 0; i < cells.Length; i++) cells[i] = new CellData(TerrainKind.Ground, CellArea.Exterior);
            var edge = new BoundaryCoord(1, 3, BoundaryAxis.Horizontal);
            var edges = new List<BoundaryEdit> { new BoundaryEdit(edge, new CellBoundary(BoundaryKind.Floor)) };
            for (int x = 0; x < width; x++)
                edges.Add(new BoundaryEdit(new BoundaryCoord(x, 12, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            var space = new WorldGridSimulation(width, height, cells, edges, Array.Empty<PlacementRequest>(),
                Array.Empty<DungeonStory.World.Environment.GasDefinition>());
            var calendar = new WorldCalendar(-100, 100);
            calendar.Configure(new CalendarDefinition(1440, 12, 0, 0, 100,
                new[] { new SeasonDefinition("covered", "Covered", 30, 20, 12) }));
            var art = WorldSiteArtSO.Resolve(Resources.Load<WorldSiteArtSO>("DungeonSiteArt"));
            using var sky = new CelestialLightProjection(space.Grid, art);
            sky.Refresh(calendar.Read(), 1, true);
            Check();
            int revision = sky.Revision;
            Edit(BoundaryKind.Open); Check();
            Require(sky.Revision == revision, "strictly covered removal must not upload a new sky field");
            Edit(BoundaryKind.Floor); Check();
            Require(sky.Revision == revision, "strictly covered addition must not upload a new sky field");
            Edit(BoundaryKind.Open);
            calendar.Advance(180);
            sky.Refresh(calendar.Read(), 1, true); Check();
            revision = sky.Revision;
            Edit(BoundaryKind.Floor); Check();
            Require(sky.Revision > revision, "geometry exposed at a new sun angle must publish immediately");
            revision = sky.Revision;
            Edit(BoundaryKind.Open); Check();
            Require(sky.Revision > revision, "removing exposed geometry repairs its published range immediately");
            foreach (var kind in new[] { BoundaryKind.Open, BoundaryKind.Roof })
            {
                Require(space.TryChangeBoundaries(new[] {
                    new BoundaryEdit(new BoundaryCoord(2, 12, BoundaryAxis.Horizontal), new CellBoundary(kind)),
                    new BoundaryEdit(new BoundaryCoord(14, 12, BoundaryAxis.Horizontal), new CellBoundary(kind))
                }, out var change, out var failure), "disjoint visible spans: " + failure);
                sky.Invalidate(change); sky.Refresh(calendar.Read(), 1, true); Check();
            }
            File.WriteAllText(output, "PASS covered addition/removal, no redundant publication, new-angle segment index, immediate exposed range repair, disjoint changed spans and independent per-anchor reference.\n");

            void Edit(BoundaryKind kind)
            {
                Require(space.TryChangeBoundaries(new[] { new BoundaryEdit(edge, new CellBoundary(kind)) },
                    out var change, out var failure), "covered geometry edit: " + failure);
                sky.Invalidate(change); sky.Refresh(calendar.Read(), 1, true);
            }
            void Check()
            {
                var expected = Reference(space.Grid, art, calendar.Read(), out float minimum, out float density);
                for (int i = 0; i < expected.Length; i++)
                    Require(Mathf.Abs(sky.ObstructionAt(minimum + (i + .5f) / density) - expected[i]) * density < .01f,
                        "covered geometry differs from independent complete projection");
            }
        }

        public static void Run(string output)
        {
            var art = WorldSiteArtSO.Resolve(Resources.Load<WorldSiteArtSO>("DungeonSiteArt")); // QA fixture palette
            const int width = 24, height = 16;
            var lines = new List<string>();
            int comparisons = 0;
            float worstPixels = 0;
            foreach (double hour in new[] { 6.0, 6.25, 7.0, 9.0, 12.0, 15.0, 17.75, 18.0, 21.0 })
            {
                var cells = new CellData[width * height];
                for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                    cells[y * width + x] = new CellData(TerrainKind.Ground,
                        y < 2 || x == 7 && y < 7 ? CellArea.Blocked : CellArea.Exterior,
                        isNaturalTerrain: y < 2 || x == 7 && y < 7);
                var door = new BoundaryCoord(12, 8, BoundaryAxis.Vertical);
                var edges = new List<BoundaryEdit> {
                    new BoundaryEdit(door, new CellBoundary(BoundaryKind.OpenDoor)),
                    new BoundaryEdit(new BoundaryCoord(4, 10, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)),
                    new BoundaryEdit(new BoundaryCoord(18, 5, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall))
                };
                // Stacked overlapping silhouettes exercise conservative block rejection. A narrow
                // shaft crosses partial 64-sample blocks at oblique angles as its floors are removed.
                foreach (int y in new[] { 4, 8, 12, 15 })
                    for (int x = 0; x < width; x++)
                        edges.Add(new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Horizontal),
                            new CellBoundary(y == 15 ? BoundaryKind.Roof : BoundaryKind.Floor)));
                var space = new WorldGridSimulation(width, height, cells, edges,
                    Array.Empty<PlacementRequest>(), System.Array.Empty<DungeonStory.World.Environment.GasDefinition>());
                var calendar = new WorldCalendar(-100, 100);
                calendar.Configure(new CalendarDefinition(1440, hour, 0, 0, 100,
                    new[] { new SeasonDefinition("verification", "Verification", 30, 20, 12) }));
                using var sky = new CelestialLightProjection(space.Grid, art);
                Check("initial-open");
                foreach (int y in new[] { 15, 12, 8, 4 })
                {
                    EditShaft(y, BoundaryKind.Open);
                    Check("shaft-open-" + y);
                    Check("shaft-open-cached-" + y);
                }
                foreach (int y in new[] { 4, 8, 12, 15 })
                {
                    EditShaft(y, y == 15 ? BoundaryKind.Roof : BoundaryKind.Floor);
                    Check("shaft-closed-" + y);
                }
                foreach (var kind in new[] { BoundaryKind.ClosedDoor, BoundaryKind.Wall, BoundaryKind.OpenDoor, BoundaryKind.Open })
                {
                    Require(space.TryChangeBoundaries(new[] { new BoundaryEdit(door, new CellBoundary(kind)) },
                        out var change, out var failure), "boundary mutation: " + failure);
                    sky.Invalidate(change);
                    Check("door-" + kind);
                }
                Require(space.TryExcavate(new CellCoord(7, 6), out var excavation, out var excavationFailure),
                    "excavation: " + excavationFailure);
                sky.Invalidate(excavation);
                Check("excavated");
                calendar.Advance(37);
                Check("angle-after-excavation");

                void EditShaft(int y, BoundaryKind kind)
                {
                    Require(space.TryChangeBoundaries(new[] {
                        new BoundaryEdit(new BoundaryCoord(10, y, BoundaryAxis.Horizontal), new CellBoundary(kind))
                    }, out var change, out var failure), "shaft mutation: " + failure);
                    sky.Invalidate(change);
                }

                void Check(string scenario)
                {
                    var reading = calendar.Read();
                    sky.Refresh(reading, 1);
                    var reference = Reference(space.Grid, art, reading, out float minimum, out float density);
                    float maximum = 0;
                    for (int i = 0; i < reference.Length; i++)
                    {
                        float actual = sky.ObstructionAt(minimum + (i + .5f) / density);
                        float expected = reference[i];
                        Require((actual == -10000) == (expected == -10000),
                            $"obstruction coverage hour={hour} case={scenario} index={i}");
                        float error = Mathf.Abs(actual - expected) * density;
                        maximum = Mathf.Max(maximum, error);
                        Require(float.IsFinite(error) && error < .01f,
                            $"projection error {error:R} source pixels hour={hour} case={scenario} index={i}");
                    }
                    comparisons += reference.Length;
                    worstPixels = Mathf.Max(worstPixels, maximum);
                    lines.Add($"hour={hour:R} case={scenario} anchors={reference.Length} maxSourcePixelError={maximum:R}");
                }
            }
            lines.Insert(0, $"PASS comparisons={comparisons} maxSourcePixelError={worstPixels:R}");
            string parent = Path.GetDirectoryName(Path.GetFullPath(output));
            Directory.CreateDirectory(parent);
            File.WriteAllLines(output, lines);
        }

        private static float[] Reference(Spatial.Grid grid, WorldSiteArtSO art, CalendarReading clock,
            out float minimum, out float density)
        {
            // Independent pre-optimization algorithm: full geometry and per-anchor interpolation,
            // without the implementation's fixed/door caches or incremental linear depth formula.
            density = art.NativePixelsPerCell > 0 ? art.NativePixelsPerCell : art.Hallway.sprite.pixelsPerUnit;
            minimum = -grid.Height - 1;
            int count = Mathf.CeilToInt((grid.Width - 2 * minimum) * density) + 1;
            int textureWidth = Math.Min(count, Math.Min(4096, SystemInfo.maxTextureSize));
            var result = new float[textureWidth * ((count + textureWidth - 1) / textureWidth)];
            Array.Fill(result, -10000);
            float hour = clock.Hour + clock.MinuteOfHour / 60f;
            float sunrise = 12 - clock.DaylightHours * .5f, sunset = 12 + clock.DaylightHours * .5f;
            float phase = hour >= sunrise && hour < sunset ? (hour - sunrise) / clock.DaylightHours
                : Mathf.Repeat(hour - sunset, 24) / (24 - clock.DaylightHours);
            float angle = Mathf.Round(phase * Mathf.PI * 2048) / 2048;
            var direction = new Vector2(Mathf.Cos(angle), Mathf.Max(0, Mathf.Sin(angle))).normalized;
            var across = new Vector2(direction.y, -direction.x);
            var edges = new List<Vector4>();
            for (int y = 0; y <= grid.Height; y++) for (int x = 0; x < grid.Width; x++)
                if (grid.GetBoundary(new BoundaryCoord(x, y, BoundaryAxis.Horizontal)).IsSolid)
                    edges.Add(new Vector4(x, y, x + 1, y));
            for (int x = 0; x <= grid.Width; x++) for (int y = 0; y < grid.Height; y++)
                if (grid.GetBoundary(new BoundaryCoord(x, y, BoundaryAxis.Vertical)).IsSolid)
                    edges.Add(new Vector4(x, y, x, y + 1));
            for (int y = 0; y < grid.Height; y++) for (int x = 0; x < grid.Width; x++)
            {
                if (!Blocked(x, y)) continue;
                if (!Blocked(x, y + 1)) edges.Add(new Vector4(x, y + 1, x + 1, y + 1));
                if (!Blocked(x - 1, y)) edges.Add(new Vector4(x, y, x, y + 1));
                if (!Blocked(x + 1, y)) edges.Add(new Vector4(x + 1, y, x + 1, y + 1));
            }
            foreach (var edge in edges)
            {
                var start = new Vector2(edge.x, edge.y); var end = new Vector2(edge.z, edge.w);
                float a = Vector2.Dot(across, start), b = Vector2.Dot(across, end);
                if (Mathf.Abs(b - a) < .000001f) continue;
                float startDepth = Vector2.Dot(direction, start), endDepth = Vector2.Dot(direction, end);
                int first = Math.Max(0, Mathf.CeilToInt((Mathf.Min(a, b) - minimum) * density - .5f));
                int last = Math.Min(result.Length - 1, Mathf.FloorToInt((Mathf.Max(a, b) - minimum) * density - .5f));
                for (int i = first; i <= last; i++)
                {
                    float anchor = minimum + (i + .5f) / density;
                    float depth = Mathf.LerpUnclamped(startDepth, endDepth, (anchor - a) / (b - a));
                    result[i] = Math.Max(result[i], depth);
                }
            }
            return result;
            bool Blocked(int x, int y) => grid.TryGetCell(new CellCoord(x, y), out var cell) && cell.Area == CellArea.Blocked;
        }

        public static void VerifyContactShadows(string output)
        {
            var parent = new GameObject("Contact shadow regression");
            using var batch = new ContactShadowBatch(parent.transform,"Contact shadow regression mesh");
            try
            {
                var edge = new[] {
                    new Vector2(-.5f,-.25f),new Vector2(-.375f,-.25f),new Vector2(-.375f,-.5f),new Vector2(.375f,-.5f),
                    new Vector2(.375f,-.25f),new Vector2(.5f,-.25f),new Vector2(.5f,.25f),new Vector2(.375f,.25f),
                    new Vector2(.375f,.5f),new Vector2(-.375f,.5f),new Vector2(-.375f,.25f),new Vector2(-.5f,.25f) };
                var identity = Matrix4x4.identity;
                var transformed = Matrix4x4.TRS(new Vector3(3,-2,.5f),Quaternion.Euler(0,0,17),new Vector3(1.5f,.75f,1));
                var a = (identity,new Vector2(2,4),new Vector2(.6f,.2f),(byte)100);
                var b = (identity,new Vector2(-3,1),new Vector2(.8f,.3f),(byte)170);
                float maxSourcePixelError=0;
                Check(a,b); Check(a,b); // Cold and retained geometry.
                Check((identity,a.Item2,a.Item3,(byte)200),b); // Opacity only.
                Check(b,a); Check(a); Check(); Check(a,b); // Reorder, removal, hide and re-add.
                Check((transformed,a.Item2,a.Item3,a.Item4),b);
                Check((transformed,a.Item2+Vector2.right*.03125f,a.Item3,a.Item4),b);
                Check((identity,a.Item2,a.Item3*1.25f,a.Item4),b);
                Check((identity,a.Item2,Vector2.zero,a.Item4),b,(identity,a.Item2,a.Item3,(byte)0));
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
                File.WriteAllText(output,"PASS contact shadow colors/triangles exact; native/managed vertices and bounds differ by less than 1/128 of a source pixel. Covers unchanged inputs, opacity, order, count, removal/re-add, mapping, movement and skipped inputs.\nmaxSourcePixelError="+maxSourcePixelError+"\n");

                void Check(params (Matrix4x4 mapping,Vector2 foot,Vector2 size,byte opacity)[] input)
                {
                    batch.Begin();
                    var expected = new List<Vector3>(); var colors = new List<Color32>(); var triangles = new List<int>();
                    Color source = new Color32(28,24,32,255);
                    Color32 ink = QualitySettings.activeColorSpace==ColorSpace.Linear ? (Color32)source.linear : (Color32)source;
                    var min = Vector3.positiveInfinity; var max = Vector3.negativeInfinity;
                    foreach (var shadow in input)
                    {
                        batch.Add(shadow.mapping,shadow.foot,shadow.size,shadow.opacity);
                        if (shadow.size.x<=0 || shadow.size.y<=0 || shadow.opacity==0) continue;
                        int start = expected.Count;
                        Add(Vector2.zero);
                        foreach (var offset in edge) Add(Vector2.Scale(offset,shadow.size));
                        for (int i=0;i<12;i++) { triangles.Add(start);triangles.Add(start+i+1);triangles.Add(start+(i+1)%12+1); }
                        void Add(Vector2 offset)
                        {
                            var point = shadow.mapping.MultiplyPoint3x4(new Vector3(shadow.foot.x+offset.x,shadow.foot.y+offset.y,.09f));
                            expected.Add(point);var color=ink;color.a=shadow.opacity;colors.Add(color);
                            min=Vector3.Min(min,point);max=Vector3.Max(max,point);
                        }
                    }
                    batch.End();
                    var renderer = parent.GetComponentInChildren<MeshRenderer>();
                    Require(renderer.enabled==(expected.Count>0),"contact shadow visibility");
                    if (expected.Count==0) return;
                    var mesh = parent.GetComponentInChildren<MeshFilter>().sharedMesh;
                    var actual = mesh.vertices;var actualColors=mesh.colors32;var actualTriangles=mesh.GetTriangles(0);
                    Require(mesh.GetSubMesh(0).vertexCount==expected.Count && actualTriangles.Length==triangles.Count,"contact shadow active counts");
                    for (int i=0;i<expected.Count;i++)
                    {
                        Near(actual[i],expected[i],"vertex "+i);
                        Require(actualColors[i].Equals(colors[i]),"contact shadow exact color "+i);
                    }
                    for (int i=0;i<triangles.Count;i++) Require(actualTriangles[i]==triangles[i],"contact shadow triangle "+i);
                    var bounds = new Bounds((min+max)*.5f,max-min);
                    Near(mesh.bounds.center,bounds.center,"bounds center");
                    Near(mesh.bounds.size,bounds.size,"bounds size");
                    Require(mesh.GetSubMesh(0).bounds.Equals(mesh.bounds),"contact shadow submesh bounds");
                    void Near(Vector3 actualPoint,Vector3 expectedPoint,string label)
                    {
                        // Mono and Burst round intermediate float expressions differently.
                        // Bound that difference in authored pixels, never a visible pixel.
                        float error=(actualPoint-expectedPoint).magnitude*128;
                        maxSourcePixelError=Mathf.Max(maxSourcePixelError,error);
                        Require(error<=1f/128,"contact shadow "+label+" pixel error="+error);
                    }
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(parent); }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
#endif
