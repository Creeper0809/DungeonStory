using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Profiling;
using UnityEngine;

public enum RoomEnvironmentStatus
{
    Usable,
    OpenBoundary,
    MissingDoor,
    SelfContained
}

public sealed class RoomRoleContribution
{
    public RoomRoleContribution(FacilityRole role, IReadOnlyList<BuildableObject> fixtures)
    {
        Role = role;
        Fixtures = fixtures ?? Array.Empty<BuildableObject>();
    }

    public FacilityRole Role { get; }
    public IReadOnlyList<BuildableObject> Fixtures { get; }
    public int Count => Fixtures.Count;
}

public sealed class RoomEnvironmentSnapshot
{
    public RoomEnvironmentSnapshot(
        Grid grid,
        RoomInstance room,
        RoomEnvironmentStatus status,
        IReadOnlyList<BuildableObject> fixtures,
        IReadOnlyList<RoomRoleContribution> roleContributions,
        FacilityRole primaryRole,
        bool usesMixedColor,
        int occupiedCells,
        float luxury,
        float hygiene,
        int cleanServiceStreak,
        int damagedFixtures,
        float spaciousness,
        float beauty,
        float cleanliness,
        float impressiveness,
        float shelter = 50f,
        float temperature = 50f,
        float ventilation = 50f,
        float lighting = 50f,
        float temperatureC = float.NaN)
    {
        Grid = grid;
        Room = room;
        Status = status;
        Fixtures = fixtures ?? Array.Empty<BuildableObject>();
        RoleContributions = roleContributions ?? Array.Empty<RoomRoleContribution>();
        PrimaryRole = primaryRole;
        UsesMixedColor = usesMixedColor;
        OccupiedCells = Mathf.Max(0, occupiedCells);
        Luxury = luxury;
        Hygiene = hygiene;
        CleanServiceStreak = Mathf.Max(0, cleanServiceStreak);
        DamagedFixtures = Mathf.Max(0, damagedFixtures);
        Spaciousness = Mathf.Clamp(spaciousness, 0f, 100f);
        Beauty = Mathf.Clamp(beauty, 0f, 100f);
        Cleanliness = Mathf.Clamp(cleanliness, 0f, 100f);
        Impressiveness = Mathf.Clamp(impressiveness, 0f, 100f);
        Shelter = Mathf.Clamp(shelter, 0f, 100f);
        Temperature = Mathf.Clamp(temperature, 0f, 100f);
        Ventilation = Mathf.Clamp(ventilation, 0f, 100f);
        Lighting = Mathf.Clamp(lighting, 0f, 100f);
        TemperatureC = float.IsNaN(temperatureC)
            ? Mathf.Lerp(-10f, 40f, Temperature / 100f)
            : temperatureC;
    }

    public Grid Grid { get; }
    public RoomInstance Room { get; }
    public RoomEnvironmentStatus Status { get; }
    public IReadOnlyList<BuildableObject> Fixtures { get; }
    public IReadOnlyList<RoomRoleContribution> RoleContributions { get; }
    public FacilityRole PrimaryRole { get; }
    public bool UsesMixedColor { get; }
    public int OccupiedCells { get; }
    public float Luxury { get; }
    public float Hygiene { get; }
    public int CleanServiceStreak { get; }
    public int DamagedFixtures { get; }
    public float Spaciousness { get; }
    public float Beauty { get; }
    public float Cleanliness { get; }
    public float Impressiveness { get; }
    public float Shelter { get; }
    public float Temperature { get; }
    public float Ventilation { get; }
    public float Lighting { get; }
    public float TemperatureC { get; }
    public int Area => Room?.Cells.Count ?? 0;
    public int FreeCells => Mathf.Max(0, Area - OccupiedCells);
    public int DoorCount => Room?.Doors.Count ?? 0;
    public int WallCount => Room?.SolidBoundaryCount ?? 0;
    public FacilityRole Roles => Room?.Roles ?? FacilityRole.None;
    public bool IsEnvironmentActive => Status == RoomEnvironmentStatus.Usable;
}

