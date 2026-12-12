using System.Collections.Generic;
using System.Diagnostics;
using DungeonStory.Foundation;
using UnityEngine;

public static class FacilityCandidateScorer
{
    // The nearest-candidate cache already preserves spatial diversity by
    // 16-cell horizontal bucket and exact floor. Fully evaluating twenty facilities per role caused a
    // 500-actor dense dungeon invalidation to miss the two-second response
    // horizon. Six still covers the nearest room and adjacent-room options
    // while bounding the
    // dynamic queue/preference scoring cost.
    private const int MaximumFullyScoredCandidates = 6;
    private const float EstimatedFacilityTravelSecondsPerCell = 1f;
    private const float PhysicalMealServiceSeconds = 4f;

    [System.ThreadStatic]
    private static BuildableObject[] scoringShortlist;

    [System.ThreadStatic]
    private static int[] scoringShortlistCosts;

    [System.ThreadStatic]
    private static float[] scoredCandidateValues;

    [System.ThreadStatic]
    private static CharacterAiUtilityBreakdown[] scoredCandidateBreakdowns;

    [System.ThreadStatic]
    private static bool[] scoredCandidateValid;

    private static readonly FacilityRole[] ScoredRoles =
    {
        FacilityRole.Meal,
        FacilityRole.Purchase,
        FacilityRole.Rest,
        FacilityRole.Training,
        FacilityRole.Research,
        FacilityRole.Mana,
        FacilityRole.Logistics,
        FacilityRole.Toilet,
        FacilityRole.Hygiene,
        FacilityRole.Entertainment
    };

    public static List<BuildableObject> GetCandidates(
        CharacterActor actor,
        GridPathSearchResult searchResult,
        FacilityRole role)
    {
        List<BuildableObject> result = new List<BuildableObject>();
        IEnumerable<BuildableObject> source = GetCandidateSource(actor, searchResult, role);
        FacilityScoringContext scoringContext = FacilityScoringContext.RequireFromActor(actor);

        foreach (BuildableObject building in source)
        {
            if (!IsReachableFromSearch(actor, searchResult, building))
            {
                continue;
            }

            if (IsQueueableCandidate(actor, building, role, scoringContext, out _))
            {
                result.Add(building);
            }
        }

        return result;
    }

    public static BuildableObject SelectBest(
        CharacterActor actor,
        IReadOnlyList<BuildableObject> candidates,
        FacilityRole role,
        GridPathSearchResult searchResult,
        FacilityScoringContext scoringContext,
        System.Predicate<BuildableObject> additionalPredicate = null)
    {
        if (candidates == null || candidates.Count == 0)
        {
            return null;
        }

        TrySelectEquivalentAware(
            actor,
            candidates,
            candidates.Count,
            useThreadShortlist: false,
            role,
            searchResult,
            scoringContext,
            additionalPredicate,
            requirePositiveScore: false,
            out BuildableObject bestBuilding,
            out CharacterAiUtilityBreakdown bestBreakdown,
            out float bestScore);
        RecordFacilityBreakdown(actor, bestBreakdown, bestScore);
        return bestBuilding;
    }

    public static bool HasCandidate(
        CharacterActor actor,
        GridPathSearchResult searchResult,
        FacilityRole role)
    {
        return HasCandidate(actor, searchResult, role, null);
    }

    /// <summary>
    /// Checks an actor-usable facility rather than the coarse role-presence index.
    /// Primitive survival fallbacks use this path so an indexed role on an
    /// unavailable or non-visitable building cannot suppress the fallback.
    /// </summary>
    public static bool HasUsableCandidate(
        CharacterActor actor,
        FacilityRole role)
    {
        return HasImmediateCandidate(actor, null, role);
    }

    internal static bool HasImmediateCandidate(
        CharacterActor actor, GridPathSearchResult searchResult, FacilityRole role) =>
        HasCandidate(actor, searchResult, role, building => HasImmediateUseResources(actor, building));

    internal static bool HasImmediateUseResources(BuildableObject building)
    {
        if (building?.BuildingData == null) return false;
        if (building.BuildingData.GetAbility<BuildingWaterFixtureAbility>() == null) return true;
        return building is Facility facility && facility.CanStartWaterDependentUse(out _);
    }

    internal static bool HasImmediateUseResources(CharacterActor actor, BuildableObject building) =>
        HasImmediateUseResources(actor, building, out _);

    internal static bool HasImmediateUseResources(
        CharacterActor actor, BuildableObject building, out DomainFailure failure)
    {
        failure = DomainFailure.None;
        if (building?.BuildingData == null)
        {
            failure = new DomainFailure(FailureCode.IndustrialBuildingUnavailable);
            return false;
        }
        if (building.BuildingData.GetAbility<BuildingWaterFixtureAbility>() == null) return true;
        if (actor == null || building is not Facility facility)
        {
            failure = new DomainFailure(FailureCode.IndustrialBuildingUnavailable);
            return false;
        }
        // Admission already consumed this user's water.
        if (building.IsActiveUser(actor.BuildingCharacterId)) return true;
        return facility.CanStartWaterDependentUse(GetVisitReservationsAhead(actor, building) + 1, out failure);
    }

    /// <summary>
    /// Returns whether the actor can reach authored service infrastructure
    /// whose non-capacity requirements are valid. A full or reserved facility
    /// remains infrastructure: routine self-care should wait for it instead of
    /// incorrectly switching to primitive survival. Emergency self-care uses
    /// <see cref="HasImmediateCandidate(CharacterActor, GridPathSearchResult, FacilityRole)"/>
    /// so it may bypass temporary capacity pressure.
    /// </summary>
    public static bool HasReachableQueueableCandidate(
        CharacterActor actor,
        GridPathSearchResult searchResult,
        FacilityRole role)
    {
        return HasReachableQueueableCandidate(
            actor,
            searchResult,
            role,
            allowPendingMealDelivery: false);
    }

    /// <summary>
    /// Returns authored meal infrastructure that is either immediately usable
    /// or has a real physical delivery route pending. This is deliberately
    /// narrower than <see cref="HasReachableQueueableCandidate"/>: normal
    /// facility actions still require food already present, while the
    /// primitive fallback gate may wait for a committed primary-service
    /// pipeline at routine hunger.
    /// </summary>
    public static bool HasReachableQueueableCandidateIncludingPendingMealDelivery(
        CharacterActor actor,
        GridPathSearchResult searchResult,
        FacilityRole role)
    {
        return HasReachableQueueableCandidate(
            actor,
            searchResult,
            role,
            allowPendingMealDelivery: role == FacilityRole.Meal);
    }

    private static bool HasReachableQueueableCandidate(
        CharacterActor actor,
        GridPathSearchResult searchResult,
        FacilityRole role,
        bool allowPendingMealDelivery)
    {
        if (actor == null
            || searchResult == null
            || role == FacilityRole.None)
        {
            return false;
        }

        FacilityScoringContext scoringContext =
            FacilityScoringContext.RequireFromActor(actor);
        IReadOnlyList<BuildableObject> source =
            GetCandidateSource(actor, searchResult, role);
        for (int sourceIndex = 0; sourceIndex < source.Count; sourceIndex++)
        {
            BuildableObject building = source[sourceIndex];
            if (IsReachableFromSearch(actor, searchResult, building)
                && IsQueueableCandidate(
                    actor,
                    building,
                    role,
                    scoringContext,
                    allowPendingMealDelivery,
                    out _))
            {
                return true;
            }
        }

        return false;
    }

