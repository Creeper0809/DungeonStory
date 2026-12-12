using System;
using DungeonStory.World.Content;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
namespace DungeonStory.Tests.WorldContracts
{
    public static class CombatSurfaceIceContractTests
    {
        [Test]
        public static void ActualColdStatusReactionFreezesOnlyExistingWetSurfaceAndRestoresThenThaws()
        {
            var catalog=Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset"));
            SurfacePrecipitationSO precipitation=null;
            try
            {
                using(var edit=new SerializedObject(catalog))
                {
                    edit.FindProperty("campaignScenario").objectReferenceValue=null;
                    precipitation=Object.Instantiate((SurfacePrecipitationSO)edit.FindProperty("surfacePrecipitation").objectReferenceValue);
                    using(var surface=new SerializedObject(precipitation)){surface.FindProperty("meltUnitsPerSecond").floatValue=20;surface.ApplyModifiedPropertiesWithoutUndo();}
                    edit.FindProperty("surfacePrecipitation").objectReferenceValue=precipitation;edit.ApplyModifiedPropertiesWithoutUndo();
                }
                var cell=new CellCoord(3,0);
                var world=catalog.CreateNewGame(12,5,new CellData(TerrainKind.Ground,CellArea.Interior),seed:207,
                    naturalEnvironment:new NaturalEnvironmentSetup(new LiquidDefinition("water"),new[]{new LiquidCellVolume(cell,"water",20)},null,null));
                const string actor="cold-surface-resident";
                Assert.That(world.Construction.Workforce.TryAdd(actor,cell,32,bodyPlanId:"body:human",
                    origin:new CharacterOriginProfile(91,Array.Empty<InitialProficiency>(),"빙판 검증 주민","beastfolk")),Is.True);
                Assert.That(world.Residents.TryEnroll(actor),Is.True);
                Assert.That(world.Bodies.TryAddCombatStatus(actor,"#combat-freeze",1),Is.True);
                Assert.That(world.SurfacePrecipitation.IceWaterEquivalentAt(cell),Is.EqualTo(20));
                Assert.That(world.Liquids.TotalUnits,Is.Zero);
                var saved=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var restored,out var reason),Is.True,reason);world=restored;
                Assert.That(world.SurfacePrecipitation.IceWaterEquivalentAt(cell),Is.EqualTo(20));
                const string dry="dry-cold-resident";
                Assert.That(world.Construction.Workforce.TryAdd(dry,new CellCoord(10,0),32,bodyPlanId:"body:human",
                    origin:new CharacterOriginProfile(92,Array.Empty<InitialProficiency>(),"마른 바닥 검증 주민","beastfolk")),Is.True);
                Assert.That(world.Bodies.TryAddCombatStatus(dry,"#combat-freeze",1),Is.True);
                Assert.That(world.SurfacePrecipitation.IceWaterEquivalentAt(new CellCoord(10,0)),Is.Zero);
                Assert.That(world.Environment.Query.TryGetValue(EnvironmentChannels.Temperature,cell,out float degrees),Is.True);
                Assert.That(degrees,Is.GreaterThan(0));
                for(int i=0;i<20;i++)world.Tick(world.WorkStepDurationSeconds,new EnvironmentStepInputs(20,70));
                Assert.That(world.SurfacePrecipitation.IceWaterEquivalentAt(cell),Is.Zero);
                Assert.That(world.Liquids.TotalUnits+world.SurfacePrecipitation.RetainedRainUnits,Is.EqualTo(20).Within(1e-6));
            }
            finally{Object.DestroyImmediate(precipitation);Object.DestroyImmediate(catalog);}
        }
    }
}
