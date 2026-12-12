using System.Collections.Generic;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Intelligence;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridCampaignChart
    {
        private static readonly Color32 Land = new(65, 89, 75, 255), Shade = new(39, 63, 60, 255),
            Ridge = new(109, 132, 108, 255), Peak = new(161, 173, 141, 255),
            LightStone = new(104, 115, 102, 255), Ink = new(27, 45, 46, 255),
            Gold = new(232, 192, 117, 255), Water = new(80, 137, 146, 255),
            Mint = new(132, 225, 185, 255), Red = new(233, 139, 110, 255), Cream = new(242, 226, 182, 255);
        private static readonly Vector2[] HexCorners = CreateHexCorners();

        private readonly VisualElement element;
        private ExpeditionMap campaign;
        private HexWorld previewRegion;
        private bool Knows(HexCoord cell) => previewRegion != null || knowledge.IsKnown(cell);
        private IReadOnlyList<TravelPartyView> patrons;
        private bool hadPatrons;
        private FortDefinition fort;
        private IKnowledgeQuery knowledge;
        private long knowledgeRevision = -1, partyRevision = -1;
        private double checkedPartySecond = double.NaN;
        private int stalePartyCount;
        private ExpeditionPhase? lastPhase;
        private IReadOnlyList<HexCoord> selectedRoute;
        private HexCoord? selectedCell, routeOrigin;
        private readonly List<Vertex> fogVertices = new();
        private readonly List<ushort> fogIndices = new();
        private readonly List<Rect> revealedAreas = new();
        private bool drawingLandscape;
        private Painter2D pen;
        private float width, height;

        internal GridCampaignChart(VisualElement element)
        {
            this.element = element;
            element.generateVisualContent += Draw;
        }

        internal void Set(ExpeditionMap current, FortDefinition target, IKnowledgeQuery archive, IReadOnlyList<TravelPartyView> patronParties, HexCoord? cell = null, HexCoord? previewOrigin = null)
        {
            previewRegion = null;
            bool patronMotion = hadPatrons || patronParties.Count > 0;
            patrons = patronParties;
            hadPatrons = patronParties.Count > 0;
            var phase = current.Phase;
            bool partiesChanged = archive != knowledge || archive.PartyRevision != partyRevision;
            bool freshnessChanged = false;
            var sightings = archive.KnownParties;
            double second = System.Math.Floor(archive.Now);
            if (partiesChanged || sightings.Count > 0 && second != checkedPartySecond)
            {
                int stale = 0;
                for (int i = 0; i < sightings.Count; i++)
                    if (sightings[i].ExpiresAt <= archive.Now) stale++;
                freshnessChanged = stale != stalePartyCount;
                stalePartyCount = stale;
                checkedPartySecond = second;
            }
            if (phase == ExpeditionPhase.Home && lastPhase == phase && current == campaign && target == fort &&
                cell == selectedCell && previewOrigin == routeOrigin && archive == knowledge && archive.Revision == knowledgeRevision && !partiesChanged && !freshnessChanged && !patronMotion) return;
            bool knowledgeChanged = archive != knowledge || archive.Revision != knowledgeRevision;
            knowledge = archive;
            knowledgeRevision = archive.Revision;
            partyRevision = archive.PartyRevision;
            if (current.HasHexTravel && (phase == ExpeditionPhase.Outbound || phase == ExpeditionPhase.Returning))
                selectedRoute = current.TravelPath;
            else if (current != campaign || target != fort || cell != selectedCell || previewOrigin != routeOrigin || phase != lastPhase || knowledgeChanged)
            {
                selectedRoute = null;
                if (current.Region is { } region)
                {
                    HexCoord? destination = cell;
                    if (!destination.HasValue && target != null && region.TryGetSite(target.Id, out var site)) destination = site.Cell;
                    var origin = previewOrigin ?? (current.Mode == ExpeditionMode.Travel && phase == ExpeditionPhase.Waiting ? current.TravelCell : region.Home);
                    if (destination.HasValue && archive.IsKnown(destination.Value) && region.TryFindPath(origin, destination.Value, out var route))
                    {
                        bool known = true;
                        foreach (var step in route) if (!archive.IsKnown(step)) { known = false; break; }
                        if (known) selectedRoute = route;
                    }
                }
            }
            selectedCell = cell;
            routeOrigin = previewOrigin;
            lastPhase = phase;
            campaign = current;
            fort = target;
            element.MarkDirtyRepaint();
        }

        internal void SetPreview(HexWorld region, HexCoord? selected = null)
        {
            previewRegion = region ?? throw new System.ArgumentNullException(nameof(region));
            campaign = null; selectedCell = selected; selectedRoute = null;
            patrons = System.Array.Empty<TravelPartyView>();
            element.MarkDirtyRepaint();
        }

        internal void Unbind() => element.generateVisualContent -= Draw;
        private Vector2 At(Vector2 relative) => new(relative.x * width, relative.y * height);
        private Vector2 At(float x, float y) => new(x * width, y * height);

        private void Draw(MeshGenerationContext context)
        {
            if (campaign == null && previewRegion == null || element.contentRect.width < 2) return;
            pen = context.painter2D;
            width = element.contentRect.width;
            height = element.contentRect.height;
            if ((previewRegion ?? campaign?.Region) is { } region) DrawHexRegion(region, context);
            else DrawRegion();
        }

        private void DrawHexRegion(HexWorld region, MeshGenerationContext context)
        {
            Box(0, 0, width, height, Land);
            var bounds = new Rect(0, 0, width, height);
            var projection = new CampaignMapProjection(region, bounds);
            float size = projection.CellSize;
            if (size <= 0) return;
            var rows = projection.VisibleRows;
            revealedAreas.Clear();
            for (int r = rows.first; r <= rows.last; r++)
            {
                var columns = projection.VisibleColumns(r);
                for (int q = columns.first; q <= columns.last; q++)
                {
                    var cell = new HexCoord(q, r);
                    if (!Knows(cell) || !region.TryGetCell(cell, out _)) continue;
                    var center = projection.Center(cell);
                    revealedAreas.Add(new Rect(center.x - size, center.y - size, size * 2, size * 2));
                }
            }
            drawingLandscape = true;
            try { DrawLandscape(); }
            finally { drawingLandscape = false; }
            // Coordinate lines cover the viewport; terrain comes only from actual world cells.
            for (int r = rows.first; r <= rows.last; r++)
            {
                var columns = projection.VisibleColumns(r);
                for (int q = columns.first; q <= columns.last; q++)
                {
                    var cell = new HexCoord(q, r);
                    // Unknown cells are painted by the fog pass; do not build hidden terrain strokes.
                    if (!Knows(cell) || !region.TryGetCell(cell, out var tile)) continue;
                    var center = projection.Center(cell);
                    pen.strokeColor = new Color32(191, 202, 164, 45);
                    pen.lineWidth = 1;
                    pen.BeginPath();
                    AppendHex(center, size);
                    uint tint = tile.Terrain.TintRGB;
                    pen.fillColor = new Color32((byte)(tint >> 16), (byte)(tint >> 8), (byte)tint, 22);
                    pen.Fill();
                    pen.Stroke();
                }
            }
            if (selectedRoute != null)
                DrawRoute(selectedRoute, projection, Gold);
            float marker = Mathf.Clamp(size * .45f, 5, 18);
            if (previewRegion == null || selectedCell.HasValue) Tower(projection.Center(previewRegion != null ? selectedCell.Value : region.Home), marker * .8f, Mint);
            foreach (var site in region.Sites)
            {
                if (previewRegion == null && !knowledge.HasSite(site.Id)) continue;
                var center = projection.Center(site.Cell);
                if (!site.IsAttackTarget)
                {
                    uint tint = region.TryGetCountry(site.CountryId, out var country) ? country.TintRGB : 0xe8c075;
                    var color = new Color32((byte)(tint >> 16), (byte)(tint >> 8), (byte)tint, 255);
                    Diamond(center, marker + 2, Ink);
                    Diamond(center, marker, color);
                    Dot(center, marker * .3f, Cream);
                    continue;
                }
                if (site.IsPrimary)
                {
                    Tower(center + Vector2.left * marker * .65f, marker * .48f, Red);
                    Tower(center + Vector2.right * marker * .65f, marker * .48f, Red);
                }
                Tower(center, site.IsPrimary ? marker * 1.2f : marker,
                    campaign?.IsCaptured(site.Id) == true ? Mint : site.IsPrimary ? Gold : Red);
            }
            if (previewRegion == null) DrawKnownParties(projection, size);
            foreach (var patron in patrons)
            {
                if (!Knows(patron.Cell)) continue;
                var point = Knows(patron.Next)
                    ? RoadPoint(projection.Center(patron.Cell), projection.Center(patron.Next), Mathf.Clamp01((float)patron.Fraction))
                    : projection.Center(patron.Cell);
                Diamond(point, 7, Ink);
                Diamond(point, 5, Mint);
                Dot(point, 2, Cream);
            }
            if (campaign != null && campaign.HasHexTravel && (campaign.Phase == ExpeditionPhase.Outbound || campaign.Phase == ExpeditionPhase.Returning || campaign.Phase == ExpeditionPhase.Waiting))
            {
                var party = RoadPoint(projection.Center(campaign.TravelCell),
                    projection.Center(campaign.NextTravelCell), Mathf.Clamp01((float)campaign.TravelFraction));
                Diamond(party, 9, Ink); Diamond(party, 6, Cream); Dot(party, 2, Mint);
            }
            // Opaque fog also masks the decorative landscape and all map area outside the region.
            fogVertices.Clear(); fogIndices.Clear();
            for (int r = rows.first; r <= rows.last; r++)
            {
                var columns = projection.VisibleColumns(r);
                for (int q = columns.first; q <= columns.last; q++)
                {
                    var cell = new HexCoord(q, r);
                    if (region.TryGetCell(cell, out _) && Knows(cell)) continue;
                    var center = projection.Center(cell);
                    if (fogVertices.Count > 60000) FlushFog(context);
                    AppendFog(center, size + .6f);
                }
            }
            FlushFog(context);
            if (selectedCell.HasValue)
            {
                pen.strokeColor = Gold; pen.lineWidth = 2.5f;
                pen.BeginPath(); AppendHex(projection.Center(selectedCell.Value), size * .86f); pen.Stroke();
            }
            DrawCompass();
        }

        private void DrawKnownParties(CampaignMapProjection projection, float cellSize)
        {
            var sightings = knowledge.KnownParties;
            for (int i = 0; i < sightings.Count; i++)
            {
                var sighting = sightings[i];
                if (!Knows(sighting.Cell)) continue;
                bool stale = sighting.ExpiresAt <= knowledge.Now;
                float size = Mathf.Clamp(cellSize * .28f, 4, 10) * (stale ? .65f : 1);
                var center = projection.Center(sighting.Cell);
                Color color = sighting.Hostile ? Red : Gold;
                Color outline = Ink, detail = Cream;
                if (stale) { color.a *= .35f; outline.a *= .35f; detail.a *= .35f; }
                Diamond(center, size + 2, outline);
                Diamond(center, size, color);
                Dot(center, size * .22f, detail);
                var mast = center + Vector2.right * size * .65f;
                var top = mast + new Vector2(0, -size * 1.5f);
                Line(mast, top, detail, 1.5f);
                Triangle(top, top + new Vector2(size * .8f, size * .2f), top + new Vector2(0, size * .65f), color);
            }
        }

        private void AppendFog(Vector2 center, float radius)
        {
            int first = fogVertices.Count;
            AddRing(center, radius, new Color32(22, 35, 40, 255));
            for (int i = 1; i < 5; i++) AddTriangle(first, first + i, first + i + 1);
            // Four concentric rings give the one-pixel border an antialiased outer edge.
            // Emit fill then border for each cell, preserving overlap order at shared edges.
            int border = fogVertices.Count;
            var line = new Color32(64, 86, 90, 90);
            var clear = new Color32(64, 86, 90, 0);
            const float halfWidth = .5773503f; // .5 / cos(30 degrees)
            AddRing(center, radius - halfWidth * 2, clear);
            AddRing(center, radius - halfWidth, line);
            AddRing(center, radius + halfWidth, line);
            AddRing(center, radius + halfWidth * 2, clear);
            for (int ring = 0; ring < 3; ring++)
            for (int corner = 0; corner < 6; corner++)
            {
                int next = (corner + 1) % 6;
                int inner = border + ring * 6, outer = inner + 6;
                AddTriangle(inner + corner, outer + corner, outer + next);
                AddTriangle(inner + corner, outer + next, inner + next);
            }
        }

        private void AddRing(Vector2 center, float radius, Color32 color)
        {
            foreach (var corner in HexCorners)
            {
                var p = center + corner * radius;
                fogVertices.Add(new Vertex { position = new Vector3(p.x, p.y, Vertex.nearZ), tint = color });
            }
        }

        private void AddTriangle(int a, int b, int c)
        {
            fogIndices.Add((ushort)a); fogIndices.Add((ushort)b); fogIndices.Add((ushort)c);
        }

        private void FlushFog(MeshGenerationContext context)
        {
            if (fogVertices.Count == 0) return;
            var mesh = context.Allocate(fogVertices.Count, fogIndices.Count);
            foreach (var vertex in fogVertices) mesh.SetNextVertex(vertex);
            foreach (var index in fogIndices) mesh.SetNextIndex(index);
            fogVertices.Clear(); fogIndices.Clear();
        }

        private static Vector2[] CreateHexCorners()
        {
            var corners = new Vector2[6];
            for (int i = 0; i < corners.Length; i++)
            {
                float angle = (i * 60 - 30) * Mathf.Deg2Rad;
                corners[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            }
            return corners;
        }

        private void AppendHex(Vector2 center, float size)
        {
            pen.MoveTo(center + HexCorners[0] * size);
            for (int i = 1; i < HexCorners.Length; i++) pen.LineTo(center + HexCorners[i] * size);
            pen.ClosePath();
        }

        private void DrawRoute(IReadOnlyList<HexCoord> route, CampaignMapProjection projection, Color color)
        {
            for (int i = 1; i < route.Count; i++)
                if (Knows(route[i - 1]) && Knows(route[i]))
                    Trail(projection.Center(route[i - 1]), projection.Center(route[i]), color);
        }

        private void DrawRegion()
        {
            Box(0, 0, width, height, Land);
            DrawLandscape();
            var home = At(CampaignMapProjection.LegacyHome);
            var capital = At(CampaignMapProjection.LegacyCapital);
            foreach (var location in campaign.Forts)
            {
                var node = At((float)location.MapX, (float)location.MapY);
                if (location.Id == fort?.Id) Trail(home, node, Gold);
                Tower(node, 13, campaign.IsCaptured(location.Id) ? Mint : Red);
            }
            Tower(home, 14, Mint);
            Tower(capital + Vector2.left * 12, 9, Red);
            Tower(capital + Vector2.right * 12, 9, Red);
            Tower(capital, 20, Gold);
            var phase = campaign.Phase;
            if ((phase == ExpeditionPhase.Outbound || phase == ExpeditionPhase.Returning) && fort != null)
            {
                float time = Mathf.Clamp01((float)(campaign.TravelRemaining / fort.TravelSeconds));
                float t = phase == ExpeditionPhase.Outbound ? 1 - time : time;
                var point = RoadPoint(home, At((float)fort.MapX, (float)fort.MapY), t);
                Diamond(point, 9, Ink); Diamond(point, 6, Cream);
                Dot(point, 2, Mint);
            }
            DrawCompass();
        }

        private void DrawLandscape()
        {
            // A low river valley divides the two ridges; all campaign roads and symbols sit above it.
            pen.BeginPath(); pen.MoveTo(At(.02f, 0));
            pen.BezierCurveTo(At(.38f, .11f), At(.19f, .31f), At(.43f, .40f));
            pen.BezierCurveTo(At(.74f, .54f), At(.45f, .70f), At(.72f, 1));
            pen.lineWidth = 12; pen.strokeColor = Shade; pen.Stroke();
            pen.lineWidth = 7; pen.strokeColor = Water; pen.Stroke();
            for (int i = 0; i < 19; i++)
            {
                float x = .025f + i * .052f;
                float y = .14f + .09f * Mathf.Sin(i * .72f);
                Mountain(At(x, y), 10 + (i * 17 % 11));
            }
            for (int i = 0; i < 9; i++) Mountain(At(.02f + .032f * i, .42f + .06f * Mathf.Sin(i)), 7 + i % 4);
            Grove(.30f, .70f, 13); Grove(.71f, .33f, 12); Grove(.77f, .85f, 17); Grove(.055f, .87f, 9);
        }

        private void DrawCompass()
        {
            Vector2 compass = At(.945f, .82f);
            Line(compass + Vector2.left * 12, compass + Vector2.right * 12, Ridge, 1);
            Line(compass + Vector2.down * 13, compass + Vector2.up * 13, Ridge, 1);
            Triangle(compass + new Vector2(0, -15), compass + new Vector2(-4, 2), compass, Cream);
            Triangle(compass + new Vector2(0, 12), compass + new Vector2(4, -2), compass, Ridge);
        }

        private static Vector2 RoadPoint(Vector2 a, Vector2 b, float t)
        {
            var p = Vector2.Lerp(a, b, t);
            p.y -= Mathf.Sin(t * Mathf.PI * 2) * Mathf.Min(9f, Vector2.Distance(a, b) * .035f);
            return p;
        }

        private void Trail(Vector2 a, Vector2 b, Color color)
        {
            pen.BeginPath(); pen.MoveTo(a);
            for (int i = 1; i <= 20; i++) pen.LineTo(RoadPoint(a, b, i / 20f));
            pen.lineWidth = 5; pen.strokeColor = Shade; pen.Stroke();
            pen.lineWidth = 2; pen.strokeColor = color; pen.Stroke();
        }

        private void Mountain(Vector2 p, float size)
        {
            var tip = p + new Vector2(0, -size);
            var left = p + new Vector2(-size, 3);
            var right = p + new Vector2(size, 3);
            Triangle(left, tip, right, Ridge);
            Triangle(tip, right, p + new Vector2(-2, 3), Shade);
            Triangle(tip, tip + new Vector2(-4, 5), tip + new Vector2(3, 5), Peak);
        }

        private void Grove(float x, float y, int trees)
        {
            for (int i = 0; i < trees; i++)
            {
                var p = At(x + ((i * 7 % 11) - 5) * .008f, y + ((i * 3 % 8) - 4) * .015f);
                Box(p.x - 1, p.y, 2, 3, Ink);
                Triangle(p + new Vector2(-4, 0), p + new Vector2(0, -9 - i % 3), p + new Vector2(4, 0), Shade);
            }
        }

        private void Tower(Vector2 p, float size, Color banner)
        {
            Box(p.x - size * .68f, p.y - size, size * 1.36f, size + 2, Ink);
            Box(p.x - size * .54f, p.y - size + 1, size * 1.08f, size, LightStone);
            for (int i = -1; i <= 1; i++) Box(p.x + i * size * .44f - 2, p.y - size - 3, 4, 4, Cream);
            Box(p.x - 2, p.y - 5, 4, 7, Ink);
            Flag(p + new Vector2(0, -size - 1), size * .85f, banner);
        }

        private void Flag(Vector2 p, float size, Color color)
        {
            Line(p, p + new Vector2(0, -size), Cream, 1.5f);
            Triangle(p + new Vector2(0, -size), p + new Vector2(size * .8f, -size + 1), p + new Vector2(0, -size * .43f), color);
        }

        private void Line(Vector2 a, Vector2 b, Color color, float weight)
        {
            pen.BeginPath(); pen.MoveTo(a); pen.LineTo(b); pen.strokeColor = color; pen.lineWidth = weight; pen.Stroke();
        }
        private void Triangle(Vector2 a, Vector2 b, Vector2 c, Color color)
        {
            if (drawingLandscape && !LandscapeVisible(Rect.MinMaxRect(Mathf.Min(a.x, Mathf.Min(b.x, c.x)),
                Mathf.Min(a.y, Mathf.Min(b.y, c.y)), Mathf.Max(a.x, Mathf.Max(b.x, c.x)), Mathf.Max(a.y, Mathf.Max(b.y, c.y))))) return;
            pen.BeginPath(); pen.MoveTo(a); pen.LineTo(b); pen.LineTo(c); pen.ClosePath(); pen.fillColor = color; pen.Fill();
        }
        private void Diamond(Vector2 p, float size, Color color)
        {
            pen.BeginPath(); pen.MoveTo(p + Vector2.down * size); pen.LineTo(p + Vector2.right * size);
            pen.LineTo(p + Vector2.up * size); pen.LineTo(p + Vector2.left * size); pen.ClosePath(); pen.fillColor = color; pen.Fill();
        }
        private void Box(float x, float y, float w, float h, Color color)
        {
            if (drawingLandscape && !LandscapeVisible(new Rect(x, y, w, h))) return;
            pen.BeginPath(); pen.MoveTo(new Vector2(x, y)); pen.LineTo(new Vector2(x + w, y));
            pen.LineTo(new Vector2(x + w, y + h)); pen.LineTo(new Vector2(x, y + h)); pen.ClosePath(); pen.fillColor = color; pen.Fill();
        }
        private bool LandscapeVisible(Rect bounds)
        {
            // Conservative bounds retain every partially visible decoration. Fog handles the exact hex boundary.
            bounds.xMin -= 1; bounds.yMin -= 1; bounds.xMax += 1; bounds.yMax += 1;
            foreach (var area in revealedAreas) if (area.Overlaps(bounds)) return true;
            return false;
        }
        private void Dot(Vector2 center, float radius, Color color)
        {
            pen.BeginPath(); pen.Arc(center, radius, Angle.Degrees(0), Angle.Degrees(360)); pen.fillColor = color; pen.Fill();
        }
    }
}
