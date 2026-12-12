using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using UnityEngine;
using VContainer;

internal sealed class CanonicalOperationalCityLayout
{
    private static readonly (int Id, int Count)[] Specifications = {
        // Authored cooking hearths retain the twelve meal slots and 1.5s use
        // duration in half the counter footprint. Add heating while retaining
        // the ceiling lights and every other production/service provision.
        (1065, 18), (1000, 12),
        (1075, 3), (1073, 3), (1050, 8), (1057, 16),
        // One FUN provider in each district/floor (four districts, three floors). The
        // 24 slots give 19.2 base FUN points/sec (2 * 8 / 10 per sofa), above
        // 300 residents' base 13.33/sec; actual travel/traits are tested live.
        (1059, 16), (1023, 12), (1022, 52), (1066, 12), (1052, 4)
    };
    private readonly bool distributedDistricts = Environment.GetEnvironmentVariable(
        "DUNGEONSTORY_AUDIT_OPERATIONAL_DISTRIBUTED_LAYOUT") == "1";
    private readonly IObjectResolver services;
    private readonly List<BuildableObject> facilities = new();
    internal IReadOnlyList<BuildableObject> Facilities => facilities;
    internal Grid Grid { get; private set; }
    internal DungeonInteriorLayoutSnapshot Layout { get; private set; }

    internal CanonicalOperationalCityLayout(IObjectResolver services) => this.services = services;

    internal IEnumerator Prepare()
    {
        var research = services.Resolve<BlueprintResearchRuntime>();
        var expansion = services.Resolve<IDungeonSpaceExpansionQuery>();
        foreach (string project in new[] { DungeonSpaceExpansionCatalog.QuarryResearchId,
            DungeonSpaceExpansionCatalog.StonecuttingResearchId, DungeonSpaceExpansionCatalog.DeepMiningResearchId })
        {
            Require(research.TryCompleteProjectImmediatelyForVerification(new ResearchProjectId(project), out var failure),
                "Canonical city research failed: " + project + ": " + failure);
            yield return null;
        }
        Require(services.Resolve<IGridSystemProvider>().TryGetGrid(out var grid), "Canonical city has no grid.");
        Grid = grid;
        Require(expansion.TryCaptureLayout(out var layout, out string layoutFailure), layoutFailure);
        Layout = layout;
        Require(layout.ColumnCount == 87 && grid.height == 3 && !expansion.HasPendingExpansion,
            "Canonical city requires the completed87-column/3-floor research layout.");
        var world = services.Resolve<IBuildingWorldQuery>();
        foreach (BuildableObject building in world.Buildings.Where(value => value != null
            && value is not IRetailFacility
            && value.BuildingData.Placement.Layer != GridLayer.Hallway
            && value.buildPoses.Any(cell => cell.x >= layout.StartX && cell.x < layout.EndExclusiveX)).ToArray())
            building.DestroySelf();
        yield return null;
        var controller = services.Resolve<IDungeonGridBuildingControllerProvider>().Controller;
        BuildingSO hallway = Resources.Load<BuildingSO>("SO/Building/Hallway");
        BuildingSO door = Resources.Load<BuildingSO>("SO/Building/InteriorDoor");
        BuildingSO stair = Resources.Load<BuildingSO>("SO/Building/Stair");
        Require(hallway != null && door != null && stair != null, "Canonical city authored structures are missing.");
        var floors = new List<InitialBuildInfo>();
        for (int y = 0; y < 3; y++)
        for (int x = layout.StartX; x < layout.EndExclusiveX; x++)
            if (!grid.GetGridCell(new Vector2Int(x, y)).HasOccupantInLayer(GridLayer.Hallway))
                floors.Add(new InitialBuildInfo { Building = hallway, Position = new Vector2Int(x, y) });
        Place(floors);
        var doors = new List<InitialBuildInfo>();
        for (int y = 0; y < 3; y++)
            foreach (int x in new[] { layout.StartX, layout.EndExclusiveX - 1 })
                doors.Add(new InitialBuildInfo { Building = door, Position = new Vector2Int(x, y) });
        Place(doors);
        Vector2Int[] stairs = { new(layout.StartX + 12, 0), new(layout.StartX + 52, 0),
            new(layout.StartX + 24, 1), new(layout.StartX + 64, 1) };
        Place(stairs.Select(position => new InitialBuildInfo { Building = stair, Position = position }).ToArray());
        facilities.AddRange(world.Buildings.Where(value => value != null && value.BuildingData == stair));
        var rooms = services.Resolve<IRoomLayoutCache>();
        var catalog = services.Resolve<IDataCatalog>().GetData<BuildingSO>();
        // Reserve the heat distribution, then pack wide fixtures before singles.
        // One-cell services can fill the gaps between heat sources afterwards.
        IEnumerable<(int Id, int Count)> specifications = Specifications
            .OrderByDescending(spec => catalog.Values.Single(value => value != null && value.id == spec.Id)
                .GetAbility<BuildingThermalEmitterAbility>() != null)
            .ThenByDescending(spec => catalog.Values
                .Single(value => value != null && value.id == spec.Id)
                .GetGridPosList(Vector2Int.zero).Count);
        foreach (var spec in specifications)
        {
            BuildingSO definition = catalog.Values.Single(value => value != null && value.id == spec.Id);
            bool heating = definition.GetAbility<BuildingThermalEmitterAbility>() != null;
            bool centralHeating = heating && (definition.Facility?.roles ?? FacilityRole.None) == FacilityRole.None;
            for (int index = 0; index < spec.Count; index++)
            {
                rooms.Clear();
                Vector2Int? target = null;
                // Radius-three heat reaches the adjacent floors from the middle
                // floor. Spread these sources before packing the other fixtures.
                int preferredFloor = centralHeating ? grid.height / 2 : index % grid.height;
                int countOnFloor = centralHeating ? spec.Count
                    : (spec.Count + grid.height - 1 - preferredFloor) / grid.height;
                float preferredX = layout.StartX + ((centralHeating ? index : index / grid.height) + 0.5f)
                    * layout.ColumnCount / Math.Max(1, countOnFloor);
                foreach (var room in rooms.GetLayout(grid).Rooms.Where(value => value.IsUsable)
                    .OrderBy(value => value.Cells.Min(cell => Mathf.Abs(cell.y - preferredFloor)))
                    .ThenBy(value => distributedDistricts || heating
                        ? value.Cells.Min(cell => Mathf.Abs(cell.x - preferredX)) : 0f))
                {
                    foreach (Vector2Int cell in room.Cells.OrderBy(value => Mathf.Abs(value.y - preferredFloor))
                        .ThenBy(value => distributedDistricts || heating ? Mathf.Abs(value.x - preferredX) : value.x)
                        .ThenBy(value => value.x))
                    {
                        if (definition.GetGridPosList(cell).All(part => room.ContainsCell(part)
                            && grid.GetGridCell(part).CanBuildInArea(definition)
                            && !grid.GetGridCell(part).HasOccupantInLayer(definition.Placement.Layer)))
                        { target = cell; break; }
                    }
                    if (target.HasValue) break;
                }
                Require(target.HasValue, $"Canonical city has no room for definition{spec.Id}, item{index + 1}/{spec.Count}.");
                Place(new[] { new InitialBuildInfo { Building = definition, Position = target.Value } });
                facilities.Add(world.Buildings.Single(value => value != null && value.BuildingData == definition
                    && value.buildPoses.Contains(target.Value)));
            }
        }
        rooms.Clear();
        yield return null;
        var policy = services.Resolve<IRoomFacilityPolicy>();
        foreach (var facility in facilities.Where(value => value.Facility != null && value.Facility.roles != FacilityRole.None))
            Require(policy.IsFacilityRoleAvailable(facility, facility.Facility.roles, out string reason),
                $"Canonical city role unavailable for{facility.BuildingData.id}: {reason}");
        Require(facilities.Where(value => value.Facility != null
                && (value.Facility.roles & FacilityRole.Rest) != 0).Sum(value => value.EffectiveCapacity) == 128,
            "Canonical city lost the128 authored rest-provider slots.");
        Require(facilities.Any(value => value.Facility != null
                && (value.Facility.roles & FacilityRole.Entertainment) != 0),
            "Canonical natural-needs city has no authored FUN recovery provider.");
        Require(facilities.Count(value => value.BuildingData.GetAbility<BuildingThermalEmitterAbility>() != null) == 30,
            "Canonical city lost its authored fuel heating provision.");
        Require(facilities.Where(value => value.Facility != null && value.Facility.SupportsRole(FacilityRole.Meal))
                .Sum(value => value.EffectiveCapacity) == 12,
            "Canonical city lost its twelve meal-provider slots.");

        void Place(IReadOnlyList<InitialBuildInfo> items)
        {
            if (items.Count == 0) return;
            Require(controller.TryPlaceInitialBuildings(items, out string reason), "Canonical placement failed: " + reason);
        }
    }