    public static bool TryGetMinimumQueueableServiceEta(
        CharacterActor actor,
        GridPathSearchResult searchResult,
        FacilityRole role,
        out float etaSeconds,
        BuildableObject requiredDestination = null)
    {
        etaSeconds = float.PositiveInfinity;
        if (actor == null
            || searchResult == null
            || role == FacilityRole.None)
        {
            return false;
        }

        FacilityScoringContext scoringContext =
            FacilityScoringContext.RequireFromActor(actor);
        IReadOnlyList<BuildableObject> source =
            GetCandidateSource(actor, searchResult, role);
        float? stayDurationMultiplier = null;
        for (int sourceIndex = 0; sourceIndex < source.Count; sourceIndex++)
        {
            BuildableObject building = source[sourceIndex];
            if ((requiredDestination != null && building != requiredDestination)
                || !IsReachableFromSearch(actor, searchResult, building)
                || !IsQueueableCandidate(
                    actor,
                    building,
                    role,
                    scoringContext,
                    out _)
                // Supply awaiting an unbounded delivery has no finite service ETA.
                || !HasImmediateUseResources(actor, building))
            {
                continue;
            }

            int capacity = Mathf.Max(1, building.EffectiveCapacity);
            int reservationsAhead = GetVisitReservationsAhead(actor, building);
            // IsQueueableCandidate already verified this visitor's prepared servings.
            int peopleAhead = Mathf.Max(0, building.CurrentUserCount)
                + Mathf.Max(0, reservationsAhead);
            int serviceWaves = Mathf.Max(
                1,
                Mathf.CeilToInt((peopleAhead + 1f) / capacity));
            float serviceSeconds = building.Facility != null
                ? Mathf.Max(0.1f, building.Facility.useDuration)
                : 1f;
            if ((role & FacilityRole.Meal) != 0)
            {
                serviceSeconds = Mathf.Max(
                    serviceSeconds,
                    PhysicalMealServiceSeconds);
            }
            stayDurationMultiplier ??= Mathf.Max(0.1f,
                actor.BuildingVisitor.VisitorSnapshot.StayDurationMultiplier);
            serviceSeconds *= stayDurationMultiplier.Value;
            float travelSeconds = GetEstimatedTravelCells(
                    actor,
                    building,
                    searchResult)
                * EstimatedFacilityTravelSecondsPerCell;
            float candidateEta = travelSeconds
                + serviceWaves * serviceSeconds;
            etaSeconds = Mathf.Min(etaSeconds, candidateEta);
        }

        return !float.IsInfinity(etaSeconds);
    }

    public static bool HasCandidate(
        CharacterActor actor,
        GridPathSearchResult searchResult,
        FacilityRole role,
        System.Predicate<BuildableObject> additionalPredicate)
    {
        if (role == FacilityRole.None)
        {
            return false;
        }

        if (searchResult == null
            && additionalPredicate == null
            && actor != null
            && actor.Brain != null
            && actor.Brain.TryGetRuntimeGrid(out Grid activeGrid))
        {
            IFacilityCandidateCache cache =
                RequireFacilityCandidateCache(actor);
            FacilityRole availableRoles = cache.GetAvailableRoles(activeGrid);
            return (availableRoles & role) != 0
                || cache.HasPendingIndexBuild;
        }

        ICharacterAiPerformanceRecorder recorder = actor?.Brain?.PerformanceRecorder;
        long started = recorder?.DetailedCollectionEnabled == true
            ? Stopwatch.GetTimestamp()
            : 0L;
        try
        {
            FacilityScoringContext scoringContext =
                FacilityScoringContext.RequireFromActor(actor);
            IReadOnlyList<BuildableObject> source = GetCandidateSource(actor, searchResult, role);
            for (int sourceIndex = 0; sourceIndex < source.Count; sourceIndex++)
            {
                BuildableObject building = source[sourceIndex];
                if (IsReachableCandidate(
                        actor,
                        searchResult,
                        building,
                        role,
                        scoringContext)
                    && (additionalPredicate == null
                        || additionalPredicate(building)))
                {
                    return true;
                }
            }

            return false;
        }
        finally
        {
            if (started != 0L)
            {
                recorder.Record(
                    AiPerformanceCategory.FacilityAvailability,
                    (Stopwatch.GetTimestamp() - started)
                    * 1000.0
                    / Stopwatch.Frequency);
            }
        }
    }

    public static bool TrySelectBestIncremental(
        CharacterActor actor,
        GridPathSearchResult searchResult,
        FacilityRole role,
        FacilityScoringContext scoringContext,
        out BuildableObject bestBuilding,
        out bool pending)
    {
        return TrySelectBestIncremental(
            actor,
            searchResult,
            role,
            scoringContext,
            additionalPredicate: null,
            out bestBuilding,
            out pending);
    }

    public static bool TrySelectBestIncremental(
        CharacterActor actor,
        GridPathSearchResult searchResult,
        FacilityRole role,
        FacilityScoringContext scoringContext,
        System.Predicate<BuildableObject> additionalPredicate,
        out BuildableObject bestBuilding,
        out bool pending)
    {
        bestBuilding = null;
        pending = false;
        if (role == FacilityRole.None)
        {
            return false;
        }

        if (searchResult != null)
        {
            return TrySelectBest(
                actor,
                searchResult,
                role,
                scoringContext,
                additionalPredicate,
                out bestBuilding);
        }

        if (actor == null
            || actor.Brain == null
            || !actor.Brain.TryGetRuntimeGrid(out Grid grid))
        {
            return false;
        }

        double sliceMilliseconds = actor.FrameWorkBudget?.GetSliceMilliseconds(
                DynamicFrameWorkDomain.AiDecision,
                0.02,
                0.15)
            ?? 0.15;
        IFacilityCandidateCache cache =
            RequireFacilityCandidateCache(actor);
        if (!cache.TryGetNearestCandidates(
                grid,
                role,
                actor.GetNowXY(),
                MaximumFullyScoredCandidates,
                sliceMilliseconds,
                out IReadOnlyList<BuildableObject> candidates))
        {
            pending = true;
            return false;
        }

        if (TrySelectBestFromCandidates(
            actor,
            candidates,
            role,
            scoringContext,
            additionalPredicate,
            out bestBuilding))
            return true;
        return TrySelectEligibleAlternatives(actor,
            cache.GetCandidates(grid, role), searchResult: null, role,
            scoringContext, additionalPredicate, out bestBuilding);
    }

    public static bool TrySelectBest(
        CharacterActor actor,
        GridPathSearchResult searchResult,
        FacilityRole role,
        FacilityScoringContext scoringContext,
        out BuildableObject bestBuilding)
    {
        return TrySelectBest(
            actor,
            searchResult,
            role,
            scoringContext,
            additionalPredicate: null,
            out bestBuilding);
    }

    private static bool TrySelectBest(
        CharacterActor actor,
        GridPathSearchResult searchResult,
        FacilityRole role,
        FacilityScoringContext scoringContext,
        System.Predicate<BuildableObject> additionalPredicate,
        out BuildableObject bestBuilding)
    {
        bestBuilding = null;
        if (role == FacilityRole.None)
        {
            return false;
        }

        ICharacterAiPerformanceRecorder recorder =
            actor?.Brain?.PerformanceRecorder;
        long sourceStarted = recorder?.DetailedCollectionEnabled == true
            ? Stopwatch.GetTimestamp()
            : 0L;
        IReadOnlyList<BuildableObject> source =
            GetCandidateSource(actor, searchResult, role);
        if (sourceStarted != 0L)
        {
            recorder.Record(
                AiPerformanceCategory.FacilityCandidateSource,
                (Stopwatch.GetTimestamp() - sourceStarted)
                * 1000.0
                / Stopwatch.Frequency);
        }

        long loopStarted = recorder?.DetailedCollectionEnabled == true
            ? Stopwatch.GetTimestamp()
            : 0L;
        int shortlistCount = BuildScoringShortlist(actor, source);
        bool selected = TrySelectEquivalentAware(
            actor,
            source,
            shortlistCount,
            source.Count > MaximumFullyScoredCandidates,
            role,
            searchResult,
            scoringContext,
            additionalPredicate,
            requirePositiveScore: true,
            out bestBuilding,
            out CharacterAiUtilityBreakdown bestBreakdown,
            out float bestScore);
        ClearScoringShortlist(source, shortlistCount);
        if (loopStarted != 0L)
        {
            recorder.Record(
                AiPerformanceCategory.FacilityCandidateLoop,
                (Stopwatch.GetTimestamp() - loopStarted)
                * 1000.0
                / Stopwatch.Frequency);
        }

        if (bestBuilding != null)
        {
            RecordFacilityBreakdown(actor, bestBreakdown, bestScore);
        }

        return selected || TrySelectEligibleAlternatives(actor, source, searchResult,
            role, scoringContext, additionalPredicate, out bestBuilding);
    }