public interface IRoomEnvironmentEvaluator
{
    RoomEnvironmentSnapshot Evaluate(Grid grid, RoomInstance room);
}

public readonly struct WorkEnvironmentDefinitionMaximumSnapshot
{
    public WorkEnvironmentDefinitionMaximumSnapshot(
        WorkTypeId workTypeId,
        double maximumSpeedMultiplier,
        string sourceDigest)
    {
        if (!workTypeId.IsValid
            || double.IsNaN(maximumSpeedMultiplier)
            || double.IsInfinity(maximumSpeedMultiplier)
            || maximumSpeedMultiplier <= 0d
            || sourceDigest == null
            || sourceDigest.Length != 64)
        {
            throw new ArgumentException(
                "Work-environment definition maximum is invalid.");
        }
        WorkTypeId = workTypeId;
        MaximumSpeedMultiplier = maximumSpeedMultiplier;
        SourceDigest = sourceDigest;
    }

    public WorkTypeId WorkTypeId { get; }
    public double MaximumSpeedMultiplier { get; }
    public string SourceDigest { get; }
}

public interface IWorkEnvironmentDefinitionMaximumQuery
{
    WorkEnvironmentDefinitionMaximumSnapshot CaptureDefinitionMaximum(
        WorkTypeId workTypeId);
}

public static class RoomWorkEnvironmentRateAuthority
{
    public const string Schema = "room-work-environment-rate-authority@1";
    public const float MinimumSpeedMultiplier = 0.85f;
    public const float MaximumSpeedMultiplier = 1.15f;
    public const float ScoreSlope = 0.003f;
    public const float ImpressivenessScoreWeight = 0.6f;
    public const float CleanlinessScoreWeight = 0.4f;
    public const float MinimumScore = 0f;
    public const float MaximumScore = 100f;

    public static bool UsesWorkEnvironment(WorkTypeId workTypeId) =>
        workTypeId == BuiltInWorkTypeIds.Operate
        || workTypeId == BuiltInWorkTypeIds.Research
        || workTypeId == BuiltInWorkTypeIds.Restock
        || workTypeId == BuiltInWorkTypeIds.Guard
        || workTypeId == BuiltInWorkTypeIds.Craft;

    public static float ResolveScore(
        float impressiveness,
        float cleanliness) => Mathf.Clamp(
        impressiveness * ImpressivenessScoreWeight
        + cleanliness * CleanlinessScoreWeight,
        MinimumScore,
        MaximumScore);

    public static float ResolveSpeedMultiplier(float score) => Mathf.Clamp(
        MinimumSpeedMultiplier
        + Mathf.Clamp(score, MinimumScore, MaximumScore) * ScoreSlope,
        MinimumSpeedMultiplier,
        MaximumSpeedMultiplier);

    public static WorkEnvironmentDefinitionMaximumSnapshot
        CaptureDefinitionMaximum(WorkTypeId workTypeId)
    {
        if (!WorkTypeCatalog.TryGet(workTypeId, out WorkTypeDefinition definition))
            throw new InvalidOperationException(
                "Unknown work type has no room-environment maximum: "
                + workTypeId.Value);
        WorkTypeId canonicalId = definition.WorkTypeId;
        bool usesEnvironment = UsesWorkEnvironment(canonicalId);
        double maximum = usesEnvironment ? MaximumSpeedMultiplier : 1d;
        CanonicalSemanticDigestBuilder digest = new();
        digest.Append(Schema);
        digest.Append(canonicalId.Value);
        digest.Append(usesEnvironment);
        digest.AppendFloat(MinimumSpeedMultiplier);
        digest.AppendFloat(MaximumSpeedMultiplier);
        digest.AppendFloat(ScoreSlope);
        digest.AppendFloat(ImpressivenessScoreWeight);
        digest.AppendFloat(CleanlinessScoreWeight);
        digest.AppendFloat(MinimumScore);
        digest.AppendFloat(MaximumScore);
        digest.AppendDouble(maximum);
        return new WorkEnvironmentDefinitionMaximumSnapshot(
            canonicalId,
            maximum,
            digest.ComputeSha256());
    }
}

