using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.Research;

namespace DungeonStory.World.Persistence
{
    public sealed class WorldCheckpoint
    {
        private Fire.SavedFire[] RestoreFireTargets(GridWorldSaveData data)
        {
            if (data.industry.includesMaterialDurability || data.fires == null) return data.fires;
            List<Fire.SavedFire> expanded = null;
            foreach (var saved in data.industry.facilities)
            {
                if (!facilities.Facilities.TryGetSnapshot(saved.id, out var node) ||
                    node.Definition.Durability?.UsesMaterialFuel != true) continue;
                expanded ??= new List<Fire.SavedFire>(data.fires);
                expanded.Add(new Fire.SavedFire { id = saved.id, fuel = node.Definition.Combustion.Material.Fuel });
            }
            return expanded?.ToArray() ?? data.fires;
        }

        private static bool AllCapturedResidents(IReadOnlyList<string> members,Construction.ConstructionWorkforce workforce)
        {foreach(var id in members)if(!workforce.HasCapturedResident(id))return false;return members.Count>0;}
        public const int CurrentVersion = 126;
        private readonly Runes.RuneWorkshopLedger runes;
        private readonly Exploration.LocalExploration exploration;
        private Liquids.SurfacePrecipitationSimulation surfacePrecipitation;
        private readonly Action<Liquids.SurfacePrecipitationSimulation> restorePrecipitation;
        private string naturalDrinkingWater, naturalDrinkingFluid;
        private readonly Action<string, string> restoreNaturalIntake;
        private readonly Liquids.LiquidSimulation liquids;
        private readonly ResourceSites.ResourceSiteSystem resourceSites;
        private readonly Calendar.WorldCalendar calendar;
        private readonly Environment.WeatherPattern weather;
        private readonly Action<Environment.WeatherDefinition> restoreWeather;
        private readonly Customs.CustomsSimulation customs;
        private readonly Quests.Integration.QuestCampaign quests;
        private readonly Campaign.CampaignSimulation strategicCampaign;
        private readonly Fire.FireSimulation fire;
        private readonly Fire.Work.FirefightingWork fireWork;
        private readonly Cultivation.CultivationSimulation cultivation;
        private readonly Action<long> reserveFoodIds;
        private readonly Inventory.ItemInstances individualItems;
        private readonly Equipment.EquipmentRuntime equipmentRuntime;
        private readonly Action<string, int> ensurePossessions;
        private readonly Action<string,int,Inventory.InventoryStack[],Inventory.SavedStockLot[]> restorePersonalPossessions;
        private readonly WorldGridSimulation space;
        private readonly FacilitySimulation facilities;
        private readonly Construction.WorkforceSimulation workforce;
        private readonly ResidentSimulation residents;
        private readonly ActorPopulation actors;
        private readonly ShopSimulation shops;
        private readonly DefenseSimulation defense;
        private readonly WorldAdmissions admissions;
        private readonly MedicalSimulation medical;
        private readonly ResearchSimulation research;
        private readonly Intelligence.InformationOffice information;
        private readonly Expeditions.ExpeditionSimulation expeditions;
        private readonly Trade.CaravanTrading caravans;
        private readonly Travel.TravelSimulation travel;
        private readonly Encounters.EncounterSimulation encounters;
        private readonly Battlefields.BattlefieldSimulation battlefields;
        private readonly JourneyPopulation journeyPopulation;
        private readonly Expeditions.ExpeditionOutfitting outfitting;
        private readonly JourneyCare.JourneyCare journeyCare;
        private readonly PatronJourneys.PatronTravel patronTravel;
        private readonly PatronJourneyCharacters patronCharacters;
        private readonly DungeonStory.World.CharacterOrders.DirectedOrders directedOrders;
        private readonly Action<double> restoreClock;
        private readonly Action<SavedResident[]> validateAssignments;
        private readonly Predicate<string> skillRegistered;
        private readonly Func<Construction.SavedSiegeWork[]> captureSiege;
        private readonly Action<Construction.SavedSiegeWork[]> restoreSiege;

        public WorldCheckpoint(
            WorldGridSimulation space, FacilitySimulation facilities, Construction.WorkforceSimulation workforce,
            ResidentSimulation residents, ActorPopulation actors, ShopSimulation shops,
            DefenseSimulation defense, WorldAdmissions admissions, MedicalSimulation medical, ResearchSimulation research, Trade.CaravanTrading caravans, Expeditions.ExpeditionSimulation expeditions, Intelligence.InformationOffice information, Travel.TravelSimulation travel,
            Encounters.EncounterSimulation encounters, Battlefields.BattlefieldSimulation battlefields, JourneyPopulation journeyPopulation,
            Expeditions.ExpeditionOutfitting outfitting, JourneyCare.JourneyCare journeyCare,
            PatronJourneys.PatronTravel patronTravel, PatronJourneyCharacters patronCharacters,
            Action<double> restoreClock, Action<SavedResident[]> validateAssignments, Predicate<string> skillRegistered,
            Inventory.ItemInstances individualItems, Equipment.EquipmentRuntime equipmentRuntime, Action<string, int> ensurePossessions, DungeonStory.World.CharacterOrders.DirectedOrders directedOrders,
            Cultivation.CultivationSimulation cultivation, Action<long> reserveFoodIds, Fire.FireSimulation fire, Fire.Work.FirefightingWork fireWork, Campaign.CampaignSimulation strategicCampaign = null, Quests.Integration.QuestCampaign quests = null, Customs.CustomsSimulation customs = null, Calendar.WorldCalendar calendar = null, Environment.WeatherPattern weather = null, Action<Environment.WeatherDefinition> restoreWeather = null,
            Liquids.LiquidSimulation liquids = null, ResourceSites.ResourceSiteSystem resourceSites = null,
            Liquids.SurfacePrecipitationSimulation surfacePrecipitation = null, Action<Liquids.SurfacePrecipitationSimulation> restorePrecipitation = null,
            string naturalDrinkingWater = null, Action<string, string> restoreNaturalIntake = null, Exploration.LocalExploration exploration = null,
            string naturalDrinkingFluid = null,
            Func<Construction.SavedSiegeWork[]> captureSiege = null,
            Action<Construction.SavedSiegeWork[]> restoreSiege = null,
            Action<string,int,Inventory.InventoryStack[],Inventory.SavedStockLot[]> restorePersonalPossessions = null,
            Runes.RuneWorkshopLedger runes = null)
        {
            this.runes = runes;
            this.captureSiege = captureSiege;
            this.restoreSiege = restoreSiege;
            this.exploration = exploration;
            this.surfacePrecipitation = surfacePrecipitation; this.restorePrecipitation = restorePrecipitation;
            this.naturalDrinkingWater = naturalDrinkingWater; this.naturalDrinkingFluid = naturalDrinkingFluid; this.restoreNaturalIntake = restoreNaturalIntake;
            this.liquids = liquids; this.resourceSites = resourceSites;
            this.calendar = calendar; this.weather = weather; this.restoreWeather = restoreWeather;
            this.fire = fire; this.fireWork = fireWork; this.strategicCampaign = strategicCampaign;
            this.quests = quests;
            this.customs = customs;
            this.directedOrders = directedOrders;
            this.space = space;
            this.facilities = facilities;
            this.workforce = workforce;
            this.residents = residents;
            this.actors = actors;
            this.shops = shops;
            this.defense = defense;
            this.admissions = admissions;
            this.medical = medical;
            this.research = research;
            this.caravans = caravans;
            this.expeditions = expeditions;
            this.travel = travel;
            this.encounters = encounters; this.battlefields = battlefields; this.journeyPopulation = journeyPopulation;
            this.outfitting = outfitting; this.journeyCare = journeyCare;
            this.patronTravel = patronTravel; this.patronCharacters = patronCharacters;
            this.information = information;
            this.restoreClock = restoreClock;
            this.validateAssignments = validateAssignments;
            this.skillRegistered = skillRegistered;
            this.individualItems = individualItems;
            this.equipmentRuntime = equipmentRuntime;
            this.ensurePossessions = ensurePossessions;
            this.restorePersonalPossessions=restorePersonalPossessions;
            this.cultivation = cultivation;
            this.reserveFoodIds = reserveFoodIds;
        }

