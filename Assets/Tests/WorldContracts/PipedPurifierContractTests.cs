using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class PipedPurifierContractTests
    {
        [Test]
        public void ActualPurifierRequiresPowerAndConsumesFiniteFluidOnceAcrossReload()
        {
            var catalog=AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var cells=new CellData[120];
            for(int i=0;i<cells.Length;i++)cells[i]=new CellData(TerrainKind.Ground,i<20?CellArea.Blocked:CellArea.Interior);
            var world=catalog.CreateWorld(20,6,new CellData(TerrainKind.Ground,CellArea.Interior),null,Array.Empty<BuilderProfileSO>(),cells,
                new NaturalEnvironmentSetup(new LiquidDefinition("water"),Array.Empty<LiquidCellVolume>(),Array.Empty<ResourceSiteDefinition>(),Array.Empty<ResourceSitePlacement>()));
            void Place(string id,string definition,int x,int y)
            {Assert.That(world.Facilities.TryPlaceForSetup(id,definition,new CellCoord(x,y),0,out var reason),Is.True,reason);}
            Place("generator","wood-generator",1,1);Place("purifier","water-purifier",6,1);
            Place("wire-a","wire",4,1);Place("wire-b","wire",5,1);
            FacilitySnapshot Read(){Assert.That(world.Facilities.TryGetSnapshot("purifier",out var node),Is.True);return node;}
            foreach(var recipe in Read().Definition.ProductionOptions)
                if(world.Facilities.TryReadProductionPlan("purifier",recipe.Key,out _))world.Facilities.TryPauseProductionPlan("purifier",recipe.Key);
            Assert.That(Read().Definition.ProductionOptions.Any(r=>r.Key=="purify-drinking-water"),Is.True,"The existing bucket recipe remains available.");
            Assert.That(world.Facilities.TryFillFluid("purifier","water",8),Is.True);
            Assert.That(world.Facilities.TrySetProductionPlan("purifier","purify-piped-drinking-water",0,8),Is.True);
            var ambient=new EnvironmentStepInputs(20,70);
            for(int i=0;i<100;i++)world.Tick(.1,ambient);
            Assert.That(Read().FluidUnits,Is.EqualTo(8));Assert.That(Read().Inventory.Count("drinking-water"),Is.Zero);
            Assert.That(world.Facilities.TryDepositItem("generator","wood",6),Is.True);
            for(int i=0;i<100 && Read().Progress==0;i++)world.Tick(.1,ambient);
            Assert.That(Read().Progress,Is.GreaterThan(0));
            var saved=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out var error),Is.True,error);world=loaded;
            for(int i=0;i<150;i++)world.Tick(.1,ambient);
            Assert.That(Read().FluidUnits,Is.Zero);Assert.That(Read().Inventory.Count("drinking-water"),Is.EqualTo(8));
            for(int i=0;i<100;i++)world.Tick(.1,ambient);
            Assert.That(Read().Inventory.Count("drinking-water"),Is.EqualTo(8));
        }
    }
}