    private static bool TrySelectEligibleAlternatives(
        CharacterActor actor,
        IReadOnlyList<BuildableObject> source,
        GridPathSearchResult searchResult,
        FacilityRole role,
        FacilityScoringContext context,
        System.Predicate<BuildableObject> additionalPredicate,
        out BuildableObject bestBuilding)
    {
        bestBuilding = null;
        if (source == null || source.Count <= MaximumFullyScoredCandidates)
            return false;
        // A ranking limit is not evidence that the role has no usable service.
        // Filter before ranking this recovery pass; utility scoring stays bounded.
        var eligible = new List<BuildableObject>();
        for (int index = 0; index < source.Count; index++)
        {
            BuildableObject building = source[index];
            if (CanScoreSelectionCandidate(actor, building, searchResult)
                && IsQueueableCandidate(actor, building, role, context, out _)
                && (additionalPredicate == null || additionalPredicate(building)))
                eligible.Add(building);
        }
        if (eligible.Count == 0) return false;
        int count = BuildScoringShortlist(actor, eligible);
        try
        {
            bool selected = TrySelectEquivalentAware(actor, eligible, count,
                eligible.Count > MaximumFullyScoredCandidates, role, searchResult,
                context, additionalPredicate: null, requirePositiveScore: true,
                out bestBuilding, out CharacterAiUtilityBreakdown breakdown, out float score);
            if (selected) RecordFacilityBreakdown(actor, breakdown, score);
            return selected;
        }
        finally { ClearScoringShortlist(eligible, count); }
    }

    private static bool TrySelectBestFromCandidates(
        CharacterActor actor,
        IReadOnlyList<BuildableObject> candidates,
        FacilityRole role,
        FacilityScoringContext scoringContext,
        System.Predicate<BuildableObject> additionalPredicate,
        out BuildableObject bestBuilding)
    {
        bestBuilding = null;
        if (candidates == null || candidates.Count == 0)
        {
            return false;
        }

        bool selected = TrySelectEquivalentAware(
            actor,
            candidates,
            candidates.Count,
            useThreadShortlist: false,
            role,
            searchResult: null,
            scoringContext,
            additionalPredicate,
            requirePositiveScore: true,
            out bestBuilding,
            out CharacterAiUtilityBreakdown bestBreakdown,
            out float bestScore);

        if (bestBuilding != null)
        {
            RecordFacilityBreakdown(actor, bestBreakdown, bestScore);
        }

        return selected;
    }

    private static bool TrySelectEquivalentAware(
        CharacterActor actor,
        IReadOnlyList<BuildableObject> source,
        int count,
        bool useThreadShortlist,
        FacilityRole role,
        GridPathSearchResult searchResult,
        FacilityScoringContext scoringContext,
        System.Predicate<BuildableObject> additionalPredicate,
        bool requirePositiveScore,
        out BuildableObject selectedBuilding,
        out CharacterAiUtilityBreakdown selectedBreakdown,
        out float selectedScore)
    {
        selectedBuilding = null;
        selectedBreakdown = null;
        selectedScore = float.MinValue;
        int selectedId = int.MaxValue;
        int selectedSourceIndex = -1;
        int safeCount = Mathf.Min(count, useThreadShortlist
            ? MaximumFullyScoredCandidates
            : source?.Count ?? 0);
        EnsureScoredCandidateBuffers(safeCount);
        System.Array.Clear(scoredCandidateValid, 0, safeCount);

        for (int index = 0; index < safeCount; index++)
        {
            BuildableObject building = useThreadShortlist
                ? scoringShortlist[index]
                : source[index];
            if (!CanScoreSelectionCandidate(actor, building, searchResult)
                || !IsQueueableCandidate(
                    actor,
                    building,
                    role,
                    scoringContext,
                    out _))
            {
                continue;
            }

            if (additionalPredicate != null
                && !additionalPredicate(building))
            {
                continue;
            }

            float score = ScoreCandidateWithBreakdown(
                actor,
                building,
                role,
                searchResult,
                scoringContext,
                out CharacterAiUtilityBreakdown breakdown);
            scoredCandidateValues[index] = score;
            scoredCandidateBreakdowns[index] = breakdown;
            scoredCandidateValid[index] = true;
            if ((requirePositiveScore && score <= 0f)
                || (selectedBuilding != null
                    && score < selectedScore
                    && !Mathf.Approximately(score, selectedScore)))
            {
                continue;
            }

            if (selectedBuilding == null
                || score > selectedScore
                || (Mathf.Approximately(score, selectedScore)
                    && building.id < selectedId))
            {
                selectedBuilding = building;
                selectedBreakdown = breakdown;
                selectedScore = score;
                selectedId = building.id;
                selectedSourceIndex = index;
            }
        }

        if (selectedBuilding == null || actor == null)
        {
            return selectedBuilding != null;
        }

        CharacterAiNaturalnessSettingsSO settings =
            CharacterAiNaturalnessSettingsResolver.Require(actor);
        float tolerance = settings.EquivalentFacilityUtilityTolerance;
        float minimumSavings = settings.EquivalentFacilityMinimumTravelSavingsCells;
        if (tolerance <= 0f || minimumSavings <= 0f)
        {
            return true;
        }

        BuildableObject scoreLeader = selectedBuilding;
        float scoreLeaderSpeciesAffinity = GetSpeciesAffinityBias(actor, scoreLeader);
        CharacterAiUtilityBreakdown scoreLeaderBreakdown = selectedBreakdown;
        float scoreLeaderScore = selectedScore;
        float scoreLeaderTravel = GetEstimatedFacilityAccessCells(
            actor,
            scoreLeader,
            searchResult);
        BuildableObject nearestEquivalent = scoreLeader;
        CharacterAiUtilityBreakdown nearestBreakdown = scoreLeaderBreakdown;
        float nearestScore = scoreLeaderScore;
        float nearestTravel = scoreLeaderTravel;
        int nearestId = scoreLeader.id;

        for (int index = 0; index < safeCount; index++)
        {
            if (index == selectedSourceIndex)
            {
                continue;
            }

            if (!scoredCandidateValid[index])
            {
                continue;
            }

            BuildableObject building = useThreadShortlist
                ? scoringShortlist[index]
                : source[index];
            float score = scoredCandidateValues[index];
            CharacterAiUtilityBreakdown breakdown =
                scoredCandidateBreakdowns[index];
            float candidateSpeciesAffinity = GetSpeciesAffinityBias(actor, building);
            if ((requirePositiveScore && score <= 0f)
                || score + tolerance < scoreLeaderScore
                // A preferred or disliked facility is not equivalent to a
                // neutral one. The proximity nudge must never erase authored
                // species identity merely because their final scores are close.
                || !Mathf.Approximately(
                    candidateSpeciesAffinity,
                    scoreLeaderSpeciesAffinity))
            {
                continue;
            }

            float travel = GetEstimatedFacilityAccessCells(actor, building, searchResult);
            if (travel < nearestTravel
                || (Mathf.Approximately(travel, nearestTravel)
                    && (score > nearestScore
                        || (Mathf.Approximately(score, nearestScore)
                            && building.id < nearestId))))
            {
                nearestEquivalent = building;
                nearestBreakdown = breakdown;
                nearestScore = score;
                nearestTravel = travel;
                nearestId = building.id;
            }
        }

        if (scoreLeaderTravel - nearestTravel >= minimumSavings)
        {
            selectedBuilding = nearestEquivalent;
            selectedBreakdown = nearestBreakdown;
            selectedScore = nearestScore;
        }

        RecordDistantFacilitySelection(
            actor,
            role,
            selectedBuilding,
            selectedBreakdown,
            selectedScore,
            GetEstimatedTravelCells(actor, selectedBuilding, searchResult),
            source,
            safeCount,
            useThreadShortlist,
            selectedSourceIndex,
            searchResult);

        return true;
    }