        public GridWorldSaveData Capture()
        {
            expeditions.PrepareCapture();
            // Care releases expired claims before stock and worker checkpoints are captured.
            var care = medical.Capture();
            var crops = cultivation.Capture();
            fireWork.Advance(0);
            var environment = space.CaptureEnvironment();
            var grid = space.Grid;
            var data = new GridWorldSaveData { version = CurrentVersion, hasRunes = runes != null, runes = runes?.Capture(), hasExploration = exploration != null, exploration = exploration?.Capture(), naturalEnvironment = SavedNaturalEnvironment.Capture(liquids, resourceSites, surfacePrecipitation, naturalDrinkingWater, naturalDrinkingFluid), quests = quests?.Capture(), customs = customs?.Capture(), width = grid.Width, height = grid.Height,
                calendar = calendar?.Capture() ?? new Calendar.CalendarCheckpoint(), weather = weather?.Capture() ?? new Environment.SavedWeatherProfile(),
                cells = new int[grid.CellCount], vertical = new int[(grid.Width + 1) * grid.Height], horizontal = new int[grid.Width * (grid.Height + 1)],
                environment = environment, cultivation = crops, fires = fire.Capture(), fireDuties = fireWork.Capture(), industry = facilities.Capture(),
                construction = workforce.Capture(), residents = residents.Capture(),
                defense = defense.Capture(), shops = shops.Capture(), medical = care, research = research.Capture(), trade = caravans.Capture(), campaign = expeditions.Capture(), hasStrategicCampaign = strategicCampaign != null, strategicCampaign = strategicCampaign?.Capture(), information = information.Capture(), travel = travel.Capture(),
                encounters = encounters.Capture(), battlefields = battlefields.Capture(), journeyPopulation = journeyPopulation.Capture(),
                outfitting = outfitting.Capture(), journeyCare = journeyCare.Capture(), patronTraffic = patronTravel.Capture() };
            var otherActors = new List<SavedWorldActor>();
            var visitingBodies = new List<SavedVisitingBody>();
            foreach (var actor in actors.Members)
            {
                if (actor.IsVisiting) visitingBodies.Add(new SavedVisitingBody { id = actor.Id, body = actor.CaptureBody() });
                else if (!workforce.ContainsWorker(actor.Id))
                    otherActors.Add(new SavedWorldActor { id = actor.Id, cell = new SavedCell(actor.Cell), body = actor.CaptureBody() });
            }
            data.otherActors = otherActors.ToArray();
            data.siegeWorks = captureSiege?.Invoke() ?? Array.Empty<Construction.SavedSiegeWork>();
            data.visitingBodies = visitingBodies.ToArray();
            var remote = new List<SavedVisitingBody>();
            foreach (var member in actors.RemoteMembers)
                remote.Add(new SavedVisitingBody { id = member.Id, body = member.CaptureBody() });
            data.fortBodies = remote.ToArray();
            admissions.WriteMembership(data);
            data.equipment = Array.Empty<SavedEquipment>(); // Legacy read-only migration field.
            data.itemInstances = individualItems.Capture();
            var capacities = new List<SavedEquipmentCapacity>();
            var capacityOwners = new HashSet<string>(StringComparer.Ordinal);
            void SaveCapacity(string actor)
            {
                if (!capacityOwners.Add(actor)) return;
                if (individualItems.TryReadCapacity(Inventory.IndividualContainerKey.Character(actor), out int capacity))
                    capacities.Add(new SavedEquipmentCapacity { actor = actor, capacity = capacity });
            }
            foreach (var actor in actors.Members) SaveCapacity(actor.Id);
            foreach (var actor in actors.RemoteMembers) SaveCapacity(actor.Id);
            // Returning patrons retain their physical possessions while their bodies are away.
            foreach (var actor in data.awayBodies) SaveCapacity(actor.id);
            // The workforce checkpoint includes residents temporarily absent on an expedition.
            foreach (var worker in data.construction.workers) SaveCapacity(worker.id);
            data.equipmentCapacities = capacities.ToArray();
            var workerBags=new HashSet<string>(StringComparer.Ordinal);
            foreach(var worker in data.construction.workers)workerBags.Add(worker.id);
            var personalStock=new List<SavedPersonalCountedStock>();
            foreach(var owner in capacities)
            {
                if(workerBags.Contains(owner.actor))continue;
                if(!individualItems.TryCaptureCountedContents(Inventory.IndividualContainerKey.Character(owner.actor),out var contents,out var food))throw new InvalidOperationException("Missing personal counted inventory: "+owner.actor);
                var rows=new SavedPersonalStack[contents.Length];for(int i=0;i<rows.Length;i++)rows[i]=new(){item=contents[i].Item,units=contents[i].Count};
                personalStock.Add(new(){actor=owner.actor,stock=rows,food=food});
            }
            data.personalCountedStock=personalStock.ToArray();
            data.loadout = equipmentRuntime.Capture();
            data.directedOrders = directedOrders.Capture();
            data.actorPractice = actors.CapturePractice();
            for (int i = 0; i < data.cells.Length; i++)
            {
                grid.TryGetCell(new CellCoord(i % grid.Width, i / grid.Width), out var cell);
                data.cells[i] = (int)cell.Terrain + ((int)cell.Area << 8) + (cell.IsExcavated ? 1 << 16 : 0) + (cell.IsNaturalTerrain ? 1 << 17 : 0);
            }
            var restrictions = new List<SavedDoorAccess>();
            var profiles=new List<SavedBoundaryProfile>();
            var definitions=new Dictionary<string,BoundaryProfile>(StringComparer.Ordinal);
            foreach(var definition in workforce.Construction.BoundaryDefinitions)definitions.Add(definition.Id,definition.Profile);
            void SaveProfile(BoundaryCoord edge,CellBoundary boundary)
            {
                if(boundary.Profile.Id==null)
                {
                    if(boundary.Kind==BoundaryKind.Open && boundary.OpeningHeight>0)throw new InvalidOperationException("Persistent apertures require a registered boundary definition.");
                    return;
                }
                if(!definitions.TryGetValue(boundary.Profile.Id,out var registered) ||
                    !(boundary.Kind==BoundaryKind.Open?registered.AsOpening():registered).Equals(boundary.Profile))
                    throw new InvalidOperationException("Unregistered or changed boundary profile: "+boundary.Profile.Id+" at "+edge.X+","+edge.Y);
                if(boundary.Kind==BoundaryKind.Open && registered.Kind==BoundaryKind.ClosedDoor &&
                    (!workforce.Construction.TryReadBoundaryIntegrity(edge,out var integrity) || !integrity.Broken))
                    throw new InvalidOperationException("A destroyed doorway is missing its restoration intent.");
                profiles.Add(new SavedBoundaryProfile{x=edge.X,y=edge.Y,axis=(int)edge.Axis,definition=registered.Id});
            }
            for (int i = 0; i < data.vertical.Length; i++)
            {
                var edge = new BoundaryCoord(i % (grid.Width + 1), i / (grid.Width + 1), BoundaryAxis.Vertical);
                var boundary = grid.GetBoundary(edge);
                data.vertical[i] = (int)boundary.Kind;
                SaveProfile(edge,boundary);
                if (boundary.RequiredAccess != 0 || boundary.Admission.Mode != DoorAdmissionMode.Everyone || boundary.ConnectsServices)
                    restrictions.Add(new SavedDoorAccess { x = edge.X, y = edge.Y, requiredAccess = boundary.RequiredAccess,
                        admissionMode = (int)boundary.Admission.Mode, allowedResidents = new List<string>(boundary.Admission.ResidentIds).ToArray(), connectsServices = boundary.ConnectsServices });
            }
            data.doorAccess = restrictions.ToArray();
            for (int i = 0; i < data.horizontal.Length; i++)
            {
                var edge=new BoundaryCoord(i%grid.Width,i/grid.Width,BoundaryAxis.Horizontal);
                var boundary=grid.GetBoundary(edge);data.horizontal[i]=(int)boundary.Kind;SaveProfile(edge,boundary);
            }
            data.boundaryProfiles=profiles.ToArray();
            var placements = new List<SavedPlacement>();
            foreach (var item in grid.Placements)
            {
                var shape = item.Footprint; var offsets = new SavedCell[shape.Count];
                for (int i = 0; i < offsets.Length; i++) offsets[i] = new SavedCell(shape.GetOffset(i));
                placements.Add(new SavedPlacement { id = item.Id, origin = new SavedCell(item.Origin), offsets = offsets,
                    layer = (int)shape.Layer, support = (int)shape.Support, providesSupport = shape.ProvidesSupport, blocksMovement = shape.BlocksMovement });
            }
            data.placements = placements.ToArray();
            var links = new List<SavedLink>();
            foreach (var item in space.Navigation.Links) links.Add(new SavedLink { id = item.Id, from = new SavedCell(item.From), to = new SavedCell(item.To),
                kind = (int)item.Kind, cost = item.Cost, openingWidth = item.OpeningWidth, installedItem = item.InstalledItem, requiredAccess = item.RequiredAccess, bidirectional = item.Bidirectional });
            data.links = links.ToArray();
            var gases = new List<SavedGasDefinition>();
            foreach (var item in space.Environment.GasDefinitions)
            {
                var c = item.Combustion;
                var ct = item.Contact;
                var cd = item.Condensation;
                gases.Add(new SavedGasDefinition
                {
                    channel = item.Channel, diffusion = item.Diffusion, decay = 0, halfLifeSeconds = item.HalfLifeSeconds,
                    airQualityPenalty = item.AirQualityPenalty, displayName = item.Descriptor.Name,
                    overlayRgb = new[] { (int)item.Descriptor.OverlayColor.Value.r, item.Descriptor.OverlayColor.Value.g, item.Descriptor.OverlayColor.Value.b },
                    lowerExplosiveLimit = c.LowerExplosiveLimit,
                    blastDamagePerConcentration = c.BlastDamagePerConcentration,
                    burnSeconds = c.BurnSeconds,
                    burnPotency = c.BurnPotency,
                    boundaryDamagePerConcentration = c.BoundaryDamagePerConcentration,
                    impulseStrength = c.ImpulseStrength,
                    heatPerConcentration = c.HeatPerConcentration,
                    smokeChannel = c.SmokeChannel,
                    smokePerConcentration = c.SmokePerConcentration,
                    secondaryFireExposure = c.SecondaryFireExposure,
                    contactStatusId = ct.ContactStatusId,
                    contactThreshold = ct.ThresholdConcentration,
                    contactRatePerSecond = ct.RatePerSecond,
                    contactMaxAmount = ct.MaxAmount,
                    condensationLiquidKind = cd.LiquidKind,
                    condensationBelowTemperature = cd.BelowTemperature,
                    condensationThreshold = cd.ThresholdConcentration,
                    condensationGasPerSecond = cd.CondenseGasPerSecond,
                    condensationLiquidUnitsPerGas = cd.LiquidUnitsPerGas,
                });
            }
            data.gases = gases.ToArray();
            return data;
        }
        // The caller only publishes its newly composed world after every checkpoint section succeeds.
        private static long MaximumFoodLotId(GridWorldSaveData data)
        {
            long maximum = 0;
            void Lots(Inventory.SavedStockLot[] lots)
            { if (lots != null) foreach (var lot in lots) if (lot != null) maximum = Math.Max(maximum, lot.id); }
            void Rows<T>(IEnumerable<T> rows, Func<T, Inventory.SavedStockLot[]> read)
            { if (rows != null) foreach (var row in rows) Lots(read(row)); }
            Rows(data.industry?.facilities, row => row?.food);
            Rows(data.construction?.sites, row => row?.food); Rows(data.construction?.piles, row => row?.food);
            Rows(data.construction?.wildlife, row => row?.food);
            Rows(data.construction?.groundStock, row => row?.food); Rows(data.construction?.workers, row => row?.food);
            Rows(data.shops?.customers, row => row?.boughtFood);
            if (data.shops?.customers != null) foreach (var customer in data.shops.customers) Rows(customer?.basket, row => row?.food);
            Rows(data.shops?.orders, row => row?.food); Rows(data.shops?.residentOrders, row => row?.order?.food);
            Rows(data.shops?.pendingMealDrops, row => row.food);
            Rows(data.defense?.invaders, row => row?.food); Rows(data.defense?.pendingLoot, row => row?.food);
            Lots(data.campaign?.food); Rows(data.campaign?.otherGarrisons, row => row?.food);
            Lots(data.outfitting?.food);
            if (data.trade?.visits != null)
                foreach (var visit in data.trade.visits)
                {
                    Lots(visit?.food);
                    Rows(visit?.capturedCargo, row => row?.food);
                }
            Rows(data.journeyCare?.packs, row => row?.food);
            Rows(data.personalCountedStock,row=>row?.food);
            return maximum;
        }
        public static bool TryRestore(GridWorldSaveData data, EnvironmentModuleFactory[] factories, IReadOnlyList<GasDefinition> sceneGases,
            Func<WorldGridSimulation, Liquids.LiquidSimulation, ResourceSites.ResourceSiteSystem, WorldCheckpoint> compose, out string failure,
            IReadOnlyList<BoundaryProfile> boundaryProfiles=null)
        {
            failure = null;
            try
            {
                Require(data != null && (data.version == CurrentVersion || data.version == 125),
                    "Unsupported or missing grid save version. Expected version " + CurrentVersion + " or 125.");
                Require(data.width > 0 && data.height > 0 && data.cells != null && data.cells.LongLength == (long)data.width * data.height, "Invalid grid dimensions.");
                Require(data.vertical != null && data.vertical.LongLength == ((long)data.width + 1) * data.height
                    && data.horizontal != null && data.horizontal.LongLength == (long)data.width * (data.height + 1L), "Boundary dimensions differ.");
                Require(data.placements != null && data.links != null && data.gases != null, "Missing world records.");
                var cells = new CellData[data.cells.Length];
                for (int i = 0; i < cells.Length; i++)
                {
                    int value = data.cells[i];
                    int allowedBits = data.version >= 93 ? 0x3ffff : data.version >= 92 ? 0x1ffff : 0xffff;
                    Require(value >= 0 && (value & ~allowedBits) == 0, "Invalid cell encoding.");
                    int terrain = value & 255, area = (value >> 8) & 255;
                    bool isExcavated = (value & (1 << 16)) != 0;
                    Require(!isExcavated || terrain == (int)TerrainKind.Ground && area == (int)CellArea.Interior,
                        "Excavated cell must be open ground.");
                    Require(terrain <= (int)TerrainKind.DeepWater && area <= (int)CellArea.Blocked, "Unknown cell kind.");
                    bool natural = (value & (1 << 17)) != 0;
                    Require(!natural || terrain == (int)TerrainKind.Ground, "Natural terrain requires solid ground geometry.");
                    cells[i] = new CellData((TerrainKind)terrain, (CellArea)area, isExcavated, natural);
                }
                var edges = new BoundaryEdit[checked(data.vertical.Length + data.horizontal.Length)];
                DecodeEdges(data.vertical, data.width + 1, BoundaryAxis.Vertical, 0);
                DecodeEdges(data.horizontal, data.width, BoundaryAxis.Horizontal, data.vertical.Length);
                if (data.version >= 6)
                {
                    Require(data.doorAccess != null, "Missing door access records.");
                    var doorEdges = new HashSet<int>();
                    foreach (var door in data.doorAccess)
                    {
                        Require(door != null && door.x >= 0 && door.x <= data.width && door.y >= 0 && door.y < data.height
                            && door.requiredAccess >= 0 && door.requiredAccess <= uint.MaxValue
                            && (data.version >= 101 || door.requiredAccess > 0), "Invalid door access record.");
                        int index = door.y * (data.width + 1) + door.x;
                        var edit = edges[index];
                        Require(edit.Value.Kind == BoundaryKind.ClosedDoor || edit.Value.Kind == BoundaryKind.OpenDoor, "Door metadata requires a door boundary.");
                        Require(doorEdges.Add(index), "Duplicate door access record.");
                        var admission = data.version >= 101 ? new DoorAdmission((DoorAdmissionMode)door.admissionMode, door.allowedResidents) : DoorAdmission.Everyone;
                        edges[index] = new BoundaryEdit(edit.Edge, new CellBoundary(edit.Value.Kind, (uint)door.requiredAccess, admission, door.connectsServices));
                    }
                }
                Require(data.boundaryProfiles!=null,"Missing boundary profile records.");
                var registeredProfiles=new Dictionary<string,BoundaryProfile>(StringComparer.Ordinal);
                if(boundaryProfiles!=null)foreach(var profile in boundaryProfiles)registeredProfiles.Add(profile.Id,profile);
                var profileEdges=new HashSet<int>();
                var destroyedDoorways=new HashSet<(int x,int y,int axis,string definition)>();
                if(data.construction?.boundaryIntegrity!=null)
                    foreach(var damaged in data.construction.boundaryIntegrity)
                        if(damaged!=null && damaged.broken)destroyedDoorways.Add((damaged.x,damaged.y,damaged.axis,damaged.definition));
                foreach(var row in data.boundaryProfiles)
                {
                    Require(row!=null && row.axis>=0 && row.axis<=1 && row.definition!=null,"Invalid saved boundary profile.");
                    bool vertical=row.axis==(int)BoundaryAxis.Vertical;
                    bool inside=vertical?row.x>=0 && row.x<=data.width && row.y>=0 && row.y<data.height:
                        row.x>=0 && row.x<data.width && row.y>=0 && row.y<=data.height;
                    int index=vertical?row.y*(data.width+1)+row.x:data.vertical.Length+row.y*data.width+row.x;
                    Require(inside && profileEdges.Add(index),"Invalid or duplicate boundary profile position.");
                    Require(registeredProfiles.TryGetValue(row.definition,out var profile),"Unknown saved boundary profile: "+row.definition);
                    var edit=edges[index];
                    if(edit.Value.Kind==BoundaryKind.Open)
                    {
                        Require(profile.Kind==BoundaryKind.ClosedDoor && destroyedDoorways.Contains((row.x,row.y,row.axis,row.definition)),
                            "Destroyed doorway lacks its restoration intent.");
                        profile=profile.AsOpening();
                    }
                    Require(edit.Value.ConnectsServices==profile.ConnectsServices,"Boundary service metadata differs from its profile.");
                    edges[index]=new BoundaryEdit(edit.Edge,edit.Value.WithProfile(profile));
                }
                var placements = new List<PlacementRequest>(data.placements.Length); var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var item in data.placements)
                {
                    Require(item != null && !string.IsNullOrWhiteSpace(item.id) && ids.Add(item.id) && item.offsets != null, "Invalid or duplicate placement.");
                    Require(item.layer >= 0 && item.layer <= (int)OccupancyLayer.Utility && item.support >= 0 && item.support <= 7, "Invalid placement rules.");
                    var offsets = new CellCoord[item.offsets.Length]; for (int i = 0; i < offsets.Length; i++) offsets[i] = item.offsets[i].Coordinate;
                    placements.Add(new PlacementRequest(item.id, item.origin.Coordinate, new Footprint(offsets, (OccupancyLayer)item.layer,
                        (SupportRequirement)item.support, item.providesSupport, item.blocksMovement)));
                }
                var gases = new List<GasDefinition>();
                foreach (var gas in data.gases)
                {
                    Require(gas != null, "Missing gas definition.");
                    UnityEngine.Color32? color = null;
                    if (gas.overlayRgb != null)
                    {
                        Require(gas.overlayRgb.Length == 3 && Array.TrueForAll(gas.overlayRgb, c => c >= 0 && c <= 255), "Invalid gas display color.");
                        color = new UnityEngine.Color32((byte)gas.overlayRgb[0], (byte)gas.overlayRgb[1], (byte)gas.overlayRgb[2], 255);
                    }
                    // Version 1 predates half-life. Its retired decay field never overrides the current rule.
                    float halfLife = data.version == 1 ? GasDefinition.DefaultHalfLifeSeconds : gas.halfLifeSeconds;
                    var combustion = gas.lowerExplosiveLimit > 0f
                        ? new GasCombustionDefinition(gas.lowerExplosiveLimit, gas.blastDamagePerConcentration, gas.burnSeconds,
                            gas.burnPotency, gas.boundaryDamagePerConcentration, gas.impulseStrength, gas.heatPerConcentration,
                            gas.smokeChannel, gas.smokePerConcentration, gas.secondaryFireExposure)
                        : GasCombustionDefinition.None;
                    var contact = !string.IsNullOrWhiteSpace(gas.contactStatusId) && gas.contactThreshold > 0f && gas.contactRatePerSecond > 0f && gas.contactMaxAmount > 0f
                        ? new GasContactDefinition(gas.contactStatusId, gas.contactThreshold, gas.contactRatePerSecond, gas.contactMaxAmount)
                        : GasContactDefinition.None;
                    var condensation = !string.IsNullOrWhiteSpace(gas.condensationLiquidKind) && gas.condensationThreshold > 0f && gas.condensationGasPerSecond > 0f && gas.condensationLiquidUnitsPerGas > 0f
                        ? new GasCondensationDefinition(gas.condensationBelowTemperature, gas.condensationLiquidKind,
                            gas.condensationThreshold, gas.condensationGasPerSecond, gas.condensationLiquidUnitsPerGas)
                        : GasCondensationDefinition.None;
                    gases.Add(new GasDefinition(gas.channel, gas.diffusion, gas.airQualityPenalty, gas.displayName, color, halfLife, combustion, contact, condensation));
                }
                Liquids.LiquidSimulation restoredLiquid = null;
                ResourceSites.ResourceSiteSystem restoredSites = null;
                var restoredFactories = new List<EnvironmentModuleFactory>(factories ?? Array.Empty<EnvironmentModuleFactory>());
                if (data.naturalEnvironment?.HasPayload == true)
                {
                    Require(data.version >= 93, "Natural environment requires save version 93.");
                    var definition = data.naturalEnvironment.ReadLiquidDefinition();
                    restoredFactories.Add(context => restoredLiquid = new Liquids.LiquidSimulation(context.Grid, definition));
                }
                var core = WorldGridSimulation.FromCheckpoint(data.width, data.height, cells, edges, placements, gases,
                    data.environment, restoredFactories, sceneGases);
                if (data.naturalEnvironment?.HasPayload == true)
                    restoredSites = ResourceSites.ResourceSiteSystem.FromCheckpoint(data.naturalEnvironment.resources, core.Grid.Contains);
                foreach (var item in data.links)
                {
                    Require(item != null && item.requiredAccess >= 0 && item.requiredAccess <= uint.MaxValue, "Invalid traversal record.");
                    var link = new TraversalLink(item.id, item.from.Coordinate, item.to.Coordinate, (TraversalKind)item.kind, item.cost, item.bidirectional, (uint)item.requiredAccess, item.openingWidth, string.IsNullOrEmpty(item.installedItem) ? null : item.installedItem);
                    Require(core.TryAddTraversalLink(link, out var error), "Invalid traversal link: " + error);
                }
                var candidate = compose(core, restoredLiquid, restoredSites);
                if (data.hasRunes)
                {
                    Require(data.version >= 126 && data.runes != null && candidate.runes != null,
                        "Missing rune workshop configuration or invalid rune checkpoint.");
                }
                if (data.naturalEnvironment?.HasPayload == true)
                {
                    Require(data.version >= 94 || !data.naturalEnvironment.hasPrecipitation, "Precipitation requires save version 94.");
                    var precipitation = data.naturalEnvironment.RestorePrecipitation(core.Grid, restoredLiquid);
                    if (precipitation != null)
                    {
                        Require(candidate.restorePrecipitation != null, "Missing surface precipitation binding.");
                        candidate.restorePrecipitation(precipitation);
                        candidate.surfacePrecipitation = precipitation;
                    }
                }
                if (data.version >= 90)
                {
                    Require(data.calendar != null, "Missing calendar checkpoint.");
                    Require(candidate.calendar != null, "Missing calendar owner.");
                    candidate.calendar.Restore(data.calendar);
                    if (data.version >= 91 && data.weather?.enabled == true)
                    {
                        Require(data.calendar.enabled && candidate.restoreWeather != null, "Weather requires calendar and composition binding.");
                        candidate.restoreWeather(data.weather.Restore());
                    }
                }
                candidate.reserveFoodIds(MaximumFoodLotId(data));
                Action finishPractice = null;
                if (data.version >= 29)
                {
                    Require(data.construction?.workers != null, "Missing worker records.");
                    var legacy = data.version == 29 ? new List<SavedActorPractice>() : null;
                    foreach (var worker in data.construction.workers)
                    {
                        Require(worker != null, "Missing worker record.");
                        if (legacy == null)
                            Require(worker.proficiencies == null || worker.proficiencies.Length == 0, "Unexpected duplicate worker proficiency authority.");
                        else
                        {
                            Require(worker.proficiencies != null, "Missing worker proficiency records for " + worker.id);
                            if (worker.proficiencies.Length != 0)
                                legacy.Add(new SavedActorPractice { actorId = worker.id, proficiencies = worker.proficiencies });
                        }
                    }
                    finishPractice = candidate.actors.PreparePracticeRestore(legacy?.ToArray() ?? data.actorPractice);
                }
                if (data.version >= 3)
                {
                    Require(data.industry != null, "Missing facility records.");
                    candidate.restoreClock(data.industry.remainder);
                    candidate.facilities.Restore(data.industry, core.Grid, data.version);
                    candidate.research.RestoreMaterialRequests(data.research);
                    if (candidate.liquids != null)
                        foreach (var material in candidate.liquids.Definition.Materials)
                        {
                            bool registered = false;
                            foreach (string item in candidate.facilities.Facilities.ItemIds)
                                if (item == material.FluidKind) { registered = true; break; }
                            Require(registered && candidate.facilities.Facilities.AcceptsCountedItem(material.FluidKind),
                                "Saved liquid requires a registered counted item: " + material.FluidKind);
                        }
                    Require(string.IsNullOrEmpty(data.naturalEnvironment?.naturalDrinkingWater) ==
                        string.IsNullOrEmpty(data.naturalEnvironment?.naturalDrinkingFluid), "Incomplete saved natural intake relationship.");
                    if (!string.IsNullOrEmpty(data.naturalEnvironment?.naturalDrinkingWater))
                    {
                        Require(data.version >= 94 && candidate.restoreNaturalIntake != null, "Missing natural intake binding or incompatible save version.");
                        candidate.restoreNaturalIntake(data.naturalEnvironment.naturalDrinkingWater, data.naturalEnvironment.naturalDrinkingFluid);
                        candidate.naturalDrinkingWater = data.naturalEnvironment.naturalDrinkingWater;
                        candidate.naturalDrinkingFluid = data.naturalEnvironment.naturalDrinkingFluid;
                    }
                    if (data.version >= 88)
                    {
                        Require(data.defense != null, "Missing defense records.");
                        candidate.defense.RestoreTuningProtection(data.defense, data.version);
                    }
                }
                if (data.version >= 4)
                {
                    Require(data.construction != null, "Missing construction records.");
                    candidate.workforce.Restore(data.construction, core.Grid, data.version);
                }
                if (data.version >= 80)
                {
                    candidate.fire.Restore(candidate.RestoreFireTargets(data));
                    candidate.fireWork.Restore(data.fireDuties);
                }
                if (data.version >= 13)
                {
                    Require(data.otherActors != null, "Missing non-worker actor records.");
                    foreach (var row in data.otherActors)
                        Require(row != null && core.Grid.Contains(row.cell.Coordinate) && candidate.actors.TryRestore(row.id, row.cell.Coordinate, row.body, data.version, out _),
                            "Invalid or duplicate non-worker actor: " + row?.id);
                }
                if (data.version >= 57)
                {
                    Require(data.fortBodies != null, "Missing off-site characters.");
                    foreach (var row in data.fortBodies)
                        Require(row?.body != null && candidate.actors.TryRegisterRemote(row.id, row.body, data.version),
                            "Invalid or duplicate off-site character: " + row?.id);
                }
                if (data.version >= 26) candidate.admissions.ExpectBodies(data.visitingBodies);
                if (data.version >= 7)
                {
                    Require(data.residents != null, "Missing resident routine records.");
                    foreach (var fact in data.residents.facts ?? Array.Empty<SavedResidentFact>())
                        if (!string.IsNullOrEmpty(fact?.site))
                        {
                            bool knownCell = false;
                            foreach (var fort in candidate.expeditions.Map.Forts)
                                if (fact.site == fort.Id && (uint)fact.x < fort.Layout.Width && (uint)fact.y < fort.Layout.Height)
                                { knownCell = true; break; }
                            if (!knownCell && data.version >= 64)
                                knownCell = candidate.battlefields.IsSavedLocationValid(data.battlefields, fact.site, new CellCoord(fact.x, fact.y));
                            Require(knownCell, "Unknown journal site or cell: " + fact.site);
                        }
                    candidate.residents.Restore(data.residents, data.version);
                    if(data.construction?.workers!=null)foreach(var worker in data.construction.workers)
                        if(worker.capturedAway)
                        {
                            Require(candidate.workforce.Construction.Workforce.RestoreHostileCaptiveAway(worker.id),"Invalid captured resident body ownership.");
                            Require(candidate.residents.SetCapturedResidentAway(worker.id,restoring:true),"Invalid captured resident routine ownership.");
                        }
                }
                candidate.facilities.ValidatePersonalAttachments();
                if (data.version >= 27 && data.receptionOpen) Require(core.Grid.Contains(data.entrance.Coordinate), "Reception entrance is outside the world.");
                candidate.admissions.RestoreMembership(data, candidate.skillRegistered);
                if (data.version >= 14) candidate.defense.Restore(data.defense, data.version);
                if (data.version >= 18)
                {
                    Require(data.shops != null, "Missing shop checkpoint.");
                    if (candidate.defense.Defense.RaidInProgress)
                        Require(data.shops.closed, "Shops must be closed during a raid.");
                    Require(data.shops.customers != null && DefenseSystem.CanShareSettlement(candidate.defense.Defense.HasHostilePresence,
                        data.shops.customers.Length > 0, data.shops.closed), "Customers must be evacuating while raiders occupy the settlement.");
                    candidate.shops.Restore(data.shops, data.version, candidate.residents.CancelRestoredResidentMeal);
                }
                else if (candidate.defense.Defense.HasHostilePresence) candidate.shops.Shops.BeginEvacuation();
                if (data.version >= 54)
                    candidate.caravans.Restore(data.trade, core.Grid.Contains, item =>
                    {
                        var facilities = candidate.facilities.Facilities;
                        if (!facilities.AcceptsCountedItem(item)) return false;
                        foreach (var id in facilities.ItemIds) if (id == item) return true;
                        return false;
                    });
                if (data.version >= 52) candidate.research.Restore(data.research, data.residents?.actors, candidate.shops.HasStaffAssignment);
                if (data.version >= 78) candidate.cultivation.Restore(data.cultivation, data.residents?.actors,
                    id => candidate.shops.HasStaffAssignment(id) || candidate.research.HoldsAssignment(id, null));
                if (data.version >= 41) candidate.validateAssignments(data.residents?.actors);
                if (data.version >= 27 && data.version < 71) candidate.RestoreEquipment(data.equipment);
                finishPractice?.Invoke();
                if (data.version >= 55) candidate.expeditions.Restore(data.campaign, data.version, data.travel);
                else candidate.expeditions.RestoreLegacy();
                if (candidate.expeditions.Map.Region != null) foreach (var site in candidate.expeditions.Map.Region.Sites)
                    Require(site.OwnerFactionId == null || candidate.travel.Parties.HasFaction(site.OwnerFactionId), "Unknown saved site owner: " + site.Id);
                candidate.patronTravel.Restore(data.patronTraffic, data.version < 69);
                if(data.version>=84) {
                    Require(data.hasStrategicCampaign==(candidate.strategicCampaign!=null), "Campaign definition/save binding differs.");
                    if(data.hasStrategicCampaign)
                    {
                        Require(data.strategicCampaign!=null,"Missing campaign state.");
                        candidate.strategicCampaign.Restore(data.strategicCampaign);
                        var accepted=new Dictionary<string,long>(StringComparer.Ordinal);
                        foreach(var source in data.strategicCampaign.sources)
                            if(source.sequence>0)accepted.Add(source.source,source.sequence);
                        foreach(var receipt in data.defense.raidReceipts)
                        {
                            Require(accepted.TryGetValue(receipt.source,out long sequence)&&sequence==receipt.sequence,
                                "Campaign issue sequence disagrees with its accepted raid receipt.");
                            accepted.Remove(receipt.source);
                        }
                        Require(accepted.Count==0,"Campaign issue has no accepted raid receipt.");
                        if (data.strategicCampaign.autonomyVersion == 1)
                        {
                            var autonomy = data.strategicCampaign.autonomy;
                            Require(autonomy.completedVisits <= candidate.patronTravel.CompletedTrips, "Campaign has unrecorded visitor returns.");
                            foreach (var mission in autonomy.sites)
                            {
                                if (mission.planId == 0) continue;
                                Require(Array.Exists(data.defense.raidReceipts, receipt => receipt.source == mission.source &&
                                    receipt.planId == mission.planId && receipt.count == mission.strength),
                                    "Campaign mission has no matching accepted receipt.");
                            }
                        }
                    }
                    else if(data.strategicCampaign!=null)
                        Require(!data.strategicCampaign.completed&&!data.strategicCampaign.acknowledged&&data.strategicCampaign.completedAt==0&&
                            data.strategicCampaign.now==0&&(data.strategicCampaign.sources==null||data.strategicCampaign.sources.Length==0)&&
                            data.strategicCampaign.autonomyVersion==0&&!(data.strategicCampaign.autonomy?.sites?.Length>0)&&
                            !data.strategicCampaign.hasRaidPacing&&(data.strategicCampaign.raidPacing==null||
                            data.strategicCampaign.raidPacing.recoveryUntil==0&&data.strategicCampaign.raidPacing.nextRecoveryAt==0),"Unexpected campaign state without its presence marker.");
                }
                if (data.version >= 64)
                {
                    candidate.defense.ValidateTravelAfterRestore();
                    candidate.caravans.ValidateTravelAfterRestore();
                    candidate.battlefields.Restore(data.battlefields);
                    candidate.encounters.Restore(data.encounters, candidate.expeditions.Map.Region);
                    candidate.battlefields.ValidateOperationOwnership(candidate.encounters.Encounters.OwnsOperation);
                    if (candidate.caravans.Market.TryReadFieldTrade(out var fieldTrade))
                        Require(candidate.encounters.Encounters.OwnsOperation(fieldTrade.Operation), "Field trade has no encounter owner.");
                    var travelling = new List<Travel.TravelPartyView>();
                    candidate.travel.Parties.CollectParties(travelling);
                    if (data.version >= 65) candidate.journeyPopulation.Restore(data.journeyPopulation, candidate.skillRegistered);
                    else candidate.journeyPopulation.RestoreLegacyBackgrounds();
                    foreach (var party in travelling)
                    {
                        if(candidate.journeyPopulation.OwnsCapturedReturn(party.Id))
                            Require(candidate.expeditions.Map.Region!=null && party.Origin==candidate.expeditions.Map.Region.Home && party.Destination!=party.Origin &&
                                candidate.expeditions.Map.Region.Sites.Any(site=>site.Cell==party.Destination),
                                "Local captive carrier has no actual return destination: "+party.Id);
                        int owners = (candidate.expeditions.OwnsParty(party.Id) ? 1 : 0) + (candidate.defense.OwnsParty(party.Id) ? 1 : 0) + (candidate.caravans.OwnsParty(party.Id) ? 1 : 0) + (candidate.patronTravel.OwnsParty(party.Id) ? 1 : 0) + (candidate.journeyPopulation.OwnsCapturedReturn(party.Id) ? 1 : 0);
                        Require(owners == 1 || owners == 0 && party.CaptureSite != null && !party.Definition.PlayerControlled,
                            "Travel party has no single mission owner: " + party.Id);
                        if (party.CaptureSite != null)
                            Require(party.CaptureSite==WorldSites.Local && AllCapturedResidents(party.Members,candidate.workforce.Construction.Workforce) || candidate.battlefields.HasVisitedSite(party.CaptureSite) || candidate.expeditions.HasRecordedGarrison(party.CaptureSite),
                                "Captive has no recorded field battle or fortress garrison: " + party.Id);
                    }
                    candidate.journeyPopulation.BindRestored();
                    if(data.construction?.workers!=null)foreach(var worker in data.construction.workers)
                        if(worker.capturedAway)
                        {
                            var ownerParties=new List<Travel.TravelPartyView>();candidate.travel.Parties.CollectParties(ownerParties);
                            Require(ownerParties.Any(party=>party.IsCaptive && party.Members.Contains(worker.id)),"Captured resident has no actual captive journey: "+worker.id);
                        }
                    candidate.patronCharacters.BindWaitingAfterRestore(candidate.patronTravel);
                }
                if (data.version >= 67)
                {
                    Require(data.outfitting != null && (string.IsNullOrEmpty(data.outfitting.fort) || core.Grid.Contains(new CellCoord(data.outfitting.x, data.outfitting.y))), "Invalid outfitting rally cell.");
                    candidate.outfitting.Restore(data.outfitting);
                    candidate.journeyCare.Restore(data.journeyCare);
                }
                var returningPatrons = new List<PatronJourneys.PatronTripView>();
                candidate.patronTravel.CollectTrips(returningPatrons);
                foreach (var trip in returningPatrons)
                {
                    foreach (var route in candidate.patronTravel.Routes)
                    {
                        if (route.Id != trip.RouteId) continue;
                        foreach (var member in trip.Members)
                            if (candidate.patronCharacters.IsBooked(member) && !candidate.patronCharacters.IsResident(member))
                                candidate.journeyCare.RestoreUnassistedVisitorPack(member, route.PartyDefinition);
                        break;
                    }
                }
                if (data.version >= 62)
                {
                    candidate.information.Restore(data.information, candidate.expeditions.Map.Region);
                    SavedResident.ValidateStationAssignments(candidate.information.AssignedResidents, data.residents?.actors,
                        ResidentWorkKinds.Intelligence, id => candidate.shops.HasStaffAssignment(id) || candidate.cultivation.HoldsAssignment(id, null));
                }
                else candidate.information.RestoreLegacy(candidate.expeditions.Map.Region);
                candidate.admissions.ValidateReturningGuards((id, fort, escort) => candidate.actors.TryFindRemote(id, out _) &&
                    candidate.expeditions.Map.HasGuard(fort, id) && candidate.expeditions.Map.IsAccompanying(fort, escort));
                Require(candidate.admissions.FinishRestore(), "A visiting character is missing its active role.");
                if (data.version >= 71)
                {
                    Require(data.itemInstances != null && data.loadout != null, "Missing physical equipment records.");
                    var personal = new HashSet<string>(StringComparer.Ordinal);
                    if (data.version >= 86)
                    {
                        Require(data.equipmentCapacities != null, "Missing personal equipment capacities.");
                        Require(data.personalCountedStock!=null,"Missing personal counted inventory records.");
                        var workerBags=new HashSet<string>(StringComparer.Ordinal);
                        foreach(var worker in data.construction.workers)workerBags.Add(worker.id);
                        var countedBags=new Dictionary<string,SavedPersonalCountedStock>(StringComparer.Ordinal);
                        foreach(var row in data.personalCountedStock)
                            Require(row!=null&&!string.IsNullOrWhiteSpace(row.actor)&&row.stock!=null&&row.food!=null&&!workerBags.Contains(row.actor)&&countedBags.TryAdd(row.actor,row),"Invalid or multiply owned personal counted stock.");
                        foreach (var row in data.equipmentCapacities)
                        {
                            Require(row != null && !string.IsNullOrEmpty(row.actor) && row.capacity > 0 && candidate.actors.HasIdentity(row.actor), "Invalid personal equipment capacity.");
                            string key = Inventory.IndividualContainerKey.Character(row.actor);
                            Require(personal.Add(key), "Duplicate personal equipment capacity.");
                            if(workerBags.Contains(row.actor))candidate.ensurePossessions(row.actor,row.capacity);
                            else
                            {
                                Require(countedBags.Remove(row.actor,out var stock),"Missing personal counted inventory owner.");
                                var contents=new Inventory.InventoryStack[stock.stock.Length];
                                for(int i=0;i<contents.Length;i++){var entry=stock.stock[i];Require(entry!=null,"Missing personal counted stack.");contents[i]=new(entry.item,entry.units);}
                                Require(candidate.restorePersonalPossessions!=null,"Missing personal counted restoration owner.");
                                candidate.restorePersonalPossessions(row.actor,row.capacity,contents,stock.food);
                            }
                            Require(candidate.individualItems.TryReadCapacity(key, out int actual) && actual == row.capacity, "Conflicting personal equipment capacity.");
                        }
                        Require(countedBags.Count==0,"Personal counted stock has no capacity/identity owner.");
                    }
                    void EnsurePersonal(string container)
                    {
                        if (!Inventory.IndividualContainerKey.TryReadCharacter(container, out var actor)) return;
                        if (data.version >= 86) { Require(personal.Contains(container), "Missing item owner's equipment capacity."); return; }
                        candidate.ensurePossessions(actor, 8); personal.Add(container);
                    }
                    foreach (var row in data.itemInstances)
                    {
                        Require(row != null, "Missing physical item record."); EnsurePersonal(row.container); EnsurePersonal(row.destination);
                        if (Inventory.ItemInstances.TryReadLooseLocation(row.container, out var site, out int x, out int y)) {
                            var cell = new CellCoord(x,y); bool valid = site == WorldSites.Local && core.Grid.Contains(cell);
                            foreach (var fort in candidate.expeditions.Map.Forts) if (fort.Id == site && (uint)x < fort.Layout.Width && (uint)y < fort.Layout.Height) valid = true;
                            if (!valid) valid = candidate.battlefields.IsSavedLocationValid(data.battlefields, site, cell);
                            Require(valid, "Unknown dropped weapon location: " + site);
                        }
                    }
                    candidate.individualItems.Restore(data.itemInstances, personal.Contains);
                    candidate.workforce.Construction.Workforce.RestoreIndividualHauls(data.itemInstances);
                    candidate.shops.VerifyRestoredIndividualMerchandise();
                    candidate.facilities.RestoreItemServiceClaims();
                    candidate.facilities.ValidateItemServiceClaims(data.itemInstances);
                    if(data.version>=75)Require(data.loadout.policies!=null && data.loadout.returns!=null,"Missing equipment policy/return records.");
                    candidate.equipmentRuntime.Restore(data.loadout, data.version <= 71);
                }
                Require(data.siegeWorks != null, "Missing siege construction records.");
                if (candidate.restoreSiege != null) candidate.restoreSiege(data.siegeWorks);
                else Require(data.siegeWorks.Length == 0, "Siege construction is not configured.");
                // Individual organ claims refer to the real restored item identities and containers.
                if (data.version >= 31) candidate.medical.Restore(data.medical, data.version);
                candidate.expeditions.FinishRecruitmentRestore();
                foreach (var remote in candidate.actors.RemoteMembers)
                    Require(candidate.expeditions.Map.HasGuard(remote.Id) || candidate.journeyPopulation.Contains(remote.Id) || candidate.patronTravel.OwnsWaitingCharacter(remote.Id), "Off-site character has no owning mission: " + remote.Id);
                if (data.version < 50) candidate.residents.FinishLegacyAutonomyRestore();
                if(data.version>=73) candidate.directedOrders.Restore(data.directedOrders);
                if (data.version >= 88 && data.quests != null) candidate.quests?.Restore(data.quests);
                if (data.version >= 89 && data.customs != null) candidate.customs?.Restore(data.customs);
                if (candidate.liquids != null) candidate.facilities.RefreshImmersion();
                if (data.version >= 102)
                {
                    Require(data.hasExploration == (candidate.exploration != null), "Exploration configuration does not match checkpoint.");
                    if (data.hasExploration)
                        Require(candidate.exploration.TryRestore(data.exploration, id => candidate.residents.Residents.TryRead(id, out _), out var explorationFailure,
                            id => candidate.facilities.Facilities.Definitions.Any(definition => definition.Id == id),
                            kind => candidate.liquids != null && candidate.liquids.TryReadMaterial(kind, out _)), explorationFailure);
                }
                else candidate.exploration?.RevealLegacyWorld();
                // Attach circuits last. Restoring a downed body can raise a collapse notification.
                if (data.hasRunes) candidate.runes.Restore(data.runes);
                return true;
                void DecodeEdges(int[] kinds, int stride, BoundaryAxis axis, int offset)
                {
                    for (int i = 0; i < kinds.Length; i++)
                    {
                        Require(kinds[i] >= 0 && kinds[i] <= (int)BoundaryKind.Roof, "Unknown boundary kind.");
                        edges[offset + i] = new BoundaryEdit(new BoundaryCoord(i % stride, i / stride, axis), new CellBoundary((BoundaryKind)kinds[i]));
                    }
                }
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is OverflowException)
            { failure = ex.Message; return false; }
        }
        private void RestoreEquipment(SavedEquipment[] records)
        {
            if (records == null) throw new ArgumentException("Missing character equipment inventory.");
            foreach (var row in records)
            {
                if (row == null || string.IsNullOrWhiteSpace(row.character) || row.items == null || row.items.Length == 0)
                    throw new ArgumentException("Missing equipment holder or items.");
                if (!actors.ReceiveEquipment(row.character, row.items)) throw new ArgumentException("Invalid equipment or holder: " + row.character);
            }
        }

        private static void Require(bool condition, string message) { if (!condition) throw new ArgumentException(message); }
    }
}

