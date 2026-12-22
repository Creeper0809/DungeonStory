using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Persistence
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    [Serializable] public sealed class SavedPlacement
    {
        public string id;
        public SavedCell origin;
        public SavedCell[] offsets;
        public int layer, support;
        public bool providesSupport, blocksMovement;
    }
    [Serializable] public sealed class SavedLink
    {
        public string id;
        public SavedCell from, to;
        public int kind, cost, openingWidth;
        public string installedItem;
        public bool bidirectional;
        public long requiredAccess;
    }
    [Serializable] public sealed class SavedDoorAccess
    {
        public bool connectsServices;
        public int x, y;
        public long requiredAccess;
        public int admissionMode;
        public string[] allowedResidents;
    }
    [Serializable] public sealed class SavedBoundaryProfile
    {
        public int x,y,axis;
        public string definition;
    }
    [Serializable] public sealed class SavedGasDefinition
    {
        public string channel;
        public float diffusion, decay, airQualityPenalty, halfLifeSeconds;
        public string displayName;
        public int[] overlayRgb;
        public float lowerExplosiveLimit, blastDamagePerConcentration, burnSeconds, burnPotency;
        public float boundaryDamagePerConcentration, impulseStrength, heatPerConcentration;
        public string smokeChannel;
        public float smokePerConcentration, secondaryFireExposure;
        public string contactStatusId;
        public float contactThreshold, contactRatePerSecond, contactMaxAmount;
        public string condensationLiquidKind;
        public float condensationBelowTemperature, condensationThreshold, condensationGasPerSecond, condensationLiquidUnitsPerGas;
    }
    [Serializable] public sealed class SavedWorldActor
    {
        public string id;
        public SavedCell cell;
        public SavedBody body;
    }
    [Serializable] public sealed class SavedEquipment
    {
        public string character;
        public string[] items;
    }
    [Serializable] public sealed class SavedEquipmentCapacity
    {
        public string actor;
        public int capacity;
    }
    [Serializable] public sealed class SavedPersonalCountedStock
    {
        public string actor;
        public SavedPersonalStack[] stock;
        public Inventory.SavedStockLot[] food;
    }
    [Serializable] public sealed class SavedPersonalStack { public string item;public int units; }
    [Serializable] public sealed class GridWorldSaveData : WorldMembershipSave
    {
        public Construction.SavedSiegeWork[] siegeWorks;
        public string[] trainingDummyIds;
        public bool hasRunes;
        public Runes.RuneWorkshopCheckpoint runes;
        public bool hasExploration;
        public Exploration.ExplorationCheckpoint exploration;
        public SavedNaturalEnvironment naturalEnvironment;
        public Calendar.CalendarCheckpoint calendar;
        public Environment.SavedWeatherProfile weather;
        public Quests.QuestCheckpoint quests;
        public Customs.CustomsCheckpoint customs;
        public bool hasStrategicCampaign;
        public Fire.SavedFire[] fires;
        public Fire.Work.SavedFireDuty[] fireDuties;
        public Intelligence.InformationCheckpoint information;
        public Research.ResearchCheckpoint research;
        public Cultivation.CultivationCheckpoint cultivation;
        public Trade.CaravanCheckpoint trade;
        public Travel.TravelCheckpoint travel;
        public JourneyPopulationCheckpoint journeyPopulation;
        public PatronJourneys.PatronTrafficSave patronTraffic;
        public Expeditions.OutfittingCheckpoint outfitting;
        public JourneyCare.JourneyCareCheckpoint journeyCare;
        public Encounters.EncounterCheckpoint encounters;
        public Battlefields.BattlefieldCheckpoint battlefields;
        public DungeonStory.World.CharacterOrders.DirectedOrdersSave directedOrders;
        public SavedEquipment[] equipment;
        public Inventory.SavedItemInstance[] itemInstances;
        public Equipment.EquipmentCheckpoint loadout;
        public SavedEquipmentCapacity[] equipmentCapacities;
        public SavedPersonalCountedStock[] personalCountedStock;
        public SavedActorPractice[] actorPractice;
        public int width, height;
        public int[] cells, vertical, horizontal;
        public SavedPlacement[] placements;
        public SavedLink[] links;
        public SavedDoorAccess[] doorAccess;
        public SavedBoundaryProfile[] boundaryProfiles;
        public SavedGasDefinition[] gases;
        public EnvironmentCheckpoint[] environment;
        public FacilityCheckpoint industry;
        public ConstructionCheckpoint construction;
        public ResidentCheckpoint residents;
        public DefenseCheckpoint defense;
        public ShopCheckpoint shops;
        // Workers already carry these values in the established construction record.
        public SavedWorldActor[] otherActors;
        public Expeditions.ExpeditionCheckpoint campaign;
        public Campaign.CampaignCheckpoint strategicCampaign;
        public MedicalCheckpoint medical;
    }
}