    private static void RecordDistantFacilitySelection(
        CharacterActor actor,
        FacilityRole role,
        BuildableObject selected,
        CharacterAiUtilityBreakdown selectedBreakdown,
        float selectedScore,
        float selectedTravel,
        IReadOnlyList<BuildableObject> source,
        int count,
        bool useThreadShortlist,
        int selectedSourceIndex,
        GridPathSearchResult searchResult)
    {
        if (actor == null
            || selected == null
            || float.IsInfinity(selectedTravel))
        {
            return;
        }

        BuildableObject nearest = selected;
        CharacterAiUtilityBreakdown nearestBreakdown = selectedBreakdown;
        float nearestScore = selectedScore;
        float nearestTravel = selectedTravel;
        for (int index = 0; index < count; index++)
        {
            if (index == selectedSourceIndex || !scoredCandidateValid[index])
            {
                continue;
            }

            BuildableObject candidate = useThreadShortlist
                ? scoringShortlist[index]
                : source[index];
            float travel = GetEstimatedTravelCells(actor, candidate, searchResult);
            if (travel < nearestTravel
                || (Mathf.Approximately(travel, nearestTravel)
                    && candidate.id < nearest.id))
            {
                nearest = candidate;
                nearestBreakdown = scoredCandidateBreakdowns[index];
                nearestScore = scoredCandidateValues[index];
                nearestTravel = travel;
            }
        }

        float extraTravel = selectedTravel - nearestTravel;
        if (nearest == selected || extraTravel < 4f)
        {
            return;
        }

        actor.PublishDomainEvent(new CharacterAiDistantFacilitySelectionEvent(
            actor,
            role,
            GetFacilityLabel(selected),
            selected.centerPos.x,
            selected.centerPos.y,
            selectedScore,
            selectedTravel,
            CharacterAiUtilityBreakdownEvidence.Capture(
                selectedBreakdown,
                selectedScore),
            GetFacilityLabel(nearest),
            nearest.centerPos.x,
            nearest.centerPos.y,
            nearestScore,
            nearestTravel,
            CharacterAiUtilityBreakdownEvidence.Capture(
                nearestBreakdown,
                nearestScore),
            extraTravel));
    }

    private static void EnsureScoredCandidateBuffers(int count)
    {
        int capacity = Mathf.Max(MaximumFullyScoredCandidates, count);
        if (scoredCandidateValues == null
            || scoredCandidateValues.Length < capacity)
        {
            scoredCandidateValues = new float[capacity];
            scoredCandidateBreakdowns =
                new CharacterAiUtilityBreakdown[capacity];
            scoredCandidateValid = new bool[capacity];
        }
    }

    private static bool CanScoreSelectionCandidate(
        CharacterActor actor,
        BuildableObject building,
        GridPathSearchResult searchResult)
    {
        return building != null
            && !building.isDestroy
            && (searchResult == null
                || IsReachableFromSearch(actor, searchResult, building));
    }

    public static bool IsCandidate(
        CharacterActor actor,
        BuildableObject building,
        FacilityRole role,
        out string rejectReason)
    {
        return IsCandidate(
            actor,
            building,
            role,
            FacilityScoringContext.RequireFromActor(actor),
            out rejectReason);
    }

    public static bool IsCandidate(
        CharacterActor actor,
        BuildableObject building,
        FacilityRole role,
        FacilityScoringContext scoringContext,
        out string rejectReason)
    {
        rejectReason = string.Empty;
        if (building == null)
        {
            rejectReason = "시설 없음";
            return false;
        }

        if (!building.SupportsFacilityRole(role))
        {
            rejectReason = "role mismatch";
            return false;
        }

        if (!scoringContext.IsFacilityRoleAvailable(building, role, out rejectReason))
        {
            return false;
        }

        if (actor != null
            && actor.Blackboard != null
            && actor.Blackboard.IsFacilityCoolingDown(building, out float remainingSeconds))
        {
            rejectReason = $"AI facility cooldown {remainingSeconds:0.0}s";
            return false;
        }

        if (!building.CanVisit(actor, out rejectReason))
        {
            return false;
        }

        // A role-compatible fixture is not necessarily able to serve a meal.
        // Empty cooking/service fixtures used to suppress the field-ration
        // fallback and strand founders until emergency starvation. Workers
        // must use the same physical-meal availability authority that the
        // facility will call at execution time. Visitors retain retail/service
        // selection semantics and are filtered by their purchase rules below.
        if (role == FacilityRole.Meal
            && actor != null
            && CharacterWorkRoleUtility.TryGetWork(actor, out _)
            && !HasPhysicalMealAvailable(actor, building, out rejectReason))
        {
            return false;
        }

        if (building is IRetailFacility shop
            && actor != null
            && actor.TryGetAbility(out AbilityShopping shopping)
            && !shopping.CanBuyFrom(shop, out rejectReason))
        {
            return false;
        }

        return true;
    }

    internal static bool IsQueueableCandidate(
        CharacterActor actor,
        BuildableObject building,
        FacilityRole role,
        FacilityScoringContext scoringContext,
        out string rejectReason)
    {
        return IsQueueableCandidate(
            actor,
            building,
            role,
            scoringContext,
            allowPendingMealDelivery: false,
            out rejectReason);
    }

    private static bool IsQueueableCandidate(
        CharacterActor actor,
        BuildableObject building,
        FacilityRole role,
        FacilityScoringContext scoringContext,
        bool allowPendingMealDelivery,
        out string rejectReason)
    {
        rejectReason = string.Empty;
        if (building == null)
        {
            rejectReason = "facility missing";
            return false;
        }

        if (!building.SupportsFacilityRole(role))
        {
            rejectReason = "role mismatch";
            return false;
        }

        if (!scoringContext.IsFacilityRoleAvailable(
                building,
                role,
                out rejectReason)
            || !building.CanQueueVisit(actor, out rejectReason))
        {
            return false;
        }

        if (role == FacilityRole.Meal
            && CharacterWorkRoleUtility.TryGetWork(actor, out _)
            && !HasPhysicalMealAvailable(
                actor,
                building,
                allowPendingMealDelivery,
                out rejectReason,
                requiredPreparedServings: allowPendingMealDelivery
                    ? 1 : GetVisitReservationsAhead(actor, building) + 1))
        {
            return false;
        }

        if (building is IRetailFacility shop
            && actor.TryGetAbility(out AbilityShopping shopping)
            && !shopping.CanBuyFrom(shop, out rejectReason))
        {
            return false;
        }

        return true;
    }

    internal static bool HasPhysicalMealAvailable(
        CharacterActor actor,
        BuildableObject building,
        out string rejectReason)
    {
        return HasPhysicalMealAvailable(
            actor,
            building,
            allowPendingMealDelivery: false,
            out rejectReason,
            requiredPreparedServings: GetVisitReservationsAhead(actor, building) + 1);
    }

    private static int GetVisitReservationsAhead(CharacterActor actor, BuildableObject building)
    {
        // Arrived visitors use the actual FIFO position. Before arrival, account
        // for other committed approaches and exclude this actor's own renewal.
        // Current users already reserved/consumed their meal or water at admission.
        int ownQueuePosition = building.GetVisitQueuePosition(actor.BuildingVisitor);
        return ownQueuePosition > 0
            ? ownQueuePosition - 1
            : Mathf.Max(0, building.ActiveVisitReservationCount
                - (building.HasVisitReservation(actor.BuildingVisitor) ? 1 : 0));
    }

    private static bool HasPhysicalMealAvailable(
        CharacterActor actor,
        BuildableObject building,
        bool allowPendingMealDelivery,
        out string rejectReason,
        int requiredPreparedServings = 1)
    {
        bool available;
        CharacterConsumablesFailure failure;
        switch (building)
        {
            case Facility facility:
                available = facility.HasMealAvailableFor(actor, out failure, includeDeliveryPending: allowPendingMealDelivery, requiredPreparedServings);
                break;
            case Shop shop:
                available = shop.HasMealAvailableFor(actor, out failure, includeDeliveryPending: allowPendingMealDelivery, requiredPreparedServings);
                break;
            default:
                rejectReason = "meal facility has no physical consumption authority";
                return false;
        }

        // DeliveryPending means that a remote source may eventually be routed
        // into this fixture; it is not a meal the actor can consume now. The
        // primitive fallback must remain eligible until physical food is
        // already committed to the facility buffer.
        available &= !failure.IsFailure
            || allowPendingMealDelivery
                && failure.Code == CharacterConsumablesFailureCode.DeliveryPending;

        rejectReason = available
            ? string.Empty
            : $"meal unavailable: {failure.Code} "
                + string.Join(",", failure.Parameters);
        return available;
    }