public interface IRoomEnvironmentQuery
{
    bool TryGetSnapshot(BuildableObject facility, out RoomEnvironmentSnapshot snapshot);
    float GetWorkEnvironmentScore(BuildableObject facility);
    float GetWorkDurationMultiplier(BuildableObject facility, WorkTypeId workTypeId);
    float GetFacilityPreferenceScore(BuildableObject facility);
}

public sealed class RoomEnvironmentQuery :
    IRoomEnvironmentQuery,
    IWorkEnvironmentDefinitionMaximumQuery
{
    private static readonly ProfilerMarker ValidationMarker =
        new ProfilerMarker("RoomEnvironment.Query.Validation");
    private static readonly ProfilerMarker LayoutMarker =
        new ProfilerMarker("RoomEnvironment.Query.Layout");
    private static readonly ProfilerMarker CacheMarker =
        new ProfilerMarker("RoomEnvironment.Query.Cache");
    private static readonly ProfilerMarker EvaluateMarker =
        new ProfilerMarker("RoomEnvironment.Query.Evaluate");

    private sealed class CachedSnapshot
    {
        public int GridVersion = -1;
        public int FacilityStateVersion = -1;
        public int FilthVersion = -1;
        public int EnvironmentalFieldVersion = -1;
        public RoomEnvironmentSnapshot Snapshot;
    }

    private const int MaxCachedRooms = 256;

    private readonly IRoomLayoutCache roomLayoutCache;
    private readonly IRoomEnvironmentEvaluator evaluator;
    private readonly IFacilityCandidateCache facilityCandidateCache;
    private readonly IWorldFilthQuery worldFilthQuery;
    private readonly IEnvironmentalFieldQuery environmentalField;
    private readonly Dictionary<RoomInstance, CachedSnapshot> cacheByRoom =
        new Dictionary<RoomInstance, CachedSnapshot>();

    public RoomEnvironmentQuery(
        IRoomLayoutCache roomLayoutCache,
        IRoomEnvironmentEvaluator evaluator,
        IFacilityCandidateCache facilityCandidateCache,
        IWorldFilthQuery worldFilthQuery,
        IEnvironmentalFieldQuery environmentalField)
    {
        this.roomLayoutCache = roomLayoutCache
            ?? throw new ArgumentNullException(nameof(roomLayoutCache));
        this.evaluator = evaluator
            ?? throw new ArgumentNullException(nameof(evaluator));
        this.facilityCandidateCache = facilityCandidateCache
            ?? throw new ArgumentNullException(nameof(facilityCandidateCache));
        this.worldFilthQuery = worldFilthQuery;
        this.environmentalField = environmentalField
            ?? throw new ArgumentNullException(nameof(environmentalField));
    }

    public bool TryGetSnapshot(BuildableObject facility, out RoomEnvironmentSnapshot snapshot)
    {
        snapshot = null;
        using (ValidationMarker.Auto())
        {
            if (facility == null
                || facility.isDestroy
                || facility.Grid == null)
            {
                return false;
            }
        }

        RoomInstance room;
        using (LayoutMarker.Auto())
        {
            if (!roomLayoutCache.TryGetRoom(facility, out room)
                || room == null
                || room.IsSelfContained)
            {
                return false;
            }
        }

        CachedSnapshot cache;
        using (CacheMarker.Auto())
        {
            if (!cacheByRoom.TryGetValue(room, out cache))
            {
                if (cacheByRoom.Count >= MaxCachedRooms)
                {
                    cacheByRoom.Clear();
                }

                cache = new CachedSnapshot();
                cacheByRoom[room] = cache;
            }
        }

        int gridVersion = facility.Grid.version;
        int stateVersion = facilityCandidateCache.DynamicStateVersion;
        int filthVersion = worldFilthQuery?.StateVersion ?? 0;
        int environmentalFieldVersion = environmentalField.Version;
        if (cache.Snapshot == null
            || cache.GridVersion != gridVersion
            || cache.FacilityStateVersion != stateVersion
            || cache.FilthVersion != filthVersion
            || cache.EnvironmentalFieldVersion != environmentalFieldVersion)
        {
            RoomEnvironmentSnapshot evaluated;
            using (EvaluateMarker.Auto())
            {
                evaluated = evaluator.Evaluate(facility.Grid, room);
            }
            cache.GridVersion = gridVersion;
            cache.FacilityStateVersion = stateVersion;
            cache.FilthVersion = filthVersion;
            cache.EnvironmentalFieldVersion = environmentalFieldVersion;
            cache.Snapshot = evaluated;
        }

        snapshot = cache.Snapshot;
        return snapshot != null;
    }

    public float GetWorkEnvironmentScore(BuildableObject facility)
    {
        return TryGetSnapshot(facility, out RoomEnvironmentSnapshot snapshot)
            && snapshot.IsEnvironmentActive
                ? Mathf.Clamp(snapshot.Impressiveness * 0.6f + snapshot.Cleanliness * 0.4f, 0f, 100f)
                : 50f;
    }

    public float GetWorkDurationMultiplier(BuildableObject facility, WorkTypeId workTypeId)
    {
        if (!RoomWorkEnvironmentRateAuthority.UsesWorkEnvironment(workTypeId)
            || !TryGetSnapshot(facility, out RoomEnvironmentSnapshot snapshot)
            || !snapshot.IsEnvironmentActive)
        {
            return 1f;
        }

        float score = RoomWorkEnvironmentRateAuthority.ResolveScore(
            snapshot.Impressiveness,
            snapshot.Cleanliness);
        float speedMultiplier = RoomWorkEnvironmentRateAuthority
            .ResolveSpeedMultiplier(score);
        return 1f / speedMultiplier;
    }

    public WorkEnvironmentDefinitionMaximumSnapshot CaptureDefinitionMaximum(
        WorkTypeId workTypeId) => RoomWorkEnvironmentRateAuthority
        .CaptureDefinitionMaximum(workTypeId);

    internal float GetLegacyWorkDurationMultiplier(BuildableObject facility, FacilityWorkType workType)
    {
        return FacilityWorkTypeMap.TryGet(workType, out WorkTypeDefinition definition)
            ? GetWorkDurationMultiplier(facility, definition.WorkTypeId)
            : 1f;
    }

    public float GetFacilityPreferenceScore(BuildableObject facility)
    {
        if (!TryGetSnapshot(facility, out RoomEnvironmentSnapshot snapshot))
        {
            return 8f;
        }

        if (!snapshot.IsEnvironmentActive)
        {
            return facility != null && facility.BuildingData != null && facility.BuildingData.RequiresRoomRole()
                ? -15f
                : 0f;
        }

        float score = Mathf.Clamp(snapshot.Impressiveness * 0.6f + snapshot.Cleanliness * 0.4f, 0f, 100f);
        return Mathf.Lerp(8f, 28f, score / 100f);
    }

}

