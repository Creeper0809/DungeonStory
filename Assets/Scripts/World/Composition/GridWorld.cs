using DungeonStory.World.Expeditions;
using DungeonStory.World.Intelligence;
using DungeonStory.World.Research;
using DungeonStory.World.Trade;
using DungeonStory.World.Travel;
using DungeonStory.World.Battlefields;
using DungeonStory.World.Encounters;
using DungeonStory.World.Spatial;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Industry;
using DungeonStory.World.Construction;
using System.Collections.Generic;
using System;
using Allegiance = DungeonStory.World.Residents.CharacterAllegiance;
using ResidentsTask = DungeonStory.World.Residents.ResidentTasks;

namespace DungeonStory.World.Runtime
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    public sealed partial class GridWorld
    {
        public bool TryCopyCharacterMovementPath(string actor, List<TraversalStep> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            destination.Clear();
            return actor != null && (Construction.Workforce.TryCopyMovementPath(actor, destination) ||
                Shops.TryCopyMovementPath(actor, destination) || Defense.TryCopyMovementPath(actor, destination));
        }

        private readonly Calendar.WorldCalendar calendar = new(EnvironmentChannelDefinition.Temperature.Minimum, EnvironmentChannelDefinition.Temperature.Maximum);
        private EnvironmentStepInputs climateSource, climateInputs;
        private EnvironmentStepInputs lightingExternalInputs;
        private long climateMinute = -1;
        private WeatherPattern weather;
        public WeatherReading Weather { get { var now = calendar.Read(); return now.Enabled && weather != null ? weather.Read(now.Minute, now.OutdoorTemperature) : WeatherReading.Clear; } }
        internal void ConfigureWeather(WeatherDefinition definition)
        {
            if (!calendar.Read().Enabled || weather != null) throw new InvalidOperationException("Weather requires a calendar and may only be configured once.");
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            var climate = calendar.Capture();
            foreach (var effect in definition.Events)
            {
                foreach (var season in climate.seasons)
                {
                    double low = season.temperature - climate.dailyTemperatureSwing + Math.Min(0, effect.TemperatureOffset);
                    double high = season.temperature + climate.dailyTemperatureSwing + Math.Max(0, effect.TemperatureOffset);
                    if (low < EnvironmentChannelDefinition.Temperature.Minimum || high > EnvironmentChannelDefinition.Temperature.Maximum)
                        throw new ArgumentException("Weather temperature exceeds the climate range: " + effect.Id);
                }
                foreach (var gas in effect.OutdoorGases)
                {
                    bool registered = false;
                    foreach (var known in Environment.GasDefinitions) if (known.Channel == gas.Channel) registered = true;
                    if (!registered) throw new ArgumentException("Unregistered weather gas: " + effect.Id + "/" + gas.Channel);
                }
            }
            weather = new WeatherPattern(definition);
            climateMinute = -1;
        }
        public Calendar.CalendarReading Calendar => calendar.Read();
        internal void ConfigureCalendar(Calendar.CalendarDefinition definition) => calendar.Configure(definition);
        public EnvironmentStepInputs ReadEnvironmentInputs(EnvironmentStepInputs inputs)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            var now = calendar.Read();
            if (!now.Enabled) return inputs;
            if (!ReferenceEquals(climateSource, inputs) || climateMinute != now.Minute)
            {
                var current = Weather;
                float light = (float)Math.Round(now.OutdoorLight * current.LightMultiplier * 10) / 10;
                float temperature = now.OutdoorTemperature + current.TemperatureOffset;
                climateSource = inputs;
                climateMinute = now.Minute;
                if (current.OutdoorGases.Count == 0 || current.Intensity == 0)
                    climateInputs = inputs.WithOutdoorClimate(temperature, light);
                else
                {
                    var gases = new List<OutdoorGas>(inputs.OutdoorGases.Count + current.OutdoorGases.Count);
                    foreach (var gas in inputs.OutdoorGases) gases.Add(gas);
                    foreach (var emission in current.OutdoorGases)
                    {
                        int index = -1;
                        for (int i = 0; i < gases.Count; i++) if (gases[i].Channel == emission.Channel) { index = i; break; }
                        // Sources describe one outside concentration. Overlapping sources use the stronger concentration.
                        float value = emission.Concentration * current.Intensity;
                        if (index < 0) gases.Add(new OutdoorGas(emission.Channel, value));
                        else if (value > gases[index].Concentration) gases[index] = new OutdoorGas(emission.Channel, value);
                    }
                    climateInputs = inputs.WithOutdoorClimate(temperature, light, gases);
                }
            }
            return climateInputs;
        }
        private readonly WorldStockStorage preservation;
        private WorldStockExposure stockExposure;
        internal DungeonStory.World.Liquids.ILiquidPollutionTransfer StockPollution => liquids;
        public int RejectedStockExposureSources { get; private set; }
        internal void ConfigureStockExposure(IReadOnlyList<WorldStockExposureDefinition> definitions)
        {
            if (stockExposure != null || ticking) throw new InvalidOperationException("Stock exposure already configured or running.");
            stockExposure = new WorldStockExposure(this, definitions);
        }
        private void AdvanceStockExposure(double seconds)
        {
            if (stockExposure == null) return;
            var result = stockExposure.Advance(seconds);
            RejectedStockExposureSources = result.RejectedGasSources + result.RejectedPollutionSources;
        }
        internal void ConfigurePreservation(string item, Inventory.PerishabilityDefinition definition) => preservation.Register(item, definition);
        internal bool TryReadHomeStorageCell(string actor, out CellCoord cell)
        {
            if (workforce.TryReadExpeditionPack(actor, out _)) { cell = default; return false; }
            if (actors.TryFind(actor, out var person)) { cell = person.Cell; return true; }
            if (actors.TryFindRemote(actor, out _)) { cell = default; return false; }
            throw new InvalidOperationException("Carried stock has no actor: " + actor);
        }
        // Phase clocks are compiled into the rendered QA player only. Counters span all
        // world slices that belong to one sampled frame; nested route timings are separate.
        private enum WorkPhase { Environment, Facilities, Physiology, Dispatch, Emergencies, Construction, Residents, Reception, Shops, Defense, Captivity, Medicine, Exploration, Travel, NaturalSources, FacilitySources, Clock, LightRefresh, Count }
#if DUNGEONSTORY_GRID_RENDERED_QA
        private readonly long[] phaseTicks = new long[(int)WorkPhase.Count];
        private readonly long[] phaseAllocations = new long[(int)WorkPhase.Count];
        private long phaseStart, phaseAllocationStart;
        private Func<long> readAllocationBytes;
        public void MeasureAllocationsForQa(Func<long> read) => readAllocationBytes = read;
        [Serializable] public struct FrameWorkTimesForQa
        {
            public double explorationMs, lightRefreshMs, travelMs, naturalSourcesMs, facilitySourcesMs, clockMs;
            public long explorationBytes, lightRefreshBytes, travelBytes, naturalSourcesBytes, facilitySourcesBytes, clockBytes;
            public double environmentMs, facilitiesMs, physiologyMs, dispatchMs, emergenciesMs, constructionMs;
            public double residentsMs, receptionMs, shopsMs, defenseMs, captivityMs, medicineMs;
            public long environmentBytes, facilitiesBytes, physiologyBytes, dispatchBytes, emergenciesBytes, constructionBytes;
            public long residentsBytes, receptionBytes, shopsBytes, defenseBytes, captivityBytes, medicineBytes;
        }

        public FrameWorkTimesForQa TakeFrameWorkTimesForQa(bool capture)
        {
            FrameWorkTimesForQa result = default;
            if (capture)
            {
                double Ms(WorkPhase phase) => phaseTicks[(int)phase] * (1000.0 / System.Diagnostics.Stopwatch.Frequency);
                long Bytes(WorkPhase phase) => phaseAllocations[(int)phase];
                result = new FrameWorkTimesForQa {
                    explorationMs = Ms(WorkPhase.Exploration), lightRefreshMs = Ms(WorkPhase.LightRefresh), travelMs = Ms(WorkPhase.Travel),
                    naturalSourcesMs = Ms(WorkPhase.NaturalSources), facilitySourcesMs = Ms(WorkPhase.FacilitySources), clockMs = Ms(WorkPhase.Clock),
                    explorationBytes = Bytes(WorkPhase.Exploration), lightRefreshBytes = Bytes(WorkPhase.LightRefresh), travelBytes = Bytes(WorkPhase.Travel),
                    naturalSourcesBytes = Bytes(WorkPhase.NaturalSources), facilitySourcesBytes = Bytes(WorkPhase.FacilitySources), clockBytes = Bytes(WorkPhase.Clock),
                    environmentMs = Ms(WorkPhase.Environment), facilitiesMs = Ms(WorkPhase.Facilities),
                    physiologyMs = Ms(WorkPhase.Physiology), dispatchMs = Ms(WorkPhase.Dispatch), emergenciesMs = Ms(WorkPhase.Emergencies),
                    constructionMs = Ms(WorkPhase.Construction), residentsMs = Ms(WorkPhase.Residents), receptionMs = Ms(WorkPhase.Reception),
                    shopsMs = Ms(WorkPhase.Shops), defenseMs = Ms(WorkPhase.Defense), captivityMs = Ms(WorkPhase.Captivity), medicineMs = Ms(WorkPhase.Medicine),
                    environmentBytes = phaseAllocations[0], facilitiesBytes = phaseAllocations[1], physiologyBytes = phaseAllocations[2],
                    dispatchBytes = phaseAllocations[3], emergenciesBytes = phaseAllocations[4], constructionBytes = phaseAllocations[5],
                    residentsBytes = phaseAllocations[6], receptionBytes = phaseAllocations[7], shopsBytes = phaseAllocations[8],
                    defenseBytes = phaseAllocations[9], captivityBytes = phaseAllocations[10], medicineBytes = phaseAllocations[11] };
            }
            Array.Clear(phaseTicks, 0, phaseTicks.Length);
            Array.Clear(phaseAllocations, 0, phaseAllocations.Length);
            return result;
        }
#endif
        [System.Diagnostics.Conditional("DUNGEONSTORY_GRID_RENDERED_QA")]
        private void BeginPhaseTiming()
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            phaseStart = System.Diagnostics.Stopwatch.GetTimestamp();
            if (readAllocationBytes != null) phaseAllocationStart = readAllocationBytes();
#endif
        }

        [System.Diagnostics.Conditional("DUNGEONSTORY_GRID_RENDERED_QA")]
        private void FinishPhaseTiming(WorkPhase phase)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            long end = System.Diagnostics.Stopwatch.GetTimestamp();
            phaseTicks[(int)phase] += end - phaseStart;
            phaseStart = end;
            if (readAllocationBytes != null)
            {
                long bytes = readAllocationBytes();
                phaseAllocations[(int)phase] += bytes - phaseAllocationStart;
                phaseAllocationStart = bytes;
            }
