using System;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Content;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEngine;
using DungeonStory.World.Inventory;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Production;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using NUnit.Framework;
using static DungeonStory.Tests.WorldContracts.ProductionOrderTests;

namespace DungeonStory.Tests.WorldContracts
{
    public static class AutomaticProductionWorldTests
    {
        private static readonly EnvironmentStepInputs Ambient = new(20,70);
        public static GridWorld CreateSharedScene()
        {
            var world=WorkingWorld();
            foreach(var row in new[]{("generator",2),("generator-b",10)})
            {Place(world,row.Item1,"wood-generator",row.Item2);Deposit(world,row.Item1,"wood",6);}
            foreach(var row in new[]{("kiln",5),("kiln-b",13)})
            {
                Place(world,row.Item1,"smelting-kiln",row.Item2);
                Deposit(world,row.Item1,"ore",8);Deposit(world,row.Item1,"wood",4);
                Assert.That(world.Facilities.TrySetProductionPlan(row.Item1,"ingot",0,3),Is.True);
            }
            return world;
        }
        public static ProductionRefillSnapshot Plan(GridWorld world,string id="kiln",string recipe="ingot")
        {
            Assert.That(world.Facilities.TryReadProductionPlan(id,recipe,out var plan),Is.True);
            Assert.That(plan.Configured,Is.True);return plan;
        }
        private static void Step(GridWorld world,int ticks=100)
        {for(int i=0;i<ticks;i++)world.Tick(.1,Ambient);}
        private static int Stock(GridWorld world,string item)=>world.Facilities.Snapshots.Sum(s=>s.Inventory.Count(item));

        [Test]
        public static void ProductionReadinessUsesAuthoritativeMaterialsAndReservedBatches()
        {
            foreach (bool automatic in new[] { false, true })
            {
                var world = WorkingWorld();
                Place(world, "generator", "wood-generator", 2); Deposit(world, "generator", "wood", 6);
                Place(world, "kiln", "smelting-kiln", 5);
                Step(world, 10);
                if (automatic) Assert.That(world.Facilities.TrySetProductionPlan("kiln", "ingot", 0, 2), Is.True);
                else Assert.That(world.Facilities.TryQueueProduction("kiln", "ingot", 1), Is.True);
                Assert.That(world.Facilities.TryReadProductionReadiness("missing", "ingot", out _), Is.False);
                Assert.That(world.Facilities.TryReadProductionReadiness("kiln", "missing", out _), Is.False);
                Assert.That(world.Facilities.TryReadProductionReadiness("kiln", "ingot", out var blocked), Is.True);
                Assert.That(blocked.Kind, Is.EqualTo(ProductionReadinessKind.MissingMaterials));
                var ore = blocked.Shortages.Single(row => row.Item == "ore");
                var wood = blocked.Shortages.Single(row => row.Item == "wood");
                Assert.That((ore.Required, ore.Available, ore.Missing), Is.EqualTo((2, 0, 2)));
                Assert.That((wood.Required, wood.Available, wood.Missing), Is.EqualTo((1, 0, 1)));
                Deposit(world, "kiln", "ore", 2); Deposit(world, "kiln", "wood", 1);
                Assert.That(world.Facilities.TryReadProductionReadiness("kiln", "ingot", out var ready), Is.True);
                Assert.That(ready.Kind, Is.EqualTo(ProductionReadinessKind.Ready));
                Assert.That(Facility(world, "kiln").Inventory.Available("ore"), Is.EqualTo(2), "Reading must not reserve a batch.");
                Step(world, 1);
                Assert.That(world.Facilities.TryReadProductionReadiness("kiln", "ingot", out var working), Is.True);
                Assert.That(working.Kind, Is.EqualTo(ProductionReadinessKind.Working));
                Assert.That(working.Shortages, Is.Empty, "The current batch already owns its ingredients and output space.");
                Assert.That(blocked.Shortages.Single(row => row.Item == "ore").Available, Is.Zero, "An earlier snapshot stays unchanged.");
            }
        }

        [Test]
        public static void ProductionReadinessReportsPowerAndWorkerBlockers()
        {
            var world = WorkingWorld(); Place(world, "kiln", "smelting-kiln", 5);
            Step(world, 1);
            Assert.That(world.Facilities.TryReadProductionReadiness("kiln", "ingot", out var unpowered), Is.True);
            Assert.That(unpowered.Kind, Is.EqualTo(ProductionReadinessKind.NoPower));
            world = CreateStaffedScene(); Step(world, 10);
            Assert.That(world.Facilities.TryQueueProduction("kiln", "ingot", 1), Is.True);
            Assert.That(world.Facilities.TryReadProductionReadiness("kiln", "ingot", out var unstaffed), Is.True);
            Assert.That(unstaffed.Kind, Is.EqualTo(ProductionReadinessKind.NoWorker));
        }

