using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Intelligence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Content Catalog")]
    public sealed partial class WorldContentCatalogSO : ScriptableObject
    {
        [Serializable] private struct AccessEntry
        {
            public WorldItemSO item;
            public bool descend;
            [Min(1)] public int reach;
            [Min(1)] public int costPerCell;
            [Min(.01f)] public float setupSeconds;
        }
        [SerializeField] private AccessEntry[] fieldAccess = Array.Empty<AccessEntry>();
        [SerializeField] private WorldItemSO[] fieldProvisions = Array.Empty<WorldItemSO>();
        [SerializeField, Min(0)] private float fieldTripSeconds = 45;
        [SerializeField, Min(1)] private int fieldPortions = 2;
        [SerializeField] private WorldCalendarSO calendar;
        [SerializeField] private BoundaryConstructionSO[] boundaryConstruction = Array.Empty<BoundaryConstructionSO>();
        [SerializeField] private LocalExplorationProfileSO localExploration;
        [SerializeField] private WeatherProfileSO weather;
        [SerializeField] private SurfacePrecipitationSO surfacePrecipitation;
        [SerializeField] private WorldItemSO naturalDrinkingWater;
        [SerializeField] private WorldItemSO naturalDrinkingFluid;
        [SerializeField] private CultivationCatalogSO cultivation;
        [SerializeField] private FireResponseWorkSO fireResponse;
        [SerializeField] private WorldStockExposureSO[] stockExposure = Array.Empty<WorldStockExposureSO>();
        [SerializeField] private TraversalProfileSO defaultTraversal;
        [SerializeField] private LedgeMotionSO ledgeMotion;
        [SerializeField] private ForcedMotionProfileSO forcedMotion;
        [SerializeField] private CombatReactionCatalogSO combatReactions;
        [Serializable] private sealed class TacticalSettings
        {
            [SerializeField,Min(0)] private float unarmedReach=1;
            [SerializeField,Min(.01f)] private float unarmedInterval=1;
            [SerializeField,Range(.001f,1)] private float unarmedInjury=.05f;
            internal DungeonStory.World.Tactics.TacticalPolicy Compile()=>new(unarmedReach,unarmedInterval,unarmedInjury);
        }
        [SerializeField] private TacticalSettings tacticalSettings=new();
        [SerializeField] private WorldTagSO[] tags = Array.Empty<WorldTagSO>();
        [SerializeField] private WorldItemSO[] items = Array.Empty<WorldItemSO>();
        public string ItemDisplayName(string id)
        {
            foreach (var item in items)
                if (item && item.Id == id) return item.DisplayName;
            return id;
        }
        [SerializeField] private EnvironmentChannelSO[] channels = Array.Empty<EnvironmentChannelSO>();
        public string RequireChannel(EnvironmentChannelSO channel) =>
            channel && channels != null && Array.IndexOf(channels, channel) >= 0 ? channel.Id :
                throw new ArgumentException($"Missing or unregistered environment channel '{channel?.name}' in {name}.");
        [SerializeField] private FluidOriginSO[] fluidOrigins = Array.Empty<FluidOriginSO>();
        [SerializeField] private FluidQualitySO[] fluidQualities = Array.Empty<FluidQualitySO>();
        public IEnumerable<string> FluidOrigins { get { foreach (var origin in fluidOrigins) yield return origin.Id; } }
        public IEnumerable<string> FluidQualities { get { foreach (var quality in fluidQualities) yield return quality.Id; } }
        [SerializeField] private WorldHarvestSourceSO[] harvestSources = Array.Empty<WorldHarvestSourceSO>();
        [SerializeField] private FacilityBlueprintSO[] facilities = Array.Empty<FacilityBlueprintSO>();
        [SerializeField] private FacilityDurabilityDefaults facilityDurability = new();
        [SerializeField] private InvaderBlueprintSO[] invaders = Array.Empty<InvaderBlueprintSO>();
        [SerializeField] private RaidObjectiveSO[] raidObjectives = Array.Empty<RaidObjectiveSO>();
        [SerializeField] private ResearchCatalogSO research;
        [SerializeField] private Quests.Integration.QuestCatalogSO quests;
        [SerializeField] private Customs.DiningCultureCatalogSO diningCulture;
        [SerializeField] private WorldMapGenerationSO worldMapGeneration;
        [SerializeField] private CampaignScenarioSO campaignScenario;
        [SerializeField] private TravelPartySO capturedResidentTravel;
        [SerializeField] private TravelPartySO[] travelParties = Array.Empty<TravelPartySO>();
        [SerializeField] private TravelPartySO expeditionTravel;
        [SerializeField] private EncounterSettingsSO encounters;
        [SerializeField] private BattleEncounterActionSO[] battlefieldActions = Array.Empty<BattleEncounterActionSO>();
        [SerializeField] private TradeEncounterActionSO[] tradeActions = Array.Empty<TradeEncounterActionSO>();
        [SerializeField] private RaidRouteSO raidRoute;
        [SerializeField] private CaravanRouteSO[] caravanRoutes = Array.Empty<CaravanRouteSO>();
        [SerializeField] private InformationSettingsSO information;
        [SerializeField, HideInInspector] private FortressSiteSO[] expeditionForts = Array.Empty<FortressSiteSO>();
        public FortressSiteSO FindFortSite(string id)
        {
            if (worldMapGeneration)
                foreach (var site in CampaignContentCompiler.EnumerateSites(worldMapGeneration)) if (site.Id == id) return site.Battlefield;
            return null;
        }
        [SerializeField] private TradeCaravanSO[] caravans = Array.Empty<TradeCaravanSO>();
        [SerializeField] private ResidentRoutineSO residentRoutine;
        [SerializeField] private PatronageSettingsSO patronage;
        [SerializeField] private string[] characterNames = Array.Empty<string>();
        [SerializeField] private DungeonOriginSO[] dungeonOrigins = Array.Empty<DungeonOriginSO>();
        [SerializeField] private MonsterFormSO[] monsterForms = Array.Empty<MonsterFormSO>();
        [SerializeField] private ConstructionSkillSO[] constructionSkills = Array.Empty<ConstructionSkillSO>();
        [SerializeField] private BodyPlanSO[] bodyPlans = Array.Empty<BodyPlanSO>();
        [SerializeField] private BodyCapacityFactorSO nutritionEfficiency;
        [SerializeField] private WorkPerformanceFormulaSO haulingSpeed;
        [SerializeField] private WorkPerformanceFormulaSO constructionSpeed;
        public string ConstructionSpeedId => constructionSpeed ? constructionSpeed.Id : null;
        [SerializeField] private CharacterPerformanceSO[] characterPerformance = Array.Empty<CharacterPerformanceSO>();
        [SerializeField] private CharacterPerformanceSO movementSpeed, combatMovement, carryingLimit, restockingSpeed, cookingSpeed, receptionSpeed, spending;
        [SerializeField] private CharacterPerformanceSO huntingSpeed, butcherySpeed;
        [SerializeField] private CharacterPerformanceSO combatMeleePower, combatMeleeHit, combatRangedHit, combatArcanePower;
        [SerializeField] private SurgerySO[] surgeries = Array.Empty<SurgerySO>();
        [SerializeField] private CharacterSpeciesSO[] species = Array.Empty<CharacterSpeciesSO>();
        [SerializeField] private CharacterSpeciesSO defaultSpecies;
        // Retained only as input to the one-time Editor migration of existing producer assets.
        [SerializeField, HideInInspector] private CharacterSpeciesSO hostileSpecies;
        [SerializeField] private BodyPlanSO defaultBody;
        [SerializeField] private BodyCapacitySO walkingCapacity;
        [SerializeField] private EquipmentCatalogSO equipment;
        [SerializeField, Min(1)] private int personalPossessionsCapacity = 8, recruitedWorkerCapacity = 4;

        private string RequireSpecies(CharacterSpeciesSO selected) => selected && Array.IndexOf(species, selected) >= 0
            ? selected.Id : throw new ArgumentException("Missing or unregistered character species in " + name + ": " + selected?.name);
        private string RequireFaction(CampaignFactionSO selected) => CampaignContentCompiler.ResolveFaction(selected, travelParties);
        public string RequireRegisteredItem(WorldItemSO selected) => selected && items != null && Array.IndexOf(items, selected) >= 0
            ? selected.Id : throw new ArgumentException("Missing or unregistered item in " + name + ": " + selected?.name);
        public string RequireRegisteredTag(WorldTagSO selected) => selected && tags != null && Array.IndexOf(tags, selected) >= 0
            ? selected.Key : throw new ArgumentException("Missing or unregistered tag in " + name + ": " + selected?.name);

        public DungeonStory.World.WorldMap.HexWorld CreateRegion(int seed)
        {
            if (!worldMapGeneration) throw new InvalidOperationException("This world has no region generation definition.");
            var known = new HashSet<WorldItemSO>(items);
            Index(species, value => value.Id);
            var definition = CampaignContentCompiler.CompileWorldMap(worldMapGeneration, known.Contains, out _, RequireSpecies, RequireFaction);
            return DungeonStory.World.WorldMap.HexWorld.Generate(definition, seed);
        }

        public GridWorld CreateNewGame(int width, int height, CellData cell,
            IReadOnlyList<EnvironmentModuleFactory> moduleFactories = null, IReadOnlyList<BuilderProfileSO> builderProfiles = null, int? seed = null,
            DungeonStory.World.WorldMap.HexCoord? home = null, CellData[] initialCells = null, NaturalEnvironmentSetup naturalEnvironment = null)
        {
            int worldSeed = seed ?? Guid.NewGuid().GetHashCode();
            var candidate = worldMapGeneration
                ? CreateRegionalWorld(width, height, cell, moduleFactories, builderProfiles, worldSeed, home, initialCells, naturalEnvironment)
                : CreateWorld(width, height, cell, moduleFactories, builderProfiles ?? Array.Empty<BuilderProfileSO>(), initialCells, naturalEnvironment);
            if (weather) candidate.ConfigureWeather(weather.Compile(worldSeed, channel => channel && channel.IsGas && Array.IndexOf(channels, channel) >= 0));
            if (surfacePrecipitation && candidate.Liquids != null)
                candidate.ConfigureSurfacePrecipitation(surfacePrecipitation.Compile(RequireRegisteredItem));
            if (worldMapGeneration)
            {
                var patronRoutes = CampaignContentCompiler.CompilePatronRoutes(worldMapGeneration);
                foreach (var route in patronRoutes)
                {
                    if (!Array.Exists(travelParties, party => party.Id == route.PartyDefinition) ||
                        !candidate.PatronVisits.IsValidBackground(route.Origin, null)) throw new ArgumentException("Unregistered patron travel/origin on " + route.Id);
                }
                candidate.ConfigurePatronRoutes(patronRoutes);
            }
            if(campaignScenario) {
                var definition=CampaignContentCompiler.CompileCampaign(campaignScenario,worldMapGeneration,
                    id=>Array.Exists(travelParties,p=>p.Id==id),id=>Array.Exists(invaders,k=>k.Id==id),id=>Array.Exists(raidObjectives,o=>o.Id==id),item=>Array.IndexOf(items,item)>=0);
                candidate.ConfigureStrategicCampaign(definition);
            }
            return candidate;
        }

        public GridWorld CreateRegionalWorld(int width, int height, CellData cell,
            IReadOnlyList<EnvironmentModuleFactory> moduleFactories = null, IReadOnlyList<BuilderProfileSO> builderProfiles = null, int? seed = null,
            DungeonStory.World.WorldMap.HexCoord? home = null, CellData[] initialCells = null, NaturalEnvironmentSetup naturalEnvironment = null)
        {
            if (!worldMapGeneration) throw new InvalidOperationException("Regional simulation requires an authored world map.");
            var known = new HashSet<WorldItemSO>(items);
            var definition = CampaignContentCompiler.CompileWorldMap(worldMapGeneration, known.Contains, out var forts, RequireSpecies, RequireFaction);
            var region = DungeonStory.World.WorldMap.HexWorld.Generate(definition, seed ?? Guid.NewGuid().GetHashCode());
            if (home.HasValue)
            {
                if (!region.TryWithHome(home.Value, out var selected, out var reason)) throw new ArgumentException(reason, nameof(home));
                region = selected;
            }
            var candidate = CreateWorld(width, height, cell, moduleFactories, builderProfiles ?? Array.Empty<BuilderProfileSO>(), initialCells, naturalEnvironment);
            candidate.ConfigureForts(forts, region);
            if (information)
            {
                information.Compile(out var methods, out var profiles, out int radius);
                candidate.ConfigureInformation(methods, profiles, radius, information.StartingSites, information.SightingMemorySeconds);
            }
            else candidate.ConfigureInformation(Array.Empty<InformationMethod>(), Array.Empty<InformationContactProfile>(), region.Radius, Array.Empty<string>());
            return candidate;
        }

        public GridWorld CreateWorld(int width, int height, CellData cell, IReadOnlyList<EnvironmentModuleFactory> moduleFactories = null,
            NaturalEnvironmentSetup naturalEnvironment = null)
            => CreateWorld(width, height, cell, moduleFactories, Array.Empty<BuilderProfileSO>(), naturalEnvironment: naturalEnvironment);

        public GridWorld CreateWorld(int width, int height, CellData cell, IReadOnlyList<EnvironmentModuleFactory> moduleFactories,
            IReadOnlyList<BuilderProfileSO> builderProfiles, CellData[] initialCells = null, NaturalEnvironmentSetup naturalEnvironment = null)
        {
            var knownTags = Index(tags, t => t.Key);
            var knownItems = Index(items, i => i.Id);
            var knownSkills = Index(constructionSkills, s => s.Id);
            var knownDungeons = Index(dungeonOrigins, d => d.Id);
            var knownChannels = Index(channels, c => c.Id);
            Index(species, value => value.Id);
            var knownOrigins = Index(fluidOrigins, o => o.Id);
            var knownQualities = Index(fluidQualities, q => q.Id);
            var knownHarvestSources = Index(harvestSources, s => s.Id);
            foreach (var source in harvestSources) source.ValidateLinks(knownHarvestSources);
            Index(facilities, f => f.Id);
            Index(invaders, invader => invader.Id);
            Index(raidObjectives, objective => objective.Id);
            var objectiveTasks = new Dictionary<string, ResidentTaskSO>(StringComparer.Ordinal);
            foreach (var objective in raidObjectives)
            {
                var task = objective.TaskDefinition;
                if (!task) continue;
                string key = task.Id;
                if (objectiveTasks.TryGetValue(key, out var prior) && prior != task)
                    throw new ArgumentException($"Raid objective '{objective.name}' uses '{task.name}' but '{prior.name}' already defines task '{key}'.");
                objectiveTasks[key] = task;
            }
            var gases = new List<GasDefinition>();
            foreach (var channel in channels)
            {
                var gas = channel.CreateGas();
                if (gas != null) gases.Add(gas);
            }
            var candidate = new GridWorld(width, height, cell, gases, moduleFactories, initialCells);
            candidate.ConfigureInventoryDefaults(personalPossessionsCapacity, recruitedWorkerCapacity);
            foreach (var item in items)
            {
                var definition = item.Compile(knownTags.Contains);
                if (!candidate.FacilitySimulation.TryRegisterItem(item.Id, definition.tags, definition.unitMassGrams, definition.requiresIdentity))
                    throw new ArgumentException("Invalid or conflicting item " + item.Id);
            }
            if (localExploration) candidate.ConfigureExploration(localExploration.Compile());
            if(ledgeMotion)candidate.Navigation.BindLedgeMotion(ledgeMotion.Compile());
            candidate.ConfigurePersonalFurnishingNames(ItemDisplayName);
            naturalEnvironment?.Initialize(candidate);
            if (calendar) candidate.ConfigureCalendar(calendar.Compile());
            candidate.ConfigureConstructionSkills(new BuilderQualifications(Array.ConvertAll(constructionSkills, s => s.Id)));
            if (defaultTraversal) candidate.ConfigureDefaultTraversal(defaultTraversal.CreatePolicy(candidate.Environment));
            if (patronage) candidate.PatronVisits.Configure(patronage.Compile(knownItems, knownDungeons));
            var knownForms = Index(monsterForms, form => form.Id);
            foreach (var form in knownForms) candidate.RegisterKinForm(form.Compile());

            var formulas = Index(characterPerformance, f => f.Id);
            bool IsRegisteredGas(EnvironmentChannelSO channel) => channel && knownChannels.Contains(channel)
                && candidate.Environment.GasDefinitions.Any(gas => gas.Channel == channel.Id);
            var bodyContent = RegisterBodies(candidate, formulas, IsRegisteredGas);
            foreach (var channel in channels)
                if (!candidate.Environment.TryGetChannel(channel.Id, out _))
                    throw new ArgumentException($"Channel {channel.Id} has no registered owner.");
            var relations = new ContentRelations(candidate.Facilities.AcceptsCountedItem, candidate.Environment.ValidateSourceDefinition,
                knownItems, knownChannels, knownOrigins, knownQualities, knownTags, knownForms, knownSkills, formulas, bodyContent.RequireProficiency);
            foreach (var profile in builderProfiles)
                if (profile) profile.CreateQualifications(relations.Skill);
                else throw new ArgumentException("Missing builder profile in grid definition.");
            var preservation = new Dictionary<PerishabilityProfileSO, Inventory.PerishabilityDefinition>();
            if (naturalDrinkingWater && candidate.Liquids != null)
            {
                if (!knownItems.Contains(naturalDrinkingWater) || !naturalDrinkingFluid || !knownItems.Contains(naturalDrinkingFluid))
                    throw new ArgumentException("Natural intake needs registered output and liquid item references.");
                candidate.ConfigureNaturalIntake(naturalDrinkingWater.Id, naturalDrinkingFluid.Id);
            }
            foreach (var item in items)
            {
                if (!item.Preservation) continue;
                if (!preservation.TryGetValue(item.Preservation, out var definition))
                    preservation.Add(item.Preservation, definition = item.Preservation.Compile());
                candidate.ConfigurePreservation(item.Id, definition);
            }
            Index(surgeries, operation => operation.Id);
            if (travelParties == null || (travelParties.Length > 0) != (expeditionTravel != null))
                throw new ArgumentException("Travel party catalog and expedition reference must be configured together.");
            if (travelParties.Length > 0)
            {
                if (!Array.Exists(travelParties, party => party == expeditionTravel)) throw new ArgumentException("The expedition party must refer to a registered travel asset.");
                candidate.ConfigureTravel(CampaignContentCompiler.CompileTravelParties(travelParties), expeditionTravel.Id);
            }
            if (encounters) candidate.ConfigureEncounters(encounters, CampaignContentCompiler.CompileFieldBattles(battlefieldActions), CampaignContentCompiler.CompileTradeActions(tradeActions));
            Index(caravans, caravan => caravan.Id);
            candidate.ConfigureCaravans(Array.ConvertAll(caravans, caravan => CampaignContentCompiler.CompileCaravan(caravan, relations.Item)));
            candidate.MedicalSimulation.Configure(Array.ConvertAll(surgeries, operation =>
                operation.Compile(relations.Item, relations.Performance, asset => Array.Exists(bodyPlans, plan => plan.SupportsImplant(asset)), EquipmentItem)));
            string EquipmentItem(WorldItemSO item) =>
                item && knownItems.Contains(item) && candidate.Facilities.RequiresIdentity(item.Id) ? item.Id :
                    throw new ArgumentException("Starting equipment must reference a registered individual item.");
            var equipmentDefinitions = equipment ? equipment.Compile(EquipmentItem, channel => IsRegisteredGas(channel)) : Array.Empty<DungeonStory.World.Equipment.EquipmentDefinition>();
            var combatTagKeys = new HashSet<string>(knownTags.Select(tag => tag.Key), StringComparer.Ordinal);
            void RequireCombatTag(string tag)
            {
                if (tag != null && !combatTagKeys.Contains(tag)) throw new ArgumentException("Unregistered weapon impact tag on " + name + ": " + tag);
            }
            foreach (var definition in equipmentDefinitions)
                foreach (var feature in definition.Features) if (feature.Weapon != null) RequireCombatTag(feature.Weapon.ImpactTag);
            if (equipmentDefinitions.Any(definition => definition.Features.Any(feature => feature.Weapon != null)) &&
                (!combatMovement || !combatMeleePower || !combatMeleeHit || !combatRangedHit || !combatArcanePower))
                throw new ArgumentException($"Weapon content on {name} requires all five registered combat formulas.");
            candidate.ConfigureEquipment(equipmentDefinitions);
            if (combatReactions)
            {
                combatReactions.Compile(relations.Tag, RequireChannel, out var statuses, out var reactions);
                candidate.ConfigureCombatReactions(statuses, reactions);
            }
            if (forcedMotion) candidate.ConfigureForcedMotion(forcedMotion.Compile());
            candidate.ConfigureTactics(tacticalSettings.Compile());
            candidate.ConfigureEquipmentPolicies(equipment ? equipment.CompilePolicies() : Array.Empty<DungeonStory.World.Equipment.EquipmentPolicyDefinition>());
            if (equipment)
            {
                equipment.CompileMaterials();
                foreach (var ammunition in equipment.CompileAmmunition(channel => IsRegisteredGas(channel))) RequireCombatTag(ammunition.ImpactTag);
            }
            var compiledInvaders=Array.ConvertAll(invaders, invader => invader.Compile(EquipmentItem, relations.Skill, RequireSpecies, RequireChannel, relations.Item));
            if(Array.Exists(compiledInvaders,invader=>invader.Capture!=null) && !capturedResidentTravel)
                throw new ArgumentException("Capture-enabled invaders require a registered captive resident travel definition.");
            candidate.ConfigureHostileCapture(capturedResidentTravel?capturedResidentTravel.Id:null);
            candidate.ConfigureInvaders(compiledInvaders);
            candidate.DefenseSimulation.ConfigureObjectives(Array.ConvertAll(raidObjectives, objective => objective.Compile(relations.Item, relations.Performance)));
            candidate.ConfigureIncomingRoutes(raidRoute ? CampaignContentCompiler.CompileRaidOrigin(raidRoute) : null,
                CampaignContentCompiler.CompileCaravanRoutes(caravanRoutes, EquipmentItem));
            foreach (var source in harvestSources)
            {
                var definition = source.Create(relations.Item, relations.WorkSpeed, EquipmentItem);
                if (definition.Life?.Wildlife != null && (!huntingSpeed || !butcherySpeed || !combatRangedHit))
                    throw new ArgumentException($"Wildlife {source.name} needs hunting, butchery and ranged combat formulas on {name}.");
                candidate.WorkforceSimulation.RegisterHarvestSource(definition);
            }
            foreach (var boundary in boundaryConstruction)
            {
                if (!boundary) throw new ArgumentException("Missing boundary construction definition in " + name);
                candidate.WorkforceSimulation.RegisterBoundaryConstruction(boundary.Compile(relations.Item, relations.Skill));
            }
            candidate.ValidateSiegeDefinitions();
            foreach (var facility in facilities) facility.Register(candidate.FacilitySimulation, relations, facilityDurability);
            candidate.ConfigureStockExposure(Array.ConvertAll(stockExposure ?? throw new ArgumentException("Missing stock exposure list."),
                exposure => exposure ? exposure.Compile(relations.Item, IsRegisteredGas) : throw new ArgumentException("Missing stock exposure definition.")));
            if (fireResponse) candidate.ConfigureFireResponse(fireResponse.Compile(relations.Item));
            if (cultivation) candidate.ConfigureCultivation(cultivation.Compile(facilities, relations.Item, RequireChannel,
                formula => formula && !formula.RequiresSkillContext && formulas.Contains(formula) ? formula.Id :
                    throw new ArgumentException("Cultivation requires a registered work formula without skill selectors."),
                project => research ? research.RequireProject(project) : throw new ArgumentException("Missing research catalog for cultivar.")));
            if (research) candidate.ConfigureResearch(research.Compile(facilities, relations.Item, relations.Tag), research.RequireWorkRate(formulas.Contains), research.CompileProgression());
            if (residentRoutine != null)
            {
                EnvironmentChannelDefinition FindChannel(EnvironmentChannelSO channel) =>
                    channel != null && knownChannels.Contains(channel) && candidate.Environment.TryGetChannel(channel.Id, out var definition)
                        ? definition : null;
                candidate.ConfigureResidentRoutine(residentRoutine.Compile(knownTags.Contains, FindChannel, bodyContent.RequiredNeeds, objectiveTasks, f => f is CharacterPerformanceSO formula && !formula.RequiresSkillContext && formulas.Contains(formula), bodyContent.RequireProficiency, knownItems.Contains,
                    pathogen => bodyPlans.Length > 0 && Array.TrueForAll(bodyPlans, plan => plan.SupportsPathogen(pathogen))));
            }
            if (fieldAccess.Length != 0 || fieldProvisions.Length != 0)
            {
                string Registered(WorldItemSO source) => source && knownItems.Contains(source) ? source.Id :
                    throw new ArgumentException(name + " contains unregistered field supplies.");
                candidate.ConfigureFieldWork(new FieldWorkPolicy(
                    Array.ConvertAll(fieldAccess, tool => new FieldAccessTool(Registered(tool.item), tool.descend,
                        tool.reach, tool.costPerCell, tool.setupSeconds)), Array.ConvertAll(fieldProvisions, Registered),
                    fieldTripSeconds, fieldPortions));
            }
            candidate.ConfigureJourneyCare(CampaignContentCompiler.CompileJourneyCare(travelParties, relations.Item));
            candidate.ConfigureQuests(quests, relations);
            candidate.ConfigureCustoms(diningCulture, relations, activity => residentRoutine && residentRoutine.ContainsActivity(activity));
            return candidate;
        }

        private BodyContentCompiler RegisterBodies(GridWorld world, HashSet<CharacterPerformanceSO> registered,
            Predicate<EnvironmentChannelSO> isRegisteredGas)
        {
            var plans = Index(bodyPlans, plan => plan.Id);
            if (plans.Count == 0 && !defaultBody && !walkingCapacity)
            {
                if (haulingSpeed || constructionSpeed || nutritionEfficiency || characterPerformance.Length != 0 ||
                    movementSpeed || combatMovement || carryingLimit || restockingSpeed || cookingSpeed || huntingSpeed || butcherySpeed || receptionSpeed || spending || surgeries?.Length > 0 ||
                    combatMeleePower || combatMeleeHit || combatRangedHit || combatArcanePower)
                    throw new ArgumentException("Health and capacity formulas require a body catalog.");
                return new BodyContentCompiler();
            }
            if (!defaultBody || !plans.Contains(defaultBody) || !walkingCapacity)
                throw new ArgumentException($"Missing or unregistered default body, or missing walking capacity on {name}.");
            var compiler = new BodyContentCompiler(bodyPlans, walkingCapacity, registered.Contains, isRegisteredGas, out var compiled,
                item => item && Array.IndexOf(items, item) >= 0);
            var definitions = new Dictionary<string, CharacterPerformance>(StringComparer.Ordinal);
            foreach (var asset in characterPerformance) definitions.Add(asset.Id, compiler.CompileFormula(asset));
            CharacterPerformance Resolve(CharacterPerformanceSO asset)
            {
                if (!asset) return null;
                if (definitions.Count == 0) return compiler.CompileFormula(asset);
                if (!registered.Contains(asset))
                    throw new ArgumentException("Unregistered character performance on " + name + ": " + asset.name);
                return definitions[asset.Id];
            }
            CharacterPerformance BindAction(CharacterPerformanceSO asset)
            {
                if (!asset) return null;
                if (!definitions.TryGetValue(asset.Id, out var rule) ||
                    !registered.Contains(asset))
                    throw new ArgumentException($"Unregistered action formula {asset.name} on {name}.");
                if (rule.RequiresContext)
                    throw new ArgumentException($"Action formula {asset.name} on {name} requires a proficiency selector.");
                return rule;
            }
            var nutrition = Resolve(nutritionEfficiency);
            if (nutrition != null)
            {
                if (nutrition.RequiresContext)
                    throw new ArgumentException($"Nutrition formula {nutritionEfficiency.name} requires a proficiency selector.");
                foreach (var plan in bodyPlans)
                    nutritionEfficiency.RequireApplicableContribution(plan);
            }
            if (restockingSpeed && !restockingSpeed.IsWorkSpeed)
                throw new ArgumentException("Restocking requires a work speed formula with fixed proficiency inputs.");
            var hunt = Resolve(huntingSpeed);
            if (huntingSpeed || butcherySpeed)
            {
                if (hunt == null || hunt.Domain != PerformanceDomain.Work || hunt.Channel != PerformanceChannel.Speed ||
                    !hunt.SelectPrimary || hunt.Secondary != null || !butcherySpeed || !butcherySpeed.IsWorkSpeed)
                    throw new ArgumentException($"Hunting requires a combat skill selector and butchery requires a fixed work speed on {name}.");
            }
            var restock = BindAction(restockingSpeed);
            var haul = haulingSpeed ? haulingSpeed.WorkRule(Resolve(haulingSpeed), registered.Count == 0) : null;
            var build = constructionSpeed ? constructionSpeed.WorkRule(Resolve(constructionSpeed), registered.Count == 0) : null;
            world.ConfigureBodies(compiled, defaultBody.Id, walkingCapacity.Id);
            world.ConfigureCharacterNames(characterNames);
            var speciesDefinitions = new CharacterSpecies[species.Length];
            for (int i = 0; i < species.Length; i++) speciesDefinitions[i] = species[i] ? species[i].Compile() : throw new ArgumentException("Missing species definition.");
            if (defaultSpecies && Array.IndexOf(species, defaultSpecies) < 0)
                throw new ArgumentException("Unregistered population species.");
            world.ConfigureSpecies(speciesDefinitions, defaultSpecies ? defaultSpecies.Id : null);
            world.ConfigurePerformance(definitions, compiler.ProficiencyIds, new GridWorld.ActionFormulas
            {
                Walking = BindAction(movementSpeed), CombatWalking = BindAction(combatMovement),
                Carrying = BindAction(carryingLimit), Cooking = BindAction(cookingSpeed),
                Hunting = huntingSpeed ? huntingSpeed.Id : null, Butchery = BindAction(butcherySpeed),
                Checkout = BindAction(receptionSpeed), Spending = BindAction(spending)
            }, nutrition);
            var combatRules = new[] { combatMovement, combatMeleePower, combatMeleeHit, combatRangedHit, combatArcanePower };
            if (Array.Exists(combatRules, rule => rule))
            {
                if (Array.Exists(combatRules, rule => !rule))
                    throw new ArgumentException($"Combat formulas on {name} must assign movement, melee power, melee hit, ranged hit and arcane power together.");
                foreach (var rule in combatRules) BindAction(rule);
                world.ConfigureCombatFormulas(new CombatFormulaIds(combatMovement.Id, combatMeleePower.Id, combatMeleeHit.Id, combatRangedHit.Id, combatArcanePower.Id));
            }
            world.WorkforceSimulation.ConfigurePerformance(haul, build, restock);
            return compiler;
        }

        private static HashSet<T> Index<T>(T[] assets, Func<T, string> key) where T : UnityEngine.Object
        {
            if (assets == null) throw new ArgumentException($"Missing {typeof(T).Name} collection.");
            var result = new HashSet<T>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var asset in assets)
                if (asset == null || !ids.Add(key(asset)) || !result.Add(asset))
                    throw new ArgumentException($"Missing or duplicate {typeof(T).Name} in world catalog.");
            return result;
        }
    }
}