    public static float ScoreCandidate(
        CharacterActor actor,
        BuildableObject building,
        FacilityRole role,
        GridPathSearchResult searchResult,
        FacilityScoringContext scoringContext)
    {
        return ScoreCandidateWithBreakdown(
            actor,
            building,
            role,
            searchResult,
            scoringContext,
            out _);
    }

    public static float ScoreCandidateWithBreakdown(
        CharacterActor actor,
        BuildableObject building,
        FacilityRole role,
        GridPathSearchResult searchResult,
        FacilityScoringContext scoringContext,
        out CharacterAiUtilityBreakdown breakdown)
    {
        AIBrain brain = actor?.Brain;
        bool useDecisionCache = brain != null
            && searchResult == null
            && !actor.ShouldCollectDetailedAiDiagnostics;
        if (useDecisionCache
            && brain.TryGetCachedFacilityScore(building, role, out float cachedScore))
        {
            breakdown = null;
            return cachedScore;
        }

        ICharacterAiPerformanceRecorder recorder = brain?.PerformanceRecorder;
        long started = recorder?.DetailedCollectionEnabled == true
            ? Stopwatch.GetTimestamp()
            : 0L;
        try
        {
            float score = ScoreCandidateWithBreakdownCore(
                actor,
                building,
                role,
                searchResult,
                scoringContext,
                out breakdown);
            if (useDecisionCache)
            {
                brain.CacheFacilityScore(building, role, score);
            }

            return score;
        }
        finally
        {
            if (started != 0L)
            {
                recorder.Record(
                    AiPerformanceCategory.FacilityScoring,
                    (Stopwatch.GetTimestamp() - started)
                    * 1000.0
                    / Stopwatch.Frequency);
            }
        }
    }

    public static string DescribeCandidateForDiagnostics(
        CharacterActor actor,
        BuildableObject building,
        FacilityRole role,
        GridPathSearchResult searchResult)
    {
        if (building == null)
        {
            return "facility=null";
        }

        FacilityScoringContext context =
            FacilityScoringContext.RequireFromActor(actor);
        bool queueable = IsQueueableCandidate(
            actor,
            building,
            role,
            context,
            out string queueReason);
        bool immediate = IsCandidate(
            actor,
            building,
            role,
            context,
            out string immediateReason);
        bool reachable = IsReachableFromSearch(actor, searchResult, building);
        CharacterAiUtilityBreakdown breakdown = null;
        float score = queueable && reachable
            ? ScoreCandidateWithBreakdown(
                actor,
                building,
                role,
                searchResult,
                context,
                out breakdown)
            : 0f;
        float travel = reachable
            ? GetEstimatedTravelCells(actor, building, searchResult)
            : float.PositiveInfinity;
        string scoreDetail = queueable && reachable
            ? (breakdown?.ToCompactString(6) ?? $"score={score:0.###}")
            : string.Empty;
        return $"facility={GetFacilityLabel(building)}@{building.centerPos}"
            + $"; role={role}; reachable={reachable}; queueable={queueable}:{queueReason}"
            + $"; immediate={immediate}:{immediateReason}; score={score:0.###}"
            + $"; travel={travel:0.##}; users={building.CurrentUserCount}"
            + $"; reservations={building.ActiveVisitReservationCount}"
            + $"; waiting={building.WaitingVisitReservationCount}"
            + $"; capacity={building.EffectiveCapacity}; why={scoreDetail}";
    }

    private static float ScoreCandidateWithBreakdownCore(
        CharacterActor actor,
        BuildableObject building,
        FacilityRole role,
        GridPathSearchResult searchResult,
        FacilityScoringContext scoringContext,
        out CharacterAiUtilityBreakdown breakdown)
    {
        breakdown = null;
        long stageStarted = BeginSlowFacilityStage(actor);
        if (!IsQueueableCandidate(actor, building, role, scoringContext, out _))
        {
            return 0f;
        }
        RecordSlowFacilityStage(actor, building, "candidate", ref stageStarted);

        FacilityRole matchedRole = GetBestMatchedRole(actor, building, role);
        float desireScore = GetNeedScore(actor, matchedRole);
        RecordSlowFacilityStage(actor, building, "need", ref stageStarted);
        float preferenceScore = GetPreferenceScore(actor, building, matchedRole);
        RecordSlowFacilityStage(actor, building, "preference", ref stageStarted);
        float stockScore = GetStockScore(building);
        RecordSlowFacilityStage(actor, building, "stock", ref stageStarted);
        float affordabilityScore = GetAffordabilityScore(actor, building);
        RecordSlowFacilityStage(actor, building, "affordability", ref stageStarted);
        float crowdScore = GetCrowdScore(actor, building);
        RecordSlowFacilityStage(actor, building, "crowd", ref stageStarted);
        float distanceScore = GetDistanceScore(actor, building, searchResult);
        RecordSlowFacilityStage(actor, building, "distance", ref stageStarted);
        float travelOpportunityPenalty = GetFacilityTimeOpportunityPenalty(actor,
            GetEstimatedFacilityAccessCells(actor, building, searchResult));
        RecordSlowFacilityStage(actor, building, "travel-penalty", ref stageStarted);
        float noveltyScore = GetNoveltyScore(actor, building);
        RecordSlowFacilityStage(actor, building, "novelty", ref stageStarted);
        float reputationBias = GetReputationBias(actor, building, scoringContext);
        float roomScore = scoringContext.GetRoomUtilityScore(building, matchedRole);
        float cultureBias = scoringContext.GetCulturePreferenceBias(
            actor,
            building,
            matchedRole);
        float facilityStateScore = GetFacilityStateScore(building);
        RecordSlowFacilityStage(actor, building, "social-room-culture", ref stageStarted);
        float memoryScore = actor != null && actor.AiMemory != null
            ? actor.AiMemory.GetFacilityMemoryScore(building)
            : 0.5f;
        RecordSlowFacilityStage(actor, building, "memory", ref stageStarted);
        CharacterAiWorldSignalSnapshot signals = actor?.WorldSignalQuery?.Capture(
                actor,
                GetBranchForRole(matchedRole),
                building,
                searchResult)
            ?? CharacterAiWorldSignalSnapshot.Neutral;
        RecordSlowFacilityStage(actor, building, "world-signal", ref stageStarted);
        float queueScore = Mathf.Clamp01(1f - signals.QueuePressure);
        float socialScore = ResolveSocialFacilityScore(matchedRole, signals);
        float weatherScore = Mathf.Clamp01(1f - signals.WeatherPressure);
        float pathScore = signals.PathConfidence;
        float fatigueScore = Mathf.Clamp01(1f - signals.RecentFailurePressure);
        float scheduleScore = signals.ScheduleScore;
        float speciesAffinityBias = GetSpeciesAffinityBias(actor, building);

        float score =
            desireScore * 0.26f
            + preferenceScore * 0.14f
            + stockScore * 0.1f
            + affordabilityScore * 0.07f
            + crowdScore * 0.06f
            + distanceScore * 0.05f
            + noveltyScore * 0.04f
            + roomScore * 0.1f
            + facilityStateScore * 0.04f
            + memoryScore * 0.04f
            + queueScore * 0.05f
            + socialScore * 0.03f
            + weatherScore * 0.02f
            + pathScore * 0.03f
            + fatigueScore * 0.02f
            + scheduleScore * 0.02f
            + cultureBias
            + reputationBias
            - travelOpportunityPenalty;

        float finalScore = ApplySpeciesAffinityBias(score, speciesAffinityBias);
        RecordSlowFacilityStage(actor, building, "combine", ref stageStarted);
        if (actor != null && !actor.ShouldCollectDetailedAiDiagnostics)
        {
            return finalScore;
        }

        breakdown = new CharacterAiUtilityBreakdown(
            CharacterAiUtilityText.GetIntention(GetBranchForRole(matchedRole)),
            GetFacilityLabel(building),
            true);
        breakdown.Add(CharacterAiUtilityFactorKind.Need, desireScore, 0.3f, FacilityRoleDisplayName(matchedRole));
        breakdown.Add(CharacterAiUtilityFactorKind.Personality, preferenceScore, 0.17f, "개인 취향");
        breakdown.Add(CharacterAiUtilityFactorKind.Stock, stockScore, 0.12f, "재고");
        breakdown.Add(CharacterAiUtilityFactorKind.Crowd, crowdScore, 0.08f, "혼잡");
        breakdown.Add(CharacterAiUtilityFactorKind.Distance, distanceScore, 0.06f, "거리");
        breakdown.Add(CharacterAiUtilityFactorKind.Queue, queueScore, 0.05f, "대기열");
        breakdown.Add(CharacterAiUtilityFactorKind.Room, roomScore, 0.11f, "방 환경");
        breakdown.Add(CharacterAiUtilityFactorKind.Memory, memoryScore, 0.05f, "최근 기억");
        breakdown.Add(CharacterAiUtilityFactorKind.Reservation, facilityStateScore, 0.04f, "시설 상태");
        breakdown.Add(CharacterAiUtilityFactorKind.PathConfidence, pathScore, 0.03f, "경로 신뢰");
        breakdown.Add(CharacterAiUtilityFactorKind.Social, socialScore, 0.03f, "주변 분위기");
        breakdown.Add(CharacterAiUtilityFactorKind.Novelty, noveltyScore, 0.03f, "새로움");
        breakdown.Add(CharacterAiUtilityFactorKind.Schedule, scheduleScore, 0.02f, "일정");
        breakdown.SetFinalScore(finalScore);
        return finalScore;
    }

