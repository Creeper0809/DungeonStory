using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Spatial;
using DungeonStory.World.Runtime;
using DungeonStory.World.Persistence;
using DungeonStory.World.Environment;
using DungeonStory.World.Hauling;
using DungeonStory.World.Inventory;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
namespace DungeonStory.Tests.ResourceSitesContracts
{
    public sealed class FacilityNaturalResourceContractTests
    {
        private readonly List<UnityEngine.Object> assets=new();
        private T Asset<T>() where T:ScriptableObject {var a=ScriptableObject.CreateInstance<T>();assets.Add(a);return a;}
        private static void Configure(UnityEngine.Object asset,Action<SerializedObject> edit)
        {using var s=new SerializedObject(asset);edit(s);s.ApplyModifiedPropertiesWithoutUndo();}
        private WorldItemSO Item(string id)
        {var item=Asset<WorldItemSO>();Configure(item,s=>s.FindProperty("id").stringValue=id);return item;}
        [TearDown] public void Cleanup(){foreach(var a in assets)UnityEngine.Object.DestroyImmediate(a);assets.Clear();}
        private sealed class World:IFacilityWorld
        {
            public double WorkStepRemainder=>0;
            public double SimulatedWorkSeconds=>0;
            public bool CanIntroduceItem(string item,bool individual)=>true;
            public bool HasEnvironmentChannel(string channel)=>true;
            public bool RemoveRegisteredPlacement(string id,out GridChange change,out GridFailure failure){change=default;failure=default;return true;}
            public bool CanPlace(PlacementRequest request,out GridFailure failure, bool allowResourceClearance = false){failure=default;return true;}
            public bool TryPlaceFootprint(PlacementRequest request,out GridChange change,out GridFailure failure, bool allowResourceClearance = false){change=default;failure=default;return true;}
            public void Publish(GridChange change){}
        }
        private sealed class Liquid:ILiquidTransfer,IResourceSourceReceiver
        {
            private static readonly IReadOnlyList<CellCoord> occupied = Array.AsReadOnly(new[] { new CellCoord(0, 0) });
            public IReadOnlyList<CellCoord> OccupiedCells => Units > 0 ? occupied : Array.Empty<CellCoord>();
            public int CellCapacity=100;
            private static readonly IReadOnlyList<LiquidMaterialDefinition> materials = Array.AsReadOnly(new[] { new LiquidMaterialDefinition("water", 1) });
            public IReadOnlyList<LiquidMaterialDefinition> Materials => materials;
            public string FluidAt(CellCoord cell) => UnitsAt(cell)>0 ? "water" : null;
            public bool TryReadMaterial(string fluidKind,out LiquidMaterialDefinition material)
            { material=fluidKind=="water"?materials[0]:null;return material!=null; }
            public bool AcceptsFluid(string fluidKind)=>TryReadMaterial(fluidKind,out _);
            public int CapacityPerCell=>CellCapacity;public long Revision=>0;public long TotalUnits=>Units;
            public int Units=30;public int UnitsAt(CellCoord c)=>c.X==0?Units:0;public float DepthAt(CellCoord c)=>(float)UnitsAt(c)/CapacityPerCell;
            public int DepositCapacity(CellCoord c,string fluidKind)=>AcceptsFluid(fluidKind)?CapacityPerCell-UnitsAt(c):0;
            public bool TryDeposit(CellCoord c,string fluidKind,int units){if(!AcceptsFluid(fluidKind)||c.X!=0||units<=0||units>CapacityPerCell-Units)return false;Units+=units;return true;}
            public bool TryWithdraw(CellCoord c,string expectedFluid,int units,Func<bool> commit){if(FluidAt(c)!=expectedFluid||c.X!=0||units<=0||units>Units||!commit())return false;Units-=units;return true;}
            public bool TryMove(CellCoord a,CellCoord b,int units)=>false;
        }
        private FacilitySimulation Simulation(params WorldItemSO[] additionalItems)
        {
            var simulation = new FacilitySimulation(new World(), _ => false, (_, _, _) => true);
            foreach (var item in assets.OfType<WorldItemSO>().Concat(additionalItems).Distinct())
            {
                var definition = item.Compile(_ => true);
                Assert.That(simulation.TryRegisterItem(item.Id, definition.tags, definition.unitMassGrams, definition.requiresIdentity), Is.True, item.Id);
            }
            return simulation;
        }
        private ContentRelations Relations(WorldItemSO item)=>new(_=>true,(_,_,_)=>{},new HashSet<WorldItemSO>{item},null,null,null,null,null,null,null,null);
        private FacilityBlueprintSO Blueprint(string id,WorldItemSO constructionMaterial,params FacilityFeatureSO[] features)
        {
            var blueprint=Asset<FacilityBlueprintSO>();Configure(blueprint,s=>
            {
                s.FindProperty("id").stringValue=id;
                s.FindProperty("allowsWaterPlacement").boolValue = features.Any(feature => feature is FacilityLiquidTransferSO);
                s.FindProperty("productionStaffing").enumValueIndex=features.Any(f=>f is FacilityExtractionSO || f is FacilityRecipeSO)?2:0;
                var materials=s.FindProperty("materials");materials.arraySize=1;
                materials.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue=constructionMaterial;
                materials.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue=1;
                var f=s.FindProperty("features");f.arraySize=features.Length;for(int i=0;i<features.Length;i++)f.GetArrayElementAtIndex(i).objectReferenceValue=features[i];
            });return blueprint;
        }
        private FacilityInventorySO Inventory(int capacity,int fluidCapacity=0)
        {
            var inventory=Asset<FacilityInventorySO>();Configure(inventory,s=>{s.FindProperty("capacity").intValue=capacity;s.FindProperty("fluidCapacity").intValue=fluidCapacity;});return inventory;
        }
        private GridWorld CreatePersistedScene(float maximumDepth=1)
        {
            var water=Item("contract-water");var ore=Item("contract-ore");
            var site=Asset<ResourceSiteDefinitionSO>();Configure(site,s=>
            {s.FindProperty("id").stringValue="contract-site";s.FindProperty("resource").objectReferenceValue=ore;s.FindProperty("unitsPerSecond").floatValue=1;});
            var recipe=Asset<FacilityRecipeSO>();Configure(recipe,s=>
            {
                s.FindProperty("seconds").floatValue=2;
                var output=s.FindProperty("outputs");output.arraySize=1;
                output.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue=ore;
                output.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue=1;
            });
            var extraction=Asset<FacilityExtractionSO>();Configure(extraction,s=>
            {s.FindProperty("site").objectReferenceValue=site;s.FindProperty("recipe").objectReferenceValue=recipe;});
            var transfer=Asset<FacilityLiquidTransferSO>();Configure(transfer,s=>
            {s.FindProperty("fluid").objectReferenceValue=water;s.FindProperty("unitsPerSecond").floatValue=3.5f;});
            var immersion=Asset<FacilityImmersionConditionSO>();Configure(immersion,s=>
            {s.FindProperty("maximumDepth").floatValue=maximumDepth;s.FindProperty("resumeDepth").floatValue=maximumDepth;});
            var pump=Blueprint("contract-pump",ore,Inventory(0,10),transfer,immersion);
            var extractor=Blueprint("contract-extractor",ore,Inventory(4),extraction,immersion);
            var catalog=Asset<WorldContentCatalogSO>();Configure(catalog,s=>
            {
                var items=s.FindProperty("items");items.arraySize=2;items.GetArrayElementAtIndex(0).objectReferenceValue=water;items.GetArrayElementAtIndex(1).objectReferenceValue=ore;
                var facilities=s.FindProperty("facilities");facilities.arraySize=2;facilities.GetArrayElementAtIndex(0).objectReferenceValue=pump;facilities.GetArrayElementAtIndex(1).objectReferenceValue=extractor;
            });
            var world=catalog.CreateWorld(5,1,new CellData(TerrainKind.Ground,CellArea.Interior));
            world.InitializeNaturalEnvironment(new LiquidDefinition(water.Id,100,10),new[]{new LiquidCellVolume(default,water.Id,50)},
                new[]{site.Compile()},new[]{new ResourceSitePlacement("persistent-site",site.Id,new CellCoord(3,0))});
            Assert.That(world.Facilities.TryPlaceForSetup("pump","contract-pump",default,0,out var pumpError),Is.True,pumpError);
            Assert.That(world.Facilities.TryPlaceForSetup("extractor","contract-extractor",new CellCoord(3,0),0,out var extractorError),Is.True,extractorError);
            Assert.That(world.Facilities.TryQueueProduction("extractor",2),Is.True);
            return world;
        }
        private static GridWorld Reload(GridWorld world)
        {
            var saved=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(world.CaptureCheckpoint(false)));
            Assert.That(GridWorld.TryRecreate(saved,world,null,out var restored,out var failure),Is.True,failure);
            return restored;
        }
        private static FacilitySnapshot Read(GridWorld world,string id)=>world.Facilities.Snapshots.Single(s=>s.Id==id);
        [Test]
        public void FacilityStateHistorySkipsInitialFloodAndRepeatedTicksAndKeepsOnlyTwentyTransitions()
        {
            var item=Item("water");var pump=Asset<FacilityLiquidTransferSO>();
            Configure(pump,s=>s.FindProperty("fluid").objectReferenceValue=item);
            var condition=Asset<FacilityImmersionConditionSO>();Configure(condition,s=>
            {s.FindProperty("maximumDepth").floatValue=.2f;s.FindProperty("resumeDepth").floatValue=.1f;});
            var simulation=Simulation();Blueprint("history-pump",item,Inventory(0,5),pump,condition).Register(simulation,Relations(item));
            var liquid=new Liquid{Units=30};simulation.BindNaturalResources(new ResourceSiteSystem(),liquid);
            Assert.That(simulation.TryInstallInitial("p","history-pump",default,0,out _),Is.True);
            simulation.RefreshImmersion();simulation.RefreshImmersion();
            Assert.That(simulation.Facilities.RecentStateChanges,Is.Empty,"An already flooded initial placement has not suffered a live interruption.");
            liquid.Units=0;simulation.RefreshImmersion();
            Assert.That(simulation.Facilities.RecentStateChanges.Single().Kind,Is.EqualTo(FacilityStateChangeKind.ImmersionRecovered));
            var prior=simulation.Facilities.RecentStateChanges;
            for(int i=0;i<12;i++)
            {
                liquid.Units=30;simulation.RefreshImmersion();simulation.RefreshImmersion();
                liquid.Units=0;simulation.RefreshImmersion();simulation.RefreshImmersion();
            }
            var history=simulation.Facilities.RecentStateChanges;
            Assert.That(history.Count,Is.EqualTo(20));Assert.That(history[history.Count-1].Sequence,Is.EqualTo(25));
            Assert.That(prior.Count,Is.EqualTo(1),"Published history is an immutable point-in-time snapshot.");
            Assert.That(history,Is.Not.InstanceOf<FacilityStateChange[]>());
            Assert.That(simulation.Capture().stateChanges.Length,Is.EqualTo(20));
            for(int i=1;i<history.Count;i++)Assert.That(history[i].Sequence,Is.EqualTo(history[i-1].Sequence+1));
        }
        [Test]
        public void FacilityStateHistorySurvivesWorldRestoreWithoutReplayingFloodTransitions()
        {
            var world=CreatePersistedScene(.2f);var ambient=new EnvironmentStepInputs(20,70);
            world.Tick(.1,ambient);
            Assert.That(Read(world,"pump").Immersed,Is.True);
            Assert.That(world.Facilities.RecentStateChanges,Is.Empty);
            world=Reload(world);
            Assert.That(world.Facilities.RecentStateChanges,Is.Empty,"Restoring a flooded installation must not invent a fresh interruption.");
            for(int i=0;i<200;i++)world.Tick(.1,ambient);
            Assert.That(Read(world,"pump").Operational,Is.True);
            Assert.That(world.Facilities.RecentStateChanges.Any(e=>e.FacilityId=="pump"&&e.Kind==FacilityStateChangeKind.ImmersionRecovered),Is.True);
            var before=world.Facilities.RecentStateChanges.ToArray();world=Reload(world);
            Assert.That(world.Facilities.RecentStateChanges.Select(e=>e.Sequence),Is.EqualTo(before.Select(e=>e.Sequence)));
            for(int i=0;i<10;i++)world.Tick(.1,ambient);
            Assert.That(world.Facilities.RecentStateChanges.Select(e=>e.Sequence),Is.EqualTo(before.Select(e=>e.Sequence)));
            var retainedTime=world.CaptureCheckpoint(false).industry.stateHistoryTime;
            world=Reload(world);world.Tick(.1,ambient);
            Assert.That(world.CaptureCheckpoint(false).industry.stateHistoryTime,Is.EqualTo(retainedTime+.1).Within(1e-8));
            var future=world.CaptureCheckpoint(false);future.industry.stateChanges[0].time=future.industry.stateHistoryTime+1;
            Assert.That(GridWorld.TryRecreate(future,world,null,out _,out _),Is.False,"Records beyond the saved history clock remain invalid.");
            var invalid=world.CaptureCheckpoint(false);invalid.industry.stateChanges[0].sequence=0;
            Assert.That(GridWorld.TryRecreate(invalid,world,null,out _,out _),Is.False);
            Assert.That(world.Facilities.RecentStateChanges.Count,Is.EqualTo(before.Length));
        }
        [Test]
        public void FullWorldRestorePreservesPumpAndExtractorDefinitionsStockQueueAndPartialProgress()
        {
            var world=CreatePersistedScene();var ambient=new EnvironmentStepInputs(20,70);
            for(int i=0;i<5;i++)world.Tick(.1,ambient);
            var original=world.CaptureCheckpoint(false);
            var pumpBefore=Read(world,"pump");var extractorBefore=Read(world,"extractor");
            Assert.That(pumpBefore.FluidUnits,Is.GreaterThan(0));
            Assert.That(extractorBefore.Progress,Is.GreaterThan(0).And.LessThan(1));
            Assert.That(world.Liquids.TotalUnits+pumpBefore.FluidUnits,Is.EqualTo(50));
            world=Reload(world);
            var pump=Read(world,"pump");var extractor=Read(world,"extractor");
            Assert.That(pump.Definition.LiquidTransfer.FluidKind,Is.EqualTo("contract-water"));
            Assert.That(pump.Definition.LiquidTransfer.UnitsPerSecond,Is.EqualTo(3.5));
            Assert.That(pump.Definition.Immersion.MaximumDepth,Is.EqualTo(1));
            Assert.That(extractor.Definition.Extraction.SiteDefinition,Is.EqualTo("contract-site"));
            Assert.That(extractor.Definition.Extraction.ResourceKind,Is.EqualTo("contract-ore"));
            Assert.That(pump.FluidUnits,Is.EqualTo(pumpBefore.FluidUnits));
            Assert.That(extractor.Progress,Is.EqualTo(extractorBefore.Progress).Within(1e-10));
            var after=world.CaptureCheckpoint(false);
            Assert.That(after.industry.facilities.Single(f=>f.id=="pump").pumpRemainder,Is.EqualTo(original.industry.facilities.Single(f=>f.id=="pump").pumpRemainder).Within(1e-10));
            Assert.That(after.industry.facilities.Single(f=>f.id=="extractor").production.orders[0].units,Is.EqualTo(2));
            Assert.That(after.industry.facilities.Single(f=>f.id=="extractor").production.started,Is.True);
            Assert.That(world.NaturalResourceSites.Single().Id,Is.EqualTo("persistent-site"));
            for(int i=0;i<45;i++)world.Tick(.1,ambient);
            Assert.That(Read(world,"extractor").Inventory.Count("contract-ore"),Is.EqualTo(2));
            Assert.That(world.Facilities.ReadProductionQueue("extractor"),Is.Empty);
            Assert.That(world.Liquids.TotalUnits+Read(world,"pump").FluidUnits,Is.EqualTo(50));
            world=Reload(world);
            for(int i=0;i<10;i++)world.Tick(.1,ambient);
            Assert.That(Read(world,"extractor").Inventory.Count("contract-ore"),Is.EqualTo(2));
            Assert.That(world.Liquids.TotalUnits+Read(world,"pump").FluidUnits,Is.EqualTo(50));
        }
        [Test]
        public void CancelAfterFullWorldRestoreReleasesOutputReservationAndDoesNotCreateOre()
        {
            var world=CreatePersistedScene();var ambient=new EnvironmentStepInputs(20,70);
            for(int i=0;i<5;i++)world.Tick(.1,ambient);
            world=Reload(world);
            Assert.That(world.Facilities.TryCancelProduction("extractor"),Is.True);
            // The canceled batch's reserved output slot must immediately become ordinary storage space.
            Assert.That(world.Facilities.TryDepositItem("extractor","contract-ore",4),Is.True);
            for(int i=0;i<30;i++)world.Tick(.1,ambient);
            Assert.That(Read(world,"extractor").Inventory.Count("contract-ore"),Is.EqualTo(4));
            Assert.That(world.Facilities.ReadProductionQueue("extractor"),Is.Empty);
            Assert.That(Read(world,"extractor").Progress,Is.Zero);
        }
        [Test]
        public void ActualDemoFacilitiesDeliverWaterAndExposeProducedOreToHaulingAcrossPowerLoss()
        {
            const string folder="Assets/Settings/World/Demo/NaturalTerrain/";
            var pump=AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(folder+"TerrainPump.asset");
            var extractor=AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(folder+"SiteExtractor.asset");
            var site=AssetDatabase.LoadAssetAtPath<ResourceSiteDefinitionSO>(folder+"Ore site.asset");
            var water=AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Water.asset");
            var ore=AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Ore.asset");
            var wood=AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Wood.asset");
            Assert.That(pump&&extractor&&site&&water&&ore&&wood,Is.True,"Demo authoring must create and migrate the real content before this contract runs.");
            var simulation=Simulation(water,ore,wood);SupplyPickupAccess orePickup=null;
            simulation.BindWarehouses((id,cell,pickup,shape)=>{if(id=="extractor")orePickup=pickup;},_=>{});
            var relations=new ContentRelations(_=>true,(_,_,_)=>{},new HashSet<WorldItemSO>{water,ore,wood},null,null,null,null,null,null,null,null);
            pump.Register(simulation,relations);extractor.Register(simulation,relations);
            var generator = Asset<FacilityPowerSO>(); Configure(generator, p => p.FindProperty("generation").intValue = 8);
            Blueprint("generator", wood, generator).Register(simulation, relations);
            var pipe = Inventory(0, 8); Configure(pipe, p =>
            {
                p.FindProperty("transport").enumValueIndex = (int)TransportRole.Pipe;
                p.FindProperty("fluidIn").intValue = 14; p.FindProperty("fluidOut").intValue = 1;
            });
            var pipeBlueprint = Blueprint("pipe", wood, pipe);
            Configure(pipeBlueprint, p => p.FindProperty("layer").enumValueIndex = (int)OccupancyLayer.Utility);
            pipeBlueprint.Register(simulation, relations);
            var tank = Inventory(0, 1024); Configure(tank, p =>
            { p.FindProperty("transport").enumValueIndex = (int)TransportRole.FluidSink; p.FindProperty("fluidIn").intValue = 15; });
            Blueprint("tank", wood, tank).Register(simulation, relations);

            var extractorDefinition = simulation.Facilities.Definitions.Single(d => d.Id == extractor.Id);
            var pumpCell = new CellCoord(0, 1);
            // The actual Demo assets use the outer footprint faces as ports. Keep
            // their full authored footprints, placing the single-cell pipe beyond the pump.
            var pipeCell = new CellCoord(pumpCell.X + pump.LocalBounds.xMax, pumpCell.Y);
            var receiverCell = new CellCoord(pipeCell.X + 1, pipeCell.Y);
            var generatorCell = new CellCoord(pumpCell.X + pump.LocalBounds.xMin - 1, pumpCell.Y);
            var extractorCell = new CellCoord(generatorCell.X - extractor.LocalBounds.xMax, generatorCell.Y);
            var sourceOffset = extractorDefinition.Extraction.SourceOffset;
            var sourceCell = new CellCoord(extractorCell.X + sourceOffset.X, extractorCell.Y + sourceOffset.Y);
            var sites=new ResourceSiteSystem();sites.RegisterDefinition(site.Compile());sites.TryAdd("ore-point",site.Id,sourceCell);
            var liquid=new Liquid{CellCapacity=1000,Units=600};simulation.BindNaturalResources(sites,liquid);
            foreach(var row in new[]{("power","generator",generatorCell),("pump",pump.Id,pumpCell),("pipe","pipe",pipeCell),
                ("receiver","tank",receiverCell),("extractor",extractor.Id,extractorCell)})
                Assert.That(simulation.TryInstallInitial(row.Item1,row.Item2,row.Item3,0,out var error),Is.True,error);
            Assert.That(orePickup,Is.Not.Null,"The authored extractor must register its existing hauling pickup port.");
            Assert.That(simulation.Facilities.TryQueueProduction("extractor",2),Is.True);
            var ambient=new EnvironmentStepInputs(20,70);
            void Step(int ticks)
            {
                for(int i=0;i<ticks;i++)
                {
                    simulation.AdvanceOperatingSources(.1,ambient);simulation.Step(.1,true);
                    Assert.That(liquid.Units+simulation.Facilities.Snapshots.Sum(f=>f.FluidUnits),Is.EqualTo(600));
                }
            }
            Step(30);
            Assert.That(simulation.Facilities.Snapshots.Single(f=>f.Id=="receiver").FluidUnits,Is.GreaterThan(0),"Terrain water must traverse the real pump and existing pipe into the receiver tank.");
            Assert.That(orePickup.Available(ore.Id),Is.EqualTo(1));
            Assert.That(orePickup.TryReserve("carrier",ore.Id,1,out var claim),Is.True);
            var bag=new StockInventory(4);Assert.That(claim.Collect(bag),Is.True);
            Assert.That(bag.Count(ore.Id),Is.EqualTo(1));Assert.That(orePickup.Available(ore.Id),Is.Zero);
            var before=simulation.Capture().facilities.Single(f=>f.id=="extractor").progress;
            int sourceBefore=liquid.Units;
            simulation.Removed("power");Step(20);
            Assert.That(liquid.Units,Is.EqualTo(sourceBefore),"Power loss stops finite terrain withdrawal.");
            Assert.That(simulation.Capture().facilities.Single(f=>f.id=="extractor").progress,Is.EqualTo(before).Within(1e-10));
            Assert.That(orePickup.Available(ore.Id)+bag.Count(ore.Id),Is.EqualTo(1));
            Assert.That(simulation.TryInstallInitial("restored-power","generator",generatorCell,0,out _),Is.True);
            Step(15);
            Assert.That(orePickup.Available(ore.Id)+bag.Count(ore.Id),Is.EqualTo(2));
            Assert.That(liquid.Units,Is.LessThan(sourceBefore));
        }
        private (WorldItemSO water, ResourceSiteDefinitionSO site, FacilityBlueprintSO pump) GroundwaterAssets(float rate, bool requiresPower=false, string fluid="water")
        {
            var water=Item(fluid);var site=Asset<ResourceSiteDefinitionSO>();
            Configure(site,s=>
            {
                s.FindProperty("id").stringValue="groundwater-site";
                s.FindProperty("resource").objectReferenceValue=water;
                s.FindProperty("unitsPerSecond").floatValue=rate;
                s.FindProperty("pumpOnlyLiquid").boolValue=true;
            });
            var transfer=Asset<FacilityLiquidTransferSO>();Configure(transfer,s=>
            {
                s.FindProperty("fluid").objectReferenceValue=water;
                s.FindProperty("source").enumValueIndex=(int)FacilityLiquidSource.ResourceSite;
                s.FindProperty("resourceSite").objectReferenceValue=site;
                s.FindProperty("unitsPerSecond").floatValue=rate;
            });
            var features=new List<FacilityFeatureSO>{Inventory(0,100),transfer};
            if(requiresPower)
            {
                var power=Asset<FacilityPowerSO>();Configure(power,s=>s.FindProperty("demand").intValue=1);features.Add(power);
            }
            return (water,site,Blueprint("groundwater-pump",water,features.ToArray()));
        }
        [Test]
        public void ResourceSitePumpProducesNonWaterAtSiteRateWithoutWithdrawingTerrainWater()
        {
            var content=GroundwaterAssets(10,fluid:"oil");var sites=new ResourceSiteSystem();
            Configure(content.site,s=>s.FindProperty("unitsPerSecond").floatValue=6);
            Assert.That(sites.RegisterDefinition(content.site.Compile()),Is.True);
            Assert.That(sites.TryAdd("oil-source",content.site.Id,default),Is.True);
            var simulation=Simulation();content.pump.Register(simulation,Relations(content.water));
            var terrain=new Liquid{Units=30};simulation.BindNaturalResources(sites,terrain);
            Assert.That(simulation.TryInstallInitial("p",content.pump.Id,default,0,out var error),Is.True,error);
            simulation.Step(.5);simulation.Step(.5);
            Assert.That(simulation.Facilities.Snapshots.Single().FluidUnits,Is.EqualTo(6));
            Assert.That(terrain.TotalUnits,Is.EqualTo(30));
            simulation.Step(1);
            Assert.That(simulation.Facilities.Snapshots.Single().FluidUnits,Is.EqualTo(12));
            Assert.That(terrain.TotalUnits,Is.EqualTo(30));
        }
        [TestCase("power")]
        [TestCase("full")]
        [TestCase("missing")]
        public void NonWaterResourceSitePumpRejectionDoesNotAccumulateOutputOrConsumeTerrain(string blocked)
        {
            var content=GroundwaterAssets(10,blocked=="power","oil");var sites=new ResourceSiteSystem();
            Assert.That(sites.RegisterDefinition(content.site.Compile()),Is.True);
            if(blocked!="missing")Assert.That(sites.TryAdd("oil-source",content.site.Id,default),Is.True);
            var simulation=Simulation();var relations=Relations(content.water);content.pump.Register(simulation,relations);
            var generation=Asset<FacilityPowerSO>();Configure(generation,s=>s.FindProperty("generation").intValue=1);
            Blueprint("oil-generator",content.water,generation).Register(simulation,relations);
            var terrain=new Liquid{Units=30};simulation.BindNaturalResources(sites,terrain);
            Assert.That(simulation.TryInstallInitial("p",content.pump.Id,default,0,out var error),Is.True,error);
            if(blocked=="full")Assert.That(simulation.Facilities.TryFillFluid("p","oil",100),Is.True);
            int before=simulation.Facilities.Snapshots.Single().FluidUnits;
            var ambient=new EnvironmentStepInputs(20,70);
            for(int i=0;i<2;i++){simulation.AdvanceOperatingSources(1,ambient);simulation.Step(1,true);}
            Assert.That(simulation.Facilities.Snapshots.Single().FluidUnits,Is.EqualTo(before));
            Assert.That(terrain.TotalUnits,Is.EqualTo(30));
            if(blocked=="full")Assert.That(simulation.Facilities.TryDrainFluid("p","oil",100),Is.True);
            if(blocked=="missing")Assert.That(sites.TryAdd("oil-source",content.site.Id,default),Is.True);
            if(blocked=="power")Assert.That(simulation.TryInstallInitial("power","oil-generator",new CellCoord(-1,0),0,out _),Is.True);
            simulation.AdvanceOperatingSources(1,ambient);simulation.Step(1,true);
            Assert.That(simulation.Facilities.Snapshots.Single(f=>f.Id=="p").FluidUnits,Is.EqualTo(10),"Rejected production must not be replayed after recovery.");
            Assert.That(terrain.TotalUnits,Is.EqualTo(30));
        }
        [Test]
        public void TerrainPumpRejectsDifferentFluidKindAndPreservesFiniteSource()
        {
            var oil=Item("oil");var pump=Asset<FacilityLiquidTransferSO>();
            Configure(pump,s=>{s.FindProperty("fluid").objectReferenceValue=oil;s.FindProperty("unitsPerSecond").floatValue=10;});
            var simulation=Simulation();Blueprint("oil-terrain-pump",oil,Inventory(0,100),pump).Register(simulation,Relations(oil));
            var terrain=new Liquid{Units=30};simulation.BindNaturalResources(new ResourceSiteSystem(),terrain);
            Assert.That(simulation.TryInstallInitial("p","oil-terrain-pump",default,0,out var error),Is.True,error);
            simulation.Step(1);simulation.Step(1);
            Assert.That(simulation.Facilities.Snapshots.Single().FluidUnits,Is.Zero);
            Assert.That(terrain.TotalUnits,Is.EqualTo(30));
        }
        [Test]
        public void GroundwaterDoesNotEmitAndPoweredPumpProducesSourceRateIntoTank()
        {
            var content=GroundwaterAssets(40,true);var sites=new ResourceSiteSystem();
            Assert.That(sites.RegisterDefinition(content.site.Compile()),Is.True);
            Assert.That(sites.TryAdd("aquifer",content.site.Id,default),Is.True);
            var liquid=new Liquid{Units=0};
            Assert.That(sites.EmitSources(10,liquid),Is.Zero);
            Assert.That(liquid.TotalUnits,Is.Zero,"An unpumped aquifer must not flood the terrain.");
            var simulation=Simulation();var relations=Relations(content.water);content.pump.Register(simulation,relations);
            var power=Asset<FacilityPowerSO>();Configure(power,s=>s.FindProperty("generation").intValue=1);
            Blueprint("aquifer-generator",content.water,power).Register(simulation,relations);
            simulation.BindNaturalResources(sites,liquid);
            Assert.That(simulation.TryInstallInitial("p",content.pump.Id,default,0,out _),Is.True);
            Assert.That(simulation.TryInstallInitial("power","aquifer-generator",new CellCoord(-1,0),0,out _),Is.True);
            simulation.AdvanceOperatingSources(1,new EnvironmentStepInputs(20,70));
            simulation.Step(1,true);
            Assert.That(simulation.Facilities.Snapshots.Single(f=>f.Id=="p").FluidUnits,Is.EqualTo(40));
            Assert.That(liquid.TotalUnits,Is.Zero,"Pumping groundwater must not withdraw finite surface water.");
        }
        [TestCase("power")]
        [TestCase("full")]
        [TestCase("missing")]
        public void GroundwaterPumpWithoutPowerCapacityOrMatchingSiteProducesNothing(string blocked)
        {
            var content=GroundwaterAssets(40,blocked=="power");var sites=new ResourceSiteSystem();
            sites.RegisterDefinition(content.site.Compile());
            if(blocked!="missing")Assert.That(sites.TryAdd("aquifer",content.site.Id,default),Is.True);
            var simulation=Simulation();content.pump.Register(simulation,Relations(content.water));
            var liquid=new Liquid{Units=0};simulation.BindNaturalResources(sites,liquid);
            Assert.That(simulation.TryInstallInitial("p",content.pump.Id,default,0,out _),Is.True);
            if(blocked=="full")Assert.That(simulation.Facilities.TryFillFluid("p",content.water.Id,100),Is.True);
            int before=simulation.Facilities.Snapshots.Single().FluidUnits;
            simulation.Step(1);simulation.Step(1);
            Assert.That(simulation.Facilities.Snapshots.Single().FluidUnits,Is.EqualTo(before));
            Assert.That(liquid.TotalUnits,Is.Zero);
        }
        [Test]
        public void GroundwaterFractionalProductionAndTypedSourceSurviveWorldRestore()
        {
            var content=GroundwaterAssets(.25f);var catalog=Asset<WorldContentCatalogSO>();
            Configure(catalog,s=>
            {
                var items=s.FindProperty("items");items.arraySize=1;items.GetArrayElementAtIndex(0).objectReferenceValue=content.water;
                var facilities=s.FindProperty("facilities");facilities.arraySize=1;facilities.GetArrayElementAtIndex(0).objectReferenceValue=content.pump;
            });
            var world=catalog.CreateWorld(3,1,new CellData(TerrainKind.Ground,CellArea.Interior));
            world.InitializeNaturalEnvironment(new LiquidDefinition(content.water.Id,100,10),Array.Empty<LiquidCellVolume>(),
                new[]{content.site.Compile()},new[]{new ResourceSitePlacement("aquifer",content.site.Id,default)});
            Assert.That(world.Facilities.TryPlaceForSetup("p",content.pump.Id,default,0,out _),Is.True);
            var ambient=new EnvironmentStepInputs(20,70);
            for(int i=0;i<20;i++)world.Tick(.1,ambient);
            Assert.That(Read(world,"p").FluidUnits,Is.Zero);
            world=Reload(world);
            Assert.That(Read(world,"p").Definition.LiquidTransfer.Source,Is.EqualTo(FacilityLiquidSource.ResourceSite));
            Assert.That(Read(world,"p").Definition.LiquidTransfer.SiteDefinition,Is.EqualTo(content.site.Id));
            Assert.That(world.NaturalResourceSites.Single().PumpOnlyLiquid,Is.True);
            for(int i=0;i<21;i++)world.Tick(.1,ambient);
            Assert.That(Read(world,"p").FluidUnits,Is.EqualTo(1),"Sub-unit production resumes from the saved remainder without loss or duplication.");
            Assert.That(world.Liquids.TotalUnits,Is.Zero);
        }
        [Test]
        public void PumpUsesFiniteTerrainStockAndFullOrRejectedTankDoesNotLoseWater()
        {
            var item=Item("water");var pump=Asset<FacilityLiquidTransferSO>();
            Configure(pump,s=>{s.FindProperty("fluid").objectReferenceValue=item;s.FindProperty("unitsPerSecond").floatValue=10;});
            var simulation=Simulation();Blueprint("pump",item,Inventory(0,2),pump).Register(simulation,Relations(item));
            var liquid=new Liquid();simulation.BindNaturalResources(new ResourceSiteSystem(),liquid);
            Assert.That(simulation.TryInstallInitial("p","pump",default,0,out var error),Is.True,error);
            simulation.Step(1);
            Assert.That(simulation.Facilities.Snapshots[0].FluidUnits,Is.EqualTo(2));Assert.That(liquid.Units,Is.EqualTo(28));
            simulation.Step(10);Assert.That(liquid.Units,Is.EqualTo(28));
        }
        [Test]
        public void ImmersionStopsPumpAndDrainRestoresAvailabilityWithoutLosingTankStock()
        {
            var item=Item("water");var pump=Asset<FacilityLiquidTransferSO>();
            Configure(pump,s=>{s.FindProperty("fluid").objectReferenceValue=item;s.FindProperty("unitsPerSecond").floatValue=10;});
            var condition=Asset<FacilityImmersionConditionSO>();
            Configure(condition,s=>{s.FindProperty("maximumDepth").floatValue=.2f;s.FindProperty("resumeDepth").floatValue=.1f;});
            var power=Asset<FacilityPowerSO>();
            var simulation=Simulation();Blueprint("submersible",item,Inventory(0,5),pump,condition,power).Register(simulation,Relations(item));
            var liquid=new Liquid();simulation.BindNaturalResources(new ResourceSiteSystem(),liquid);
            Assert.That(simulation.TryInstallInitial("p","submersible",default,0,out _),Is.True);
            simulation.Step(1);Assert.That(liquid.Units,Is.EqualTo(30));
            Assert.That(simulation.Facilities.Snapshots[0].FluidUnits,Is.Zero);
            Assert.That(simulation.TryInstallInitial("overlap","submersible",default,0,out _),Is.False,"Suspension retains physical network port occupancy.");
            liquid.Units=10;simulation.Step(.2);
            Assert.That(liquid.Units,Is.EqualTo(8));Assert.That(simulation.Facilities.Snapshots[0].FluidUnits,Is.EqualTo(2));
            liquid.Units=30;simulation.Step(1);
            Assert.That(simulation.Facilities.Snapshots[0].FluidUnits,Is.EqualTo(2));
            liquid.Units=10;simulation.Step(.2);
            Assert.That(simulation.Facilities.Snapshots[0].FluidUnits,Is.EqualTo(4));
        }
        [Test]
        public void FloodedExtractorReleasesBatchOutputClaimAndRetainsQueuedIntent()
        {
            var item=Item("ore");var site=Asset<ResourceSiteDefinitionSO>();
            Configure(site,s=>{s.FindProperty("id").stringValue="flood-site";s.FindProperty("resource").objectReferenceValue=item;});
            var recipe=Asset<FacilityRecipeSO>();Configure(recipe,s=>
            {
                s.FindProperty("seconds").floatValue=1;
                var rows=s.FindProperty("outputs");rows.arraySize=1;
                rows.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue=item;
                rows.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue=1;
            });
            var extraction=Asset<FacilityExtractionSO>();Configure(extraction,s=>
            {s.FindProperty("site").objectReferenceValue=site;s.FindProperty("recipe").objectReferenceValue=recipe;});
            var condition=Asset<FacilityImmersionConditionSO>();Configure(condition,s=>
            {s.FindProperty("maximumDepth").floatValue=.2f;s.FindProperty("resumeDepth").floatValue=.1f;});
            var simulation=Simulation();Blueprint("flood-extractor",item,Inventory(4),extraction,condition).Register(simulation,Relations(item));
            var sites=new ResourceSiteSystem();sites.RegisterDefinition(site.Compile());sites.TryAdd("source",site.Id,default);
            var liquid=new Liquid{Units=0};simulation.BindNaturalResources(sites,liquid);
            Assert.That(simulation.TryInstallInitial("e","flood-extractor",default,0,out _),Is.True);
            Assert.That(simulation.Facilities.TryQueueProduction("e",2),Is.True);
            simulation.Step(.5);Assert.That(simulation.Capture().facilities[0].progress,Is.EqualTo(.5).Within(1e-10));
            liquid.Units=30;simulation.Step(.1);
            Assert.That(simulation.Facilities.Snapshots[0].Immersed,Is.True);
            Assert.That(simulation.Capture().facilities[0].production.started,Is.False);
            Assert.That(simulation.Facilities.ReadProductionQueue("e").Count,Is.EqualTo(1));
            liquid.Units=0;simulation.RefreshImmersion();
            Assert.That(simulation.Facilities.Snapshots[0].Operational,Is.True);
            Assert.That(simulation.Facilities.TryDepositItem("e","ore",4),Is.True,"Flood cancellation releases the reserved output slot before another batch starts.");
            simulation.Step(.1);
            Assert.That(simulation.Facilities.Snapshots[0].Inventory.Count("ore"),Is.EqualTo(4));
            Assert.That(simulation.Facilities.TryWithdrawItem("e","ore",4),Is.True);
            simulation.Step(1);
            Assert.That(simulation.Facilities.Snapshots[0].Inventory.Count("ore"),Is.EqualTo(1));
            Assert.That(simulation.Facilities.TryCancelProduction("e"),Is.True);
            simulation.Step(2);Assert.That(simulation.Facilities.Snapshots[0].Inventory.Count("ore"),Is.EqualTo(1));
        }
        [Test]
        public void TwoExtractorsShareRateAndCancellationUsesExistingOrderReservation()
        {
            var item=Item("ore");var site=Asset<ResourceSiteDefinitionSO>();
            Configure(site,s=>{s.FindProperty("id").stringValue="ore-site";s.FindProperty("resource").objectReferenceValue=item;s.FindProperty("unitsPerSecond").floatValue=1;});
            var recipe=Asset<FacilityRecipeSO>();Configure(recipe,s=>
            {
                s.FindProperty("seconds").floatValue=1;
                var outputs=s.FindProperty("outputs");outputs.arraySize=1;outputs.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue=item;outputs.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue=1;
            });
            var first=Asset<FacilityExtractionSO>();var second=Asset<FacilityExtractionSO>();
            Configure(first,s=>{s.FindProperty("site").objectReferenceValue=site;s.FindProperty("recipe").objectReferenceValue=recipe;});
            Configure(second,s=>{s.FindProperty("site").objectReferenceValue=site;s.FindProperty("recipe").objectReferenceValue=recipe;s.FindProperty("sourceOffset").vector2IntValue=new Vector2Int(-1,0);});
            var simulation=Simulation();var relations=Relations(item);
            Blueprint("extract-a",item,Inventory(4),first).Register(simulation,relations);Blueprint("extract-b",item,Inventory(4),second).Register(simulation,relations);
            var sites=new ResourceSiteSystem();sites.RegisterDefinition(site.Compile());sites.TryAdd("shared",site.Id,default);simulation.BindNaturalResources(sites,new Liquid());
            Assert.That(simulation.TryInstallInitial("a","extract-a",default,0,out _),Is.True);
            Assert.That(simulation.TryInstallInitial("b","extract-b",new CellCoord(1,0),0,out _),Is.True);
            Assert.That(simulation.Facilities.TryQueueProduction("a",2),Is.True);Assert.That(simulation.Facilities.TryQueueProduction("b",2),Is.True);
            simulation.Step(1);
            Assert.That(simulation.Facilities.Snapshots.Sum(s=>s.Inventory.Count("ore")),Is.Zero);
            Assert.That(simulation.Capture().facilities.All(s=>Math.Abs(s.progress-.5)<1e-9),Is.True);
            Assert.That(simulation.Facilities.TryCancelProduction("a"),Is.True);
            simulation.Step(1);
            Assert.That(simulation.Facilities.Snapshots.Sum(s=>s.Inventory.Count("ore")),Is.EqualTo(1));
            Assert.That(simulation.Capture().facilities.Single(s=>s.id=="a").progress,Is.Zero);
        }
    }
}