#endif
        }

        private readonly List<EnvironmentModuleFactory> moduleFactories = new List<EnvironmentModuleFactory>();
        private bool hasInstanceOnlyModules;
        private const string MissingModuleFactory = "A scene environment module needs a creation function for save and restore.";
        private readonly SettlementPlacements placements;
        private readonly DoorPassages doorPassages;
        private readonly WorldDungeonAccess dungeonAccess;
        public DungeonAccessView DungeonAccess=>dungeonAccess.Read();
        private bool ticking;
        private bool CanIssueOrders() => !DemoEnded && !ticking && !placements.IsNotifying;

        private IRaidTarget demoCore;
        private string demoCoreDefinition;
        private ResearchStageDefinition demoTarget;
        public bool HasDemoGoal => demoTarget != null;
        public bool DemoEnded => DemoLost || DemoWon;
        public bool DemoLost { get; private set; }
        public bool DemoWon { get; private set; }
        public string DemoCompletionProjectId => demoTarget?.EntryProject;

        public void ConfigureDemoGoal(string coreId, string definitionId, string targetStageId)
        {
            var target = Research.FindStage(targetStageId);
            if (HasDemoGoal || !CanIssueOrders() || target?.EntryProject == null)
                throw new InvalidOperationException("데모의 목표 레벨이 올바르지 않거나 이미 설정되었습니다.");
            if (string.IsNullOrWhiteSpace(coreId) || !Facilities.TryGetSnapshot(coreId, out var facility) ||
                facility.Definition.Id != definitionId || !FacilitySimulation.CreateRaidAccess().TryGet(coreId, out var core) || !core.HasCore)
                throw new InvalidOperationException("시작 던전석이 없거나 시설 정의가 일치하지 않습니다.");
            FacilitySimulation.ProtectPlacement(coreId, "시작 던전석은 철거하거나 교체할 수 없습니다.");
            demoCore = core;
            demoCoreDefinition = definitionId;
            demoTarget = target;
            ResolveDemoGoal();
        }

        private void ResolveDemoGoal()
        {
            if (!HasDemoGoal || DemoEnded) return;
            if (demoCore.CoreHealth <= 0) DemoLost = true;
            else if (Research.CurrentStage == demoTarget) DemoWon = true;
        }


        public event Action<GridChange> Changed
        {
            add => placements.Changed += value;
            remove => placements.Changed -= value;
        }
        private readonly WorldGridSimulation simulation;
        public Spatial.Grid Grid => simulation.Grid;
        public RoomMap Rooms => simulation.Rooms;
        public EnvironmentSimulation Environment => simulation.Environment;
        public NavigationService Navigation => simulation.Navigation;
        internal FacilitySimulation FacilitySimulation { get; }
        public FacilitySystem Facilities => FacilitySimulation.Facilities;
        public ShopSystem Shops => ShopSimulation.Shops;
        internal ShopSimulation ShopSimulation { get; }
        private readonly ExpeditionSimulation expeditions;
        private readonly TravelSimulation travel;
        private readonly EncounterSimulation encounters;
        private readonly BattlefieldSimulation battlefields;
        private readonly Epidemiology.ContactTransmission transmission;
        private readonly JourneyPopulation journeyPopulation;
        private readonly PatronJourneys.PatronTravel patronTravel;
        private readonly PatronJourneyCharacters patronCharacters;
        public PatronJourneys.IPatronTraffic PatronTraffic => patronTravel.Query;
        internal void ConfigurePatronRoutes(IReadOnlyList<PatronJourneys.PatronRouteDefinition> definitions) => patronTravel.Configure(definitions);
        private Content.EncounterSettingsSO encounterSettings;
        private Content.FieldBattleBinding[] fieldBindings = Array.Empty<Content.FieldBattleBinding>();
        private string[] tradeActions = Array.Empty<string>();
        private Content.EncounterConfiguration encounterConfiguration;
        public EncounterDirector Encounters => encounters.Encounters;
        public IBattlefieldQuery Battlefields => battlefields.Query;
        public long CaptiveTravelRevision => travel.Parties.Revision;
        public void CollectCapturedParties(List<TravelPartyView> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            var all = new List<TravelPartyView>(); travel.Parties.CollectParties(all);
            foreach (var party in all)
                if (party.CaptureSite != null && (party.Definition.PlayerControlled || expeditionTravel != null && (party.CaptorFaction == expeditionTravel.Faction || party.Definition.Faction == expeditionTravel.Faction))) destination.Add(party);
        }
        public bool TryAdmitTravelCaptive(string party, string member, string prison, CellCoord arrival, out string reason)
        {
            if (!CanIssueOrders() || Campaign.Region == null || !travel.Parties.TryRead(party, out var captive) ||
                expeditionTravel == null || captive.CaptorFaction != expeditionTravel.Faction)
            { reason = "본거지로 데려온 포로만 감옥에 인계할 수 있습니다."; return false; }
            if (!journeyCare.CanUnloadPersonalPack(member, (item, units) => workforce.CanDrop(arrival, item, units)))
            { reason = "포로의 개인 보급품을 내려놓을 공간이 없습니다."; return false; }
            bool accepted = journeyPopulation.TryAdmitCaptive(party, member, Campaign.Region.Home, arrival, prison, admissions, out reason);
            if (accepted)
            {
                if (!journeyCare.UnloadPersonalPack(member, (item, units, cargo) => Construction.Ground.TryDrop(arrival, item, units, cargo))) throw new InvalidOperationException("Cannot unload admitted captive's personal supplies.");
                caravans.CapturedMemberAdmitted(party, captive.Members.Count == 1, arrival);
            }
            return accepted;
        }
        private TravelPartyDefinition[] travelDefinitions = Array.Empty<TravelPartyDefinition>();
        private TravelPartyDefinition expeditionTravel;
        public ExpeditionMap Campaign => expeditions.Map;
        private readonly ExpeditionOutfitting outfitting;
        private readonly JourneyCare.JourneyCare journeyCare;
        public IExpeditionOutfitting Outfitting => outfitting.Commands;
        public JourneyCare.IJourneyCare JourneyCare => journeyCare.Commands;
        internal void ConfigureJourneyCare(JourneyCare.JourneyCareDefinition[] definitions)
        {
            foreach (var definition in definitions)
            {
                if (!Array.Exists(travelDefinitions, party => party.Id == definition.PartyDefinition)) throw new ArgumentException("Unregistered journey care party.");
                foreach (var supply in definition.Supplies)
                {
                    if (supply.Procedure != null && (!medical.Operations.TryFindFieldAid(supply.Procedure, out var procedure) || procedure.RequiredItemId != supply.Item))
                        throw new ArgumentException("Journey medicine must match a registered field-aid procedure: " + supply.Item);
                    if (supply.Procedure == null && Residents.NeedCount > 0 && !residentSimulation.SupportsServing(supply.Item, Facilities.MatchesItem))
                        throw new ArgumentException("Journey supply has no registered intake activity: " + supply.Item);
                }
            }
            journeyCare.Configure(definitions);
        }
        internal void ConfigureForts(FortDefinition[] forts, DungeonStory.World.WorldMap.HexWorld region = null)
        {
            if (region != null) foreach (var site in region.Sites)
                if (site.OwnerFactionId != null && !travel.Parties.HasFaction(site.OwnerFactionId))
                    throw new ArgumentException("Unregistered world site owner: " + site.Id);
            travel.Configure(region, travelDefinitions);
            expeditions.Configure(forts, region, expeditionTravel);
            if (encounterConfiguration != null) encounters.Configure(region, encounterConfiguration.Relations, encounterConfiguration.Policies);
            ActivateIncomingRoutes();
        }
        internal void ConfigureEncounters(Content.EncounterSettingsSO settings, Content.FieldBattleBinding[] fields, string[] tradeIds = null)
        {
            var actions = new Dictionary<string, IEncounterAction>(StringComparer.Ordinal);
            var definitions = new Dictionary<string, FieldBattleDefinition>(StringComparer.Ordinal);
            foreach (var binding in fields)
            {
                if (!actions.TryAdd(binding.Action, new FieldEncounterAction(binding.Action, binding.Definition.Id, battlefields)))
                    throw new ArgumentException("Duplicate field encounter action.");
                if (definitions.TryGetValue(binding.Definition.Id, out var previous) && previous != binding.Definition)
                    throw new ArgumentException("Duplicate field battle definition: " + binding.Definition.Id);
                definitions[binding.Definition.Id] = binding.Definition;
            }
            foreach (var id in tradeIds ?? Array.Empty<string>())
                if (!actions.TryAdd(id, new CaravanEncounterAction(id, caravans))) throw new ArgumentException("Duplicate trade encounter action.");
            var config = Content.CampaignContentCompiler.CompileEncounters(settings, id => actions.TryGetValue(id, out var action) ? action : null);
            foreach (var party in travelDefinitions)
            {
                bool found = false;
                foreach (var policy in config.Policies) if (policy.PartyDefinition == party.Id) { found = true; break; }
                if (!found) throw new ArgumentException("Missing encounter policy for " + party.Id);
            }
            foreach (var policy in config.Policies)
                if (!Array.Exists(travelDefinitions, party => party.Id == policy.PartyDefinition)) throw new ArgumentException("Unregistered encounter party: " + policy.PartyDefinition);
            battlefields.Configure(new List<FieldBattleDefinition>(definitions.Values));
            encounters.Configure(Campaign.Region, config.Relations, config.Policies);
            encounterSettings = settings; fieldBindings = (Content.FieldBattleBinding[])fields.Clone(); encounterConfiguration = config;
            tradeActions = tradeIds == null ? Array.Empty<string>() : (string[])tradeIds.Clone();
        }
        internal void ConfigureTravel(TravelPartyDefinition[] definitions, string expeditionId)
        {
            TravelPartyDefinition selected = null;
            foreach (var definition in definitions)
                if (definition.Id == expeditionId) selected = definition;
            if (selected == null || !selected.PlayerControlled) throw new ArgumentException("A player-controlled expedition party is required.");
            travel.Configure(Campaign.Region, definitions);
            travelDefinitions = (TravelPartyDefinition[])definitions.Clone(); expeditionTravel = selected;
        }
        private readonly InformationOffice information;
        public IInformationOffice Information => information.Access;
        private InformationContactProfile[] informationProfiles = Array.Empty<InformationContactProfile>();
        private string[] initialInformationSites = Array.Empty<string>();
        private int informationRadius = 1;
        private double sightingMemorySeconds = 30;
        internal void ConfigureInformation(InformationMethod[] methods, InformationContactProfile[] profiles, int radius, string[] startingSites, double sightingMemory = 30)
        {
            if (!double.IsFinite(sightingMemory) || sightingMemory <= 0) throw new ArgumentException("Invalid sighting lifetime.");
            if (Campaign.Region == null) throw new ArgumentException("Information requires a regional map.");
            foreach (var profile in profiles)
                foreach (var site in profile.KnownSites)
                    if (!Campaign.Region.TryGetSite(site,out _)) throw new ArgumentException("Information profile refers to missing site: " + site);
            foreach (var site in startingSites)
                if (!Campaign.Region.TryGetSite(site,out _)) throw new ArgumentException("Starting information refers to missing site: " + site);
            informationProfiles = (InformationContactProfile[])profiles.Clone();
            informationRadius = radius; initialInformationSites = (string[])startingSites.Clone();
            sightingMemorySeconds = sightingMemory;
            information.Configure(Campaign.Region, methods, radius);
            foreach (var site in startingSites) information.LearnStartingSite(site, Campaign.Region);
        }
        private readonly CaravanTrading caravans;
        public CaravanMarket Trade => caravans.Market;
        internal void ConfigureCaravans(CaravanDefinition[] definitions) => caravans.Configure(definitions);
        private JourneyOriginDefinition raidOrigin;
        private CaravanRouteDefinition[] caravanRoutes = Array.Empty<CaravanRouteDefinition>();
        private bool incomingRoutesActive;
        internal void ConfigureIncomingRoutes(JourneyOriginDefinition raid, CaravanRouteDefinition[] routes)
        {
            foreach (var fort in Campaign.Forts) foreach (var supply in fort.SupplyRoutes)
            {
                bool equipmentKnown = false;
                foreach (var definition in equipment.Query.Definitions) if (definition.Item == supply.Item) equipmentKnown = true;
                if (!equipmentKnown || !Array.Exists(travelDefinitions, party => party.Id == supply.TravelDefinition && !party.PlayerControlled))
                    throw new ArgumentException("Supply route needs registered travel and equipment: " + supply.Id);
            }
            void ValidateParty(JourneyOriginDefinition origin)
            {
                if (!Array.Exists(travelDefinitions, party => party.Id == origin.PartyDefinition && !party.PlayerControlled))
                    throw new ArgumentException("An incoming route needs a registered non-player party: " + origin.PartyDefinition);
            }
            if (incomingRoutesActive) throw new InvalidOperationException("Incoming travel is already configured.");
            if (raid != null) ValidateParty(raid);
            foreach (var route in routes)
            {
                ValidateParty(route.Origin);
                bool found = false; foreach (var caravan in Trade.Definitions) if (caravan.Id == route.Caravan) { found = true; break; }
                if (!found) throw new ArgumentException("Unregistered travelling caravan: " + route.Caravan);
            }
            if (routes.Length > 0)
                foreach (var caravan in Trade.Definitions)
                    if (!Array.Exists(routes, route => route.Caravan == caravan.Id)) throw new ArgumentException("Missing route for caravan " + caravan.Id);
            raidOrigin = raid; caravanRoutes = (CaravanRouteDefinition[])routes.Clone(); ActivateIncomingRoutes();
        }
        private void ActivateIncomingRoutes()
        {
            var region = Campaign.Region;
            if (region == null) return;
            if (raidOrigin != null && !region.TryGetSite(raidOrigin.Site, out _)) throw new ArgumentException("Missing raid origin site " + raidOrigin.Site);
            foreach (var route in caravanRoutes)
                if (!region.TryGetSite(route.Origin.Site, out var site) || !site.AllowsCaravanOrigin)
                    throw new ArgumentException("Site does not allow caravan departures: " + route.Origin.Site);
            if (incomingRoutesActive) return;
            if (raidOrigin != null)
            {
                var raidTrips=new RaidTravel(admissions,journeyPopulation,travel.Parties,raidOrigin,()=>Campaign.Region);
                admissions.ConfigureRaidReturns(raidTrips);DefenseSimulation.ConfigureTravel(raidTrips);
            }
            if (caravanRoutes.Length > 0) caravans.ConfigureTravel(new CaravanTravel(journeyPopulation, travel.Parties, () => Campaign.Region, caravanRoutes));
            incomingRoutesActive = raidOrigin != null || caravanRoutes.Length > 0;
        }
        private readonly ResearchSimulation research;
        private readonly Cultivation.CultivationSimulation cultivation;
        public Cultivation.ICultivation Crops => cultivation.Commands;
        internal void ConfigureCultivation(Cultivation.CultivationSiteDefinition[] sites) => cultivation.Configure(sites);
        public ResearchLedger Research => research.Research;
        internal void ConfigureResearch(ResearchDefinition[] definitions, string formula, ResearchProgressionDefinition progression = null) => research.Configure(definitions, formula, progression);
        private bool HasFacilityUpgradeDefinitions()
        {
            foreach (var definition in Facilities.Definitions) if (definition.SupportsStageUpgrade) return true;
            return false;
        }
        private bool SupportsFacilityUpgrade(string id, ResearchDefinition upgrade) => Facilities.TryGetSnapshot(id, out var station) &&
            station.Definition.SupportsStageUpgrade && upgrade.Accepts(station.Definition.ResearchTags);
        private readonly WorldStationWork stationWork;
        private readonly ProductionStationWork productionStations;
        public DefenseSystem Defense => DefenseSimulation.Defense;
        public IDefenseTuning DefenseTuning => DefenseSimulation.Tuning;
        internal DefenseSimulation DefenseSimulation { get; }
        public Patronage Patrons => PatronVisits.Patrons;
        internal PatronVisits PatronVisits { get; } = new();
        public Captivity Captivity => custody.Captivity;
        private readonly CustodySimulation custody;
        private readonly MedicalSimulation medical;
        public MedicalOperations Medicine => medical.Operations;
        internal MedicalSimulation MedicalSimulation => medical;
        private readonly Construction.WorkforceSimulation workforce;
        private readonly DungeonKin kin = new();
        private readonly WorldAdmissions admissions;
        private readonly WorldEntrance worldEntrance;
        private BuilderQualifications constructionSkills = BuilderQualifications.None;
        private FieldWorkPolicy fieldWork;
        internal void ConfigureFieldWork(FieldWorkPolicy policy)
        {
            foreach (var link in Navigation.Links)
                if (link.InstalledItem != null && !policy.Accepts(link)) throw new ArgumentException("Unknown installed tool on " + link.Id);
            workforce.ConfigureFieldWork(policy,
                (id, item, seconds) => residentSimulation.FieldServingCount(id, item, seconds, Facilities.MatchesItem),
                ConsumeFieldServing, ApplyFoodExposures, link => policy.Accepts(link) && simulation.TryAddTraversalLink(link, out _),
                (id, item) => residentSimulation.RecordStationCompletion(id, "설치 완료 · " + furnishingItemName(item)));
            fieldWork = policy;
        }

        private bool ConsumeFieldServing(string actor, string item, Func<bool> consume, out double seconds) =>
            residentSimulation.TryConsumeFieldServing(actor, item, Facilities.MatchesItem, consume, out seconds);

        internal void ConfigureConstructionSkills(BuilderQualifications skills) => constructionSkills = skills;
        private Navigation.TraversalPolicy defaultWorkerTraversal;
        internal void ConfigureDefaultTraversal(Navigation.TraversalPolicy policy)
        {
            if (policy == null || !policy.CanBind(Environment, out var error))
                throw new ArgumentException("Invalid default worker traversal.");
            workforce.ConfigureDefaultTraversal(policy); defaultWorkerTraversal = policy;
            dungeonAccess.ConfigureTraversal(policy);
        }
        public bool TryReadKinAppearance(string id, out KinAppearance appearance) => kin.TryReadAppearance(id, out appearance);
        public bool TryReadKinOrigin(string id, out string origin, out string favoriteItem) => kin.TryReadOrigin(id, out origin, out favoriteItem);
        public IReadOnlyList<string> GetEquippedItems(string id) => actors.TryFind(id, out var actor)
            ? actor.EquippedItems : Array.Empty<string>();
        internal void RegisterKinForm(KinAppearance appearance) => kin.RegisterForm(appearance);
        internal void ConfigureInvaders(InvaderDefinition[] definitions)
        {
            DefenseSimulation.ConfigureProvisionItems(IsRegisteredRaidProvision);
            DefenseSimulation.Configure(definitions);
            ConfigureSiegeWorks(definitions);
        }
        private bool IsRegisteredRaidProvision(string item)
        {
            if(!Facilities.AcceptsCountedItem(item))return false;
            foreach(var registered in Facilities.ItemIds)if(registered==item)return true;
            return false;
        }
        public Construction.ConstructionSystem Construction => workforce.Construction;
        internal Construction.WorkforceSimulation WorkforceSimulation => workforce;
        private readonly Residents.ActorPopulation actors;
        private readonly ActorPerformance performance;
        internal struct ActionFormulas
        {
            internal CharacterPerformance Walking, CombatWalking, Carrying, Cooking, Checkout, Spending, Butchery;
            internal string Hunting;
        }
        private ActionFormulas actions;
        private CombatFormulaIds combatFormulas;
        internal void ConfigureCombatFormulas(CombatFormulaIds formulas) => combatFormulas = formulas;
        internal void ConfigurePerformance(Dictionary<string, CharacterPerformance> definitions, IEnumerable<string> skills,
            ActionFormulas bindings, CharacterPerformance nutrition)
        {
            performance.Configure(definitions, skills, nutrition);
            actions = bindings;
        }
        public bool TryReadProficiency(string actorId, string proficiencyId, out double xp)
        {
            xp = 0;
            return actors.TryFind(actorId, out var actor) && actor.TryReadProficiency(proficiencyId, out xp);
        }

        // The active verb can differ from the first weapon or the first attack in a loadout.
        public string CombatWorkSkill(string actor, bool hunting, out string tool, out bool onHunt, out bool borrowed)
        {
            tool = null;
            borrowed = false;
            onHunt = hunting && Construction.Workforce.TryReadHuntingTool(actor, out tool, out borrowed);
            var kind = hunting ? DungeonStory.World.Combat.WeaponAttackKind.Projectile : DungeonStory.World.Combat.WeaponAttackKind.Melee;
            if (!onHunt && EquipmentQuery.TryReadWeapon(actor, out var active))
            {
                kind = active.Definition.Verbs[active.Verb].Kind;
                if (IndividualItems.TryRead(active.Instance, out var item)) tool = item.Item;
            }
            return performance.PrimarySkill(combatFormulas.HitFormula(kind));
        }

        public double HuntingAttackFactor(string actor) =>
            actors.Bodies.ReadCombatFactor(actor, DungeonStory.World.Combat.CombatFactor.AttackSpeed);

        public bool TryReadCurrentProduction(string actor, out string formula, out string product, out string secondary)
        {
            secondary = null;
            if (productionStations.TryReadCurrentRecipe(actor, out formula, out product)) return true;
            if (!Captivity.TryRead(actor, out var inmate) || inmate.InTransit || inmate.IsEating ||
                inmate.IsDowned || !inmate.IsConscious || !Facilities.TryGetSnapshot(inmate.PrisonId, out var facility) ||
                facility.Definition.PrisonWorkFormula == null) return false;
            formula = facility.Definition.PrisonWorkFormula;
            product = facility.Definition.PrisonWorkProduct;
            secondary = facility.Definition.PrisonSecondarySkill;
            return true;
        }

        public IEnumerable<KeyValuePair<string, CharacterPerformance>> PerformanceFormulas() => performance.Formulas();
        public bool TryExplainPerformance(string actorId, string formulaId, out PerformanceCalculation result,
            string primarySkill = null, string secondarySkill = null) =>
            performance.TryExplain(actorId, formulaId, primarySkill, secondarySkill, out result);

        public bool TryReadPerformance(string actorId, string formulaId, out double value) =>
            performance.TryRead(actorId, formulaId, out value);
        public bool TryReadPerformance(string actorId, string formulaId, string primarySkill, string secondarySkill, out double value) =>
            performance.TryRead(actorId, formulaId, primarySkill, secondarySkill, out value);

        private double? ReadWalkingSpeed(string actorId)
        {
            var formula = admissions.IsRaider(actorId) ? actions.CombatWalking : actions.Walking;
            return formula == null ? (double?)null : performance.Rate(actorId, formula) * (1 - (equipment?.ReadEncumbrance(actorId) ?? 0));
        }

        private double WorkPerformanceRate(string actor, CharacterPerformance formula) => performance.Rate(actor, formula) * EquipmentWorkFactor(actor);
        private double WorkPerformanceRate(string actor, string formula) => performance.Rate(actor, formula) * EquipmentWorkFactor(actor);

        private sealed class ShopPerformance : IShopPerformance
        {
            private readonly GridWorld world;
            internal ShopPerformance(GridWorld world) => this.world = world;
            public double CookingRate(string cookId) => world.WorkPerformanceRate(cookId, world.actions.Cooking);
            public double CheckoutRate(string cashierId) => world.WorkPerformanceRate(cashierId, world.actions.Checkout) * world.EquipmentReceptionFactor(cashierId);
            public double SpendingFraction(string patronId) => world.performance.Rate(patronId, world.actions.Spending);
        }
        public bool TryReadHomeResident(string id, out CellCoord cell, out Residents.ResidentSnapshot resident)
        {
            cell = default;
            resident = default;
            if (id == null || !actors.TryFind(id, out var actor) || actor.IsVisiting || actor.OnExpedition ||
                actor.CapturedAway || battlefields.IsDeployed(id) || !Residents.TryRead(id, out resident)) return false;
            cell = actor.Cell;
            return true;
        }

        // Live impact only. Restoring a body or reading its wounds must not replay hits.
        public event Action<string, CellCoord> ResidentHit;
        public Residents.ResidentBodySystem Bodies => actors.Bodies;
        public Residents.ICharacterAppearance Appearance => actors.Appearance;
        private static Residents.CharacterOriginProfile OriginForSpecies(string species) => species == null ? null :
            new Residents.CharacterOriginProfile(Guid.NewGuid().GetHashCode(), Array.Empty<Residents.InitialProficiency>(), species: species);
        internal void ConfigureSpecies(IReadOnlyList<Residents.CharacterSpecies> species, string defaultId)
            => actors.ConfigureSpecies(species, defaultId);
        public string CharacterDisplayName(string id) => actors.ReadDisplayName(id);
