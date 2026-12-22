using System;
using System.Collections.Generic;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Fortress")]
    public sealed partial class FortressSiteSO : WorldSiteSO
    {
        [Serializable] private struct Approach
        {
            public string id, label;
            public Vector2Int cell, guardCell;
            public bool requiresGate, targetsGate;
            public FortGateSO gate;
            [Min(.1f)] public float strikeInterval;
            [Min(0)] public float guardStrength;
            [Range(0, 1)] public float strikeDamage;
        }

        [Serializable] private struct PreviousRun
        {
            public int revision, y, firstX, lastX;
            public Vector2Int target;
        }
        [SerializeField, Min(0)] private int layoutRevision;
        [SerializeField] private PreviousRun[] previousPositions = Array.Empty<PreviousRun>();

        private IReadOnlyDictionary<(int Revision, CellCoord Cell), CellCoord> CompilePreviousPositions()
        {
            var result = new Dictionary<(int Revision, CellCoord Cell), CellCoord>();
            foreach (var run in previousPositions ?? throw new ArgumentException("Missing previous fortress positions on " + name))
            {
                if (run.firstX < 0 || run.lastX < run.firstX || run.y < 0)
                    throw new ArgumentException("Invalid previous fortress range on " + name);
                for (int x = run.firstX; x <= run.lastX; x++)
                    if (!result.TryAdd((run.revision, new CellCoord(x, run.y)), new CellCoord(run.target.x + x - run.firstX, run.target.y)))
                        throw new ArgumentException("Duplicate previous fortress position on " + name);
            }
            return result;
        }

        [Serializable] private struct FloorRun { public int y, firstX, lastX; }
        [Serializable] private struct Volume
        {
            public Vector2Int origin, size;
            public CellArea area;
        }
        [Serializable] private struct Stair
        {
            public string id;
            public Vector2Int from, to;
            [Min(1)] public int cost;
        }

        public override FortressSiteSO Battlefield => this;
        [SerializeField] private Vector2 mapPosition;
        [SerializeField, Min(.1f)] private float travelSeconds, gateWork, captureWork;
        [SerializeField] private Vector2Int dimensions;
        [Tooltip("실내 공간과 석조 기초의 실제 셀 범위. 지정하지 않은 곳은 실외입니다.")]
        [SerializeField] private Volume[] volumes = Array.Empty<Volume>();
        [SerializeField] private FloorRun[] floors = Array.Empty<FloorRun>();
        [Tooltip("각 칸의 왼쪽 경계에 놓이는 벽")]
        [SerializeField] private Vector2Int[] walls = Array.Empty<Vector2Int>();
        [SerializeField] private Stair[] stairs = Array.Empty<Stair>();
        [SerializeField] private Vector2Int[] cover = Array.Empty<Vector2Int>();
        [SerializeField] private Vector2Int gateOutside, gateInside, lever, objective, patrolStart, patrolEnd;
        [Tooltip("성문을 사용하는 입구는 이 목록의 성문을 지정합니다. 빈 목록은 성문이 없는 거점입니다.")]
        [SerializeField] private FortGateSO[] gates = Array.Empty<FortGateSO>();
        [SerializeField] private Vector2Int diningCell;
        [SerializeField] private WorldItemSO rationItem;
        [SerializeField, Min(0)] private int startingRations;
        [SerializeField] private GarrisonProfileSO garrisonProfile;
        [SerializeField] private CharacterSpeciesSO guardSpecies;
        [SerializeField] private FortRecruitmentProfileSO recruitmentProfile;
        [SerializeField] private FortRecruitmentProfileSO[] recruitmentProfiles = Array.Empty<FortRecruitmentProfileSO>();
        [SerializeField] private FortEconomyProfileSO economyProfile;
        [SerializeField] private FortSupplyRouteSO[] supplyRoutes = Array.Empty<FortSupplyRouteSO>();
        [Serializable] private struct Storage
        {
            public string id, label;
            public Vector2Int cell;
            [Min(.1f)] public float openSeconds;
            public WorldItemSO[] items;
            [Min(0)] public int decorationIndex;
        }
        [SerializeField] private Storage[] containers = Array.Empty<Storage>();
        public bool TryGetContainerDecoration(string container, out int decorationIndex)
        {
            foreach (var storage in containers) if (storage.id == container) { decorationIndex = storage.decorationIndex; return true; }
            decorationIndex = -1; return false;
        }
        private FortContainerDefinition[] CompileContainers(Predicate<WorldItemSO> registered)
        {
            if (containers == null) throw new ArgumentException("Missing fortress containers: " + name);
            var result = new FortContainerDefinition[containers.Length];
            var decorationsUsed = new HashSet<int>();
            for (int i = 0; i < result.Length; i++)
            {
                var store = containers[i];
                if ((uint)store.decorationIndex >= decorations.Length || !decorationsUsed.Add(store.decorationIndex) ||
                    Mathf.FloorToInt(decorations[store.decorationIndex].Foot.x) != store.cell.x ||
                    Mathf.FloorToInt(decorations[store.decorationIndex].Foot.y) != store.cell.y)
                    throw new ArgumentException("Container must match its physical decoration: " + name + "/" + store.id);
                var items = Array.ConvertAll(store.items ?? throw new ArgumentException("Missing container items."),
                    item => item && registered(item) ? item.Id : throw new ArgumentException("Unregistered container item: " + name));
                result[i] = new FortContainerDefinition(store.id, store.label, Cell(store.cell), store.openSeconds, items);
            }
            return result;
        }
        [SerializeField, Min(1)] private int patrolSight = 5;
        [SerializeField] private BodyCapacitySO guardHearing;
        [SerializeField, Min(0), Tooltip("정상 청각으로 돌격 소리를 들을 수 있는 거리(칸). 잠입 보행에는 적용하지 않습니다.")]
        private float assaultNoiseRange;
        [SerializeField, Min(.01f)] private float patrolStepSeconds = .8f, patrolDwellSeconds = 3.5f, soldierStepSeconds = .48f;
        [SerializeField] private Approach[] entrances = Array.Empty<Approach>();

        private static CellCoord Cell(Vector2Int position) => new(position.x, position.y);
        private CellArea[] CompileShell()
        {
            if (volumes == null) throw new ArgumentException("Missing fortress volume list on " + name);
            if (volumes.Length == 0) return null;
            var shell = new CellArea[checked(dimensions.x * dimensions.y)];
            Array.Fill(shell, CellArea.Exterior);
            foreach (var volume in volumes)
            {
                var p = volume.origin;
                var size = volume.size;
                if ((volume.area != CellArea.Interior && volume.area != CellArea.Blocked) ||
                    p.x < 0 || p.y < 0 || size.x < 1 || size.y < 1 ||
                    p.x > dimensions.x - size.x || p.y > dimensions.y - size.y)
                    throw new ArgumentException($"Invalid fortress volume at {p} on {name}.");
                for (int y = p.y; y < p.y + size.y; y++)
                for (int x = p.x; x < p.x + size.x; x++)
                {
                    int i = y * dimensions.x + x;
                    if (shell[i] != CellArea.Exterior)
                        throw new ArgumentException($"Overlapping fortress volumes at ({x},{y}) on {name}.");
                    shell[i] = volume.area;
                }
            }
            return shell;
        }

        private FortRecruitmentDefinition[] CompileAdditionalRecruitments(Predicate<WorldItemSO> registered,
            Converter<CharacterSpeciesSO, string> resolveSpecies = null)
        {
            if (recruitmentProfiles == null) throw new ArgumentException("Missing fortress recruitment profiles on " + name);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (recruitmentProfile) ids.Add(recruitmentProfile.Id);
            var result = new FortRecruitmentDefinition[recruitmentProfiles.Length];
            for (int i = 0; i < result.Length; i++)
            {
                var profile = recruitmentProfiles[i];
                if (!profile || !ids.Add(profile.Id))
                    throw new ArgumentException("Missing or duplicate fortress recruitment at " + i + " on " + name);
                result[i] = profile.Compile(registered, resolveSpecies);
            }
            return result;
        }

        internal FortDefinition Compile(Predicate<WorldItemSO> registered, Converter<CharacterSpeciesSO, string> resolveSpecies = null,
            Converter<CampaignFactionSO, string> resolveOwnerFaction = null)
            => CompileFor(this, registered, resolveSpecies, resolveOwnerFaction);

        internal FortDefinition CompileFor(WorldSiteSO site, Predicate<WorldItemSO> registered,
            Converter<CharacterSpeciesSO, string> resolveSpecies, Converter<CampaignFactionSO, string> resolveOwnerFaction)
        {
            if (dimensions.x <= 0 || dimensions.y <= 0 || floors == null || entrances == null || walls == null || stairs == null || cover == null || gates == null)
                throw new ArgumentException("Missing fortress layout on " + name);
            var cells = new List<CellCoord>();
            foreach (var row in floors)
            {
                if ((uint)row.y >= dimensions.y || row.firstX < 0 || row.lastX < row.firstX || row.lastX >= dimensions.x)
                    throw new ArgumentException("Invalid fortress floor run on " + name);
                for (int x = row.firstX; x <= row.lastX; x++) cells.Add(new CellCoord(x, row.y));
            }
            var entries = Array.ConvertAll(entrances, a => new FortEntrance(a.id, a.label, Cell(a.cell), Cell(a.guardCell),
                a.requiresGate, a.targetsGate, a.guardStrength, a.strikeInterval, a.strikeDamage, a.gate ? a.gate.Id : null));
            foreach (var approach in entrances)
                if (approach.gate && Array.IndexOf(gates, approach.gate) < 0 ||
                    (approach.requiresGate || approach.targetsGate) && !approach.gate)
                    throw new ArgumentException("Entrance needs a gate belonging to its fortress: " + approach.id);
            var layout = new FortLayout(dimensions.x, dimensions.y, cells,
                Array.ConvertAll(walls, w => new BoundaryCoord(w.x, w.y, BoundaryAxis.Vertical)),
                Array.ConvertAll(stairs, s => new TraversalLink(s.id, Cell(s.from), Cell(s.to), TraversalKind.Stairs, s.cost)),
                Array.ConvertAll(cover, Cell), Cell(gateOutside), Cell(gateInside), Cell(lever), Cell(objective),
                Cell(patrolStart), Cell(patrolEnd), patrolSight, patrolStepSeconds, patrolDwellSeconds, soldierStepSeconds, entries, CompileShell(), layoutRevision, CompilePreviousPositions(),
                Array.ConvertAll(gates, gate => gate ? gate.Compile() : throw new ArgumentException("Missing fortress gate on " + name)), usesLegacyPatrol: guardPosts.Length == 0,
                assaultSound: guardHearing || assaultNoiseRange != 0
                    ? new AssaultNoise(guardHearing ? guardHearing.Id : null, assaultNoiseRange) : null);
            ValidateDecorations(layout);
            if (!rationItem || !registered(rationItem))
                throw new ArgumentException("Missing or unregistered garrison ration on " + name);
            var garrisonUnits = garrisonProfile ? garrisonProfile.Compile(registered, resolveSpecies) : null;
            bool staffed = (garrisonUnits?.Length ?? 0) > 0 || Array.Exists(entrances, entry => entry.guardStrength > 0);
            var ownerFaction = site.OwnerFaction;
            if (staffed && !ownerFaction) throw new ArgumentException("A staffed fortress requires its owner faction on " + name);
            string faction = null;
            if (ownerFaction)
            {
                ownerFaction.Validate();
                faction = resolveOwnerFaction == null ? ownerFaction.Id : resolveOwnerFaction(ownerFaction);
                if (string.IsNullOrWhiteSpace(faction)) throw new ArgumentException("Invalid registered fortress owner on " + name);
            }
            string legacyGuardSpecies = (garrisonUnits == null || garrisonUnits.Length == 0) && Array.Exists(entrances, entry => entry.guardStrength > 0)
                ? CampaignContentCompiler.RequireSpecies(guardSpecies, resolveSpecies, name) : null;
            return new FortDefinition(site.Id, site.Label, mapPosition.x, mapPosition.y, travelSeconds, gateWork, captureWork, layout,
                Cell(diningCell), rationItem.Id, startingRations, CompileGuardPosts(), garrisonUnits,
                recruitmentProfile ? recruitmentProfile.Compile(registered, resolveSpecies) : null, CompileAdditionalRecruitments(registered, resolveSpecies),
                economyProfile ? economyProfile.Compile(registered) : null,
                Array.ConvertAll(supplyRoutes ?? throw new ArgumentException("Missing supply route list."), route => route ? route.Compile(site.Id, registered, resolveSpecies) : throw new ArgumentException("Missing supply route.")), CompileContainers(registered), guardSpecies: legacyGuardSpecies, ownerFaction: faction);
        }
    }
}