    private static long BeginSlowFacilityStage(CharacterActor actor)
    {
        return actor?.Brain?.PerformanceRecorder?.SlowTraceEnabled == true
            ? Stopwatch.GetTimestamp()
            : 0L;
    }

    private static void RecordSlowFacilityStage(
        CharacterActor actor,
        BuildableObject building,
        string stage,
        ref long started)
    {
        if (started == 0L)
        {
            return;
        }

        long finished = Stopwatch.GetTimestamp();
        string buildingName = building == null ? "none" : building.name;
        actor.Brain.PerformanceRecorder.RecordSlowOperation(
            $"facility:{stage}:{buildingName}",
            actor,
            null,
            null,
            (finished - started) * 1000.0 / Stopwatch.Frequency);
        // Slow tracing can emit a console line. Start the next interval only
        // after that diagnostic work so logging time is never charged to the
        // following gameplay stage.
        started = Stopwatch.GetTimestamp();
    }

    private static float GetSpeciesAffinityBias(CharacterActor actor, BuildableObject building)
    {
        CharacterIdentity identity = actor != null ? actor.Identity : null;
        string speciesTag = identity != null ? identity.SpeciesTag : string.Empty;
        BuildingSO data = building != null ? building.BuildingData : null;
        if (string.IsNullOrWhiteSpace(speciesTag) || data == null)
        {
            return 0f;
        }

        if (data.IsPreferredSpecies(speciesTag))
        {
            return 0.35f;
        }

        if (data.IsDislikedSpecies(speciesTag))
        {
            return -0.35f;
        }

        return 0f;
    }

    private static float ApplySpeciesAffinityBias(float score, float bias)
    {
        score = Mathf.Clamp01(score);
        // Species affinity is an authored categorical identity. Its former
        // 35%-of-remaining-headroom blend was too weak for a preferred distant
        // facility to beat a nearby neutral one. Keep a monotonic blend (rather
        // than a saturating flat addition) so novelty, crowding and memory can
        // still distinguish two preferred facilities.
        if (bias > 0f)
        {
            float preferredBlend = Mathf.Clamp01(bias * 2.2f);
            return Mathf.Lerp(score, 1f, preferredBlend);
        }

        if (bias < 0f)
        {
            return score * (1f - Mathf.Clamp01(-bias));
        }

        return score;
    }

    public static float GetNeedScore(CharacterActor actor, FacilityRole role)
    {
        if (HasMultipleRoles(role))
        {
            float highestNeed = 0f;
            foreach (FacilityRole scoredRole in ScoredRoles)
            {
                if ((role & scoredRole) == 0) continue;

                highestNeed = Mathf.Max(highestNeed, GetNeedScore(actor, scoredRole));
            }

            return highestNeed;
        }

        CharacterStats stats = actor != null ? actor.Stats : null;
        if (stats == null)
        {
            return 0.5f;
        }

        return role switch
        {
            FacilityRole.Meal => GetLowStatNeed(actor, CharacterCondition.HUNGER),
            FacilityRole.Purchase => Mathf.Max(
                GetLowStatNeed(actor, CharacterCondition.FUN),
                GetLowStatNeed(actor, CharacterCondition.MOOD) * 0.6f),
            FacilityRole.Rest => Mathf.Max(
                GetLowStatNeed(actor, CharacterCondition.SLEEP),
                GetLowStatNeed(actor, CharacterCondition.MOOD) * 0.4f,
                GetExpeditionRecoveryNeed(actor)),
            FacilityRole.Training => GetLowStatNeed(actor, CharacterCondition.FUN),
            FacilityRole.Research => GetLowStatNeed(actor, CharacterCondition.FUN),
            FacilityRole.Mana => GetLowStatNeed(actor, CharacterCondition.MOOD),
            FacilityRole.Toilet => GetLowStatNeed(actor, CharacterCondition.EXCRETION),
            FacilityRole.Hygiene => Mathf.Max(
                GetLowStatNeed(actor, CharacterCondition.HYGIENE),
                GetExpeditionStressNeed(actor) * 0.75f),
            FacilityRole.Entertainment => GetLowStatNeed(
                actor,
                CharacterCondition.FUN),
            _ => 0.5f
        };
    }

    public static float GetExpeditionRecoveryNeed(CharacterActor actor)
    {
        return Mathf.Max(
            actor != null ? actor.InjurySeverity : 0f,
            GetExpeditionStressNeed(actor));
    }

    private static IReadOnlyList<BuildableObject> GetCandidateSource(
        CharacterActor actor,
        GridPathSearchResult searchResult,
        FacilityRole role)
    {
        if (searchResult != null)
        {
            return RequireFacilityCandidateCache(actor).GetCandidates(searchResult.sourceGrid, role);
        }

        if (actor != null
            && actor.Brain != null
            && actor.Brain.TryGetRuntimeGrid(out Grid grid))
        {
            return RequireFacilityCandidateCache(actor).GetCandidates(grid, role);
        }

        return System.Array.Empty<BuildableObject>();
    }

    private static int BuildScoringShortlist(
        CharacterActor actor,
        IReadOnlyList<BuildableObject> source)
    {
        if (source == null)
        {
            return 0;
        }

        if (source.Count <= MaximumFullyScoredCandidates)
        {
            return source.Count;
        }

        scoringShortlist ??=
            new BuildableObject[MaximumFullyScoredCandidates];
        scoringShortlistCosts ??=
            new int[MaximumFullyScoredCandidates];

        Vector2Int origin = actor != null ? actor.GetNowXY() : Vector2Int.zero;
        int selectedCount = 0;
        int worstIndex = -1;
        int worstCost = int.MinValue;
        for (int sourceIndex = 0; sourceIndex < source.Count; sourceIndex++)
        {
            BuildableObject building = source[sourceIndex];
            if (building == null || building.isDestroy)
            {
                continue;
            }

            int cost = EstimateCandidateDistance(origin, building);
            if (selectedCount < MaximumFullyScoredCandidates)
            {
                scoringShortlist[selectedCount] = building;
                scoringShortlistCosts[selectedCount] = cost;
                if (cost > worstCost)
                {
                    worstCost = cost;
                    worstIndex = selectedCount;
                }

                selectedCount++;
                continue;
            }

            if (cost >= worstCost)
            {
                continue;
            }

            scoringShortlist[worstIndex] = building;
            scoringShortlistCosts[worstIndex] = cost;
            worstIndex = 0;
            worstCost = scoringShortlistCosts[0];
            for (int index = 1; index < selectedCount; index++)
            {
                if (scoringShortlistCosts[index] > worstCost)
                {
                    worstCost = scoringShortlistCosts[index];
                    worstIndex = index;
                }
            }
        }

        return selectedCount;
    }