#if UNITY_EDITOR
        public bool TryApplyCombatHitForSetup(string actor, uint seed, double fraction, out Residents.BodyPartSnapshot hit) =>
            actors.TryApplyCombatHit(actor, seed, fraction, out hit);
#endif
        private readonly Residents.ResidentSimulation residentSimulation;
        public Residents.ResidentSystem Residents => residentSimulation.Residents;
        private const double WorkStepSeconds = .1;
        // Presentation may interpolate completed samples without advancing simulation.
        public double WorkStepDurationSeconds => WorkStepSeconds;
        private const double WorkStepTolerance = 1e-10;
        private double WorkStepRemainder { get; set; }
        // Wall-clock debt belongs to this live world, not to the saved simulation.
        public double PendingFrameSeconds { get; private set; }

        private void RestoreWorkStepRemainder(double remainder)
        {
            if (!(remainder >= 0 && remainder < WorkStepSeconds))
                throw new ArgumentOutOfRangeException(nameof(remainder));
            WorkStepRemainder = remainder;
            SimulatedWorkSeconds = remainder;
        }
        private double SimulatedWorkSeconds { get; set; }
#if DUNGEONSTORY_GRID_RENDERED_QA
        public long CompletedWorkSteps => (long)Math.Round((SimulatedWorkSeconds - WorkStepRemainder) / WorkStepSeconds);