        [Test]
        public static void TypedFacilityFeatureCreatesItsDefaultPlanAndRejectsAnUnregisteredRecipe()
        {
            const string folder="Assets/Settings/World/SandboxContent/";
            var catalog=UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder+"WorldCatalog.asset"));
            var blueprint=UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(folder+"SmeltingKiln.asset"));
            var feature=ScriptableObject.CreateInstance<FacilityProductionPlanSO>();
            var recipe=AssetDatabase.LoadAssetAtPath<FacilityRecipeSO>(folder+"SmeltingRecipe.asset");
            var other=UnityEngine.Object.Instantiate(recipe);
            try
            {
                using(var data=new SerializedObject(feature))
                {
                    data.FindProperty("recipe").objectReferenceValue=recipe;
                    data.FindProperty("start").intValue=0;data.FindProperty("target").intValue=2;data.ApplyModifiedPropertiesWithoutUndo();
                }
                using(var data=new SerializedObject(blueprint))
                {
                    var rows=data.FindProperty("features");
                    rows.InsertArrayElementAtIndex(0);
                    rows.GetArrayElementAtIndex(0).objectReferenceValue=feature;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using(var data=new SerializedObject(catalog))
                {
                    var rows=data.FindProperty("facilities");bool found=false;
                    for(int i=0;i<rows.arraySize;i++)if((rows.GetArrayElementAtIndex(i).objectReferenceValue as FacilityBlueprintSO)?.Id==blueprint.Id)
                    {rows.GetArrayElementAtIndex(i).objectReferenceValue=blueprint;found=true;break;}
                    Assert.That(found,Is.True);data.ApplyModifiedPropertiesWithoutUndo();
                }
                var world=catalog.CreateWorld(20,3,new CellData(TerrainKind.Ground,CellArea.Interior));
                Place(world,"kiln",blueprint.Id,8);Assert.That(Plan(world).Target,Is.EqualTo(2));
                Assert.That(other.OrderKey,Is.EqualTo(recipe.OrderKey));
                using(var data=new SerializedObject(feature))
                {data.FindProperty("recipe").objectReferenceValue=other;data.ApplyModifiedPropertiesWithoutUndo();}
                Assert.Throws<ArgumentException>(()=>catalog.CreateWorld(20,3,new CellData(TerrainKind.Ground,CellArea.Interior)));
                using(var data=new SerializedObject(feature))
                {data.FindProperty("recipe").objectReferenceValue=AssetDatabase.LoadAssetAtPath<FacilityRecipeSO>(folder+"Ration plate recipe.asset");data.ApplyModifiedPropertiesWithoutUndo();}
                Assert.Throws<ArgumentException>(()=>catalog.CreateWorld(20,3,new CellData(TerrainKind.Ground,CellArea.Interior)));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(other);
                UnityEngine.Object.DestroyImmediate(feature);
                UnityEngine.Object.DestroyImmediate(blueprint);
                UnityEngine.Object.DestroyImmediate(catalog);
            }
        }
        [Test]
        public static void SharedStockCountsConveyorCargoOnlyOnceAndRefreshesAfterCommands()
        {
            var world=CreateSharedScene();
            Place(world,"belt","belt",16);Place(world,"depot","warehouse",17);
            Assert.That(Plan(world).Ready,Is.Zero); // Warm the shared projection before stock and reservation changes.
            Deposit(world,"belt","ingot",1);
            Assert.That(world.Facilities.IncomingUnits("depot","ingot"),Is.EqualTo(1));
            Assert.That(Plan(world).Ready,Is.EqualTo(1));
            Assert.That(Plan(world).Committed,Is.Zero,"An internal belt move is already in the settlement's physical stock.");
            Assert.That(Plan(world).Remaining,Is.EqualTo(2));
            Assert.That(world.Facilities.TryQueueProduction("kiln","ingot",1),Is.True);
            Assert.That(Plan(world).Committed,Is.EqualTo(1));
            Assert.That(world.Facilities.TryCancelProduction("kiln"),Is.True);
            Assert.That(Plan(world).Committed,Is.Zero);
            Assert.That(world.Facilities.TryWithdrawItem("belt","ingot",1),Is.True);
            Assert.That(Plan(world).Ready,Is.Zero);
        }
        [Test]
        public static void ReadingProductionDoesNotSelectWorkOrChangeTheSavedRefillCycle()
        {
            var world=CreateSharedScene();Deposit(world,"kiln","ingot",3);
            Assert.That(ResidentNeedTests.Save(world).industry.facilities.Single(n=>n.id=="kiln").production.plans[0].refilling,Is.True);
            for(int i=0;i<5;i++)Assert.That(world.Facilities.TryReadProduction("kiln",out _),Is.True);
            var after=ResidentNeedTests.Save(world).industry.facilities.Single(n=>n.id=="kiln").production;
            Assert.That(after.plans[0].refilling,Is.True);Assert.That(after.started,Is.False);Assert.That(after.automaticRecipe,Is.Null.Or.Empty);
            world.Tick(.1,Ambient);
            Assert.That(ResidentNeedTests.Save(world).industry.facilities.Single(n=>n.id=="kiln").production.plans[0].refilling,Is.False);
        }
        [Test]
        public static void TwoFacilitiesCountManualOrdersAndReservedOutputsOnceThenRefillAfterConsumption()
        {
            var world=CreateSharedScene();
            Assert.That(world.Facilities.TryQueueProduction("kiln","ingot",2),Is.True);
            for(int i=0;i<150;i++)
            {
                world.Tick(.1,Ambient);
                Assert.That(Stock(world,"ingot"),Is.LessThanOrEqualTo(3));
                Assert.That(Plan(world).Ready+Plan(world).Committed,Is.LessThanOrEqualTo(3));
            }
            Assert.That(Stock(world,"ingot"),Is.EqualTo(3));
            Assert.That(world.Facilities.ReadProductionQueue("kiln"),Is.Empty);
            world=Reload(world);Step(world,20);
            Assert.That(Stock(world,"ingot"),Is.EqualTo(3));
            foreach(var node in world.Facilities.Snapshots.ToArray())
            {int count=node.Inventory.Count("ingot");if(count>0)Assert.That(world.Facilities.TryWithdrawItem(node.Id,"ingot",count),Is.True);}
            Step(world);Assert.That(Stock(world,"ingot"),Is.EqualTo(3));
        }
        [Test]
        public static void ActiveAutomaticBatchPauseLowerTargetAndJsonRestoreKeepMaterialsAndManualQueue()
        {
            var world=CreateSharedScene();
            Assert.That(world.Facilities.TryPauseProductionPlan("kiln-b","ingot"),Is.True);
            Until(world,()=>Facility(world,"kiln").Progress>0,"Automatic kiln must reserve an actual batch.");
            Assert.That(Plan(world).InProgress,Is.EqualTo(1));
            world=Reload(world);Assert.That(Plan(world).InProgress,Is.EqualTo(1));
            int ore=Facility(world,"kiln").Inventory.Count("ore");
            Assert.That(Facility(world,"kiln").Inventory.Available("ore"),Is.EqualTo(ore-2));
            Assert.That(world.Facilities.TryPauseProductionPlan("kiln","ingot"),Is.True);
            Assert.That(Facility(world,"kiln").Inventory.Available("ore"),Is.EqualTo(ore));
            Assert.That(Plan(world).Committed,Is.Zero);
            Assert.That(world.Facilities.TryQueueProduction("kiln",MixedProductionOrderTests.StoneRecipe,2),Is.True);
            Assert.That(world.Facilities.TryCancelProduction("kiln"),Is.True);
            world=Reload(world);Assert.That(Plan(world).Paused,Is.True);
            Step(world,20);Assert.That(Stock(world,"ingot"),Is.Zero);
            Assert.That(world.Facilities.TrySetProductionPlan("kiln","ingot",0,1),Is.True);
            Step(world);Assert.That(Stock(world,"ingot"),Is.EqualTo(1));
            Assert.That(Facility(world,"kiln").Inventory.Count("ore"),Is.EqualTo(ore-2));
            var broken=ResidentNeedTests.Save(world);
            broken.industry.facilities.Single(s=>s.id=="kiln").production.plans[0].recipe="missing-recipe";
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(broken,world,out _,out var reason),Is.False);
            Assert.That(reason,Does.Contain("kiln"));Assert.That(Stock(world,"ingot"),Is.EqualTo(1));
        }
        [Test]
        public static void WholeBatchNetYieldDoesNotOvershootOddStockTargetsOrByproducts()
        {
            var world=CreateSharedScene();
            foreach(var id in new[]{"kiln","kiln-b"})Assert.That(world.Facilities.TryPauseProductionPlan(id,"ingot"),Is.True);
            Deposit(world,"kiln","stone",4);
            Assert.That(world.Facilities.TrySetProductionPlan("kiln",MixedProductionOrderTests.StoneRecipe,0,3),Is.True);
            Step(world);Assert.That(Stock(world,"dressed-stone"),Is.EqualTo(2));
            Assert.That(Plan(world,"kiln",MixedProductionOrderTests.StoneRecipe).Status,Is.EqualTo(ProductionRefillStatus.BatchTooLarge));
            Assert.That(world.Facilities.TrySetProductionPlan("kiln",MixedProductionOrderTests.StoneRecipe,0,4),Is.True);
            world=Reload(world);Step(world);Assert.That(Stock(world,"dressed-stone"),Is.EqualTo(4));
            Assert.That(world.Facilities.TrySetProductionPlan("kiln","ingot",0,2),Is.True);
            Step(world);Assert.That(Stock(world,"ingot"),Is.EqualTo(2));Assert.That(Stock(world,"slag"),Is.EqualTo(2));
        }
        [Test]
        public static void ExternalStockCancelsTheRedundantStaffedBatchBeforeAnotherOrderCanAdvance()
        {
            var world=MixedProductionOrderTests.CreateScene();
            Assert.That(world.Facilities.TrySetProductionPlan("kiln","ingot",0,1),Is.True);
            Until(world,()=>Facility(world,"kiln").Progress>0,"A resident must actually start automatic production.");
            Deposit(world,"kiln","ingot",1);
            Assert.That(world.Facilities.TryQueueProduction("kiln",MixedProductionOrderTests.StoneRecipe,2),Is.True);
            for(int tick=0;tick<60;tick++)
            {
                world.Tick(.1,Ambient);
                var saved=ResidentNeedTests.Save(world).industry.facilities.Single(n=>n.id=="kiln");
                Assert.That(saved.production.started && string.IsNullOrWhiteSpace(saved.production.worker),Is.False,
                    "A staffed batch must never run without its resident after reconciliation.");
            }
            world=Reload(world);Until(world,()=>Facility(world,"kiln").Inventory.Count("dressed-stone")==2,"The manual order must still finish.");
            Assert.That(Stock(world,"ingot"),Is.EqualTo(1));
            Assert.That(Facility(world,"kiln").Inventory.Count("ore"),Is.EqualTo(4),"The cancelled automatic batch must refund its ore.");
        }
        [Test]
        public static void IndividualClothingUsesTheSameStockPlanAndRetainsPhysicalIdentityAcrossReload()
        {
            var world=EquipmentWorldTests.Create();
            Place(world,"tailor","tailoring-workbench",6);
            Deposit(world,EquipmentWorldTests.Storage,"material:cloth",8);
            foreach(var actor in new[]{EquipmentWorldTests.Actor,EquipmentWorldTests.Other})
                Assert.That(world.Residents.TrySetWorkPriority(actor,ResidentWorkKinds.Production,1),Is.True);
            Assert.That(world.Facilities.TrySetProductionPlan("tailor","outfitting:shirt",0,2),Is.True);
            EquipmentWorldTests.Advance(world,()=>Plan(world,"tailor","outfitting:shirt").Ready==2);
            var all=new System.Collections.Generic.List<ItemInstanceView>();world.IndividualItems.Collect(null,all);
            var ids=all.Where(i=>i.Item==EquipmentWorldTests.Shirt).Select(i=>i.Id).ToArray();Assert.That(ids.Length,Is.EqualTo(2));
            Assert.That(Facility(world,"tailor").Inventory.Count(EquipmentWorldTests.Shirt),Is.Zero,"Individual goods must not become counted copies.");
            world=EquipmentWorldTests.Reload(world);Step(world,30);
            Assert.That(Plan(world,"tailor","outfitting:shirt").Ready,Is.EqualTo(2));
            all.Clear();world.IndividualItems.Collect(null,all);
            Assert.That(all.Where(i=>i.Item==EquipmentWorldTests.Shirt).Select(i=>i.Id),Is.EquivalentTo(ids));
        }
    }
}