public sealed class RoomEnvironmentEvaluator : IRoomEnvironmentEvaluator
{
    private readonly IRoomEnvironmentSettingsProvider settingsProvider;
    private readonly IFacilityEvolutionRecordProvider recordProvider;
    private readonly IWorldFilthQuery worldFilthQuery;
    private readonly ISurvivalFoodQuery survivalFoodRuntime;
    private readonly IEnvironmentalFieldQuery environmentalField;

    public RoomEnvironmentEvaluator(
        IRoomEnvironmentSettingsProvider settingsProvider,
        IFacilityEvolutionRecordProvider recordProvider,
        IWorldFilthQuery worldFilthQuery,
        ISurvivalFoodQuery survivalFoodRuntime,
        IEnvironmentalFieldQuery environmentalField)
    {
        this.settingsProvider = settingsProvider
            ?? throw new ArgumentNullException(nameof(settingsProvider));
        this.recordProvider = recordProvider
            ?? throw new ArgumentNullException(nameof(recordProvider));
        this.worldFilthQuery = worldFilthQuery;
        this.survivalFoodRuntime = survivalFoodRuntime;
        this.environmentalField = environmentalField
            ?? throw new ArgumentNullException(nameof(environmentalField));
    }

    public RoomEnvironmentSnapshot Evaluate(Grid grid, RoomInstance room)
    {
        if (grid == null)
        {
            throw new ArgumentNullException(nameof(grid));
        }

        if (room == null)
        {
            throw new ArgumentNullException(nameof(room));
        }

        RoomEnvironmentSettingsSO settings = settingsProvider.Settings;
        List<BuildableObject> fixtures = CollectInteriorFixtures(room);
        HashSet<Vector2Int> occupiedCells = CollectOccupiedCells(room, fixtures);
        List<RoomRoleContribution> contributions = BuildRoleContributions(room);
        ResolvePrimaryRole(contributions, out FacilityRole primaryRole, out bool usesMixedColor);

        float luxury = 0f;
        float hygiene = 0f;
        int cleanStreak = 0;
        int damagedFixtures = 0;
        float operationalCleanlinessTotal = 0f;
        float temperatureSupport = 0f;
        float ventilationSupport = 0f;
        float lightingSupport = 0f;
        foreach (BuildableObject fixture in fixtures)
        {
            luxury += GetEvolutionScore(fixture, FacilityEvolutionTerms.Luxury);
            hygiene += GetEvolutionScore(fixture, FacilityEvolutionTerms.Hygiene);
            if (fixture.SupportsFacilityRole(FacilityRole.Hygiene))
            {
                hygiene += settings.HygieneFacilityContribution;
            }

            FacilityEvolutionRecord record = recordProvider.GetRecord(fixture);
            cleanStreak += record != null
                ? record.GetToken(FacilityEvolutionTerms.CleanServiceStreak)
                : 0;
            if (fixture.IsDamaged)
            {
                damagedFixtures++;
            }

            operationalCleanlinessTotal += fixture.FacilityState.cleanliness;
            bool fuelConsumer = fixture.BuildingData
                .GetAbility<BuildingFuelConsumerAbility>() != null;
            bool fuelFacilityOperational = fixture.isActiveAndEnabled
                && !fixture.IsDetachedRestoreCandidate
                && !(fixture.IsDamaged
                    && fixture.Facility?.disabledWhenDamaged == true);
            bool operatingFuelAvailable = !fuelConsumer
                || (fuelFacilityOperational && fixture.HasFacilityFuelSupply);
            BuildingTemperatureAbility temperatureAbility = fixture.BuildingData.GetAbility<BuildingTemperatureAbility>();
            if (temperatureAbility != null
                && operatingFuelAvailable
                && fixture.BuildingData
                    .GetAbility<BuildingThermalEmitterAbility>() == null)
            {
                temperatureSupport += Mathf.Abs(temperatureAbility.roomTemperatureOffset)
                    + temperatureAbility.coldProtection
                    + temperatureAbility.heatProtection;
            }

            BuildingVentilationAbility ventilationAbility = fixture.BuildingData.GetAbility<BuildingVentilationAbility>();
            if (ventilationAbility != null)
            {
                ventilationSupport += ventilationAbility.hygieneRiskReduction
                    + ventilationAbility.smokeRiskReduction * 0.5f;
            }

            BuildingLightingAbility lightingAbility = fixture.BuildingData.GetAbility<BuildingLightingAbility>();
            if (lightingAbility != null && operatingFuelAvailable)
            {
                lightingSupport += lightingAbility.intensity * lightingAbility.radius * 12f;
            }
        }

        int area = Mathf.Max(1, room.Cells.Count);
        float occupiedRatio = Mathf.Clamp01((float)occupiedCells.Count / area);
        float operationalCleanliness = fixtures.Count > 0
            ? operationalCleanlinessTotal / fixtures.Count
            : 100f;
        float averageFilth = 0f;
        float peakFilth = 0f;
        if (worldFilthQuery != null && room.Cells.Count > 0)
        {
            foreach (Vector2Int cell in room.Cells)
            {
                float cellFilth = worldFilthQuery.GetCleanlinessPenalty(cell);
                averageFilth += cellFilth;
                peakFilth = Mathf.Max(peakFilth, cellFilth);
            }

            averageFilth /= room.Cells.Count;
        }

        float worldFilthPenalty = Mathf.Clamp(averageFilth * 0.65f + peakFilth * 0.35f, 0f, 70f);
        DungeonStory.Rooms.RoomEnvironmentMetrics metrics =
            DungeonStory.Rooms.RoomEnvironmentFormula.Evaluate(
                new DungeonStory.Rooms.RoomEnvironmentFormulaInput(
                    area,
                    occupiedCells.Count,
                    luxury,
                    hygiene,
                    cleanStreak,
                    damagedFixtures,
                    fixtures.Count,
                    operationalCleanliness,
                    worldFilthPenalty,
                    room.GetQualityScore()),
                settings.CreateFormulaSettings());
        float spaciousness = metrics.Spaciousness;
        float beauty = metrics.Beauty;
        float cleanliness = metrics.Cleanliness;
        float impressiveness = metrics.Impressiveness;
        RoomEnvironmentStatus status = GetStatus(room);
        float shelter = status switch
        {
            RoomEnvironmentStatus.Usable => 92f,
            RoomEnvironmentStatus.MissingDoor => 58f,
            RoomEnvironmentStatus.OpenBoundary => 25f,
            _ => 45f
        };
        SurvivalWeatherType weather;
        float outdoorTemperature;
        if (survivalFoodRuntime is ISurvivalWeatherValueQuery weatherValues)
        {
            weather = weatherValues.CurrentWeather;
            outdoorTemperature = weatherValues.CurrentOutdoorTemperature;
        }
        else
        {
            // Preserve the existing contract for overview-only providers.
            SurvivalFoodOverview survival = survivalFoodRuntime != null
                ? survivalFoodRuntime.GetOverview()
                : new SurvivalFoodOverview(0, 0, 0, 0, 0, 0);
            weather = survival.Weather;
            outdoorTemperature = survival.OutdoorTemperature;
        }
        float weatherTemperaturePenalty = weather switch
        {
            SurvivalWeatherType.ColdSnap => 24f,
            SurvivalWeatherType.HeatWave => 20f,
            SurvivalWeatherType.Storm => 10f,
            _ => 0f
        };
        float temperatureC = outdoorTemperature;
        float temperature = 70f + temperatureSupport - weatherTemperaturePenalty;
        float ventilation = 55f + ventilationSupport
            - Mathf.Max(0f, occupiedRatio - 0.65f) * 35f
            - worldFilthPenalty * 0.25f;
        float lighting = 35f + lightingSupport;
        if (environmentalField.TryGetAverage(
                room.Cells,
                out EnvironmentalCellSnapshot physicalEnvironment))
        {
            temperatureC = physicalEnvironment.TemperatureC;
            temperature = 100f
                - Mathf.Abs(physicalEnvironment.TemperatureC - 22f) * 5f
                + temperatureSupport;
            ventilation = physicalEnvironment.AirQuality;
            lighting = physicalEnvironment.LightLevel;
        }

        return new RoomEnvironmentSnapshot(
            grid,
            room,
            status,
            fixtures,
            contributions,
            primaryRole,
            usesMixedColor,
            occupiedCells.Count,
            luxury,
            hygiene,
            cleanStreak,
            damagedFixtures,
            Mathf.Clamp(spaciousness, 0f, 100f),
            Mathf.Clamp(beauty, 0f, 100f),
            Mathf.Clamp(cleanliness, 0f, 100f),
            Mathf.Clamp(impressiveness, 0f, 100f),
            Mathf.Clamp(shelter, 0f, 100f),
            Mathf.Clamp(temperature, 0f, 100f),
            Mathf.Clamp(ventilation, 0f, 100f),
            Mathf.Clamp(lighting, 0f, 100f),
            temperatureC);
    }

