using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public sealed class ServiceSupportLinkSnapshot
{
    public ServiceSupportLinkSnapshot(
        BuildableObject hub,
        BuildableObject support,
        string hubTag,
        string supportId,
        IEnumerable<string> featureTags)
    {
        Hub = hub;
        Support = support;
        HubTag = hubTag;
        SupportId = supportId;
        FeatureTags = Array.AsReadOnly(
            (featureTags ?? Enumerable.Empty<string>()).ToArray());
    }

    public BuildableObject Hub { get; }
    public BuildableObject Support { get; }
    public string HubTag { get; }
    public string SupportId { get; }
    public IReadOnlyList<string> FeatureTags { get; }
}

public interface IServiceRoomLinkRuntime
{
    int Version { get; }
    IReadOnlyList<ServiceSupportLinkSnapshot> GetLinks(BuildableObject hub);
    bool TryGetLinkForSupport(
        BuildableObject support,
        out ServiceSupportLinkSnapshot link);
    bool HasFeatures(
        BuildableObject hub,
        IReadOnlyList<string> requiredFeatureTags,
        out DomainFailure failure);
    bool TryResolveFeature(
        BuildableObject hub,
        string featureTag,
        out BuildableObject support,
        out BuildingServiceSupportAbility ability);
}

public sealed class ServiceRoomLinkRuntime : IServiceRoomLinkRuntime
{
    private readonly IBuildingWorldQuery buildings;
    private readonly IRoomLayoutCache rooms;
    private readonly Dictionary<BuildableObject, List<ServiceSupportLinkSnapshot>>
        linksByHub =
            new Dictionary<BuildableObject, List<ServiceSupportLinkSnapshot>>();
    private readonly Dictionary<BuildableObject, ServiceSupportLinkSnapshot>
        linksBySupport =
            new Dictionary<BuildableObject, ServiceSupportLinkSnapshot>();
    private struct ObservedGridVersion
    {
        internal int StructuralVersion;
        internal uint LastCheck;
    }

    private readonly Dictionary<Grid, ObservedGridVersion> observedGridVersions =
        new Dictionary<Grid, ObservedGridVersion>();
    private uint gridCheck;
    private int observedBuildingVersion = int.MinValue;

    public ServiceRoomLinkRuntime(
        IBuildingWorldQuery buildings,
        IRoomLayoutCache rooms)
    {
        this.buildings = buildings
            ?? throw new ArgumentNullException(nameof(buildings));
        this.rooms = rooms ?? throw new ArgumentNullException(nameof(rooms));
    }

    public int Version { get; private set; }

    public IReadOnlyList<ServiceSupportLinkSnapshot> GetLinks(
        BuildableObject hub)
    {
        EnsureLinks();
        return hub != null
            && linksByHub.TryGetValue(
                hub,
                out List<ServiceSupportLinkSnapshot> links)
                    ? links.AsReadOnly()
                    : Array.Empty<ServiceSupportLinkSnapshot>();
    }

    public bool TryGetLinkForSupport(
        BuildableObject support,
        out ServiceSupportLinkSnapshot link)
    {
        EnsureLinks();
        link = null;
        return support != null
            && linksBySupport.TryGetValue(support, out link);
    }

    public bool HasFeatures(
        BuildableObject hub,
        IReadOnlyList<string> requiredFeatureTags,
        out DomainFailure failure)
    {
        failure = DomainFailure.None;
        if (requiredFeatureTags == null || requiredFeatureTags.Count == 0)
        {
            return true;
        }

        for (int index = 0; index < requiredFeatureTags.Count; index++)
        {
            string featureTag = requiredFeatureTags[index]?.Trim();
            if (string.IsNullOrWhiteSpace(featureTag))
            {
                continue;
            }

            if (!TryResolveFeature(
                    hub,
                    featureTag,
                    out _,
                    out _))
            {
                failure = new DomainFailure(
                    FailureCode.ServiceFeatureMissing,
                    featureTag);
                return false;
            }
        }

        return true;
    }

    public bool TryResolveFeature(
        BuildableObject hub,
        string featureTag,
        out BuildableObject support,
        out BuildingServiceSupportAbility ability)
    {
        support = null;
        ability = null;
        if (hub == null || string.IsNullOrWhiteSpace(featureTag))
        {
            return false;
        }

        string normalized = featureTag.Trim();
        foreach (ServiceSupportLinkSnapshot link in GetLinks(hub))
        {
            BuildingServiceSupportAbility candidate =
                link.Support.GetServiceSupportAbility();
            if (candidate == null || !candidate.Provides(normalized))
            {
                continue;
            }

            support = link.Support;
            ability = candidate;
            return true;
        }

        return false;
    }

