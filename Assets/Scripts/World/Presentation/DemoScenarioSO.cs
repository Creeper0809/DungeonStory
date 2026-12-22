using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.GameStart;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using DungeonStory.World.TerrainGeneration;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;

namespace DungeonStory.World.Presentation
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Starting Scenario")]
    public sealed class DemoScenarioSO : ScriptableObject
    {
        [Serializable] private struct Skill
        {
            public WorkProficiencySO proficiency;
            public string label;
            [TextArea(1, 3)] public string effect;
            public int minimum, maximum;
        }
        [Serializable] private struct Stock { public WorldItemSO item; public int count; }
        [Serializable] private struct Facility { public string id; public FacilityBlueprintSO definition; public Vector2Int cell; public Stock[] stock; }
        [Serializable] private struct NaturalResource { public WorldHarvestSourceSO source; public Vector2Int cell; [Min(1)] public int units; }
        [Serializable] private struct Deposit { public WorldHarvestSourceSO source; public RectInt bounds; [Min(1)] public int units; }
        [SerializeField] private Deposit[] deposits = Array.Empty<Deposit>();
        [SerializeField] private WorldHarvestSourceSO generatedRock;
        [SerializeField] private SurfaceHabitatSO surfaceHabitat;
        [SerializeField] private UndergroundHarvestProfileSO[] undergroundHarvests = Array.Empty<UndergroundHarvestProfileSO>();
        [SerializeField] private GridDefinitionSO grid;
        [SerializeField, Min(1)] private int partyCount = 3;
        [SerializeField] private bool centerStartingSettlement = true;
        [SerializeField, Min(0), Tooltip("Dry building ground reserved on each side of the starting settlement.")]
        private int initialLandMargin = 2;
        [SerializeField] private int[] mapWidths = { 128, 192, 256 };
        [SerializeField] private int[] undergroundDepths = { 24, 48, 72 };
        [SerializeField, Tooltip("시작 주민의 표시 이름 후보입니다. 앞의 시작 인원수만큼은 기존 주민 ID로도 쓰므로 순서를 유지합니다.")]
        private string[] names = { "모르", "루미", "도란", "니아", "코르", "세라" };
        [SerializeField, Tooltip("주민 정보에 표시하는 기술과 시작 경험치 범위입니다. 고정값은 최소와 최대를 같게 설정합니다.")]
        private Skill[] skills = Array.Empty<Skill>();
        internal enum WorkBasis { Standard, Craft, CompoundCraft, Weapon, Hunt }
        [Serializable] private struct WorkStat
        {
            public CharacterPerformanceSO formula;
            public WorkBasis basis;
        }
        [SerializeField, Tooltip("현재 레시피나 무기로 계산할 능력치입니다.")]
        private WorkStat[] workStats = Array.Empty<WorkStat>();

        internal IEnumerable<(string id, WorkBasis basis)> WorkStats()
        {
            foreach (var stat in workStats)
                if (stat.formula) yield return (stat.formula.Id, stat.basis);
        }

        [Serializable] private struct SkillPreview
        {
            public string selector;
            public bool highest;
            public WorkProficiencySO[] choices;
        }
        [SerializeField] private SkillPreview[] skillPreviews = Array.Empty<SkillPreview>();

        internal IEnumerable<string> PreviewSkills(string selector, GridWorld world, string actor)
        {
            foreach (var preview in skillPreviews)
            {
                if (preview.selector != selector) continue;
                string best = null;
                double xp = -1;
                foreach (var skill in preview.choices)
                {
                    if (!skill || !world.TryReadProficiency(actor, skill.Id, out double experience)) continue;
                    if (!preview.highest) yield return skill.Id;
                    else if (experience > xp) { best = skill.Id; xp = experience; }
                }
                if (best != null) yield return best;
                yield break;
            }
        }
        [Serializable] internal struct Background
        {
            [Tooltip("저장과 조건 프리셋에서 참조하는 고유 ID입니다. 발행 후에는 변경하지 마세요.")]
            public string id;
            public string title;
            [TextArea(1, 3)] public string description;
            [SerializeField, Tooltip("첫 작업 적성을 이 기술 중에서 뽑습니다.")]
            private WorkProficiencySO[] preferredWork;
            internal ReadOnlySpan<WorkProficiencySO> PreferredWork => preferredWork;
            [Min(0), Tooltip("나이별 첫 건강 이상 확률에 곱하는 배율입니다. 1은 기본값입니다.")]
            public float healthRisk;
            [Tooltip("이 배경에서 더 자주 뽑는 질환입니다.")]
            public WoundIllnessSO[] commonIllnesses;
            [Tooltip("이 배경에서 더 자주 뽑는 보철입니다.")]
            public BodyImplantSO[] commonImplants;
        }
        [Header("주민 정보 탭")]
        [SerializeField, Tooltip("시작 주민의 이름과 독립적으로 뽑는 배경 이야기입니다.")]
        private Background[] backgrounds = Array.Empty<Background>();
        [SerializeField] private ResidentPersonalityAxisSO[] personalityAxes = Array.Empty<ResidentPersonalityAxisSO>();
        [SerializeField] private DungeonStory.World.Residents.ResidentAptitudeSettings aptitudes = new();

        [Serializable] private struct StartingAge
        {
            public int age, points;
            [Range(0,100)] public int illnessChance;
        }
        [Serializable] private struct TraitPrice { public ResidentTraitSO trait; public int points; }
        [Header("시작 주민 생성")]
        [SerializeField] private StartingAge[] ageBudget = Array.Empty<StartingAge>();
        [SerializeField] private TraitPrice[] traitPrices = Array.Empty<TraitPrice>();
        [Serializable] private struct HealthChoice
        {
            [Tooltip("질환 또는 대체 보철 중 하나만 지정합니다.")]
            public WoundIllnessSO illness;
            public BodyImplantSO implant;
            [Tooltip("전신 질환은 비워 둡니다. 부위별 상태는 이 중 한 부위만 선택합니다.")]
            public BodySlotSO[] slots;
            [Tooltip("같은 그룹의 상태는 함께 뽑지 않습니다. 제한이 없으면 비워 둡니다.")]
            public string exclusiveGroup;
            [Min(.01f), Tooltip("시작 최소 연령에서의 추첨 가중치입니다.")]
            public float youngWeight;
            [Min(.01f), Tooltip("시작 최대 연령에서의 추첨 가중치입니다.")]
            public float oldWeight;
            internal string Id => illness ? illness.Id : implant.Id;
            internal string Label => illness ? illness.Label : implant.Label;
        }
        [SerializeField] private HealthChoice[] startingHealth = Array.Empty<HealthChoice>();
        [SerializeField, Range(0, 1), Tooltip("상태를 하나 뽑을 때마다 다음 추첨 확률에 곱합니다.")]
        private float additionalConditionRate = .5f;
        [SerializeField, Min(.01f), Tooltip("배경과 관련된 건강 상태의 가중치 배율입니다.")]
        private float backgroundHealthWeight = 2.5f;
        [SerializeField, Min(0)] private int aptitudePrice = 60;
        [SerializeField, Range(0, DungeonStory.World.Residents.ProficiencyProgress.MaximumLevel)]
        [Tooltip("적성이 있는 기술에 먼저 배정하는 시작 레벨입니다. 기술별 최대치와 주민의 생성 점수가 적용됩니다.")]
        private int minimumAptitudeLevel = 5;
        [SerializeField, Min(0)] private int premiumAfterXp = 220;
        [SerializeField, Min(1)] private int healthySoftCap = 2200;
        internal (string id, string label)[] BackgroundChoices =>
            backgrounds.Select(value => (value.id, value.title)).ToArray();
        internal (string id, string label)[] IllnessChoices =>
            startingHealth.Select(value => (value.Id, value.Label)).ToArray();

        private StartingBudget CreateBudget(GridWorld world)
        {
            var rules = world.Residents.StartingRules();
            var prices = traitPrices.ToDictionary(entry => entry.trait.Id, entry => entry.points);
            var options = startingHealth.Select((entry, index) =>
            {
                if ((entry.illness != null) == (entry.implant != null))
                    throw new InvalidOperationException($"Choose one starting illness or prosthesis at index {index}.");
                var slots = Array.ConvertAll(entry.slots, slot => slot ? slot.Id :
                    throw new InvalidOperationException("Missing body slot in " + entry.Id));
                return (entry.Id, entry.implant != null, slots, entry.exclusiveGroup, (double)entry.youngWeight, (double)entry.oldWeight);
            }).ToArray();
            var risks = backgrounds.Select(b => (b.id, (double)b.healthRisk,
                b.commonIllnesses.Select(c => c ? c.Id : throw new InvalidOperationException("Missing illness in " + b.title))
                .Concat(b.commonImplants.Select(c => c ? c.Id : throw new InvalidOperationException("Missing prosthesis in " + b.title))).ToArray())).ToArray();
            var health = new StartingHealthRoll(options, risks, additionalConditionRate, backgroundHealthWeight);
            return new StartingBudget(ageBudget.Select(entry => (entry.age, entry.points, entry.illnessChance)).ToArray(),
                health, prices, aptitudePrice, premiumAfterXp, healthySoftCap,
                (actor, seed, background) =>
                {
                    var (traits, assigned) = rules.Draw(actor, seed, background);
                    return (traits.Select(t => t.Id).ToArray(), assigned.Select(a => a.SkillId).ToArray());
                }, minimumAptitudeLevel);
        }

        // Older saves use the original character ID as the background key.
        internal Background StartingStory(string key)
        {
            foreach (var story in backgrounds)
                if (story.id == key) return story;
            return default;
        }
        internal ReadOnlySpan<ResidentPersonalityAxisSO> PersonalityAxes => personalityAxes;
        internal void ConfigureAptitudes(GridWorld world)
        {
            var preferred = new Dictionary<string, string[]>(StringComparer.Ordinal);
            foreach (var story in backgrounds)
            {
                if (string.IsNullOrWhiteSpace(story.id) || preferred.ContainsKey(story.id))
                    throw new InvalidOperationException("Missing or duplicate starting story ID in " + story.title);
                var choices = story.PreferredWork;
                if (choices.IsEmpty || string.IsNullOrWhiteSpace(story.title) || string.IsNullOrWhiteSpace(story.description))
                    throw new InvalidOperationException("Incomplete starting story or aptitudes: " + story.id);
                var ids = new string[choices.Length];
                for (int i = 0; i < ids.Length; i++)
                    ids[i] = choices[i] ? choices[i].Id :
                        throw new InvalidOperationException("Missing work reference in " + story.title);
                preferred.Add(story.id, ids);
            }
            var labels = new Dictionary<WorkProficiencySO, string>();
            foreach (var (skill, label, _) in InspectorSkills()) labels.Add(skill, label);
            world.Residents.ConfigureAptitudes(aptitudes, preferred, labels);
        }
        internal IEnumerable<(WorkProficiencySO skill, string label, string effect)> InspectorSkills()
        {
            foreach (var entry in skills) yield return (entry.proficiency, entry.label, entry.effect);
        }

        [Header("시작 배치")]
        [SerializeField] private RectInt[] rooms = Array.Empty<RectInt>();
        [SerializeField] private Vector2Int[] doors = Array.Empty<Vector2Int>();
        [SerializeField] private Facility[] facilities = Array.Empty<Facility>();
        [SerializeField] private NaturalResource[] naturalResources = Array.Empty<NaturalResource>();
        [SerializeField] private Vector2Int[] spawnCells = Array.Empty<Vector2Int>();
        [SerializeField, Min(1)] private int bagCapacity = 12;
        [SerializeField, Tooltip("Equipment issued and worn once per starting resident.")]
        private WorldItemSO[] personalEquipment = Array.Empty<WorldItemSO>();
        [SerializeField, Tooltip("Optional species per starting position. Empty entries use the world's default.")]
        private CharacterSpeciesSO[] startingSpecies = Array.Empty<CharacterSpeciesSO>();
        [Serializable] private struct SpeciesLoadout { public CharacterSpeciesSO species; public WorldItemSO[] items; }
        [SerializeField] private SpeciesLoadout[] speciesLoadouts = Array.Empty<SpeciesLoadout>();
        [SerializeField] private string demoCoreId;
        internal string DemoCoreId => demoCoreId;

        internal void CopyStartingSupplies(List<string> items)
        {
            items.Clear();
            foreach (var placement in facilities)
                if (placement.stock != null)
                    foreach (var stock in placement.stock)
                        if (stock.item && stock.count > 0 && !items.Contains(stock.item.Id)) items.Add(stock.item.Id);
        }
        [SerializeField] private ResearchStageSO demoCompletionStage;
        internal void ApplyDemoGoal(GridWorld world)
        {
            if (!demoCompletionStage || string.IsNullOrWhiteSpace(demoCoreId))
                throw new InvalidOperationException("데모 목표 레벨과 보호할 던전석을 지정하세요.");
            foreach (var placement in facilities)
                if (placement.id == demoCoreId && placement.definition)
                {
                    world.ConfigureDemoGoal(demoCoreId, placement.definition.Id, demoCompletionStage.Id);
                    return;
                }
            throw new InvalidOperationException("시작 배치에 지정한 던전석이 없습니다.");
        }

        [SerializeField] private string gameScene = "Demo";
        [SerializeField] private string titleScene;
        [SerializeField] private string saveDirectory;
        [SerializeField] private string saveFileName;
        internal string TitleScene => RequireScene(titleScene);
        internal string SavePath => SandboxSettingsSO.ResolveSavePath(saveDirectory, saveFileName);
        private static string RequireScene(string value) => !string.IsNullOrWhiteSpace(value)
            ? value : throw new InvalidOperationException("Starting scenario requires a scene name.");
        internal GridDefinitionSO Grid => grid;
        internal string GameScene => RequireScene(gameScene);

        internal ReadOnlySpan<int> MapWidths => mapWidths;
        internal ReadOnlySpan<int> UndergroundDepths => undergroundDepths;
        internal bool GuaranteeStartingLandmarks => grid.TerrainProfile.GuaranteeStartingLandmarks;
        internal LocalGenerationSettings GenerationDefaults => grid.TerrainProfile.GenerationDefaults.WithMapSize(grid.DefaultMapSize);
        internal IReadOnlyList<ResourceSiteGenerationOption> ResourceOptions => grid.TerrainProfile.ResourceOptions;

        internal NewGameDraft CreateDraft(int seed, LocalGenerationSettings settings = null)
        {
            if (!grid || partyCount < 1 || names == null || names.Length < partyCount) throw new InvalidOperationException("Starting scenario has no complete party.");
            var chosen = new string[partyCount]; Array.Copy(names, chosen, partyCount);
            var ranges = new StartingSkillRange[skills.Length];
            for (int i = 0; i < ranges.Length; i++)
            {
                var s = skills[i];
                if (!s.proficiency) throw new InvalidOperationException("Missing starting proficiency.");
                ranges[i] = new StartingSkillRange(s.proficiency.Id, string.IsNullOrWhiteSpace(s.label) ? s.proficiency.name : s.label, s.minimum, s.maximum);
            }
            if (startingSpecies == null || startingSpecies.Length != 0 && startingSpecies.Length != partyCount)
                throw new InvalidOperationException("Starting species count does not match the party.");
            var species = startingSpecies.Length == 0 ? null : Array.ConvertAll(startingSpecies, value => value ? value.Id : null);
            settings ??= GenerationDefaults;
            var region = grid.Content.CreateRegion(seed);
            // Validate the selected dimensions before moving past the generation screen.
            grid.ValidateGeneration(seed, region.Home, StartingFootprint(), settings);
            return new NewGameDraft(region, chosen, ranges, unchecked(seed ^ 0x576137), species, settings,
                displayNames: names.Length > partyCount ? names : null);
        }

        internal GridWorld CreateWorld(NewGameDraft draft, out EnvironmentStepInputs inputs)
        {
            if (draft == null || !draft.HasSettlement) throw new InvalidOperationException("Select a settlement first.");
            var footprint = StartingFootprint();
            var world = grid.CreateForStart(draft.Region.Seed, draft.Region.Home, footprint, out var generated, out inputs, draft.Generation);
            ConfigureAptitudes(world);
            if (draft.Budget == null && ageBudget.Length > 0) draft.PrepareRoster(CreateBudget(world));
            var offset = generated?.StartOffset ?? new CellCoord(0, 0);
            CellCoord Shift(Vector2Int c) => new CellCoord(c.x + offset.X, c.y + offset.Y);
            var edges = new Dictionary<BoundaryCoord, CellBoundary>();
            foreach (var room in rooms)
            {
                var bounds = new RectInt(room.x + offset.X, room.y + offset.Y, room.width, room.height);
                if (room.width < 2 || room.height < 2) throw new InvalidOperationException("Starting room is too small.");
                for (int x = bounds.xMin; x < bounds.xMax; x++)
                {
                    edges[new BoundaryCoord(x, bounds.yMin, BoundaryAxis.Horizontal)] = new CellBoundary(BoundaryKind.Floor);
                    edges[new BoundaryCoord(x, bounds.yMax, BoundaryAxis.Horizontal)] = new CellBoundary(BoundaryKind.Roof);
                }
                for (int y = bounds.yMin; y < bounds.yMax; y++)
                {
                    var wall = new CellBoundary(BoundaryKind.Wall);
                    edges[new BoundaryCoord(bounds.xMin, y, BoundaryAxis.Vertical)] = wall;
                    edges[new BoundaryCoord(bounds.xMax, y, BoundaryAxis.Vertical)] = wall;
                }
            }
            foreach (var door in doors)
                edges[new BoundaryCoord(door.x + offset.X, door.y + offset.Y, BoundaryAxis.Vertical)] = new CellBoundary(BoundaryKind.OpenDoor);
            var boundaries = new List<BoundaryEdit>(edges.Count);
            foreach (var edge in edges) boundaries.Add(new BoundaryEdit(edge.Key, edge.Value));
            var placed = new StartingFacility[facilities.Length];
            for (int i = 0; i < placed.Length; i++)
            {
                var f = facilities[i];
                if (!f.definition) throw new InvalidOperationException("Missing starting facility definition.");
                var stock = new StartingStock[f.stock?.Length ?? 0];
                for (int j = 0; j < stock.Length; j++)
                {
                    if (!f.stock[j].item) throw new InvalidOperationException("Missing starting stock item.");
                    stock[j] = new StartingStock(f.stock[j].item.Id, f.stock[j].count);
                }
                placed[i] = new StartingFacility(f.id, f.definition.Id, Shift(f.cell), stock);
            }
            var spawns = Array.ConvertAll(spawnCells, Shift);
            var equipment = Array.ConvertAll(personalEquipment, item => item ? item.Id : throw new InvalidOperationException("Missing starting equipment item."));
            var loadouts = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            foreach (var entry in speciesLoadouts)
            {
                if (!entry.species || entry.items == null || !loadouts.TryAdd(entry.species.Id,
                    Array.ConvertAll(entry.items, item => item ? item.Id : throw new InvalidOperationException("Missing species equipment item."))))
                    throw new InvalidOperationException("Invalid or duplicate starting species loadout.");
            }
            StartingSettlement.Populate(world, draft, boundaries, placed, spawns, bagCapacity, equipment, loadouts);
            if (generated != null) PopulateNaturalRock(world, draft.Region.Seed);
            bool useHabitat = generated != null && surfaceHabitat;
            int resourceIndex = 0;
            var resourceRandom=new System.Random(unchecked(draft.Region.Seed ^ 0x524553));
            foreach (var resource in naturalResources)
            {
                if (!resource.source) throw new InvalidOperationException("Missing natural resource definition.");
                bool tree = resource.source.GenerationGroup == HarvestGenerationGroup.Tree;
                if (useHabitat && tree) { resourceIndex++; continue; }
                int percent = generated == null ? 100 : tree ? draft.Generation?.TreePercent ?? 100 : draft.Generation?.ResourcePercent ?? 100;
                int copies=generated==null?1:0;
                if(generated!=null)
                    for(long remaining=4L*world.Grid.Width;remaining>0;remaining-=grid.Width)
                        if(resourceRandom.Next(400)*(long)grid.Width < percent*Math.Min(grid.Width,remaining))copies++;
                for (int copy = 0; copy < copies; copy++)
                {
                    var cell = Shift(resource.cell);
                    if (generated != null)
                    {
                        int preferred = centerStartingSettlement || copy > 0
                            ? (int)((unchecked((uint)draft.Region.Seed * 1664525u + (uint)resourceIndex * 1013904223u + (uint)copy * 374761393u)) % (uint)world.Grid.Width)
                            : cell.X;
                        int leftClear = resource.source.Swims || !resource.source.Appearance ? 0 : resource.source.Appearance.GroundLeftClearanceCells;
                        int rightClear = resource.source.Swims || !resource.source.Appearance ? 0 : resource.source.Appearance.GroundRightClearanceCells;
                        cell = SurfaceCell(world, preferred, footprint.Y + offset.Y,
                            footprint.X + offset.X, footprint.Width, useHabitat, leftClear, rightClear);
                    }
                    if (!world.Construction.Ground.TryAddNode(cell, resource.source.Id, resource.units))
                        throw new InvalidOperationException($"Invalid starting natural resource at {cell}: {resource.source.name}");
                }
                resourceIndex++;
            }
            if (useHabitat)
                surfaceHabitat.Populate(world, draft.Region.Seed, footprint.X + offset.X, footprint.Width,
                    footprint.Y + offset.Y, draft.Generation?.TreePercent ?? 100, draft.Generation?.ResourcePercent ?? 100);
            foreach (var deposit in generated == null ? deposits : Array.Empty<Deposit>())
            {
                if (!deposit.source || deposit.bounds.width <= 0 || deposit.bounds.height <= 0 || deposit.units < 1)
                    throw new InvalidOperationException($"Invalid starting deposit: {deposit.bounds}");
                for (int y = deposit.bounds.yMin; y < deposit.bounds.yMax; y++)
                for (int x = deposit.bounds.xMin; x < deposit.bounds.xMax; x++)
                    if (!world.Construction.Ground.TryAddNode(new CellCoord(x, y), deposit.source.Id, deposit.units))
                        throw new InvalidOperationException($"Invalid starting deposit at ({x}, {y}): {deposit.source.name}");
            }
            if (generated != null) PopulateUndergroundHarvests(world, draft.Region.Seed);
            if (demoCompletionStage || !string.IsNullOrEmpty(demoCoreId)) ApplyDemoGoal(world);
            return world;
        }

        private void PopulateUndergroundHarvests(GridWorld world, int seed)
        {
            foreach (var distribution in undergroundHarvests ?? throw new InvalidOperationException("Missing underground harvest distributions."))
            {
                if (!distribution || !distribution.Source) throw new InvalidOperationException("Missing underground harvest source.");
                if (distribution.VeinSite) continue;
                bool registered = false;
                foreach (var source in world.Construction.Ground.HarvestDefinitions)
                    if (source.Id == distribution.Source.Id) { registered = !source.ExcavatesTerrain; break; }
                if (!registered) throw new InvalidOperationException("Underground harvest source must be registered and non-excavating: " + distribution.Source.Id);
                var candidates = new List<CellCoord>();
                for (int y = 1; y < world.Grid.Height - 1; y++)
                for (int x = 0; x < world.Grid.Width; x++)
                {
                    var cell = new CellCoord(x, y);
                    if (!world.Grid.TryGetCell(cell, out var data) || !data.IsNaturalTerrain || data.Area != CellArea.Interior ||
                        !world.Grid.TryGetCell(new CellCoord(x, y - 1), out var floor) || floor.Area != CellArea.Blocked || !floor.IsNaturalTerrain ||
                        !world.Grid.TryGetCell(new CellCoord(x, y + 1), out var head) || head.Area == CellArea.Blocked ||
                        world.Liquids != null && world.Liquids.DepthAt(cell) > 0 ||
                        world.Grid.GetPlacements(cell).Count != 0 || world.Construction.Ground.TryReadNode(cell, out _)) continue;
                    bool sitePresent = false;
                    foreach (var site in world.NaturalResourceSites) if (OccupiesSite(site.Cell, cell)) { sitePresent = true; break; }
                    if (!sitePresent) candidates.Add(cell);
                }
                foreach (var cell in distribution.SelectCells(seed, candidates))
                    if (!world.Construction.Ground.TryAddNode(cell, distribution.Source.Id, distribution.UnitsPerNode))
                        throw new InvalidOperationException("Cannot create underground harvest at " + cell);
            }
        }

        private TerrainStartFootprint StartingFootprint()
        {
            if (spawnCells.Length == 0) throw new InvalidOperationException("Starting scenario requires resident spawn cells.");
            int left = spawnCells[0].x, bottom = spawnCells[0].y, right = left + 1, top = bottom + 1;
            foreach (var room in rooms)
            { left = Math.Min(left, room.xMin); bottom = Math.Min(bottom, room.yMin); right = Math.Max(right, room.xMax); top = Math.Max(top, room.yMax); }
            foreach (var facility in facilities)
            {
                if (!facility.definition) throw new InvalidOperationException("Missing starting facility definition.");
                var bounds = facility.definition.LocalBounds;
                left = Math.Min(left, facility.cell.x + bounds.xMin); bottom = Math.Min(bottom, facility.cell.y + bounds.yMin);
                right = Math.Max(right, facility.cell.x + bounds.xMax); top = Math.Max(top, facility.cell.y + bounds.yMax);
            }
            foreach (var spawn in spawnCells)
            { left = Math.Min(left, spawn.x); bottom = Math.Min(bottom, spawn.y); right = Math.Max(right, spawn.x + 1); top = Math.Max(top, spawn.y + 1); }
            return new TerrainStartFootprint(left, bottom, right - left, top - bottom,
                rooms.Length > 0 ? CellArea.Interior : CellArea.Exterior, centerStartingSettlement, initialLandMargin);
        }

        private void PopulateNaturalRock(GridWorld world, int seed)
        {
            var ground = world.Construction.Ground;
            HarvestDefinition Excavation(WorldHarvestSourceSO source)
            {
                if (!source) throw new InvalidOperationException("Missing rock excavation source in " + name);
                foreach (var definition in ground.HarvestDefinitions)
                    if (definition.Id == source.Id && definition.ExcavatesTerrain) return definition;
                throw new InvalidOperationException("Unregistered rock excavation source: " + source.name);
            }
            var rock = Excavation(generatedRock);
            var veins = new Dictionary<CellCoord, HarvestDefinition>();
            var reserved = new HashSet<CellCoord>();
            foreach (var site in world.NaturalResourceSites) reserved.Add(site.Cell);
            foreach (var profile in undergroundHarvests ?? throw new InvalidOperationException("Missing underground harvest distributions."))
            {
                if (!profile) throw new InvalidOperationException("Missing underground harvest profile in " + name);
                if (!profile.VeinSite) continue;
                var ore = Excavation(profile.Source);
                if (ore.Item != profile.VeinSite.ResourceKind)
                    throw new InvalidOperationException("Vein and excavation yield different items: " + profile.name);
                foreach (var site in world.NaturalResourceSites)
                {
                    if (site.DefinitionId != profile.VeinSite.Id) continue;
                    if (site.EmitsLiquid || site.PumpOnlyLiquid)
                        throw new InvalidOperationException("Liquid site cannot seed a rock vein: " + profile.name);
                    bool Available(CellCoord cell) => (cell == site.Cell || !reserved.Contains(cell)) &&
                        cell.Y > 0 && !veins.ContainsKey(cell) && Solid(cell);
                    foreach (var cell in profile.GrowVein(seed, site.Cell, Available, Exposed))
                        veins.Add(cell, ore);
                }
            }

            // A rock cell owns one finite yield. The permanent extractor site is independent.
            for (int y = 0; y < world.Grid.Height; y++)
            for (int x = 0; x < world.Grid.Width; x++)
            {
                var cell = new CellCoord(x, y);
                if (!Solid(cell)) continue;
                var source = veins.TryGetValue(cell, out var mineral) ? mineral : rock;
                if (!ground.TryAddNode(cell, source.Id, source.YieldUnits))
                    throw new InvalidOperationException("Cannot create " + source.Id + " at " + cell);
            }
            bool Solid(CellCoord cell) => world.Grid.TryGetCell(cell, out var data) &&
                data.IsNaturalTerrain && data.Area == CellArea.Blocked;
            bool Open(int x, int y) => world.Grid.TryGetCell(new CellCoord(x, y), out var data) &&
                (data.IsNaturalCavity || data.Area == CellArea.Exterior);
            bool Exposed(CellCoord cell) => Open(cell.X, cell.Y + 1) || Open(cell.X, cell.Y - 1) ||
                Open(cell.X - 1, cell.Y) || Open(cell.X + 1, cell.Y);
        }

        private static bool OccupiesSite(CellCoord site, CellCoord cell) =>
            site == cell || site.Y + 1 == cell.Y && site.X == cell.X;

        private static CellCoord SurfaceCell(GridWorld world, int preferredX, int surfaceDatum, int start, int width, bool reserveBanks, int leftClear = 0, int rightClear = 0)
        {
            if (preferredX < 0 || preferredX >= world.Grid.Width)
                throw new InvalidOperationException("Starting resource column is outside the generated terrain: " + preferredX);
            // Authored order reserves each accepted cell. Search by horizontal distance,
            // choosing the left bank first on a tie, so equal inputs keep the same layout.
            bool Available(int x, out CellCoord candidate)
            {
                candidate = default;
                if (!((!reserveBanks || x < start || x >= start + width) &&
                    TrySurface(world, x, surfaceDatum, out candidate) &&
                    (!reserveBanks || !world.Construction.Ground.IsBank(candidate))))
                    return false;
                for (int dx = -leftClear; dx <= rightClear; dx++)
                {
                    if (dx == 0) continue;
                    int nx = x + dx;
                    if (nx <= 0 || nx >= world.Grid.Width - 1) return false;
                    if (reserveBanks && nx >= start && nx < start + width) return false;
                    if (!TrySurface(world, nx, surfaceDatum, out var side) || side.Y != candidate.Y) return false;
                }
                return true;
            }
            for (int distance = 0; distance < world.Grid.Width; distance++)
            {
                int left = preferredX - distance, right = preferredX + distance;
                if (left >= 0 && Available(left, out var cell)) return cell;
                if (distance > 0 && right < world.Grid.Width && Available(right, out cell)) return cell;
            }
            throw new InvalidOperationException("No unoccupied dry natural surface for starting resource at x=" + preferredX);

        }

        internal static bool TrySurface(GridWorld world, int x, int surfaceDatum, out CellCoord cell)
        {
            cell = default;
            // Surface resources belong on dry land above the basin datum.
            for (int y = world.Grid.Height - 1; y >= surfaceDatum; y--)
            {
                var candidate = new CellCoord(x, y);
                if (!world.Grid.TryGetCell(candidate, out var open) || open.Area != CellArea.Exterior ||
                    !world.Grid.TryGetCell(new CellCoord(x, y - 1), out var below) ||
                    below.Area != CellArea.Blocked || !below.IsNaturalTerrain ||
                    world.Liquids != null && world.Liquids.DepthAt(candidate) > 0 ||
                    world.Construction.Ground.TryReadNode(candidate, out _) || world.Grid.GetPlacements(candidate).Count != 0)
                    continue;
                bool resourceSite = false;
                foreach (var site in world.NaturalResourceSites)
                    if (OccupiesSite(site.Cell, candidate)) { resourceSite = true; break; }
                if (resourceSite) continue;
                cell = candidate;
                return true;
            }
            return false;
        }
    }
}
