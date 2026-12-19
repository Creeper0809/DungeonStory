using System;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // Natural native-pixel (128x128) clothing damage:
    // - Cloth tears start from hems, collars, cuffs, and knees (V-wedges & hanging tatters), not cookie-cutter ovals.
    // - Part destruction cleanly removes one sleeve/shoulder or one trouser leg with ragged fringe and removes floating islands.
    // - Torn rims use subtle fold shadow + light frayed thread pixels (no harsh black ink smudges on pale fabric).
    internal static class CharacterGarmentDamage
    {
        internal const byte Torn = 0;
        internal const byte RimShadow = 1; // Soft shadowed crease / upper tear lip / metal crack
        internal const byte RimThread = 2; // Crisp 1px frayed thread / chipped highlight
        internal const byte Intact = 3;

        private const int InnerGarmentMaxOrder = 15; // Underwear (10), Bra (11)
        private const int ShoesOrder = 20;
        private const int TrousersOrder = 21;
        private const int HeldEquipmentMinOrder = 50; // Grip/weapons (50)

        internal static int WearTier(double condition)
        {
            if (condition <= 0.001) return 4;
            if (condition < 0.24) return 3;
            if (condition < 0.48) return 2;
            if (condition < 0.72) return 1;
            return 0;
        }

        internal static int PatternVariant(string instanceId)
        {
            if (string.IsNullOrEmpty(instanceId)) return 0;
            uint h = 2166136261u;
            for (int i = 0; i < instanceId.Length; i++)
            {
                h ^= instanceId[i];
                h *= 16777619u;
            }
            return (int)(h & 3u);
        }

        internal static byte[] BuildMask(byte[] coverage, Color32[] primaryData, int tier, int layerOrder, int variant, out bool isMetalDominant)
        {
            isMetalDominant = false;
            if (tier <= 0 || coverage == null || coverage.Length != 128 * 128) return null;

            bool isInner = layerOrder <= InnerGarmentMaxOrder;
            bool isHeld = layerOrder >= HeldEquipmentMinOrder;
            bool isShoes = layerOrder == ShoesOrder;
            bool isTrousers = layerOrder == TrousersOrder;
            int effectiveTier = (isInner || isHeld) && tier >= 4 ? 3 : tier;

            var mask = new byte[128 * 128];

            // Outer garments at 0% durability break away completely, revealing real inner layers/skin.
            if (effectiveTier >= 4) return mask;

            int minX = 128, maxX = -1, minY = 128, maxY = -1;
            int metalCount = 0, leatherCount = 0, clothCount = 0;
            int totalOpaque = 0;
            for (int y = 0; y < 128; y++)
            {
                int row = y * 128;
                for (int x = 0; x < 128; x++)
                {
                    int i = row + x;
                    if (coverage[i] < 96) continue;
                    mask[i] = Intact;
                    totalOpaque++;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                    if (primaryData != null)
                    {
                        byte mat = primaryData[i].g;
                        if (mat == 2) metalCount++;
                        else if (mat == 3) leatherCount++;
                        else clothCount++;
                    }
                }
            }

            if (maxX < minX || maxY < minY || totalOpaque == 0) return null;

            isMetalDominant = metalCount > clothCount && metalCount >= leatherCount;
            int spanX = Math.Max(1, maxX - minX);
            int spanY = Math.Max(1, maxY - minY);
            bool isTiny = isShoes || spanY <= 10 || spanX <= 8;
            uint seed = (uint)(variant * 7919 + layerOrder * 131 + minX * 17 + minY * 31 + 109);

            // Compute exact per-column & per-row contour boundaries of the real garment pixels.
            var colBottom = new int[128];
            var colTop = new int[128];
            var rowLeft = new int[128];
            var rowRight = new int[128];
            for (int x = 0; x < 128; x++) { colBottom[x] = 128; colTop[x] = -1; }
            for (int y = 0; y < 128; y++) { rowLeft[y] = 128; rowRight[y] = -1; }
            for (int y = minY; y <= maxY; y++)
            {
                int row = y * 128;
                for (int x = minX; x <= maxX; x++)
                {
                    if (mask[row + x] != Intact) continue;
                    if (y < colBottom[x]) colBottom[x] = y;
                    if (y > colTop[x]) colTop[x] = y;
                    if (x < rowLeft[y]) rowLeft[y] = x;
                    if (x > rowRight[y]) rowRight[y] = x;
                }
            }

            if (isTiny)
            {
                ApplyTinyWear(mask, minX, maxX, minY, maxY, colBottom, colTop, effectiveTier, seed);
            }
            else if (isInner)
            {
                ApplyInnerGarmentWear(mask, minX, maxX, minY, maxY, colBottom, colTop, effectiveTier, seed);
            }
            else if (isMetalDominant)
            {
                ApplyMetalArmorDamage(mask, minX, maxX, minY, maxY, colBottom, colTop, rowLeft, rowRight, effectiveTier, variant, seed);
            }
            else if (isTrousers)
            {
                ApplyTrousersDamage(mask, minX, maxX, minY, maxY, colBottom, colTop, rowLeft, rowRight, effectiveTier, variant, seed);
            }
            else
            {
                ApplyUpperClothDamage(mask, minX, maxX, minY, maxY, colBottom, colTop, rowLeft, rowRight, effectiveTier, variant, seed);
            }

            // Remove any small disconnected cloth islands left floating in mid-air after ripping.
            if (!isTiny && !isInner)
                RemoveFloatingIslands(mask, minX, maxX, minY, maxY, Math.Max(10, totalOpaque / 24));

            // Build natural directional torn rim:
            // - Top/side edge of a tear gets subtle fold shadow (RimShadow)
            // - Hanging bottom tips / loose fray pixels get 1px pale thread highlight (RimThread)
            ApplyNaturalTearRims(mask, coverage, minX, maxX, minY, maxY, isMetalDominant, seed);

            return mask;
        }

        // Upper garments (shirts, tunics, coats, robes):
        // - Tier 1: gentle hem fray (1-2px V-notches) + 1 thin diagonal snag crease.
        // - Tier 2: tattered hem with hanging triangular strips + 1 collar/side V-wedge tear + 1 slender crooked rip.
        // - Tier 3: asymmetric shoulder/sleeve rip OR diagonal flank/hem shred (clear part destruction, coherent remaining cloth).
        private static void ApplyUpperClothDamage(byte[] mask, int minX, int maxX, int minY, int maxY,
            int[] colBottom, int[] colTop, int[] rowLeft, int[] rowRight, int tier, int variant, uint seed)
        {
            int spanX = Math.Max(1, maxX - minX);
            int spanY = Math.Max(1, maxY - minY);
            bool tearLeftSide = (variant & 1) == 0;

            // 1. Tattered bottom hem: sharp triangular V-notches pointing UP, leaving natural downward-pointing cloth strips!
            int hemDepth = tier == 1 ? 2 : tier == 2 ? Math.Clamp(spanY / 6, 3, 5) : Math.Clamp(spanY / 3, 6, 11);
            int notchCount = tier == 1 ? 2 : tier == 2 ? 3 : 4;
            for (int n = 0; n < notchCount; n++)
            {
                float nu = (n + 0.35f + 0.35f * Hash01(seed + (uint)n * 43u, 1)) / notchCount;
                int ncx = minX + Mathf.RoundToInt(nu * spanX);
                float sideBias = tearLeftSide ? (1.15f - 0.45f * nu) : (0.70f + 0.45f * nu);
                int nh = Math.Max(1, Mathf.RoundToInt(hemDepth * (0.55f + 0.45f * Hash01(seed + (uint)n * 71u, 2)) * sideBias));
                int halfW = tier == 1 ? 1 : tier == 2 ? Math.Clamp(nh / 2 + 1, 2, 3) : Math.Clamp(nh / 2 + 1, 2, 5);
                CarveBottomVNotch(mask, ncx, halfW, nh, minX, maxX, colBottom, colTop, seed + (uint)n * 19u);
            }

            // 2. Collar / shoulder V-wedge tear from top edge (classic natural shirt rip!).
            if (tier >= 2)
            {
                float cu = tearLeftSide ? 0.32f : 0.68f;
                int cx = minX + Mathf.RoundToInt((cu + (Hash01(seed, 13) - 0.5f) * 0.14f) * spanX);
                int depth = tier == 2 ? Math.Clamp(spanY / 5, 3, 5) : Math.Clamp(spanY / 3, 6, 10);
                int halfW = tier == 2 ? 2 : Math.Clamp(spanX / 5, 3, 5);
                CarveTopVNotch(mask, cx, halfW, depth, minX, maxX, colBottom, colTop, seed + 211u);
            }

            // 3. Outer side/flank V-wedge tear eating inward from the garment's real silhouette edge!
            if (tier >= 2)
            {
                int sideY = minY + Mathf.RoundToInt(spanY * (0.42f + 0.20f * Hash01(seed, 29)));
                int depth = tier == 2 ? Math.Clamp(spanX / 4, 3, 5) : Math.Clamp(spanX / 3, 5, 8);
                int halfH = tier == 2 ? 2 : 3;
                CarveSideVNotch(mask, sideY, halfH, depth, !tearLeftSide, minY, maxY, rowLeft, rowRight, seed + 307u);
            }

            // 4. Slender crooked slash rip (1px crease at Tier 1; 1-2px narrow crooked gash at Tier 2-3 — NEVER a fat oval!).
            int slashLen = tier == 1 ? Math.Clamp(spanX / 3, 3, 5) : Math.Clamp(spanX / 2, 5, 8);
            int sx = minX + Mathf.RoundToInt(spanX * (tearLeftSide ? 0.55f : 0.45f));
            int sy = minY + Mathf.RoundToInt(spanY * (0.48f + (Hash01(seed, 47) - 0.5f) * 0.16f));
            CarveCrookedRip(mask, sx, sy, slashLen, tearLeftSide ? -0.45f : 0.45f,
                openHole: tier >= 2, maxThickness: tier == 3 ? 2 : 1, minX, maxX, minY, maxY, seed + 409u);

            // 5. Tier 3 Part Destruction: rip away one shoulder/sleeve cleanly along a jagged seam + ragged hanging fringe!
            if (tier >= 3 && spanX >= 10 && spanY >= 12)
            {
                for (int y = minY; y <= maxY; y++)
                {
                    int row = y * 128;
                    float v = (y - minY) / (float)spanY; // 0 = waist hem, 1 = shoulder/neck
                    if (v < 0.36f) continue;
                    // Smooth curved diagonal tear starting from shoulder/sleeve down toward ribcage, with organic 1-2px pixel jags
                    float t = (v - 0.36f) / 0.64f;
                    float jag = (Hash01((uint)(y / 2), seed + 613u) - 0.5f) * 0.14f + (Hash01((uint)y, seed + 619u) - 0.5f) * 0.06f;
                    float cutFrac = 0.08f + 0.34f * t * t + jag;
                    for (int x = minX; x <= maxX; x++)
                    {
                        if (mask[row + x] != Intact) continue;
                        float u = (x - minX) / (float)spanX;
                        float side = tearLeftSide ? u : (1f - u);
                        if (side < cutFrac) mask[row + x] = Torn;
                    }
                }
            }
        }

        // Trousers / shorts / skirts:
        // - Tier 1: light cuff fray + 1 thin horizontal knee crease.
        // - Tier 2: realistic horizontal ripped-knee slit on one leg + frayed cuffs.
        // - Tier 3: asymmetric ONE leg ripped off up to mid-thigh/hip with jagged hanging hem strips (other leg stays worn/ripped!).
        private static void ApplyTrousersDamage(byte[] mask, int minX, int maxX, int minY, int maxY,
            int[] colBottom, int[] colTop, int[] rowLeft, int[] rowRight, int tier, int variant, uint seed)
        {
            int spanX = Math.Max(1, maxX - minX);
            int spanY = Math.Max(1, maxY - minY);
            bool ripLeftLeg = (variant & 1) == 0;
            int midX = (minX + maxX) / 2;

            // 1. Cuff fray along bottom hem (gentle V-notches).
            int cuffDepth = tier == 1 ? 1 : tier == 2 ? Math.Clamp(spanY / 8, 2, 4) : Math.Clamp(spanY / 6, 3, 5);
            for (int n = 0; n < (tier == 1 ? 2 : 3); n++)
            {
                float nu = (n + 0.4f + 0.3f * Hash01(seed + (uint)n * 29u, 3)) / (tier == 1 ? 2f : 3f);
                int cx = minX + Mathf.RoundToInt(nu * spanX);
                CarveBottomVNotch(mask, cx, tier == 1 ? 1 : 2, cuffDepth, minX, maxX, colBottom, colTop, seed + (uint)n * 53u);
            }

            // 2. Classic horizontal ripped-knee / mid-thigh slit (wide horizontal, thin vertical — looks just like ripped denim!).
            int kneeY = minY + Mathf.RoundToInt(spanY * (spanY >= 20 ? 0.42f : 0.34f));
            int legX = ripLeftLeg ? (minX + (midX - minX) / 2) : (midX + (maxX - midX) / 2);
            int slitLen = Math.Clamp(spanX / 3, 4, 7);
            CarveCrookedRip(mask, legX, kneeY, slitLen, 0.08f * (ripLeftLeg ? 1f : -1f),
                openHole: tier >= 2, maxThickness: tier == 3 ? 2 : 1, minX, maxX, minY, maxY, seed + 733u);

            // Second smaller rip on opposite thigh at Tier 2+
            if (tier >= 2)
            {
                int oppX = !ripLeftLeg ? (minX + (midX - minX) / 2) : (midX + (maxX - midX) / 2);
                int oppY = minY + Mathf.RoundToInt(spanY * 0.56f);
                CarveCrookedRip(mask, oppX, oppY, Math.Max(3, slitLen - 2), -0.10f,
                    openHole: tier >= 3, maxThickness: 1, minX, maxX, minY, maxY, seed + 761u);
            }

            // 3. Tier 3 Part Destruction: shred ONE pant leg clean off below mid-thigh along an organic jagged horizontal line!
            // Waistband (top 32% of garment) ALWAYS stays intact so trousers never look like floating scraps!
            if (tier >= 3 && spanY >= 10)
            {
                int tearHeight = minY + Mathf.RoundToInt(spanY * 0.56f);
                int safeWaistY = maxY - Math.Max(4, spanY / 3);
                tearHeight = Math.Min(tearHeight, safeWaistY);

                for (int x = minX; x <= maxX; x++)
                {
                    float u = (x - minX) / (float)spanX;
                    bool onRippedLeg = ripLeftLeg ? (u < 0.54f) : (u > 0.46f);
                    if (!onRippedLeg) continue;

                    // Taper gently near the inner crotch seam so the intact leg keeps a clean diagonal transition
                    float distFromSeam = ripLeftLeg ? Mathf.Clamp01((0.54f - u) / 0.24f) : Mathf.Clamp01((u - 0.46f) / 0.24f);
                    // Hanging triangular fringe teeth along the ripped leg hem!
                    int tooth = (Math.Abs(x - minX) % 4 == 1) ? -2 : (Math.Abs(x - minX) % 3 == 0 ? 1 : 0);
                    int cutY = minY + Mathf.RoundToInt((tearHeight - minY) * (0.45f + 0.55f * distFromSeam)) + tooth;
                    cutY = Math.Min(cutY, safeWaistY);
                    for (int y = minY; y < cutY; y++)
                    {
                        if (mask[y * 128 + x] == Intact) mask[y * 128 + x] = Torn;
                    }
                }
            }
        }

        // Metal armor: sharp angular cracks & broken corner plates (never floppy cloth tatters).
        private static void ApplyMetalArmorDamage(byte[] mask, int minX, int maxX, int minY, int maxY,
            int[] colBottom, int[] colTop, int[] rowLeft, int[] rowRight, int tier, int variant, uint seed)
        {
            int spanX = Math.Max(1, maxX - minX);
            int spanY = Math.Max(1, maxY - minY);
            bool breakLeft = (variant & 1) == 0;

            // 1. Crisp angular hairline cracks (RimShadow) across plate surface
            int cracks = tier == 1 ? 1 : tier == 2 ? 2 : 3;
            for (int c = 0; c < cracks; c++)
            {
                int cx = minX + Mathf.RoundToInt(spanX * (0.28f + 0.44f * Hash01(seed + (uint)c * 97u, 5)));
                int cy = minY + Mathf.RoundToInt(spanY * (0.30f + 0.45f * Hash01(seed + (uint)c * 97u, 6)));
                CarveCrookedRip(mask, cx, cy, Math.Clamp(spanX / 2, 4, 8), (c & 1) == 0 ? 0.65f : -0.60f,
                    openHole: false, maxThickness: 1, minX, maxX, minY, maxY, seed + (uint)c * 149u);
            }

            // 2. Tier 2: small sharp edge chip off side/lower plate rim
            if (tier >= 2)
            {
                int cy = minY + Mathf.RoundToInt(spanY * 0.45f);
                CarveSideVNotch(mask, cy, 2, Math.Clamp(spanX / 5, 2, 4), breakLeft, minY, maxY, rowLeft, rowRight, seed + 811u);
            }

            // 3. Tier 3: entire shoulder/flank armor plate shears off along a crisp diagonal fracture!
            if (tier >= 3 && spanX >= 10 && spanY >= 10)
            {
                for (int y = minY; y <= maxY; y++)
                {
                    int row = y * 128;
                    float v = (y - minY) / (float)spanY;
                    if (v < 0.40f) continue;
                    float stepJag = ((y / 3) & 1) == 0 ? 0.03f : -0.02f;
                    float cut = 0.10f + 0.36f * ((v - 0.40f) / 0.60f) + stepJag;
                    for (int x = minX; x <= maxX; x++)
                    {
                        float u = (x - minX) / (float)spanX;
                        float side = breakLeft ? u : (1f - u);
                        if (mask[row + x] == Intact && side < cut) mask[row + x] = Torn;
                    }
                }
            }
        }

        // Inner underwear (Layer.Order <= 15): gentle edge fray & 1 tiny snag only, preserves modesty cleanly.
        private static void ApplyInnerGarmentWear(byte[] mask, int minX, int maxX, int minY, int maxY,
            int[] colBottom, int[] colTop, int tier, uint seed)
        {
            if (tier < 2) return;
            int spanX = Math.Max(1, maxX - minX);
            int spanY = Math.Max(1, maxY - minY);
            // Tiny 1px edge fray notches only (never opens large holes on underwear).
            int cx = minX + Mathf.RoundToInt(spanX * (0.35f + 0.30f * Hash01(seed, 91)));
            CarveBottomVNotch(mask, cx, 1, tier >= 3 ? 2 : 1, minX, maxX, colBottom, colTop, seed + 911u);
            if (tier >= 3)
            {
                int sx = minX + Mathf.RoundToInt(spanX * 0.55f);
                int sy = minY + Mathf.RoundToInt(spanY * 0.55f);
                CarveCrookedRip(mask, sx, sy, Math.Clamp(spanX / 4, 2, 4), 0.35f,
                    openHole: false, maxThickness: 1, minX, maxX, minY, maxY, seed + 929u);
            }
        }

        // Tiny garments (shoes, caps, accessories): gentle scuff marks & 1 tiny chip at Tier 3.
        private static void ApplyTinyWear(byte[] mask, int minX, int maxX, int minY, int maxY,
            int[] colBottom, int[] colTop, int tier, uint seed)
        {
            int cx = (minX + maxX) / 2;
            int cy = (minY + maxY) / 2;
            if (tier >= 1 && mask[cy * 128 + cx] == Intact)
                mask[cy * 128 + cx] = RimShadow;
            if (tier >= 2 && cx + 1 <= maxX && mask[cy * 128 + cx + 1] == Intact)
                mask[cy * 128 + cx + 1] = RimShadow;
            if (tier >= 3)
            {
                int chipX = minX + Math.Max(1, (maxX - minX) / 3);
                int topY = colTop[chipX];
                if (topY > colBottom[chipX] + 1) mask[topY * 128 + chipX] = Torn;
            }
        }

        private static void CarveBottomVNotch(byte[] mask, int cx, int halfW, int depth, int minX, int maxX,
            int[] colBottom, int[] colTop, uint seed)
        {
            for (int dx = -halfW; dx <= halfW; dx++)
            {
                int x = cx + dx;
                if (x < minX || x > maxX || colBottom[x] >= 128) continue;
                float t = 1f - Math.Abs(dx) / (float)(halfW + 0.6f);
                int jitter = Hash01((uint)x, seed) > 0.65f ? 1 : 0;
                int h = Mathf.RoundToInt(depth * t) + jitter;
                int limit = Math.Min(colTop[x] - 2, colBottom[x] + h);
                for (int y = colBottom[x]; y < limit; y++) mask[y * 128 + x] = Torn;
            }
        }

        private static void CarveTopVNotch(byte[] mask, int cx, int halfW, int depth, int minX, int maxX,
            int[] colBottom, int[] colTop, uint seed)
        {
            for (int dx = -halfW; dx <= halfW; dx++)
            {
                int x = cx + dx;
                if (x < minX || x > maxX || colTop[x] < 0) continue;
                float t = 1f - Math.Abs(dx) / (float)(halfW + 0.6f);
                int jitter = Hash01((uint)x, seed) > 0.65f ? 1 : 0;
                int h = Mathf.RoundToInt(depth * t) + jitter;
                int limit = Math.Max(colBottom[x] + 2, colTop[x] - h);
                for (int y = colTop[x]; y > limit; y--) mask[y * 128 + x] = Torn;
            }
        }

        private static void CarveSideVNotch(byte[] mask, int cy, int halfH, int depth, bool fromLeft, int minY, int maxY,
            int[] rowLeft, int[] rowRight, uint seed)
        {
            for (int dy = -halfH; dy <= halfH; dy++)
            {
                int y = cy + dy;
                if (y < minY || y > maxY || rowLeft[y] >= 128) continue;
                float t = 1f - Math.Abs(dy) / (float)(halfH + 0.6f);
                int d = Mathf.RoundToInt(depth * t) + (Hash01((uint)y, seed) > 0.65f ? 1 : 0);
                int row = y * 128;
                if (fromLeft)
                {
                    int limit = Math.Min(rowRight[y] - 3, rowLeft[y] + d);
                    for (int x = rowLeft[y]; x < limit; x++) mask[row + x] = Torn;
                }
                else
                {
                    int limit = Math.Max(rowLeft[y] + 3, rowRight[y] - d);
                    for (int x = rowRight[y]; x > limit; x--) mask[row + x] = Torn;
                }
            }
        }

        // Draws a slender, slightly jagged slash/rip (1px crease or 1-2px narrow slit, tapering cleanly to sharp points at both ends).
        private static void CarveCrookedRip(byte[] mask, int cx, int cy, int length, float angleRad,
            bool openHole, int maxThickness, int minX, int maxX, int minY, int maxY, uint seed)
        {
            float dx = Mathf.Cos(angleRad), dy = Mathf.Sin(angleRad);
            float px = -dy, py = dx;
            int half = Math.Max(1, length / 2);
            for (int s = -half; s <= half; s++)
            {
                float norm = Math.Abs(s) / (float)Math.Max(1, half);
                float jag = (Hash01((uint)(s + 128), seed) - 0.5f) * 1.1f;
                int x = Mathf.RoundToInt(cx + dx * s + px * jag);
                int y = Mathf.RoundToInt(cy + dy * s + py * jag);
                if (x < minX || x > maxX || y < minY || y > maxY) continue;
                int idx = y * 128 + x;
                if (mask[idx] != Intact) continue;

                if (!openHole)
                {
                    mask[idx] = RimShadow;
                }
                else
                {
                    // Sharp pointed tips (only 1px shadow at extreme ends; clean narrow hole in middle)
                    if (norm > 0.80f)
                    {
                        mask[idx] = RimShadow;
                    }
                    else
                    {
                        mask[idx] = Torn;
                        if (maxThickness >= 2 && norm < 0.45f)
                        {
                            int x2 = Mathf.RoundToInt(x + px);
                            int y2 = Mathf.RoundToInt(y + py);
                            if (x2 >= minX && x2 <= maxX && y2 >= minY && y2 <= maxY && mask[y2 * 128 + x2] == Intact)
                                mask[y2 * 128 + x2] = Torn;
                        }
                    }
                }
            }
        }

        private static void RemoveFloatingIslands(byte[] mask, int minX, int maxX, int minY, int maxY, int minClusterPixels)
        {
            var visited = new bool[128 * 128];
            var queue = new Queue<int>(64);
            var comp = new List<int>(64);
            int largestSize = 0;
            var smallComps = new List<List<int>>();

            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    int start = y * 128 + x;
                    if (mask[start] == Torn || visited[start]) continue;
                    comp.Clear();
                    visited[start] = true;
                    queue.Enqueue(start);
                    while (queue.Count > 0)
                    {
                        int cur = queue.Dequeue();
                        comp.Add(cur);
                        int cx = cur & 127, cy = cur >> 7;
                        if (cx > minX && mask[cur - 1] != Torn && !visited[cur - 1]) { visited[cur - 1] = true; queue.Enqueue(cur - 1); }
                        if (cx < maxX && mask[cur + 1] != Torn && !visited[cur + 1]) { visited[cur + 1] = true; queue.Enqueue(cur + 1); }
                        if (cy > minY && mask[cur - 128] != Torn && !visited[cur - 128]) { visited[cur - 128] = true; queue.Enqueue(cur - 128); }
                        if (cy < maxY && mask[cur + 128] != Torn && !visited[cur + 128]) { visited[cur + 128] = true; queue.Enqueue(cur + 128); }
                    }
                    if (comp.Count > largestSize) largestSize = comp.Count;
                    if (comp.Count < minClusterPixels) smallComps.Add(new List<int>(comp));
                }
            }

            foreach (var c in smallComps)
            {
                if (c.Count >= largestSize) continue;
                foreach (int idx in c) mask[idx] = Torn;
            }
        }

        private static void ApplyNaturalTearRims(byte[] mask, byte[] coverage, int minX, int maxX, int minY, int maxY,
            bool isMetal, uint seed)
        {
            var src = (byte[])mask.Clone();
            for (int y = minY; y <= maxY; y++)
            {
                int row = y * 128;
                for (int x = minX; x <= maxX; x++)
                {
                    int i = row + x;
                    if (src[i] != Intact) continue;
                    bool tearBelow = y > minY && coverage[i - 128] >= 96 && src[i - 128] == Torn;
                    bool tearAbove = y < maxY && coverage[i + 128] >= 96 && src[i + 128] == Torn;
                    bool tearLeft = x > minX && coverage[i - 1] >= 96 && src[i - 1] == Torn;
                    bool tearRight = x < maxX && coverage[i + 1] >= 96 && src[i + 1] == Torn;
                    if (!tearBelow && !tearAbove && !tearLeft && !tearRight) continue;

                    if (isMetal)
                    {
                        // Top lip catches chipped metallic glint; lower/side fracture catches dark shadow
                        mask[i] = tearBelow ? RimThread : RimShadow;
                    }
                    else
                    {
                        // Cloth/leather: hanging lower hem tips get light frayed thread highlight (~45%) or soft fold shadow;
                        // upper edge of a tear gets subtle fold shadow (NOT a heavy black ink ring!).
                        if (tearBelow && Hash01((uint)(x * 19 + y * 7), seed + 991u) > 0.45f)
                            mask[i] = RimThread;
                        else if (tearAbove || tearLeft || tearRight)
                            mask[i] = RimShadow;
                    }
                }
            }
        }

        internal static Color32 ShadeRim(Color32 pixel, byte rimKind, byte material, int x, int y)
        {
            if (material == 2)
            {
                if (rimKind == RimThread)
                    return new Color32((byte)Math.Min(255, pixel.r + 24), (byte)Math.Min(255, pixel.g + 26), (byte)Math.Min(255, pixel.b + 30), pixel.a);
                return new Color32((byte)(pixel.r * 0.48f), (byte)(pixel.g * 0.50f), (byte)(pixel.b * 0.56f), pixel.a);
            }
            if (material == 3)
            {
                if (rimKind == RimThread)
                    return new Color32((byte)Math.Min(255, pixel.r + 14), (byte)Math.Min(255, pixel.g + 12), (byte)Math.Min(255, pixel.b + 10), pixel.a);
                return new Color32((byte)(pixel.r * 0.66f), (byte)(pixel.g * 0.60f), (byte)(pixel.b * 0.54f), pixel.a);
            }
            // Cloth: subtle warm-grey fold shadow (0.76x, never a harsh black stain on white shirts!) + pale frayed thread tips.
            if (rimKind == RimThread)
                return new Color32((byte)Math.Min(255, pixel.r * 0.94f + 18), (byte)Math.Min(255, pixel.g * 0.94f + 17), (byte)Math.Min(255, pixel.b * 0.93f + 16), pixel.a);
            return new Color32((byte)(pixel.r * 0.74f), (byte)(pixel.g * 0.73f), (byte)(pixel.b * 0.72f), pixel.a);
        }

        private static float Hash01(uint a, uint b)
        {
            uint h = a * 374761393u + b * 668265263u;
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFu) / 65535f;
        }
    }
}