    private static int EstimateCandidateDistance(
        Vector2Int origin,
        BuildableObject building)
    {
        IReadOnlyList<Vector2Int> positions = building.buildPoses;
        int best = int.MaxValue;
        if (positions != null)
        {
            for (int index = 0; index < positions.Count; index++)
            {
                Vector2Int candidate = positions[index];
                int distance = Mathf.Abs(origin.x - candidate.x)
                    + Mathf.Abs(origin.y - candidate.y) * 8;
                if (distance < best)
                {
                    best = distance;
                }
            }
        }

        return best != int.MaxValue
            ? best
            : Mathf.Abs(origin.x - building.centerPos.x)
                + Mathf.Abs(origin.y - building.centerPos.y) * 8;
    }

    private static void ClearScoringShortlist(
        IReadOnlyList<BuildableObject> source,
        int count)
    {
        if (source == null
            || source.Count <= MaximumFullyScoredCandidates
            || scoringShortlist == null)
        {
            return;
        }

        for (int index = 0; index < count; index++)
        {
            scoringShortlist[index] = null;
        }
    }

    private static IFacilityCandidateCache RequireFacilityCandidateCache(CharacterActor actor)
    {
        if (actor == null || actor.Brain == null)
        {
            throw new System.InvalidOperationException(
                $"{nameof(FacilityCandidateScorer)} requires an actor with {nameof(AIBrain)} for cached facility candidate lookup.");
        }

        return actor.Brain.RequireFacilityCandidateCache();
    }

    private static bool IsReachableCandidate(
        CharacterActor actor,
        GridPathSearchResult searchResult,
        BuildableObject building,
        FacilityRole role,
        FacilityScoringContext scoringContext)
    {
        if (!IsReachableFromSearch(actor, searchResult, building))
        {
            return false;
        }

        return IsCandidate(actor, building, role, scoringContext, out _);
    }

    private static FacilityRole GetBestMatchedRole(
        CharacterActor actor,
        BuildableObject building,
        FacilityRole requestedRoles)
    {
        if (building == null || requestedRoles == FacilityRole.None)
        {
            return requestedRoles;
        }

        FacilityRole bestRole = FacilityRole.None;
        float highestNeed = float.MinValue;
        foreach (FacilityRole role in ScoredRoles)
        {
            if ((requestedRoles & role) == 0 || !building.SupportsFacilityRole(role))
            {
                continue;
            }

            float need = GetNeedScore(actor, role);
            if (need > highestNeed)
            {
                highestNeed = need;
                bestRole = role;
            }
        }

        return bestRole != FacilityRole.None ? bestRole : requestedRoles;
    }

    private static bool HasMultipleRoles(FacilityRole role)
    {
        int value = (int)role;
        return value != 0 && (value & (value - 1)) != 0;
    }

    private static float GetLowStatNeed(CharacterActor actor, CharacterCondition condition)
    {
        CharacterStats stats = actor != null ? actor.Stats : null;
        if (stats == null
            || stats.Stats == null
            || !stats.Stats.TryGetValue(condition, out float value))
        {
            return 0.5f;
        }

        return Mathf.Clamp01(1f - (value / 100f));
    }

    private static float GetExpeditionStressNeed(CharacterActor actor)
    {
        CharacterLifecycle lifecycle = actor != null ? actor.Lifecycle : null;
        return Mathf.Clamp01((lifecycle?.ExpeditionRecovery?.stress ?? 0f) / 100f);
    }

    private static float GetPreferenceScore(
        CharacterActor actor,
        BuildableObject building,
        FacilityRole matchedRole)
    {
        float speciesTagPreferenceScore = GetSpeciesTagPreferenceScore(actor, building);
        float modelPreferenceScore = GetCharacterModelPreferenceScore(actor, building, matchedRole);
        float personaPreferenceScore = actor != null && actor.PersonaRuntime != null
            ? actor.PersonaRuntime.GetFacilityTagPreference(building)
            : 0.5f;
        return Mathf.Clamp01((speciesTagPreferenceScore + modelPreferenceScore + personaPreferenceScore) / 3f);
    }

    private static float GetSpeciesTagPreferenceScore(CharacterActor actor, BuildableObject building)
    {
        CharacterIdentity identity = actor != null ? actor.Identity : null;
        string speciesTag = identity != null ? identity.SpeciesTag : string.Empty;
        if (string.IsNullOrWhiteSpace(speciesTag) || building.Facility == null)
        {
            return 0.5f;
        }

        if (building.BuildingData.IsDislikedSpecies(speciesTag))
        {
            return 0.1f;
        }

        if (building.BuildingData.IsPreferredSpecies(speciesTag))
        {
            return 1f;
        }

        return 0.5f;
    }

    private static float GetCharacterModelPreferenceScore(
        CharacterActor actor,
        BuildableObject building,
        FacilityRole matchedRole)
    {
        if (actor == null || building == null || building.Facility == null)
        {
            return 0.5f;
        }

        FacilityRole roles = matchedRole != FacilityRole.None
            ? matchedRole
            : building.Facility.roles;
        return actor.Stats != null ? actor.Stats.GetFacilityPreferenceScore(roles) : 0.5f;
    }

    private static float GetStockScore(BuildableObject building)
    {
        if (building.Facility == null || !building.BuildingData.RequiresStockForUse())
        {
            return 1f;
        }

        if (building is not IStockedFacility stockedFacility)
        {
            return 0f;
        }

        int max = Mathf.Max(1, building.GetInternalStockCapacity());
        return Mathf.Clamp01((float)stockedFacility.CurrentStock / max);
    }

    private static float GetAffordabilityScore(CharacterActor actor, BuildableObject building)
    {
        if (building is not IRetailFacility shop)
        {
            return 1f;
        }

        if (actor == null || !actor.TryGetAbility(out AbilityShopping shopping))
        {
            return 1f;
        }

        return shopping.GetAffordabilityScore(shop);
    }

    private static float GetCrowdScore(CharacterActor actor, BuildableObject building)
    {
        if (building.Facility == null || building.Facility.capacity <= 0)
        {
            return 1f;
        }

        float sensitivity = actor?.Brain != null
            ? actor.Brain.GetFacilityCrowdSensitivity(actor)
            : actor?.Stats != null
                ? actor.Stats.GetCrowdSensitivityMultiplier()
                : 1f;
        int capacity = Mathf.Max(1, building.EffectiveCapacity);
        int pressureCount = building.CurrentUserCount + Mathf.Max(0, building.ActiveVisitReservationCount);
        return Mathf.Clamp01(1f - (((float)pressureCount / capacity) * sensitivity));
    }

    private static float ResolveSocialFacilityScore(
        FacilityRole role,
        CharacterAiWorldSignalSnapshot signals)
    {
        float nearby = signals.SocialOpportunity;
        if (role == FacilityRole.Purchase || role == FacilityRole.Meal)
        {
            return Mathf.Clamp01(0.45f + nearby * 0.45f - signals.QueuePressure * 0.2f);
        }

        if (role == FacilityRole.Rest || role == FacilityRole.Hygiene || role == FacilityRole.Toilet)
        {
            return Mathf.Clamp01(0.75f - nearby * 0.35f);
        }

        return Mathf.Clamp01(0.5f + nearby * 0.15f);
    }