    private void EnsureLinks()
    {
        IReadOnlyList<BuildableObject> worldBuildings =
            buildings.Buildings ?? Array.Empty<BuildableObject>();
        bool dirty = observedBuildingVersion != buildings.BuildingVersion;
        if (!dirty)
        {
            // SetGrid can change membership without changing BuildingVersion.
            // Mark the existing entries instead of allocating a distinct grid set.
            uint check = NextGridCheck();
            int currentGridCount = 0;
            foreach (BuildableObject building in worldBuildings)
            {
                Grid grid = building?.Grid;
                if (grid == null)
                    continue;
                if (!observedGridVersions.TryGetValue(grid, out ObservedGridVersion observed))
                {
                    dirty = true;
                    continue;
                }
                if (observed.LastCheck == check)
                    continue;

                currentGridCount++;
                dirty |= observed.StructuralVersion != grid.StructuralVersion;
                observed.LastCheck = check;
                observedGridVersions[grid] = observed;
            }
            dirty |= currentGridCount != observedGridVersions.Count;
        }

        if (dirty)
        {
            Rebuild(worldBuildings);
        }
    }

    private uint NextGridCheck()
    {
        if (gridCheck == uint.MaxValue)
        {
            // Rare rollover must also preserve a clean cache's public Version.
            foreach (Grid grid in observedGridVersions.Keys.ToArray())
            {
                ObservedGridVersion observed = observedGridVersions[grid];
                observed.LastCheck = 0;
                observedGridVersions[grid] = observed;
            }
            gridCheck = 0;
        }
        return ++gridCheck;
    }

    private void Rebuild(IReadOnlyList<BuildableObject> worldBuildings)
    {
        linksByHub.Clear();
        linksBySupport.Clear();
        observedGridVersions.Clear();

        BuildableObject[] hubs = worldBuildings
            .Where(IsOperational)
            .Where(building => building.GetServiceHubAbility() != null)
            .OrderBy(GetStableBuildingKey, StringComparer.Ordinal)
            .ToArray();
        BuildableObject[] supports = worldBuildings
            .Where(IsOperational)
            .Where(building => building.GetServiceSupportAbility() != null)
            .OrderBy(GetStableBuildingKey, StringComparer.Ordinal)
            .ToArray();

        foreach (BuildableObject hub in hubs)
        {
            linksByHub[hub] = new List<ServiceSupportLinkSnapshot>();
        }

        foreach (BuildableObject support in supports)
        {
            if (!rooms.TryGetRoom(support, out RoomInstance room)
                || room == null
                || !room.IsUsable)
            {
                continue;
            }

            BuildingServiceSupportAbility supportAbility =
                support.GetServiceSupportAbility();
            BuildableObject target = hubs
                .Where(hub => hub.Grid == support.Grid)
                .Where(hub =>
                    rooms.TryGetRoom(hub, out RoomInstance targetRoom)
                    && ReferenceEquals(room, targetRoom))
                .Where(hub => supportAbility.SupportsHub(
                    hub.GetServiceHubAbility().ServiceHubTag))
                .OrderBy(hub => ManhattanDistance(
                    hub.centerPos,
                    support.centerPos))
                .ThenBy(GetStableBuildingKey, StringComparer.Ordinal)
                .FirstOrDefault();
            if (target == null)
            {
                continue;
            }

            ServiceSupportLinkSnapshot link =
                new ServiceSupportLinkSnapshot(
                    target,
                    support,
                    target.GetServiceHubAbility().ServiceHubTag,
                    supportAbility.SupportId,
                    (supportAbility.featureTags
                            ?? Array.Empty<string>())
                        .Where(tag => !string.IsNullOrWhiteSpace(tag))
                        .Select(tag => tag.Trim())
                        .Distinct(StringComparer.Ordinal)
                        .OrderBy(tag => tag, StringComparer.Ordinal));
            linksByHub[target].Add(link);
            linksBySupport[support] = link;
        }

        foreach (List<ServiceSupportLinkSnapshot> links in linksByHub.Values)
        {
            links.Sort((left, right) => string.CompareOrdinal(
                GetStableBuildingKey(left.Support),
                GetStableBuildingKey(right.Support)));
        }

        foreach (Grid grid in worldBuildings
                     .Where(building => building?.Grid != null)
                     .Select(building => building.Grid)
                     .Distinct())
        {
            observedGridVersions[grid] = new ObservedGridVersion
            {
                StructuralVersion = grid.StructuralVersion
            };
        }

        observedBuildingVersion = buildings.BuildingVersion;
        unchecked
        {
            Version++;
        }
    }

    private static bool IsOperational(BuildableObject building) =>
        building != null
        && !building.IsGridDestroyed
        && building.BuildingData != null;

    private static int ManhattanDistance(Vector2Int left, Vector2Int right) =>
        Mathf.Abs(left.x - right.x) + Mathf.Abs(left.y - right.y);

    internal static string GetStableBuildingKey(BuildableObject building)
    {
        if (building == null)
        {
            return string.Empty;
        }

        return building.RequirePersistentInstanceId().Value;
    }
}