#endif
        private sealed class SpaceAccess : IFacilityWorld, IActorTravelWorld, IConstructionSpace, IExcavationTerrain, IBoundaryConstructionSpace
        {
            private readonly GridWorld world;
            internal SpaceAccess(GridWorld world) => this.world = world;
            NavigationService IActorTravelWorld.Navigation => world.Navigation;
            bool Construction.IBuildLocationQueries.IsInterior(CellCoord cell) =>
                world.Rooms.TryGetRoom(cell, out var room) && !room.IsExterior;
            bool Construction.IBuildLocationQueries.HasBuildConnection(FacilityNetworkLayout definition, CellCoord cell, int rotation, PortMedium medium) =>
                world.FacilitySimulation.HasBuildConnection(definition, cell, rotation, medium);
            bool Construction.IConstructionSpace.TryPlaceStockpile(string id, CellCoord cell, out GridChange change, out GridFailure failure) =>
                TryPlaceFootprint(new PlacementRequest(id, cell, ConstructionSystem.StockpileShape), out change, out failure);
            void Construction.IConstructionSpace.Publish(GridChange change) => world.placements.Publish(change);
            bool IBoundaryConstructionSpace.ContainsBoundary(BoundaryCoord edge) => world.Grid.ContainsBoundary(edge);
            CellBoundary IBoundaryConstructionSpace.ReadBoundary(BoundaryCoord edge) => world.Grid.GetBoundary(edge);
            CellCoord IBoundaryConstructionSpace.SiteCell(BoundaryCoord edge) => new(
                Math.Min(edge.X, world.Grid.Width - 1), Math.Min(edge.Y, world.Grid.Height - 1));
            bool IBoundaryConstructionSpace.CanChangeBoundaries(IReadOnlyList<BoundaryEdit> edits, out GridFailure failure)
            {
                if (world.DemoEnded) { failure = GridFailure.InvalidRequest; return false; }
                return world.Grid.CanChangeBoundaries(edits, out failure);
            }
            bool IBoundaryConstructionSpace.TryChangeBoundary(BoundaryCoord edge, CellBoundary boundary, out GridFailure failure)
            {
                return world.TryChangeBoundary(edge, boundary, out _, out failure);
            }
            bool IExcavationTerrain.ContainsExcavatableTerrain(CellCoord cell) =>
                world.Grid.TryGetCell(cell, out var data) && data.Area == CellArea.Blocked && data.Terrain == TerrainKind.Ground;
            bool IExcavationTerrain.CanExcavate(CellCoord cell) => world.simulation.CanExcavate(cell) && !SupportsActor(cell);
            bool IExcavationTerrain.TryExcavate(CellCoord cell, out GridChange change)
            {
                change = default;
                return !SupportsActor(cell) && world.simulation.TryExcavate(cell, out change, out _);
            }
            private bool SupportsActor(CellCoord cell)
            {
                var above = new CellCoord(cell.X, cell.Y + 1);
                if (!world.Grid.TryGetCell(above, out var data) || data.Area == CellArea.Blocked ||
                    world.Grid.GetBoundary(new BoundaryCoord(above.X, above.Y, BoundaryAxis.Horizontal)).SupportsAttachment) return false;
                foreach (var actor in world.actors.Members)
                    if (!actor.OnExpedition && actor.Cell == above) return true;
                return false;
            }

            int Construction.IActorTravelWorld.CellCount => world.Grid.CellCount;
            long Construction.IActorTravelWorld.GridRevision => world.Grid.Revision;
            long Construction.IActorTravelWorld.EnvironmentRevision => world.Environment.Revision;
            bool Construction.IActorTravelWorld.IsInSameRoom(CellCoord origin, CellCoord stand) => world.Rooms.AreInSameRoom(origin, stand);
            bool Construction.IActorTravelWorld.Contains(CellCoord cell) => world.Grid.Contains(cell);
            CellBoundary Construction.IActorTravelWorld.GetBoundary(BoundaryCoord edge) => world.Grid.GetBoundary(edge);
            IReadOnlyList<PlacementRecord> Construction.IActorTravelWorld.GetPlacements(CellCoord cell) => world.Grid.GetPlacements(cell);
            bool Construction.IActorTravelWorld.SupportsTraversal(TraversalPolicy policy) => policy.CanBind(world.Environment, out _);
            bool Construction.IActorTravelWorld.TryReadApproach(string id, out WorkplaceApproach target) =>
                world.fireWork.TryReadApproach(id, out target) || world.cultivation.TryReadApproach(id, out target) || world.information.TryReadApproach(id, out target) || world.FacilitySimulation.TryReadApproach(id, out target) ||
                world.Construction?.TryReadStockpileApproach(id, out target) == true;
            bool Construction.IActorTravelWorld.IsCurrent(WorkplaceApproach target) =>
                world.fireWork.IsCurrent(target) || world.cultivation.IsCurrent(target) || world.information.IsCurrent(target) || world.FacilitySimulation.IsCurrent(target) ||
                world.Construction?.IsCurrentStockpileApproach(target) == true;
            bool Construction.IActorTravelWorld.TryOpenDoor(BoundaryCoord edge)
            {
                var door = world.Grid.GetBoundary(edge);
                return world.doorPassages.TryOpen(edge);
            }
            bool Construction.IActorTravelWorld.TryCloseDoor(BoundaryCoord edge) => world.doorPassages.TryClose(edge);

            double IFacilityWorld.WorkStepRemainder => world.WorkStepRemainder;
            double IFacilityWorld.SimulatedWorkSeconds => world.SimulatedWorkSeconds;
            bool IFacilityWorld.CanIntroduceItem(string item, bool individual) => world.workforce.CanIntroduceItem(item, individual);
            bool IFacilityWorld.HasEnvironmentChannel(string channel) => world.Environment.TryGetChannel(channel, out _);
            bool IFacilityWorld.RemoveRegisteredPlacement(string id, out GridChange change, out GridFailure failure) =>
                world.placements.RemoveRegisteredPlacement(id, out change, out failure);
            bool IFacilityWorld.CanPlace(PlacementRequest request, out GridFailure failure, bool allowResourceClearance) => CanPlace(request, out failure, allowResourceClearance);
            bool IFacilityWorld.TryPlaceFootprint(PlacementRequest request, out GridChange change, out GridFailure failure, bool allowResourceClearance) =>
                TryPlaceFootprint(request, out change, out failure, allowResourceClearance);
            private bool CanPlace(PlacementRequest request, out GridFailure failure, bool allowResourceClearance = false)
            {
                if (world.DemoEnded) { failure = GridFailure.InvalidRequest; return false; }
                if (!world.Grid.CanPlace(request, out failure)) return false;
                // Match the traversal wet-surface threshold; small precipitation films do not occupy the build surface.
                if (!request.AllowsWaterPlacement && world.liquids != null)
                    for (int i = 0; i < request.Footprint.Count; i++)
                    {
                        var offset = request.Footprint.GetOffset(i);
                        var cell = new CellCoord(request.Origin.X + offset.X, request.Origin.Y + offset.Y);
                        if (world.liquids.Query.DepthAt(cell) >= ITraversalMedium.WadingDepthPercent * .01f)
                        { failure = GridFailure.NotBuildable; return false; }
                    }
                if (!allowResourceClearance && !world.Construction.Ground.AllowsPlacement(request.Origin, request.Footprint))
                { failure = GridFailure.Occupied; return false; }
                return true;
            }
            private bool TryPlaceFootprint(PlacementRequest request, out GridChange change, out GridFailure failure, bool allowResourceClearance = false)
            {
                change = default;
                return CanPlace(request, out failure, allowResourceClearance) && world.placements.TryPlaceFootprint(request, out change, out failure);
            }
            void IFacilityWorld.Publish(GridChange change) => world.placements.Publish(change);
        }

        public GridWorld(int width, int height, CellData initialCell, IReadOnlyList<GasDefinition> gases = null,
            IReadOnlyList<EnvironmentModuleFactory> moduleFactories = null, CellData[] initialCells = null)
            : this(initialCells == null
                ? new WorldGridSimulation(width, height, initialCell, gases ?? Array.Empty<GasDefinition>())
                : new WorldGridSimulation(width, height, initialCells, Array.Empty<BoundaryEdit>(), Array.Empty<PlacementRequest>(), gases ?? Array.Empty<GasDefinition>()))
        {
            if (moduleFactories != null)
                foreach (var create in moduleFactories) RegisterEnvironmentModule(create);
        }
        private GridWorld(WorldGridSimulation simulation, EnvironmentModuleFactory[] restoredFactories = null)
        {
            this.simulation = simulation;
            RefreshCombustibleGasPresence();
            RefreshContactGasPresence();
            fire = new DungeonStory.World.Fire.FireSimulation(CanSpreadFire, EmitFire, (id, fuel) => FacilitySimulation.ApplyBurnedFuel(id, fuel));
            simulation.RegisterEnvironmentModule(new FireExposureField(fire.Query));
            preservation = new WorldStockStorage(this);
            actors = new Residents.ActorPopulation(ReadWalkingSpeed, (child, parent, other) =>
                workforce.TryRegisterNewborn(child, parent, () => residentSimulation.TryWelcomeNewborn(child, parent, other)),
                item => Facilities.RequiresIdentity(item), ReceiveInitialEquipment,
                id => equipment?.ReadItemDefinitions(id) ?? Array.Empty<string>(),
                id => individualItems != null && individualItems.HasItems(Inventory.IndividualContainerKey.Character(id)));
            performance = new ActorPerformance(actors);
            actors.BindFlameExposure(() => fire.Query.BurningCount > 0, ReadFlameExposure);
            fireResponse = new BodyCoolingResponse(this);
            if (restoredFactories != null) moduleFactories.AddRange(restoredFactories);
            var space = new SpaceAccess(this);
            research = new ResearchSimulation(CanIssueOrders,
                () => Facilities.ResearchStationCount, index =>
                {
                    var station = Facilities.ReadResearchStation(index);
                    return new ResearchBench(station.Id, station.WorkRate, station.Tags);
                }, WorkPerformanceRate, performance.Credit, (id, label) => residentSimulation.RecordResearchCompletion(id, label),
                (id, seconds) => Facilities.ReportResearchWork(id, seconds),
                materials: new ResearchMaterials(() => workforce.CreateActivitySupplies(_ => false)),
                delivery: new ResearchMaterialDelivery(() => FacilitySimulation),
                hasUpgradeDefinitions: HasFacilityUpgradeDefinitions, supportsUpgrade: SupportsFacilityUpgrade);
            FacilitySimulation = new FacilitySimulation(space, id => residentSimulation.ControlsServiceAccess(id) || admissions.IsPresent(id) || (id != null && PatronVisits.IsKnown(id)), CanOperate,
                research.IsFacilityUnlocked, research.IsRecipeUnlocked, bindStorage: preservation.BindHome,
                productionWorkerExists: id => Residents.TryRead(id,out _));
            FacilitySimulation.BindCombustion((id, cell, material) =>
            {
                if (!Grid.Contains(cell) || !fire.Register(id, cell, material)) throw new ArgumentException("Invalid fire target: " + id);
            }, id => fire.Remove(id), (id, exposure) => fire.Ignition.TryExpose(id, exposure));
            cultivation = new Cultivation.CultivationSimulation(
                FacilitySimulation.CreateCultivationAccess((id, definition) => cultivation.Install(id, definition), id => cultivation.Remove(id), () => workforce.GroundProduction),
                new CultivationConditions(Environment.Query, Grid, () => Weather, () => surfacePrecipitation?.Definition), CanIssueOrders,
                WorkPerformanceRate, performance.Credit, (resident, job, crop, cell) => residentSimulation.RecordStationCompletion(resident,
                    (job switch { "Sow" => "파종", "Water" => "관수", "Harvest" => "수확",
                        _ => throw new InvalidOperationException("Unlabelled cultivation job: " + job) }) + " · " + crop), id => research.Research.HasKnowledge(id));
            individualItems = new Inventory.ItemInstances(item => Facilities.RequiresIdentity(item), UnityEngine.Debug.LogException,
                preservation.Definition, preservation.BindLoose);
            FacilitySimulation.BindIndividualItems(individualItems);
            workforce = new Construction.WorkforceSimulation(space, FacilitySimulation, space, actors, individualItems,
                preservation.BindHome, preservation.BindBag, space);
            fireWork = new DungeonStory.World.Fire.Work.FirefightingWork(fire.Query, fireResponse,
                workforce.CreateActivitySupplies(id => fireWork.HoldsAssignment(id)),
                (id, target) => residentSimulation.RecordStationCompletion(id, "진화 · " + target));
            equipment = new DungeonStory.World.Equipment.EquipmentRuntime(individualItems, actors.Bodies, EquipmentBag,
                CanIssueOrders, RecordEquipmentOutcome,
                (id, item) => item.Container == EquipmentBag(id) || FacilitySimulation.TryResolveIndividualPickup(item.Container, out _) ||
                    Inventory.ItemInstances.TryReadLooseLocation(item.Container, out var site, out int x, out int y) && site == WorldSites.Local && Grid.Contains(new CellCoord(x,y)),
                workforce.ContainsWorker, CarryingCapacityFactor);
            equipment.BindMovementChanged(actors.InvalidateWalking);
            equipment.BindSupplyRoutes(new EquipmentSupplyRoutes(FacilitySimulation,workforce.ResidentWork,individualItems,()=>Navigation.Revision+Facilities.LayoutRevision+Facilities.StockAndSeatingRevision+Environment.Revision));
            equipment.BindOutfitContext(id => new DungeonStory.World.Equipment.EquipmentOutfitContext(
                Defense.RaidInProgress || directedOrders?.IsDrafted(id) == true,
                calendar.Read().OutdoorTemperature + Weather.TemperatureOffset));
            var weaponCombat = new WorldWeaponCombat(actors, performance, individualItems, equipment, RecordEquipmentOutcome,
                (id, context) => { if(PullHomeCombatant(id,context))return; if (!battlefields.TryPull(context.Site, id, new CellCoord(context.FromX, context.FromY))) expeditions.TryPull(context.Site, id, new CellCoord(context.FromX, context.FromY)); }, () => combatFormulas, ObserveHomeWeapon,
                ReadWorldCombatant, DamageWorldCombatant, this);
            AttackPractice = weaponCombat;
            equipment.BindWeapons(weaponCombat);
            Construction.Ground.BindHunting(Grid, new WildlifeCombat(this, weaponCombat));
            actors.BindProtection(equipment.Protection);
            placements = new SettlementPlacements(simulation, Construction, FacilitySimulation, id => custody.IsOccupied(id) || research.OccupiesStation(id), UnityEngine.Debug.LogException);
            FacilitySimulation.BindMaintenanceOccupancy(placements.HasActiveUse);
            doorPassages = new DoorPassages(Grid, (edge,value) => TryChangeBoundary(edge,value,out _,out _));
            Changed += doorPassages.OnChanged;
            custody = new CustodySimulation(new CustodyAccess(FacilitySimulation.TryGetPrison, workforce), Grid, Navigation,
                id => residentSimulation.CanTakeEscort(id), CanIssueOrders, () => Environment.Revision,
                id => actors.TryFind(id, out var actor) || actors.TryFindRemote(id, out actor) ? actor.Walking : 0,
                id => (actors.TryFind(id, out var actor) || actors.TryFindRemote(id, out actor)) && actor.IsDowned,
                id => !Bodies.TryReadVitals(id, out var vitals) || vitals.IsConscious,
                performance.Credit, (id, detail, cell) => residentSimulation.RecordAdmissionOutcome(id, detail, cell),
                (actor, formula, secondary) => formula == null ? 1 :
                    TryReadPerformance(actor, formula, null, secondary, out double value) ? value : 0, id => medical.Occupies(id),
                (id, elapsed, working) => residentSimulation.AdvanceVisitingNeeds(id, elapsed, working));
            admissions = new WorldAdmissions(actors, workforce, FacilitySimulation.ResidentServices.HoldsSeat,
                FacilitySimulation.ReleaseManualVisitorSeat, PatronVisits, custody, kin,
                cell => Shops.TryResolveEntrance(cell, out _),
                equipment.CanEndActor, equipment.EndActor, Facilities.MatchesItem);
            admissions.ConfigureOrigins(OriginForSpecies);
            productionStations = FacilitySimulation.ProductionStations;
            worldEntrance = new WorldEntrance(Grid, Navigation,doorPassages.TryOpen);
            dungeonAccess=new WorldDungeonAccess(Grid,Navigation,Facilities,defaultActorTraversal);
            Changed+=dungeonAccess.OnChanged;
            ShopSimulation = new ShopSimulation(FacilitySimulation.CreateShopAccess(), Grid, Rooms, Navigation, Construction.Ground.TryDrop,
                id => residentSimulation.ControlsServiceAccess(id), (id, customer, amount) => { residentSimulation.RecordSale(id, customer, amount); performance.Credit(id, actions.Checkout, 1); }, () => Defense.RaidInProgress,
                id => id != null && Construction.Workforce.TryReadWorker(id, out var worker) ? worker.Cell : (CellCoord?)null,
                (id, item) => { CompletedDirectedCooking(id); residentSimulation.RecordKitchenUse(id, item); performance.Credit(id, actions.Cooking, 1); }, admissions.PatronVisits, workforce.CanDrop,
                new ShopPerformance(this), Construction.Ground.TryDrop, preservation.BindMoving, id => stationWork.HasOtherAssignment(ShopSimulation, id),
                id => (actors.Bodies.AutonomyOf(id) & DungeonStory.World.Residents.ResidentAutonomy.Work) != 0, id => information?.IsInterviewing(id) == true,
                id => journeyCare.PurchaseAllowance(id), (id, stock) => journeyCare.ReceivePurchases(id, stock, PatronVisits.IsJourneyBooked(id)),
                (id, candidates) => workforce.ResidentWork.TrySelectActivityFacility(id, candidates, out int selected) ? selected : (int?)null, doorPassages.TryOpen, worldEntrance,
                id => Construction.Workforce.TryReadTraversalPolicy(id, out var policy) ? policy : null);
            ShopSimulation.ConfigureAdmission(()=>!dungeonAccess.Read().IsBlocked);
            ShopSimulation.BindIndividualItems(individualItems);
            information = new InformationOffice(CanIssueOrders,
                (resident, detail) => residentSimulation.RecordInformationOutcome(resident, detail));
            stationWork = new WorldStationWork(
                new WorldStationWork.Provider(information, information.HoldsAssignment),
                new WorldStationWork.Provider(ShopSimulation, (id, _) => ShopSimulation.HasStaffAssignment(id)),
                new WorldStationWork.Provider(productionStations, productionStations.HoldsAssignment),
                new WorldStationWork.Provider(research, research.HoldsAssignment),
                new WorldStationWork.Provider(cultivation, cultivation.HoldsAssignment),
                new WorldStationWork.Provider(fireWork, fireWork.HoldsAssignment));
            residentSimulation = new Residents.ResidentSimulation(workforce.ResidentWork, FacilitySimulation.ResidentServices,
                Grid, Environment.Query, BindNeedExposure, stationWork, ShopSimulation,
                id => actors.TryFind(id, out var actor) ? actor.Cell : (CellCoord?)null, performance.NutritionRate, BindResidentEquipmentPerformance,
                (a, b) => Rooms.TryGetRoom(a, out var room) && !room.IsExterior && Rooms.AreInSameRoom(a, b), actors.TryBeginPregnancy,
                id => actors.Bodies.TryReadSex(id, out var sex) ? sex : DungeonStory.World.Residents.CharacterSex.Unknown,
                id => actors.Bodies.TryReadAge(id, out var age) ? age.Years : (double?)null,
                id => actors.TryFind(id, out var person) && !person.IsDowned &&
                    !(medical.Operations.TryReadRescue(id, out var rescue) && rescue.Phase == RescuePhase.InBed), Rooms.AreInSameRoom,
                new ResidentEquipmentAccess(equipment.Work, workforce.ResidentWork,
                    container => FacilitySimulation.TryResolveIndividualPickup(container, out var source) ? source : null,
                    CarryingCapacityFactor), () => { var reading = calendar.Read(); return reading.Enabled ? reading.Hour : -1; },
                (id, item, units) =>
                {
                    if (actors.Bodies.PlanIds.Count != 0 && !actors.TryExposeToIngestion(id, item, units))
                        throw new InvalidOperationException("Consumed item has no character health owner: " + id);
                }, naturalIntakeAccess, actors.CanAutomaticallyTakeMedication, new ResidentSwimmingAccess(this), new PrimitiveCareAccess(this), new FoodPickupAccess(this), new BreakdownWorldAccess(this),
                id => actors.Bodies.TryReadPregnancy(id, out var pregnancy) ? pregnancy : (Residents.PregnancySnapshot?)null,
                actors.Bodies.IsCompatibleOtherParent);
            performance.BindTraitMultiplier(residentSimulation.PerformanceMultiplier, residentSimulation.TraitRevision, residentSimulation.HasLivePerformanceTraits);
            performance.BindAptitudes(residentSimulation.AptitudeSpeed, residentSimulation.CreditAptitude,
                id => Residents.ReadAptitudes(id).Count > 0);
            FacilitySimulation.BindProductionPerformance(WorkPerformanceRate, performance.Credit);
            FacilitySimulation.BindFoodSafety(ReadCookingExposure, ApplyFoodExposures, ReportHandledProcessingInput);
            ShopSimulation.BindFoodSafety(ApplyFoodExposures);
            residentSimulation.Residents.UnwashedContact += (source, kind, recipient, pathogen, dose) =>
            {
                if (dose > 0 && kind != DungeonStory.World.Residents.HygieneRisk.Cooking &&
                    !actors.TryExposeToPathogen(recipient, pathogen, dose)) throw new InvalidOperationException("Missing hygiene infection owner: " + recipient);
            };
            actors.CombatContact += id =>
            {
                if (!actors.TryFind(id, out var person)) return;
                residentSimulation.ReportHygieneContact(id, DungeonStory.World.Residents.HygieneContact.Combat, person.Cell);
                if (ResidentHit != null && TryReadHomeResident(id, out var cell, out _))
                    ResidentHit.Invoke(id, cell);
            };
            BindPersonalFurnishings();
            actors.Bodies.AutonomyChanged += residentSimulation.OnAutonomyChanged;
            actors.Bodies.PregnancyLost += residentSimulation.OnPregnancyLost;
            actors.BindHealthProgress(performance.Rate, (id, detail) =>
            {
                if (actors.TryFind(id, out var actor)) residentSimulation.RecordHealthOutcome(id, detail, actor.Cell);
            }, Environment.Query.HasActiveGas, (channel, cell) =>
                Environment.Query.TryGetValue(channel, cell, out float concentration) ? concentration : 0);
            medical = new MedicalSimulation(workforce.MedicalWorkforce, FacilitySimulation.Care, residentSimulation, actors, performance.Rate, residentSimulation.RecordHealthOutcome, performance.Credit,
                id => Captivity.TryRead(id, out var captive) && !captive.InTransit, residentSimulation.CanTakeEscort,
                CanIssueOrders, individualItems, CarryingCapacityFactor);
            workforce.BindWorkRates(id => residentSimulation.WorkRate(id, ResidentsTask.Resupply),
                CarryingCapacityFactor, WorkPerformanceRate, performance);
            medical.BindHygiene(residentSimulation.TryPrepareTreatmentHands, residentSimulation.RecordTreatmentHygiene);
            medical.BindFoodSafety(ApplyFoodExposures);
            workforce.BindSurfaceWater(cell => liquids?.Query.DepthAt(cell) ?? 0,
                cell => naturalDrinkingFluid != null && liquids?.Query.FluidAt(cell) == naturalDrinkingFluid);
            FacilitySimulation.BindWaterBank(Construction.Ground.IsBank);
            workforce.Harvested += residentSimulation.RecordHarvest;
            FacilitySimulation.ProductionCompleted += (actor, facility, item, units) =>
            {
                // Production totals can be anonymous; personal journals require a worker.
                if (actor != null) residentSimulation.RecordProduction(actor, facility, item, units);
            };
            FacilitySimulation.WasteDisposed += residentSimulation.RecordWasteDisposal;
            FacilitySimulation.ItemServiced += (actor, facility, item, dismantled) =>
            {
                string label = "물품";
                foreach (var definition in equipment.Query.Definitions) if (definition.Item == item) { label = definition.Label; break; }
                residentSimulation.RecordStationCompletion(actor, (dismantled ? "분해 완료 · " : "수선 완료 · ") + label);
            };
            workforce.Replenished += residentSimulation.RecordReplenishment;
            workforce.MaterialCollected += (actor, item, units, use, cell) =>
                residentSimulation.RecordHandlingContact(actor, item, units, use == Inventory.StockUse.Disposal, cell);
            ConfigureDirectedOrders();
            travel = new TravelSimulation(ReadTravelWalking, cell => expeditions != null && expeditions.Map.IsTransferPoint(cell));
            battlefields = new BattlefieldSimulation(new FieldCharacters(actors, residentSimulation, workforce, equipment.Armament, equipment.WeaponUse));
            journeyPopulation = new JourneyPopulation(actors, residentSimulation, travel.Parties, battlefields.IsDeployed,
                equipment.CanEndActor, equipment.EndActor, OriginForSpecies);
            encounters = new EncounterSimulation(travel.Parties);
            encounters.Encounters.Observed += observation =>
            {
                if (!observation.PlayerObserved || !Information.Knowledge.IsEnabled) return;
                var sighting = new PartySighting(observation.Target, observation.Label, observation.Faction, observation.Cell,
                    observation.ObservedAt, observation.ObservedAt + sightingMemorySeconds, observation.Hostile);
                if (!information.Knowledge.TryObserveParty(sighting, out var reason)) throw new InvalidOperationException(reason);
            };
            encounters.Encounters.Resolved += (context, summary) =>
            {
                caravans?.AcknowledgeFieldTrade(context.Id);
                if (battlefields.TryRead(context.Id, out _) && !battlefields.TryAcknowledge(context.Id, out var reason))
                    throw new InvalidOperationException("Cannot release completed battlefield: " + reason);
            };
            expeditions = new ExpeditionSimulation(new ExpeditionRoster(workforce, residentSimulation, medical, stationWork, actors, battlefields.IsDeployed, equipment.Armament, equipment.WeaponUse),
                CanIssueOrders, new FortressCharacters(actors, residentSimulation, admissions, Facilities.MatchesItem, equipment.Armament, equipment.WeaponUse, EnsurePersonalPossessions, OriginForSpecies), travel, preservation.BindTemperature,
                new FortRecruitmentArmory(individualItems, actors, residentSimulation, equipment, EnsurePersonalPossessions, Facilities.RequiresIdentity, CarryingCapacityFactor, OriginForSpecies));
            expeditions.BindSupplyTransport(new FortSupplyTransport(individualItems, journeyPopulation, travel.Parties, EnsurePersonalPossessions, CarryingCapacityFactor));
            transmission = new Epidemiology.ContactTransmission(new WorldContacts(actors, Grid, Campaign, battlefields, travel.Parties));
            outfitting = new ExpeditionOutfitting(Campaign, new ExpeditionProvisions(workforce, FacilitySimulation,
                cell => Grid.Contains(cell) && Navigation.CanOccupy(cell, defaultActorTraversal)), CanIssueOrders, preservation.BindHome);
            journeyCare = new JourneyCare.JourneyCare(travel.Parties,
                new JourneyCareCharacters(actors, residentSimulation, workforce, medical.Operations, battlefields.IsDeployed, Facilities.MatchesItem, performance.Rate,
                    id => performance.Rate(id, actions.Carrying), ApplyFoodExposures),
                ((IConstructionItemRules)FacilitySimulation).GetItemMassGrams, item => Facilities.AcceptsCountedItem(item) || Facilities.RequiresIdentity(item), CanIssueOrders, preservation.BindTravelBag);
            journeyCare.BindIndividualItems(individualItems, id => actors.TryFind(id, out var actor) ? (WorldSites.Local, actor.Cell.X, actor.Cell.Y) : ((string, int, int)?)null);
            caravans = new CaravanTrading(workforce.Shipments, () => Shops.Revenue, CanIssueOrders,
                () => Defense.RaidInProgress, cell => Grid.Contains(cell) && Navigation.CanOccupy(cell, defaultActorTraversal),
                (cell, item, units) => Navigation.CanOccupy(cell, defaultActorTraversal) && workforce.CanDrop(cell, item, units),
                Construction.Ground.TryDrop, preservation.BindMoving,
                () => information.IsCompletingService && !placements.IsNotifying);
            caravans.ConfigureTravelPacks(id => workforce.TryReadExpeditionPack(id, out var pack) ? pack : null);
            caravans.Market.FieldGoodsTransferred += (member, item, units, buying) =>
                residentSimulation.RecordExpeditionOutcome(member, $"월드맵 현장 거래 · {item} {units}개 " + (buying ? "매입" : "납품"), null);
            workforce.Shipments.HandedOver += residentSimulation.RecordShipmentDelivery;
            Construction.ProjectCompleted += completion =>
            {
                if (completion.Actor == null) return;
                if (completion.Kind == ConstructionProjectKind.Build)
                    residentSimulation.RecordCharacterExperience(completion.Actor,
                        completion.IsBoundary ? completion.BoundaryName + " 건설 완료" : "시설 건설 완료", completion.Cell);
                else residentSimulation.RecordStationCompletion(completion.Actor,
                    (completion.Kind == ConstructionProjectKind.Repair ? "수리" : completion.Kind == ConstructionProjectKind.Rebuild ? "재건" : "잔해 철거") +
                    " · " + (completion.BoundaryName ?? completion.TargetId));
            };
            DefenseSimulation = new DefenseSimulation(Grid, Navigation, Rooms, FacilitySimulation.CreateRaidAccess(), Construction.Ground, () => Shops.Customers.Count > 0, EvacuateVisitors, admissions.RaiderVisits, performance.Rate, preservation.BindMoving, worldEntrance);
            DefenseSimulation.BindFoodSafety(ApplyFoodExposures);
            DefenseSimulation.ConnectPersonalCombat(tacticalSpace);
            DefenseSimulation.ConnectBoundaryCombat(new WorldBoundaryCombat(Construction,doorPassages,Grid));
            var trapControls = new WorldTrapControls(this);
            DefenseSimulation.ConnectEffects(new WorldTrapEffects(actors, simulation.Environment, fire.Ignition, trapControls, trapControls, this));
            FacilitySimulation.BindDefenseGround(Construction.Ground);
            admissions.Connect(ShopSimulation, DefenseSimulation, residentSimulation);
            patronCharacters = new PatronJourneyCharacters(actors, residentSimulation, PatronVisits, admissions, Shops, journeyPopulation);
            patronTravel = new PatronJourneys.PatronTravel(travel.Parties, patronCharacters, () => Campaign.Region);
            FacilitySimulation.BindDefenseRaidActiveQuery(() => Defense.RaidInProgress);
            FacilitySimulation.BindDefense(DefenseSimulation.Install, DefenseSimulation.Remove);
            InitializeDefenseOccupants();
            FacilitySimulation.BindFireSafety(fire.Query, fireResponse,
                (a, b) => Rooms.AreInSameRoom(a, b),
                id =>
                {
                    research.StationUnavailable(id);
                    workforce.CancelDeliveriesToUnavailableFacility(id);
                    ShopSimulation.SynchronizeFacilities(residentSimulation.CancelRestoredResidentMeal);
                    residentSimulation.InterruptUnavailableFacility(id);
                });
            information.ConnectSources(
                new GuestInformationSource(Shops, Patrons, () => Campaign.Region, Defense, () => informationProfiles),
                new PrisonerInformationSource(custody, () => Campaign.Region, () => informationProfiles),
                new MerchantInformationSource(Trade, caravans.InformationPayments, () => Campaign.Region, Defense, () => informationProfiles));
            Campaign.TravelCellReached += information.ObserveTravel;
            Campaign.ReconnaissanceCompleted += information.RecordReconnaissance;
            InitializeQuests();
            InitializeCustoms();
        }
        private void EvacuateVisitors()
        {
            Shops.BeginEvacuation();
            caravans.Evacuate();
        }
        private double ReadTravelWalking(string id)
        {
            if (actors.TryReadExpeditionWalking(id, out double walking)) return walking;
            if (actors.TryFindRemote(id, out var actor)) return actor.Walking;
            throw new InvalidOperationException("Missing travelling character: " + id);
        }

        private bool CanOperate(string resident, Construction.WorkArea area, bool mustBeAtStation)
            => workforce.CanOperate(resident, area, mustBeAtStation);

        private static readonly TraversalPolicy defaultActorTraversal = new TraversalPolicy();

        public CellCoord? PatronEntrance => admissions.Entrance;
        public bool TryOpenPatronEntrance(CellCoord entrance, int wallet, out string reason)
        {
            if (!CanChangeAdmissions(out reason)) return false;
            if (!Shops.TryResolveEntrance(entrance, out entrance))
            { reason = "통행 가능한 맵 외곽 입구가 없습니다."; return false; }
            return admissions.OpenEntrance(entrance, wallet, out reason);
        }
        public void ClosePatronEntrance() => admissions.CloseEntrance();
        public bool TryRecruitCharacter(string id) => TryRecruitCharacter(id, out _);
        public bool TryRecruitCharacter(string id, out string reason) =>
            CanChangeAdmissions(out reason) && admissions.AcceptOffer(id, out reason);
        public bool TryDeclinePatronOffer(string id, out string reason) =>
            CanChangeAdmissions(out reason) && admissions.DeferOffer(id, out reason);
        public bool TryCaptureInvader(string id, string prisonId, out string reason) =>
            CanChangeAdmissions(out reason) && admissions.Capture(id, prisonId, out reason);
        public bool TryRedirectPrisoner(string id, string prisonId, out string reason) =>
            CanChangeAdmissions(out reason) && custody.TryRedirectEscort(id, prisonId, out reason);
        public bool TryPersuadePrisoner(string id, out string reason) =>
            CanChangeAdmissions(out reason) && custody.TryPersuade(id, out reason);
        public bool TryIntimidatePrisoner(string id, out string intelOrReason) =>
            CanChangeAdmissions(out intelOrReason) && custody.TryIntimidate(id, out intelOrReason);
        public bool TryConvertPrisoner(string id, out string reason) =>
            CanChangeAdmissions(out reason) && admissions.Convert(id, out reason);
        private bool CanChangeAdmissions(out string reason)
        {
            reason = DemoEnded ? "이미 끝난 데모입니다." : ticking || placements.IsNotifying ? "The world is processing another action." : null;
            return reason == null;
        }
        public bool TrySpawnActor(string id, CellCoord cell, string bodyPlanId = null, TraversalPolicy traversal = null)
        {
            traversal ??= defaultActorTraversal;
            return traversal.CanBind(Environment, out _) && Navigation.CanOccupy(cell, traversal) &&
                actors.TrySpawn(id, cell, bodyPlanId, out _);
        }

        public bool TryReadActorCell(string id, out CellCoord cell)
        {
            bool found = actors.TryFind(id, out var actor);
            cell = found ? actor.Cell : default;
            return found;
        }

        internal void ConfigureResidentRoutine(Residents.ResidentRoutine routine) => residentSimulation.Configure(routine);
        internal void ConfigureBodies(Residents.BodyPlan[] plans, string defaultPlan, string walkingCapacity)
            => actors.ConfigureBodies(plans, defaultPlan, walkingCapacity);
        internal void ConfigureCharacterNames(IReadOnlyList<string> names) => actors.ConfigureNames(names);

        private Action<double> BindNeedExposure(string id, Func<string, int> resolve, Func<int, double> read)
        {
            if (!actors.TryBindNeedExposure(id, resolve, read, out var advance)) throw new InvalidOperationException("Missing character: " + id);
            return advance;
        }

        //////////////////////////////
        // 공간 변경 API 영역
        //////////////////////////////
        public bool TryPlace(PlacementRequest request, out GridChange change, out GridFailure failure)
        {
            if (DemoEnded) { change = default; failure = GridFailure.InvalidRequest; return false; }
            return placements.TryPlace(request, out change, out failure);
        }
        public bool TryRemove(string id, out GridChange change, out GridFailure failure)
        {
            if (DemoEnded) { change = default; failure = GridFailure.InvalidRequest; return false; }
            return placements.TryRemove(id, out change, out failure);
        }
        private void AdvanceDoorPassages(double seconds)
        {
            if(!doorPassages.HasOpenDoors)return;
            foreach(var worker in Construction.Workforce.WorkerSnapshots)
                if(worker.NextCell.HasValue)doorPassages.ObserveTraversal(worker.Cell,worker.NextCell.Value);
            foreach(var customer in Shops.Customers)
                doorPassages.ObserveTraversal(customer.Cell,customer.NextCell);
            for(int i=0;i<Defense.ActiveCount;i++)
            {
                var actor=Defense.ReadInvader(i);
                doorPassages.ObservePosition(actor.X+.5f,actor.Y);
            }
            doorPassages.Advance(seconds);
        }

        public bool TrySetDoorAdmission(BoundaryCoord edge, DoorAdmission admission, out string reason)
        {
            if (DemoEnded) { reason = "이미 끝난 데모입니다."; return false; }
            reason = null;
            if (admission == null || edge.Axis != BoundaryAxis.Vertical || edge.X < 0 || edge.X > Grid.Width || edge.Y < 0 || edge.Y >= Grid.Height) { reason = "문을 선택하세요."; return false; }
            var door = Grid.GetBoundary(edge);
            if (door.Kind != BoundaryKind.ClosedDoor && door.Kind != BoundaryKind.OpenDoor) { reason = "문이 없어졌습니다."; return false; }
            foreach (var id in admission.ResidentIds)
                if ((!Construction.Workforce.TryReadTraversalPolicy(id, out var policy) || policy.ResidentId != id) && !ContainsResident(door.Admission, id))
                { reason = "현재 주민을 선택하세요."; return false; }
            if (!TryChangeBoundary(edge, door.WithAdmission(admission), out _, out var failure))
            { reason = "출입 설정을 변경할 수 없습니다: " + failure; return false; }
            return true;
        }
        private static bool ContainsResident(DoorAdmission admission, string id)
        { foreach (var current in admission.ResidentIds) if (current == id) return true; return false; }

        public bool TryChangeBoundary(BoundaryCoord edge, CellBoundary value, out GridChange change, out GridFailure failure)
            => TryChangeBoundaries(new[]{new BoundaryEdit(edge,value)},out change,out failure);
        public bool TryChangeBoundaries(IReadOnlyList<BoundaryEdit> edits, out GridChange change, out GridFailure failure)
        {
            if (DemoEnded) { change = default; failure = GridFailure.InvalidRequest; return false; }
            var closing = new BoundaryBodyQuery(Grid, edits);
            if (!closing.IsEmpty && BoundariesIntersectBody(closing))
            { change = default; failure = GridFailure.Occupied; return false; }
            return placements.TryChangeBoundaries(edits,out change,out failure);
        }
        private bool BoundaryIntersectsBody(BoundaryCoord edge) => BoundariesIntersectBody(new BoundaryBodyQuery(edge));
        private bool BoundariesIntersectBody(in BoundaryBodyQuery query)
        {
            foreach(var worker in Construction.Workforce.WorkerSnapshots)
            {
                // Routine and manual dispatch still have a body here. The workforce
                // lookup already excludes members who are away or in captivity.
                if(!Construction.Workforce.TryReadTraversalPolicy(worker.Id,out var policy) || battlefields.IsDeployed(worker.Id))continue;
                if(Construction.Workforce.TryReadMotion(worker.Id,out var motion)&&motion.Active)
                {
                    if(query.IntersectsBody(motion.X,motion.Y,policy.StandingHeightCells))return true;
                    continue;
                }
                var next=worker.NextCell ?? worker.Cell;
                if(worker.TravelFraction>0 && query.IntersectsBodyMovement(worker.Cell,next,policy.StandingHeightCells))return true;
                double x=worker.Cell.X+(next.X-worker.Cell.X)*worker.TravelFraction;
                double y=worker.Cell.Y+(next.Y-worker.Cell.Y)*worker.TravelFraction+worker.TravelLift;
                if(query.IntersectsBody(x,y,policy.StandingHeightCells))return true;
            }
            return ShopSimulation?.IntersectsBoundaries(query)==true || DefenseSimulation?.IntersectsBoundaries(query)==true;
        }

        private Persistence.WorldCheckpoint Checkpoint() => new Persistence.WorldCheckpoint(
            simulation, FacilitySimulation, workforce, residentSimulation, actors, ShopSimulation, DefenseSimulation, admissions, medical, research, caravans, expeditions, information, travel, encounters, battlefields, journeyPopulation, outfitting, journeyCare, patronTravel, patronCharacters,
            RestoreWorkStepRemainder, rows =>
            {
                productionStations.ValidateAssignments(rows, id => stationWork.HasOtherAssignment(productionStations, id));
                fireWork.ValidateAssignments(rows, id => stationWork.HasOtherAssignment(fireWork, id));
            }, constructionSkills.Includes,
            individualItems, equipment, EnsurePersonalPossessions, directedOrders, cultivation, preservation.ReserveRestoredIds, fire, fireWork, strategicCampaign, quests, customs, calendar, weather, ConfigureWeather, liquids, resourceSites,
            surfacePrecipitation, BindSurfacePrecipitation, naturalDrinkingWater, ConfigureNaturalIntake, Exploration, naturalDrinkingFluid,
            CaptureSiegeWorks, RestoreSiegeWorks, RestorePersonalPossessions, runeWorkshop);

        public Persistence.GridWorldSaveData CaptureCheckpoint(bool forSceneReload)
        {
            if (DemoEnded) throw new InvalidOperationException("종료한 데모는 저장할 수 없습니다.");
            if (forSceneReload && hasInstanceOnlyModules) throw new InvalidOperationException(MissingModuleFactory);
            if (ticking) throw new InvalidOperationException("A checkpoint requires a completed world tick.");
            FlushRuneEvents();
            transmission.Flush();
            RefreshExploration();
            var data = Checkpoint().Capture();
            if (trainingDummies.Count != 0)
                data.trainingDummyIds = trainingDummies.FindAll(id => Facilities.TryGetSnapshot(id, out _)).ToArray();
            return data;
        }

        public static bool TryRecreate(Persistence.GridWorldSaveData data, GridWorld scene, EnvironmentModuleFactory[] factories,
            out GridWorld restored, out string failure)
        {
            if (scene?.hasInstanceOnlyModules == true)
            {
                restored = null;
                failure = MissingModuleFactory;
                return false;
            }
            factories = scene != null ? scene.moduleFactories.ToArray() :
                factories == null ? Array.Empty<EnvironmentModuleFactory>() : (EnvironmentModuleFactory[])factories.Clone();
            GridWorld candidate = null;
            BoundaryProfile[] boundaryProfiles=null;
            if(scene!=null)
            {
                var definitions=scene.Construction.BoundaryDefinitions;boundaryProfiles=new BoundaryProfile[definitions.Count];
                for(int i=0;i<definitions.Count;i++)boundaryProfiles[i]=definitions[i].Profile;
            }
            bool success = Persistence.WorldCheckpoint.TryRestore(data, factories, scene?.Environment.GasDefinitions, (core, restoredLiquid, restoredSites) =>
            {
                candidate = new GridWorld(core, factories);
                candidate.BindNaturalEnvironment(restoredLiquid, restoredSites);
                scene?.CopyDefinitionsTo(candidate, data.version >= 84 && data.hasStrategicCampaign,data.strategicCampaign?.hasRaidPacing==true);
                if (data.version >= 102 && data.hasExploration && candidate.Exploration == null)
                    candidate.ConfigureExploration(DungeonStory.World.Exploration.LocalExploration.ReadDefinition(data.exploration));
                if (scene?.runeWorkshop != null)
                    candidate.ConfigureRunes(scene.runeWorkshop.Catalog, grantStarterKit: false);
                candidate.preservation.BeginRestore(data.version);
                return candidate.Checkpoint();
            }, out failure,boundaryProfiles);
            candidate?.preservation.EndRestore();
            if (success && data.version >= 126 && data.trainingDummyIds != null)
                foreach (string id in data.trainingDummyIds)
                {
                    if (candidate.RegisterTrainingDummy(id, true)) continue;
                    restored = null;
                    failure = "Invalid training dummy facility: " + id;
                    return false;
                }
            if (success && scene?.HasDemoGoal == true)
            {
                try { candidate.ConfigureDemoGoal(scene.demoCore.Id, scene.demoCoreDefinition, scene.demoTarget.Id); }
                catch (InvalidOperationException e) { restored = null; failure = e.Message; return false; }
            }
            if (success)
            {
                if (scene?.lightingExternalInputs != null) candidate.RefreshLighting(scene.lightingExternalInputs);
                else candidate.RefreshExploration();
            }
            restored = success ? candidate : null;
            return success;
        }

        /// <summary>Advance at most one work boundary per rendered frame, retaining all excess time.
        /// Zero elapsed time pauses the debt as well. Offline callers can still use Tick.</summary>
        private bool advancingFrame;
        private const double ResidentDecisionFrameBudgetSeconds = 0.0004;