    internal object Describe() => new {
        width = Grid?.width, height = Grid?.height, Layout.StartX, Layout.ColumnCount,
        placed = facilities.Count,
        placementProfile = distributedDistricts
            ? "middle-floor-heat/distributed-roles/wide-footprints-first/floor-rotation"
            : "middle-floor-heat/wide-footprints-first/floor-rotation",
        preservedRetail = services.Resolve<IBuildingWorldQuery>().Buildings
            .Count(value => value != null && value is IRetailFacility),
        entertainmentProviderSlots = facilities.Where(value => value != null && value.Facility != null
            && (value.Facility.roles & FacilityRole.Entertainment) != 0).Sum(value => value.EffectiveCapacity),
        restSlots = facilities.Where(value => value != null && value.Facility != null
            && (value.Facility.roles & FacilityRole.Rest) != 0).Sum(value => value.EffectiveCapacity),
        thermalSources = facilities.Where(value => value != null
            && value.BuildingData.GetAbility<BuildingThermalEmitterAbility>() != null)
            .Select(value => new { definition = value.BuildingData.id, value.centerPos,
                radius = value.BuildingData.GetAbility<BuildingThermalEmitterAbility>().radius }).ToArray(),
        buildings = facilities.Where(value => value != null).GroupBy(value => value.BuildingData.id)
            .Select(group => new { id = group.Key, count = group.Count(),
                capacity = group.Sum(value => value.EffectiveCapacity),
                authoredUseSeconds = group.First().Facility?.useDuration,
                positions = group.Select(value => value.centerPos).ToArray() }).ToArray(),
        scope = "Authored real buildings and completed normal expansion research; geometry/role/capacity setup only. Cooking hearths replace meal counters with the same slots/use time; additional hearths provide heat. Ceiling lights and other services retained. Actual population, fuel AI, operations, save/restore and rendered FPS remain separate."
    };

    private static void Require(bool condition, string reason)
    { if (!condition) throw new InvalidOperationException(reason); }
}