    private static float GetDistanceScore(
        CharacterActor actor,
        BuildableObject building,
        GridPathSearchResult searchResult)
    {
        if (building == null)
        {
            return 0f;
        }

        if (searchResult != null)
        {
            if (actor != null && building.ContainsGridPosition(actor.GetNowXY()))
            {
                return 1f;
            }

            int travelCost = searchResult.GetMoveCostTo(building);
            if (travelCost == int.MaxValue)
            {
                return 0f;
            }

            float distance = travelCost
                / (float)DefaultGridTraversalCostPolicy.DryWalkCost;
            return 1f / (1f + distance);
        }

        Vector2Int actorPosition = actor != null
            ? actor.GetNowXY()
            : building.centerPos;
        IReadOnlyList<Vector2Int> positions = building.buildPoses;
        int bestEstimate = int.MaxValue;
        if (positions != null)
        {
            for (int index = 0; index < positions.Count; index++)
            {
                Vector2Int candidate = positions[index];
                int horizontal = Mathf.Abs(actorPosition.x - candidate.x);
                int floors = Mathf.Abs(actorPosition.y - candidate.y);
                int estimate = horizontal + floors * 8;
                if (estimate < bestEstimate)
                {
                    bestEstimate = estimate;
                }
            }
        }

        if (bestEstimate == int.MaxValue)
        {
            bestEstimate = Mathf.Abs(actorPosition.x - building.centerPos.x)
                + Mathf.Abs(actorPosition.y - building.centerPos.y) * 8;
        }

        return 1f / (1f + bestEstimate);
    }

    private static bool IsReachableFromSearch(
        CharacterActor actor,
        GridPathSearchResult searchResult,
        BuildableObject building)
    {
        if (building == null || building.isDestroy)
        {
            return false;
        }

        if (searchResult == null)
        {
            return true;
        }

        // A path flood normally records occupants reached from neighbouring
        // walkable cells. When an actor is already standing on a facility's
        // footprint there is no edge traversal, so that occupant can be absent
        // from the result even though the service is at distance zero.
        return searchResult.ContainsVisitableOccupant(building)
            || actor != null && building.ContainsGridPosition(actor.GetNowXY());
    }

    private static float GetFacilityTimeOpportunityPenalty(
        CharacterActor actor,
        float estimatedAccessCells)
    {
        if (actor == null || float.IsPositiveInfinity(estimatedAccessCells))
        {
            return 0f;
        }

        CharacterAiNaturalnessSettingsSO settings =
            CharacterAiNaturalnessSettingsResolver.Require(actor);
        float paidTravelCells = Mathf.Max(
            0f,
            estimatedAccessCells - settings.FreeFacilityTravelCells);
        return Mathf.Min(
            settings.MaximumFacilityTravelUtilityPenalty,
            paidTravelCells * settings.FacilityTravelUtilityCostPerCell);
    }

    private static float GetEstimatedFacilityAccessCells(
        CharacterActor actor, BuildableObject building, GridPathSearchResult searchResult)
    {
        float travelCells = GetEstimatedTravelCells(actor, building, searchResult);
        if (building == null || float.IsPositiveInfinity(travelCells)) return travelCells;
        return travelCells + GetEstimatedQueuedServiceSeconds(actor, building)
            / EstimatedFacilityTravelSecondsPerCell;
    }

    internal static float GetEstimatedVisitQueueWaitSeconds(CharacterActor actor, BuildableObject building)
    {
        float queuedSeconds = GetEstimatedQueuedServiceSeconds(actor, building);
        // An unready resource queue cannot be assumed to drain during travel.
        if (queuedSeconds <= 0f || !HasImmediateUseResources(actor, building)) return queuedSeconds;
        float travelSeconds = GetEstimatedTravelCells(actor, building, null)
            * EstimatedFacilityTravelSecondsPerCell;
        return Mathf.Max(0f, queuedSeconds - travelSeconds);
    }

    private static float GetEstimatedQueuedServiceSeconds(CharacterActor actor, BuildableObject building)
    {
        int capacity = Mathf.Max(1, building.EffectiveCapacity);
        int pressure = building.CurrentUserCount + Mathf.Max(0, building.ActiveVisitReservationCount);
        int wavesAhead = Mathf.Max(0, pressure / capacity);
        if (wavesAhead == 0) return 0f;
        // Compare travel and queued service time in the existing one-cell/sec units.
        // Both utility and the proximity nudge must account for the same wait.
        bool physicalMeal = building is Facility fixture && FacilityUseEffectsExecution.UsesPhysicalMeal(fixture);
        float serviceSeconds = physicalMeal ? PhysicalMealServiceSeconds
            : Mathf.Max(0f, building.Facility?.useDuration ?? 0f)
                * Mathf.Max(0.1f, actor?.BuildingVisitor?.VisitorSnapshot.StayDurationMultiplier ?? 1f);
        return wavesAhead * serviceSeconds;
    }

    private static float GetEstimatedTravelCells(
        CharacterActor actor,
        BuildableObject building,
        GridPathSearchResult searchResult)
    {
        float distanceScore = GetDistanceScore(actor, building, searchResult);
        return distanceScore > 0f
            ? Mathf.Max(0f, (1f / distanceScore) - 1f)
            : float.PositiveInfinity;
    }

    private static float GetNoveltyScore(CharacterActor actor, BuildableObject building)
    {
        if (actor == null || !actor.TryGetAbility(out AbilityShopping shopping))
        {
            return 1f;
        }

        return shopping.HasVisited(building) ? 0.2f : 1f;
    }

    private static float GetFacilityStateScore(BuildableObject building)
    {
        if (building == null)
        {
            return 0f;
        }

        float score = Mathf.Clamp01(building.FacilityState.cleanliness / 100f);
        if (building.IsDamaged)
        {
            score *= 0.45f;
        }

        if (building.Facility != null && building.Facility.capacity > 0)
        {
            float pressure = Mathf.Clamp01((float)building.CurrentUserCount / building.Facility.capacity);
            score *= Mathf.Lerp(1f, 0.6f, pressure);
        }

        return Mathf.Clamp01(score);
    }

    private static float GetReputationBias(
        CharacterActor actor,
        BuildableObject building,
        FacilityScoringContext scoringContext)
    {
        return scoringContext.GetReputationBias(actor, building);
    }

    private static void RecordFacilityBreakdown(
        CharacterActor actor,
        CharacterAiUtilityBreakdown breakdown,
        float expectedScore)
    {
        if (actor == null || actor.Blackboard == null || breakdown == null)
        {
            return;
        }

        breakdown.SetFinalScore(Mathf.Approximately(expectedScore, float.MinValue) ? breakdown.FinalScore01 : expectedScore);
        actor.Blackboard.RecordUtilityBreakdown(breakdown);
    }

    private static CharacterAiBranch GetBranchForRole(FacilityRole role)
    {
        return role switch
        {
            FacilityRole.Meal => CharacterAiBranch.Eat,
            FacilityRole.Rest => CharacterAiBranch.Rest,
            FacilityRole.Toilet => CharacterAiBranch.Toilet,
            FacilityRole.Hygiene => CharacterAiBranch.Hygiene,
            FacilityRole.Entertainment => CharacterAiBranch.LeisureVisit,
            FacilityRole.Purchase => CharacterAiBranch.Shopping,
            FacilityRole.Training => CharacterAiBranch.Work,
            FacilityRole.Research => CharacterAiBranch.Work,
            FacilityRole.Mana => CharacterAiBranch.Work,
            _ => CharacterAiBranch.Work
        };
    }

    private static string FacilityRoleDisplayName(FacilityRole role)
    {
        return role switch
        {
            FacilityRole.Meal => "식사",
            FacilityRole.Purchase => "구매",
            FacilityRole.Rest => "휴식",
            FacilityRole.Training => "훈련",
            FacilityRole.Research => "연구",
            FacilityRole.Mana => "마나",
            FacilityRole.Logistics => "물류",
            FacilityRole.Toilet => "화장실",
            FacilityRole.Hygiene => "위생",
            FacilityRole.Entertainment => "여가",
            FacilityRole.Administration => "운영",
            FacilityRole.Security => "경비",
            _ => role.ToString()
        };
    }

    private static string GetFacilityLabel(BuildableObject building)
    {
        if (building == null)
        {
            return "시설 없음";
        }

        return building.BuildingData != null && !string.IsNullOrWhiteSpace(building.BuildingData.objectName)
            ? building.BuildingData.objectName
            : building.name;
    }
}