#if DUNGEONSTORY_GRID_RENDERED_QA
        public long ResidentDecisionDeadlineFlushesForQa { get; private set; }
        public long ResidentDecisionSlicesForQa { get; private set; }
#endif
        public void AdvanceFrame(double gameDelta, EnvironmentStepInputs inputs)
        {
            if (!double.IsFinite(gameDelta) || gameDelta < 0) throw new ArgumentOutOfRangeException(nameof(gameDelta));
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            if (DemoEnded) return;
            double pending = PendingFrameSeconds + gameDelta;
            if (!double.IsFinite(pending)) throw new ArgumentOutOfRangeException(nameof(gameDelta));
            if (gameDelta == 0) { Tick(0, inputs); return; }
            if (advancingFrame || ticking) throw new InvalidOperationException("A world frame is already in progress.");
            double step = Math.Min(pending, WorkStepSeconds - WorkStepRemainder);
            bool workBoundary = WorkStepRemainder + step + WorkStepTolerance >= WorkStepSeconds;
            advancingFrame = true;
            try
            {
                Tick(step, inputs);
                PendingFrameSeconds = DemoEnded ? 0 : Math.Max(0, pending - step);
                if (DemoEnded) return;
                // Leave the frame containing physiology/work completion free of new AI searches.
                if (!workBoundary && residentSimulation.HasPendingDecisions)
                {
                    ticking = true;
                    BeginPhaseTiming();
                    long started = System.Diagnostics.Stopwatch.GetTimestamp();
                    long budget = Math.Max(1, (long)(System.Diagnostics.Stopwatch.Frequency * ResidentDecisionFrameBudgetSeconds));
                    do { residentSimulation.ContinueDecisions(1); }
                    while (residentSimulation.HasPendingDecisions && System.Diagnostics.Stopwatch.GetTimestamp() - started < budget);
                    FinishPhaseTiming(WorkPhase.Residents);
#if DUNGEONSTORY_GRID_RENDERED_QA
                    ResidentDecisionSlicesForQa++;
#endif
                }
            }
            finally { ticking = false; advancingFrame = false; }
        }

        public void Tick(double gameDelta, EnvironmentStepInputs inputs)
        {
            if (!double.IsFinite(gameDelta) || gameDelta < 0) throw new ArgumentOutOfRangeException(nameof(gameDelta));
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            if (ticking) throw new InvalidOperationException("A world tick is already in progress.");
            if (DemoEnded) return;
            calendar.ValidateAdvance(gameDelta);
            var baseInputs = inputs;
            bool hasCalendar = Calendar.Enabled;
            if (hasCalendar) Environment.ValidateStep(gameDelta, ReadEnvironmentInputs(baseInputs));
            if ((expeditions.RequiresAdvance || travel.HasParties || Campaign.Phase != ExpeditionPhase.Home || actors.HasPresentBodies || workforce.HasActors || Facilities.Snapshots.Count > 0 || Defense.RaidInProgress || DefenseSimulation.HasPendingLoot || ShopSimulation.HasPendingReturns || Shops.Customers.Count > 0) && gameDelta > WorkStepSeconds &&
                ((gameDelta - WorkStepSeconds) - WorkStepSeconds == gameDelta - WorkStepSeconds))
                throw new ArgumentOutOfRangeException(nameof(gameDelta), "Work steps cannot advance this elapsed time.");
            lightingExternalInputs = baseInputs;
            ticking = true;
            bool completedTick = false;
            try
            {
                BeginPhaseTiming();
                RefreshExploration(measureLight: true);
                FinishPhaseTiming(WorkPhase.Exploration);
                if (!advancingFrame && gameDelta > 0 && residentSimulation.HasPendingDecisions)
                {
                    residentSimulation.ContinueDecisions(int.MaxValue);
                    FinishPhaseTiming(WorkPhase.Residents);
                }
                bool interleaveEnvironment = HasDemoGoal || liquids != null || travel.HasParties || Campaign.Phase != ExpeditionPhase.Home || workforce.HasActors || FacilitySimulation.HasContinuousOperations || actors.HasPresentBodies;
                if (!interleaveEnvironment)
                {
                    // Passive facilities can advance independently of the environment.
                    if (FacilitySimulation.NeedsPowerRefresh) Environment.ValidateStep(gameDelta, inputs);
                    if (hasCalendar)
                    {
                        double pending = gameDelta;
                        do
                        {
                            double step = Math.Min(pending, calendar.SecondsUntilNextMinute);
                            inputs = ReadEnvironmentInputs(baseInputs);
                            AdvanceStockExposure(step);
                            simulation.AdvanceEnvironment(step, IncludeCombatSources(FacilitySimulation.ReadEnvironmentSources(inputs)));
                            calendar.Advance(step);
                            pending -= step;
                        } while (pending > 1e-12);
                    }
                    else { AdvanceStockExposure(gameDelta); simulation.AdvanceEnvironment(gameDelta, IncludeCombatSources(FacilitySimulation.ReadEnvironmentSources(inputs))); }
                    if (!expeditions.RequiresAdvance && !travel.HasParties && Facilities.Snapshots.Count == 0 && !Defense.RaidInProgress && !DefenseSimulation.HasPendingLoot && !ShopSimulation.HasPendingReturns && Shops.Customers.Count == 0)
                    {
                        if (gameDelta == 0) { completedTick = true; return; }
                        AdvanceRunes(gameDelta);
                        SimulatedWorkSeconds += gameDelta;
                        double elapsed = WorkStepRemainder + gameDelta;
                        double completed = Math.Floor((elapsed + WorkStepTolerance) / WorkStepSeconds) * WorkStepSeconds;
                        WorkStepRemainder = Math.Max(0, elapsed - completed);
                        if (completed > 0)
                        {
                            preservation.Advance(completed, inputs);
                            AdvanceDoorPassages(completed);
                            actors.AdvancePhysiology(completed);
                            residentSimulation.Advance(completed);
                            if (actors.Bodies.HasContactPathogens) transmission.Tick(completed);
                        }
                        completedTick = true;
                        return;
                    }
                }
                else if (FacilitySimulation.HasContinuousOperations || FacilitySimulation.NeedsPowerRefresh ||
                    gameDelta > WorkStepSeconds - WorkStepRemainder)
                    Environment.ValidateStep(gameDelta, inputs);

                // A worker must see the environment at its work step, including a facility
                // completed on the preceding step of the same frame.
                double remaining = gameDelta;
                do
                {
                    double slice = Math.Min(remaining, WorkStepSeconds - WorkStepRemainder);
                    if (remaining - slice < 1e-12) slice = remaining;
                    if (slice > 0) AdvanceRunes(slice);
                    if (hasCalendar) inputs = ReadEnvironmentInputs(baseInputs);
                    bool operating = FacilitySimulation.HasContinuousOperations;
                    if (interleaveEnvironment)
                    {
                        AdvanceNaturalSources(slice);
                        FinishPhaseTiming(WorkPhase.NaturalSources);
                        FacilitySimulation.PrepareThermal(Environment.Thermal);
                        var sources = operating ? FacilitySimulation.AdvanceOperatingSources(slice, inputs) : FacilitySimulation.ReadEnvironmentSources(inputs);
                        AdvanceStockExposure(slice);
                        var activeSources = IncludeCombatSources(sources);
                        FinishPhaseTiming(WorkPhase.FacilitySources);
                        simulation.AdvanceEnvironment(slice, activeSources);
                        FinishPhaseTiming(WorkPhase.Environment);
                        if (liquids != null) FacilitySimulation.RefreshImmersion();
                        FacilitySimulation.ApplyThermal(slice, Environment.Thermal);
                        FinishPhaseTiming(WorkPhase.FacilitySources);
                    }
                    if (interleaveEnvironment) calendar.Advance(slice);
                    SimulatedWorkSeconds += slice;
                    WorkStepRemainder += slice;
                    remaining -= slice;
                    FinishPhaseTiming(WorkPhase.Clock);
                    if (slice == 0 || WorkStepRemainder + WorkStepTolerance < WorkStepSeconds) continue;
                    WorkStepRemainder = 0;
                    BeginPhaseTiming();
                    // Never carry choices across the next authoritative work step.
                    if (residentSimulation.HasPendingDecisions)
                    {
#if DUNGEONSTORY_GRID_RENDERED_QA
                        ResidentDecisionDeadlineFlushesForQa++;
#endif
                        residentSimulation.ContinueDecisions(int.MaxValue);
                        FinishPhaseTiming(WorkPhase.Residents);
                    }
                    preservation.Advance(WorkStepSeconds, inputs);
                    FacilitySimulation.Step(WorkStepSeconds, operating);
                    AdvancePersonalFurnishings(WorkStepSeconds);
                    FinishPhaseTiming(WorkPhase.Facilities);
                    actors.AdvancePhysiology(WorkStepSeconds);
                    FinishPhaseTiming(WorkPhase.Physiology);
                    medical.AdvanceRescue(WorkStepSeconds);
                    FinishPhaseTiming(WorkPhase.Medicine);
                    custody.Dispatch(WorkStepSeconds);
                    FinishPhaseTiming(WorkPhase.Dispatch);
                    residentSimulation.DetectEmergencies();
                    FinishPhaseTiming(WorkPhase.Emergencies);
                    ReconcileSiegeWorks();
                    DefenseSimulation.BeginMovementTick(WorkStepSeconds);
                    workforce.Advance(WorkStepSeconds);
                    Construction.Ground.SettleUnsupported(Grid);
                    workforce.AdvanceSurface(Grid, WorkStepSeconds, Facilities.SimulatedSeconds);
                    FinishPhaseTiming(WorkPhase.Construction);
                    RefreshExploration(measureLight: true);
                    FinishPhaseTiming(WorkPhase.Exploration);
                    equipment.AdvanceWeapons(WorkStepSeconds);
                    equipment.AdvanceWear(WorkStepSeconds);
                    residentSimulation.Advance(WorkStepSeconds, deferDecisions: advancingFrame);
                    research.Advance(WorkStepSeconds);
                    cultivation.Advance(WorkStepSeconds);
                    fireWork.Advance(WorkStepSeconds);
                    fire.Advance(WorkStepSeconds);
                    AdvanceCombustibleGasIgnition();
                    AdvanceEnvironmentalReactions(WorkStepSeconds);
                    FacilitySimulation.AdvanceSprinklers(WorkStepSeconds);
                    FinishPhaseTiming(WorkPhase.Residents);
                    if (!patronTravel.Enabled) admissions.AdvanceReception(WorkStepSeconds);
                    patronTravel.AdvanceWaitingNeeds(WorkStepSeconds);
                    FinishPhaseTiming(WorkPhase.Reception);
                    ShopSimulation.Advance(WorkStepSeconds);
                    FinishPhaseTiming(WorkPhase.Shops);
                    strategicCampaign?.Advance();
                    FinishPhaseTiming(WorkPhase.Travel);
                    DefenseSimulation.Advance(WorkStepSeconds);
                    FinishPhaseTiming(WorkPhase.Defense);
                    AdvanceDoorPassages(WorkStepSeconds);
                    FinishPhaseTiming(WorkPhase.Clock);
                    information.Advance(WorkStepSeconds);
                    travel.Advance(WorkStepSeconds);
                    campaignRaidTravel?.AdvanceReturns();
                    caravans.Advance();
                    if (encounterConfiguration != null) encounters.Advance();
                    expeditions.Advance(WorkStepSeconds);
                    journeyPopulation.AdvanceNeeds(WorkStepSeconds);
                    patronTravel.Advance(WorkStepSeconds);
                    battlefields.Advance(WorkStepSeconds);
                    journeyCare.Advance(WorkStepSeconds);
                    FinishPhaseTiming(WorkPhase.Travel);
                    custody.Advance(WorkStepSeconds);
                    FinishPhaseTiming(WorkPhase.Captivity);
                    medical.Advance(WorkStepSeconds);
                    if (actors.Bodies.HasContactPathogens) transmission.Tick(WorkStepSeconds);
                    FinishPhaseTiming(WorkPhase.Medicine);
                    FlushRuneEvents();
                    if (HasDemoGoal)
                    {
                        ResolveDemoGoal();
                        if (DemoEnded) { gameDelta -= remaining; break; }
                    }
                }
                while (remaining > 0);
                completedTick = true;
            }
            finally
            {
                ticking = false;
                if (completedTick)
                {
                    BeginPhaseTiming();
                    RefreshExploration(measureLight: true);
                    FinishPhaseTiming(WorkPhase.Exploration);
                    quests.Advance(gameDelta);
                }
            }
        }
        // Standalone simulations using an instance supply fresh module factories on restore.
        public void RegisterEnvironmentModule(IEnvironmentModule module)
        {
            simulation.RegisterEnvironmentModule(module);
            hasInstanceOnlyModules = true;
        }
        public void RegisterEnvironmentModule(EnvironmentModuleFactory create)
        {
            simulation.RegisterEnvironmentModule(create);
            moduleFactories.Add(create);
        }

        private void CopyDefinitionsTo(GridWorld candidate, bool includeStrategicCampaign = true,bool enableRaidPacing=true)
        {
            CopyInventoryDefaultsTo(candidate);
            preservation.CopyDefinitionsTo(candidate.preservation);
            // Harvest, medical and work definitions validate their item references while binding.
            // Definitions must exist before those consumers are copied into an empty world.
            FacilitySimulation.CopyDefinitionsTo(candidate.FacilitySimulation);
            if (stockExposure != null) candidate.ConfigureStockExposure(stockExposure.CopyDefinitions());
            if (explorationDefinition != null) candidate.ConfigureExploration(explorationDefinition);
            candidate.ConfigureEquipment(new List<DungeonStory.World.Equipment.EquipmentDefinition>(equipment.Query.Definitions).ToArray());
            candidate.ConfigureEquipmentPolicies(new List<DungeonStory.World.Equipment.EquipmentPolicyDefinition>(equipment.Query.Policies).ToArray());
            candidate.ConfigurePatronRoutes(patronTravel.Routes);
            actors.CopyDefinitionsTo(candidate.actors);
            CopyCombatReactionsTo(candidate);
            performance.CopyDefinitionsTo(candidate.performance);
            candidate.actions = actions;
            candidate.combatFormulas = combatFormulas;
            research.CopyDefinitionsTo(candidate.research);
            cultivation.CopyDefinitionsTo(candidate.cultivation);
            fireWork.CopyDefinitionTo(candidate.fireWork);
            candidate.caravans.Configure(Trade.Definitions);
            if (expeditionTravel != null) candidate.ConfigureTravel(travelDefinitions, expeditionTravel.Id);
            candidate.ConfigureForts(new List<FortDefinition>(Campaign.Forts).ToArray(), Campaign.Region);
            if (encounterSettings != null) candidate.ConfigureEncounters(encounterSettings, fieldBindings, tradeActions);
            if (Information.Methods.Count > 0) candidate.ConfigureInformation(new List<InformationMethod>(Information.Methods).ToArray(),
                informationProfiles, informationRadius, initialInformationSites, sightingMemorySeconds);
            medical.CopyDefinitionsTo(candidate.medical);
            workforce.CopyDefinitionsTo(candidate.workforce);
            PatronVisits.CopyDefinitionTo(candidate.PatronVisits);
            kin.CopyDefinitionsTo(candidate.kin);
            candidate.ConfigureConstructionSkills(constructionSkills);
            if (defaultWorkerTraversal != null) candidate.ConfigureDefaultTraversal(defaultWorkerTraversal);
            candidate.Navigation.BindLedgeMotion(Navigation.LedgeMotion);
            residentSimulation.CopyDefinitionTo(candidate.residentSimulation);
            candidate.furnishingItemName = furnishingItemName;
            if (fieldWork != null) candidate.ConfigureFieldWork(fieldWork);
            else foreach (var link in candidate.Navigation.Links)
                if (link.InstalledItem != null) throw new ArgumentException("Missing field equipment configuration for " + link.Id);
            quests.CopyDefinitionsTo(candidate.quests);
            customs.CopyDefinitionsTo(candidate.customs);
            candidate.ConfigureJourneyCare(new List<JourneyCare.JourneyCareDefinition>(JourneyCare.Definitions).ToArray());
            DefenseSimulation.CopyDefinitionsTo(candidate.DefenseSimulation);
            candidate.DefenseSimulation.ConfigureProvisionItems(candidate.IsRegisteredRaidProvision);
            CopySiegeDefinitionsTo(candidate);
            candidate.ConfigureHostileCapture(capturedResidentParty);
            tacticalSpace.CopyTo(candidate.tacticalSpace);
            candidate.ConfigureIncomingRoutes(raidOrigin, caravanRoutes);
            if(includeStrategicCampaign && strategicDefinition!=null)candidate.ConfigureStrategicCampaign(strategicDefinition,enableRaidPacing);
        }
        public bool TryAddTraversalLink(TraversalLink link, out GridFailure failure)
        {
            if (link?.InstalledItem != null) { failure = GridFailure.InvalidRequest; return false; }
            return simulation.TryAddTraversalLink(link, out failure);
        }
        public bool TryRemoveTraversalLink(string id, out GridFailure failure)
        {
            TraversalLink deployed = null;
            foreach (var link in Navigation.Links)
                if (link.Id == id && link.InstalledItem != null) { deployed = link; break; }
            if (deployed != null && !workforce.CanDrop(deployed.From, deployed.InstalledItem, 1))
            { failure = GridFailure.Occupied; return false; }
            if(!simulation.TryRemoveTraversalLink(id,out failure))return false;
            if (deployed != null && !Construction.Ground.TryDrop(deployed.From, deployed.InstalledItem, 1))
                throw new InvalidOperationException("Cannot recover installed climbing equipment: " + id);
            ObserveRemovedSiegeLink(id);
            Construction.Workforce.DetachRemovedTraversalLink(id);
            Defense.DetachRemovedTraversalLink(id);
            Shops.DetachRemovedTraversalLink(id);
            return true;
        }
    }
}