    private static List<BuildableObject> CollectInteriorFixtures(RoomInstance room)
    {
        IReadOnlyList<BuildableObject> furniture = room.Furniture;
        List<BuildableObject> result =
            new List<BuildableObject>(furniture.Count);
        for (int index = 0; index < furniture.Count; index++)
        {
            BuildableObject fixture = furniture[index];
            if (fixture == null
                || fixture.isDestroy
                || fixture.BuildingData == null
                || !IsInteriorFixtureLayer(fixture.BuildingData.Placement.Layer)
                || RoomDetector.IsDoor(fixture)
                || RoomDetector.IsWall(fixture))
            {
                continue;
            }

            result.Add(fixture);
        }

        return result;
    }

    private static bool IsInteriorFixtureLayer(GridLayer layer)
    {
        return layer == GridLayer.Building
            || layer == GridLayer.WallFixture
            || layer == GridLayer.CeilingFixture
            || layer == GridLayer.FloorOverlay;
    }

    private static HashSet<Vector2Int> CollectOccupiedCells(
        RoomInstance room,
        IReadOnlyList<BuildableObject> fixtures)
    {
        HashSet<Vector2Int> occupied = new HashSet<Vector2Int>();
        for (int fixtureIndex = 0; fixtureIndex < fixtures.Count; fixtureIndex++)
        {
            BuildableObject fixture = fixtures[fixtureIndex];
            IReadOnlyList<Vector2Int> positions = fixture.buildPoses;
            if (positions == null || positions.Count == 0)
            {
                if (room.ContainsCell(fixture.centerPos))
                {
                    occupied.Add(fixture.centerPos);
                }

                continue;
            }

            for (int positionIndex = 0; positionIndex < positions.Count; positionIndex++)
            {
                Vector2Int position = positions[positionIndex];
                if (room.ContainsCell(position))
                {
                    occupied.Add(position);
                }
            }
        }

        return occupied;
    }

