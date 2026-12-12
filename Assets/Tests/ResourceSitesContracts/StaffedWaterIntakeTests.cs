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
using DungeonStory.World.Production;
using DungeonStory.World.Environment;
using DungeonStory.World.Hauling;
using DungeonStory.World.Inventory;
using NUnit.Framework;
using DungeonStory.World.Residents;
using UnityEditor;
using UnityEngine;
namespace DungeonStory.Tests.ResourceSitesContracts
{
    public sealed class StaffedWaterIntakeTests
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
        private sealed class Liquid:ILiquidTransfer
        {
            private static readonly IReadOnlyList<CellCoord> occupied = Array.AsReadOnly(new[] { new CellCoord(0, 0) });
            public IReadOnlyList<CellCoord> OccupiedCells => Units > 0 ? occupied : Array.Empty<CellCoord>();
            public int CellCapacity=100;
            private static readonly IReadOnlyList<LiquidMaterialDefinition> materials=Array.AsReadOnly(new[]{new LiquidMaterialDefinition("water",1)});
            public IReadOnlyList<LiquidMaterialDefinition> Materials=>materials;
            public string FluidAt(CellCoord cell)=>UnitsAt(cell)>0?"water":null;
            public bool TryReadMaterial(string kind,out LiquidMaterialDefinition material)
            {material=kind=="water"?materials[0]:null;return material!=null;}
            public int CapacityPerCell=>CellCapacity;public long Revision=>0;public long TotalUnits=>Units;
            public int Units=30;public int UnitsAt(CellCoord c)=>c.X==0?Units:0;public float DepthAt(CellCoord c)=>(float)UnitsAt(c)/CapacityPerCell;
            public int DepositCapacity(CellCoord c,string kind)=>kind=="water"?CapacityPerCell-UnitsAt(c):0;
            public bool TryDeposit(CellCoord c,string kind,int units){if(kind!="water"||c.X!=0||units<=0||units>CapacityPerCell-Units)return false;Units+=units;return true;}
            public bool TryWithdraw(CellCoord c,string expectedKind,int units,Func<bool> commit){if(FluidAt(c)!=expectedKind||c.X!=0||units<=0||units>Units||!commit())return false;Units-=units;return true;}
            public bool TryMove(CellCoord a,CellCoord b,int units)=>false;
        }
        private FacilitySimulation Simulation()
        {
            var simulation = new FacilitySimulation(new World(), _ => false, (_, _, _) => true);
            foreach (var group in assets.OfType<WorldItemSO>().GroupBy(item => item.Id))
            {
                var definition = group.First().Compile(_ => true);
                foreach (var item in group.Skip(1))
                {
                    var duplicate = item.Compile(_ => true);
                    Assert.That(duplicate.tags, Is.EqualTo(definition.tags), group.Key);
                    Assert.That(duplicate.unitMassGrams, Is.EqualTo(definition.unitMassGrams), group.Key);
                    Assert.That(duplicate.requiresIdentity, Is.EqualTo(definition.requiresIdentity), group.Key);
                }
                Assert.That(simulation.TryRegisterItem(group.Key, definition.tags, definition.unitMassGrams, definition.requiresIdentity), Is.True, group.Key);
            }
            return simulation;
        }
        private ContentRelations Relations(WorldItemSO item)=>new(_=>true,(_,_,_)=>{},new HashSet<WorldItemSO>{item},null,null,null,null,null,null,null,null);
        private FacilityBlueprintSO Blueprint(string id,WorldItemSO constructionMaterial,params FacilityFeatureSO[] features)
        {
            var blueprint=Asset<FacilityBlueprintSO>();Configure(blueprint,s=>
            {
                s.FindProperty("id").stringValue=id;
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
        private (FacilitySimulation simulation, Liquid water) Intake(bool staffed = true, int source = 30, bool install = true)
        {
            var water = Item("water"); var bottle = Item("bottle");
            var recipe = Asset<FacilityRecipeSO>(); Configure(recipe, s =>
            {
                s.FindProperty("fluid").objectReferenceValue = water;
                s.FindProperty("fluidUnits").intValue = 4;
                s.FindProperty("seconds").floatValue = 2;
                var rows = s.FindProperty("outputs"); rows.arraySize = 1;
                rows.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = bottle;
                rows.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
            });
            var pump = Asset<FacilityLiquidTransferSO>(); Configure(pump, s =>
            { s.FindProperty("fluid").objectReferenceValue = water; s.FindProperty("unitsPerSecond").floatValue = 2; });
            var blueprint = Blueprint("intake", bottle, Inventory(2, 10), pump, recipe);
            Configure(blueprint, s => s.FindProperty("productionStaffing").enumValueIndex = staffed ? 1 : 2);
            var simulation = Simulation();
            var relations = new ContentRelations(_ => true, (_, _, _) => {}, new HashSet<WorldItemSO>{ water, bottle }, null,null,null,null,null,null,null,null);
            blueprint.Register(simulation, relations);
            var liquid = new Liquid { Units = source };
            simulation.BindNaturalResources(new ResourceSiteSystem(), liquid);
            if (install) Assert.That(simulation.TryInstallInitial("p", "intake", default, 0, out var error), Is.True, error);
            return (simulation, liquid);
        }
        private static IResidentStationWork Work(FacilitySimulation simulation) => simulation.ProductionStations;
        private static bool Claim(FacilitySimulation simulation) => Work(simulation).TryClaimStation("worker", ResidentWorkKinds.Production, _ => true);
        [Test]
        public void IntakeRequiresQueuedWorkAssignmentAndPresenceAndStopsAfterOneBatch()
        {
            var (simulation, water) = Intake();
            simulation.Step(5); Assert.That(water.Units, Is.EqualTo(30));
            Assert.That(Claim(simulation), Is.False);
            Assert.That(simulation.Facilities.TryQueueProduction("p", 1), Is.True);
            simulation.Step(5); Assert.That(water.Units, Is.EqualTo(30));
            Assert.That(Claim(simulation), Is.True);
            simulation.Step(5); Assert.That(water.Units, Is.EqualTo(30));
            Work(simulation).ReportPresence("worker", "p", default(CellCoord));
            simulation.Step(1); Assert.That(water.Units, Is.EqualTo(28));
            Assert.That(simulation.Facilities.Snapshots[0].FluidUnits, Is.EqualTo(2));
            simulation.Step(1); simulation.Step(2);
            Assert.That(simulation.Facilities.Snapshots[0].Inventory.Count("bottle"), Is.EqualTo(1));
            Assert.That(simulation.Facilities.Snapshots[0].FluidUnits, Is.Zero);
            simulation.Step(10); Assert.That(water.Units, Is.EqualTo(26));
        }
        [Test]
        public void InsufficientLakeAndFullOutputRejectWorkWithoutWithdrawing()
        {
            var (simulation, water) = Intake(source: 3);
            Assert.That(simulation.Facilities.TryQueueProduction("p", 1), Is.True);
            Assert.That(Claim(simulation), Is.False);
            simulation.Step(5); Assert.That(water.Units, Is.EqualTo(3));
            water.Units = 30;
            Assert.That(simulation.Facilities.TryDepositItem("p", "bottle", 2), Is.True);
            Assert.That(Claim(simulation), Is.False);
            simulation.Step(5); Assert.That(water.Units, Is.EqualTo(30));
        }
        [Test]
        public void PreparationReservesOutputCancellationKeepsWithdrawnWaterAndReleasesSpace()
        {
            var (simulation, water) = Intake();
            Assert.That(simulation.Facilities.TryQueueProduction("p", 1), Is.True);
            Assert.That(Claim(simulation), Is.True);
            Assert.That(simulation.Facilities.TryDepositItem("p", "bottle", 2), Is.False);
            Work(simulation).ReportPresence("worker", "p", default(CellCoord)); simulation.Step(1);
            Assert.That(simulation.Capture().facilities[0].production.started, Is.False);
            Assert.That(simulation.Capture().facilities[0].production.worker, Is.EqualTo("worker"));
            Assert.That(simulation.Facilities.TryCancelProduction("p"), Is.True);
            Assert.That(simulation.Facilities.TryDepositItem("p", "bottle", 2), Is.True);
            simulation.Step(5); Assert.That(water.Units, Is.EqualTo(28));
            Assert.That(simulation.Facilities.Snapshots[0].FluidUnits, Is.EqualTo(2));
        }
        [Test]
        public void WorkerReleaseKeepsTankAndFreesOutputReservation()
        {
            var (simulation, water) = Intake();
            Assert.That(simulation.Facilities.TryQueueProduction("p", 1), Is.True);
            Assert.That(Claim(simulation), Is.True);
            Work(simulation).ReportPresence("worker", "p", default(CellCoord)); simulation.Step(1);
            Work(simulation).ReleaseStationClaim("worker");
            simulation.Step(5); Assert.That(water.Units, Is.EqualTo(28));
            Assert.That(simulation.Facilities.TryDepositItem("p", "bottle", 2), Is.True);
        }
        [Test]
        public void RestoreReclaimsPreparationWithoutRepumpingAlreadyWithdrawnWater()
        {
            var (original, water) = Intake();
            Assert.That(original.Facilities.TryQueueProduction("p", 1), Is.True);
            Assert.That(Claim(original), Is.True);
            Work(original).ReportPresence("worker", "p", default(CellCoord)); original.Step(1);
            var checkpoint = original.Capture();
            var (restored, restoredWater) = Intake(source: water.Units, install: false);
            var space = new WorldGridSimulation(3, 1, new CellData(TerrainKind.Ground, CellArea.Interior), System.Array.Empty<DungeonStory.World.Environment.GasDefinition>());
            var shape = new Footprint(new[] { default(CellCoord) }, OccupancyLayer.Structure);
            Assert.That(space.TryPlace(new PlacementRequest("p", default, shape), out _, out _), Is.True);
            restored.Restore(checkpoint, space.Grid, WorldCheckpoint.CurrentVersion);
            Assert.That(restored.ProductionStations.HoldsAssignment("worker", "p"), Is.True);
            Assert.That(restored.Facilities.TryDepositItem("p", "bottle", 2), Is.False);
            restored.Step(1); Assert.That(restoredWater.Units, Is.EqualTo(28));
            Work(restored).ReportPresence("worker", "p", default(CellCoord));
            restored.Step(1); restored.Step(2);
            Assert.That(restoredWater.Units, Is.EqualTo(26));
            Assert.That(restored.Facilities.Snapshots[0].Inventory.Count("bottle"), Is.EqualTo(1));
        }
        [TestCase(ProductionStockScope.Facility)]
        [TestCase(ProductionStockScope.Settlement)]
        public void ManualAndAutomaticPreparationCountOnePromiseAcrossCancellationAndRestore(ProductionStockScope scope)
        {
            var (simulation, water) = Intake();
            Assert.That(simulation.Facilities.TrySetProductionPlan("p", "bottle", 0, 2, scope), Is.True);
            Assert.That(simulation.Facilities.TryQueueProduction("p", 1), Is.True);
            void ExpectCoverage(FacilitySimulation current, long expected)
            {
                Assert.That(current.Facilities.TryReadProductionPlan("p", "bottle", out var plan), Is.True);
                Assert.That(plan.Ready + plan.Committed, Is.EqualTo(expected));
            }
            (FacilitySimulation, Liquid) Restore(FacilitySimulation current, Liquid terrain)
            {
                var checkpoint = current.Capture();
                var (loaded, loadedWater) = Intake(source: terrain.Units, install: false);
                var space = new WorldGridSimulation(3, 1, new CellData(TerrainKind.Ground, CellArea.Interior), System.Array.Empty<DungeonStory.World.Environment.GasDefinition>());
                var shape = new Footprint(new[] { default(CellCoord) }, OccupancyLayer.Structure);
                Assert.That(space.TryPlace(new PlacementRequest("p", default, shape), out _, out _), Is.True);
                loaded.Restore(checkpoint, space.Grid, WorldCheckpoint.CurrentVersion);
                return (loaded, loadedWater);
            }
            ExpectCoverage(simulation, 1);
            Assert.That(Claim(simulation), Is.True);
            ExpectCoverage(simulation, 1);
            Work(simulation).ReportPresence("worker", "p", default(CellCoord)); simulation.Step(1);
            ExpectCoverage(simulation, 1);
            (simulation, water) = Restore(simulation, water);
            Assert.That(simulation.ProductionStations.HoldsAssignment("worker", "p"), Is.True);
            ExpectCoverage(simulation, 1);
            Assert.That(simulation.Facilities.TryCancelProduction("p"), Is.True);
            ExpectCoverage(simulation, 0);
            Assert.That(Claim(simulation), Is.True, "The existing refill plan supplies work after the manual order is cancelled.");
            ExpectCoverage(simulation, 1);
            (simulation, water) = Restore(simulation, water);
            ExpectCoverage(simulation, 1);
            Assert.That(simulation.Facilities.TryQueueProduction("p", 1), Is.True);
            ExpectCoverage(simulation, 2);
            Assert.That(simulation.Facilities.TryCancelProduction("p"), Is.True);
            Assert.That(simulation.ProductionStations.HoldsAssignment("worker", "p"), Is.True, "Cancelling the queued manual order preserves the active automatic preparation.");
            ExpectCoverage(simulation, 1);
            Assert.That(simulation.Facilities.TryPauseProductionPlan("p", "bottle"), Is.True);
            ExpectCoverage(simulation, 0);
            Assert.That(simulation.ProductionStations.HoldsAssignment("worker", "p"), Is.False);
            Assert.That(simulation.Facilities.Snapshots[0].FluidUnits, Is.EqualTo(2));
        }
        [Test]
        public void UnattendedPumpStillFillsWithoutResidentOrOrder()
        {
            var (simulation, water) = Intake(staffed: false);
            simulation.Step(1);
            Assert.That(water.Units, Is.EqualTo(28));
        }
    }
}
