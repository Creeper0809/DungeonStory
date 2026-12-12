#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using VContainer;

internal static class FacilityFloorCandidateVerifier
{
    internal static JObject VerifyActual(IObjectResolver services, Grid grid)
    {
        // The paused runtime index is advanced only by its frame scheduler.
        // An owned instance reads the same actual city without warming or
        // bypassing the runtime scheduler's budget for subsequent operation.
        var cache = new FacilityCandidateCacheStore(services.Resolve<ICharacterAiWorldRegistry>(), frameWorkBudget: null);
        if (grid.height != 3)
            throw new InvalidOperationException("Floor candidate check requires the canonical three-floor grid.");
        var rows = new List<object>();
        int failures = 0;
        long scansBefore = cache.NearestScansCreated, candidatesBefore = cache.NearestCandidatesScanned;
        double millisecondsBefore = cache.NearestScanMilliseconds;
        var queries = new List<(FacilityRole Role, Vector2Int Origin)>();
        foreach (FacilityRole role in new[] { FacilityRole.Rest, FacilityRole.Toilet, FacilityRole.Hygiene })
        for (int floor = 0; floor < 3; floor++)
        {
            // x40 is deliberately the current horizontal bucket's center, so
            // this comparison isolates floor aliasing without changing x precision.
            Vector2Int origin = new(40, floor);
            IReadOnlyList<BuildableObject> actual = Read(role, origin);
            IReadOnlyList<BuildableObject> source = cache.GetCandidates(grid, role);
            int[] expectedCosts = source.Where(value => value != null && !value.isDestroy)
                .Select(value => Distance(origin, value)).OrderBy(value => value).Take(6).ToArray();
            int[] actualCosts = actual.Select(value => Distance(origin, value)).OrderBy(value => value).ToArray();
            bool passed = actualCosts.SequenceEqual(expectedCosts);
            if (!passed) failures++;
            rows.Add(new { role = role.ToString(), floor, passed, sourceCount = source.Count,
                expectedCosts, actualCosts, actualFloors = actual.Select(value => value.centerPos.y).ToArray() });
            queries.Add((role, origin));
        }
        long coldScans = cache.NearestScansCreated - scansBefore;
        long coldCandidates = cache.NearestCandidatesScanned - candidatesBefore;
        double coldMilliseconds = cache.NearestScanMilliseconds - millisecondsBefore;
        long warmScansBefore = cache.NearestScansCreated, warmCandidatesBefore = cache.NearestCandidatesScanned;
        foreach (var query in queries) _ = Read(query.Role, query.Origin);
        return JObject.FromObject(new {
            passed = failures == 0, cases = rows.Count, failures, rows,
            coldScans, coldCandidates, coldMilliseconds,
            warmNewScans = cache.NearestScansCreated - warmScansBefore,
            warmScannedCandidates = cache.NearestCandidatesScanned - warmCandidatesBefore,
            scope = "Owned production-cache instance over actual canonical three-floor city registry; runtime cache/scheduler unchanged. Public nearest API at x40 compared by unordered six distance costs with brute-force same-origin minimum. Cold scans and warm reuse observed separately; no full-frame FPS or allocation claim."
        });

        IReadOnlyList<BuildableObject> Read(FacilityRole role, Vector2Int origin)
        {
            for (int attempt = 0; attempt < 128; attempt++)
                if (cache.TryGetNearestCandidates(grid, role, origin, 6, 0.15, out var result)) return result;
            throw new InvalidOperationException("Actual floor-candidate index did not finish bounded setup queries.");
        }
    }

    private static int Distance(Vector2Int origin, BuildableObject building)
    {
        IReadOnlyList<Vector2Int> positions = building.buildPoses;
        if (positions != null && positions.Count > 0)
            return positions.Min(value => Mathf.Abs(origin.x - value.x) + Mathf.Abs(origin.y - value.y) * 8);
        return Mathf.Abs(origin.x - building.centerPos.x) + Mathf.Abs(origin.y - building.centerPos.y) * 8;
    }
}
#endif