    private static List<RoomRoleContribution> BuildRoleContributions(RoomInstance room)
    {
        List<RoomRoleContribution> result = new List<RoomRoleContribution>();
        foreach (FacilityRoleDefinition definition in FacilityRoleCatalog.Enumerate(room.Roles))
        {
            List<BuildableObject> fixtures = new List<BuildableObject>();
            IReadOnlyList<BuildableObject> furniture = room.Furniture;
            for (int index = 0; index < furniture.Count; index++)
            {
                BuildableObject fixture = furniture[index];
                if (fixture != null
                    && !fixture.isDestroy
                    && fixture.SupportsFacilityRole(definition.Role))
                {
                    fixtures.Add(fixture);
                }
            }

            result.Add(new RoomRoleContribution(definition.Role, fixtures));
        }

        return result;
    }

    private static void ResolvePrimaryRole(
        IReadOnlyList<RoomRoleContribution> contributions,
        out FacilityRole primaryRole,
        out bool usesMixedColor)
    {
        primaryRole = FacilityRole.None;
        usesMixedColor = false;
        if (contributions == null || contributions.Count == 0)
        {
            return;
        }

        int highestCount = contributions.Max((item) => item.Count);
        List<RoomRoleContribution> leaders = contributions
            .Where((item) => item.Count == highestCount)
            .ToList();
        if (leaders.Count == 1)
        {
            primaryRole = leaders[0].Role;
            return;
        }

        usesMixedColor = true;
    }

    private static float GetEvolutionScore(BuildableObject fixture, string key)
    {
        FacilityEvolutionContributionData contribution = fixture?.BuildingData?.Evolution;
        if (contribution == null
            || !contribution.contributesToRoomProfile
            || contribution.scores == null)
        {
            return 0f;
        }

        float result = 0f;
        foreach (FacilityEvolutionValue score in contribution.scores)
        {
            if (string.Equals(score.key, key, StringComparison.Ordinal))
            {
                result += score.value;
            }
        }

        return result;
    }

    private static RoomEnvironmentStatus GetStatus(RoomInstance room)
    {
        if (room.IsSelfContained) return RoomEnvironmentStatus.SelfContained;
        if (!room.IsClosed) return RoomEnvironmentStatus.OpenBoundary;
        return room.HasDoor
            ? RoomEnvironmentStatus.Usable
            : RoomEnvironmentStatus.MissingDoor;
    }
}

public static class RoomEnvironmentPresentation
{
    public static string GetRoomName(RoomEnvironmentSnapshot snapshot)
    {
        if (snapshot == null)
        {
            return "미지정 방";
        }

        if ((snapshot.Roles & FacilityRole.Medical) != 0)
        {
            if (snapshot.Fixtures.Any(fixture =>
                    fixture?.BuildingData
                        ?.GetAbility<BuildingTransplantSupportAbility>()
                        ?.circulationSupport == true))
            {
                return ReplaceMedicalRoomName(snapshot.Roles, "이식실");
            }

            if (snapshot.Fixtures.Any(fixture =>
                    fixture?.BuildingData?.GetAbility<BuildingSurgeryTableAbility>() != null
                    || fixture?.BuildingData?.GetAbility<BuildingAnatomyTableAbility>() != null
                    || fixture?.BuildingData?.GetAbility<BuildingArcaneSurgeryAbility>() != null))
            {
                return ReplaceMedicalRoomName(snapshot.Roles, "수술실");
            }
        }

        return GetRoomName(snapshot.Roles);
    }

    public static string GetRoomName(FacilityRole roles)
    {
        if (roles == FacilityRole.None)
        {
            return "미지정 방";
        }

        List<FacilityRoleDefinition> definitions = FacilityRoleCatalog
            .Enumerate(roles)
            .ToList();
        if (definitions.Count == 0)
        {
            return "미지정 방";
        }

        return definitions.Count == 1
            ? definitions[0].RoomName
            : string.Join(" + ", definitions.Select((definition) => definition.RoomLabel));
    }

    private static string ReplaceMedicalRoomName(
        FacilityRole roles,
        string medicalRoomName)
    {
        List<FacilityRoleDefinition> definitions = FacilityRoleCatalog
            .Enumerate(roles)
            .ToList();
        if (definitions.Count <= 1)
        {
            return medicalRoomName;
        }

        return string.Join(
            " + ",
            definitions.Select(definition =>
                definition.Role == FacilityRole.Medical
                    ? medicalRoomName
                    : definition.RoomLabel));
    }

    public static string GetRoleLabel(FacilityRole role)
    {
        return FacilityRoleCatalog.TryGet(role, out FacilityRoleDefinition definition)
            ? definition.RoomLabel
            : "미지정";
    }

    public static string GetStatusLabel(RoomEnvironmentStatus status)
    {
        return status switch
        {
            RoomEnvironmentStatus.Usable => "사용 가능한 방",
            RoomEnvironmentStatus.OpenBoundary => "열린 경계 · 환경 효과 비활성",
            RoomEnvironmentStatus.MissingDoor => "출입문 없음 · 환경 효과 비활성",
            RoomEnvironmentStatus.SelfContained => "독립 시설 · 방 판정 제외",
            _ => "방 상태 확인 불가"
        };
    }

    public static string GetGrade(float value)
    {
        if (value < 20f) return "끔찍함";
        if (value < 40f) return "나쁨";
        if (value < 60f) return "평범함";
        if (value < 80f) return "좋음";
        return "훌륭함";
    }

    public static string GetFixtureName(BuildableObject fixture)
    {
        if (fixture == null) return "알 수 없는 시설";
        return fixture.BuildingData != null && !string.IsNullOrWhiteSpace(fixture.BuildingData.objectName)
            ? fixture.BuildingData.objectName
            : fixture.name;
    }

}
