using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Liquids;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ObservedRaidRiskContractTests
    {
        private sealed class Costs : ITraversalAdditionalCost
        {
            public long Revision {get;private set;}
            private long cost;
            public long ReadCost(CellCoord at)=>at==new CellCoord(2,0)?cost:0;
            internal void Observe(long value){cost=value;Revision++;}
        }
        private sealed class Passage : IBoundaryPassagePlan
        {
            public bool TryRead(BoundaryCoord edge,out CellBoundary opened,out long extraCost)
            {opened=new CellBoundary(BoundaryKind.Open);extraCost=50;return edge.Equals(new BoundaryCoord(2,0,BoundaryAxis.Vertical));}
        }
        [Test]
        public void RequestCostsRemainPersonalInvalidateCachesAndUseCentisecondsForOrdinaryPlannedAndBreachPaths()
        {
            var world=new WorldGridSimulation(5,1,new CellData(TerrainKind.Ground,CellArea.Interior),new[]{new GasDefinition(EnvironmentChannels.Smoke,.1f,1)});
            var neutral=new TraversalPolicy(walkCost:10);var costs=new Costs();var personal=neutral.WithAdditionalCost(costs);
            var prior=world.Navigation.FindPath(new CellCoord(0,0),new CellCoord(4,0),personal);
            Assert.That(prior.Cost,Is.EqualTo(40));long revision=world.Navigation.GetTraversalRevision(personal);
            costs.Observe(300);
            Assert.That(world.Navigation.GetTraversalRevision(personal),Is.Not.EqualTo(revision));
            Assert.That(world.Navigation.IsPathCurrent(prior,personal),Is.False);
            Assert.That(world.Navigation.FindPath(new CellCoord(0,0),new CellCoord(4,0),personal).Cost,Is.EqualTo(340));
            Assert.That(world.Navigation.FindPath(new CellCoord(0,0),new CellCoord(4,0),neutral).Cost,Is.EqualTo(40));
            Assert.That(world.Navigation.TryReadPlannedWalkCost(new TraversalStep(new CellCoord(1,0),new CellCoord(2,0)),personal,out long planned),Is.True);
            Assert.That(planned,Is.EqualTo(310));
            Assert.That(world.TryChangeBoundaries(new[]{new BoundaryEdit(new BoundaryCoord(2,0,BoundaryAxis.Vertical),new CellBoundary(BoundaryKind.Wall))},out _,out _),Is.True);
            Assert.That(world.Navigation.TryPlanBoundaryPassage(new CellCoord(0,0),new CellCoord(4,0),personal,new Passage(),out var breach),Is.True);
            Assert.That(breach.TotalCost,Is.EqualTo(390));
            costs.Observe(-1);
            Assert.Throws<InvalidOperationException>(()=>world.Navigation.TryGetStepCost(new TraversalStep(new CellCoord(3,0),new CellCoord(2,0)),personal,out _));
        }
        [Test]
        public void ActualActivationRecordsOnlyPreEffectVisibleWitnessesAndPersonalMemorySurvivesJsonThenExpires()
        {
            var temporary=new List<Object>();T Clone<T>(T value)where T:Object{var copy=Object.Instantiate(value);temporary.Add(copy);return copy;}
            var policy=ScriptableObject.CreateInstance<RaidRiskPolicySO>();temporary.Add(policy);
            using(var data=new SerializedObject(policy))
            {data.FindProperty("observationRange").doubleValue=100;data.FindProperty("memorySeconds").doubleValue=2;data.FindProperty("weight").doubleValue=1;data.FindProperty("trapCentiseconds").intValue=1000;data.ApplyModifiedPropertiesWithoutUndo();}
            var heat=ScriptableObject.CreateInstance<TrapHeatEffectSO>();temporary.Add(heat);
            var catalog=Clone(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset"));
            try
            {
                using(var data=new SerializedObject(catalog))
                {
                    data.FindProperty("campaignScenario").objectReferenceValue=null;data.FindProperty("encounters").objectReferenceValue=null;
                    var kinds=data.FindProperty("invaders");bool troopFound=false;
                    for(int i=0;i<kinds.arraySize;i++)
                    {
                        var source=(InvaderBlueprintSO)kinds.GetArrayElementAtIndex(i).objectReferenceValue;if(source.Id!="combat-invader:formation-0")continue;
                        var troop=Clone(source);using var edit=new SerializedObject(troop);edit.FindProperty("risk").objectReferenceValue=policy;
                        // This observer fixture needs a real body and garments, not a weapon.
                        // Keep direct-admission mass within its actual default bag capacity.
                        var gear=edit.FindProperty("equipment");gear.arraySize=2;
                        gear.GetArrayElementAtIndex(0).objectReferenceValue=AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Equipment/Underwear item.asset");
                        gear.GetArrayElementAtIndex(1).objectReferenceValue=AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Equipment/Shirt item.asset");
                        edit.ApplyModifiedPropertiesWithoutUndo();kinds.GetArrayElementAtIndex(i).objectReferenceValue=troop;troopFound=true;
                    }
                    Assert.That(troopFound,Is.True);
                    var facilities=data.FindProperty("facilities");bool trapFound=false;
                    for(int i=0;i<facilities.arraySize;i++)
                    {
                        var source=(FacilityBlueprintSO)facilities.GetArrayElementAtIndex(i).objectReferenceValue;if(source.Id!="combat-facility:stun")continue;
                        var blueprint=Clone(source);facilities.GetArrayElementAtIndex(i).objectReferenceValue=blueprint;
                        using var edit=new SerializedObject(blueprint);var features=edit.FindProperty("features");
                        for(int j=0;j<features.arraySize;j++)
                        {
                            var field=features.GetArrayElementAtIndex(j);if(field.objectReferenceValue is not FacilityTrapSO original)continue;
                            var trap=Clone(original);field.objectReferenceValue=trap;using var trapData=new SerializedObject(trap);
                            var frame=Clone((TrapFrameSO)trapData.FindProperty("frame").objectReferenceValue);trapData.FindProperty("frame").objectReferenceValue=frame;
                            using var frameData=new SerializedObject(frame);frameData.FindProperty("rearmSeconds").doubleValue=100;
                            var effects=frameData.FindProperty("fixedEffects");effects.arraySize=1;effects.GetArrayElementAtIndex(0).objectReferenceValue=heat;
                            var sensor=Clone((DefenseSensorSO)frameData.FindProperty("area").objectReferenceValue);using(var sensorData=new SerializedObject(sensor)){sensorData.FindProperty("rangeCells").intValue=6;sensorData.ApplyModifiedPropertiesWithoutUndo();}
                            frameData.FindProperty("area").objectReferenceValue=sensor;frameData.ApplyModifiedPropertiesWithoutUndo();trapData.ApplyModifiedPropertiesWithoutUndo();trapFound=true;
                        }
                        edit.ApplyModifiedPropertiesWithoutUndo();
                    }
                    Assert.That(trapFound,Is.True);data.ApplyModifiedPropertiesWithoutUndo();
                }
                var world=catalog.CreateNewGame(40,5,new CellData(TerrainKind.Ground,CellArea.Interior),seed:207,naturalEnvironment:new NaturalEnvironmentSetup(new LiquidDefinition("water"),Array.Empty<LiquidCellVolume>(),null,null));
                var walls=Enumerable.Range(0,5).Select(y=>new BoundaryEdit(new BoundaryCoord(10,y,BoundaryAxis.Vertical),new CellBoundary(BoundaryKind.Wall))).ToArray();
                Assert.That(world.TryChangeBoundaries(walls,out _,out var failure),Is.True,failure.ToString());
                Assert.That(world.Facilities.TryPlaceForSetup("observed-trap","combat-facility:stun",new CellCoord(5,0),0,out var reason),Is.True,reason);
                Assert.That(world.DefenseTuning.TrySetArmed("observed-trap",true,out reason),Is.True,reason);
                Assert.That(world.Defense.TryEnter("combat-invader:formation-0",new CellCoord(0,0),new CellCoord(8,0)),Is.True);
                string visible=world.Defense.ReadInvader(0).CharacterId;
                Assert.That(world.Defense.TryEnter("combat-invader:formation-0",new CellCoord(39,0),new CellCoord(30,0)),Is.True);
                string hidden=world.Defense.ReadInvader(1).CharacterId;var trapCell=new CellCoord(5,0);
                Assert.That(world.Defense.ReadObservedRisk(visible,trapCell),Is.Zero,"Placement is not an observation.");
                for(int i=0;i<200&&world.Defense.Shots==0;i++)world.Tick(.1,new EnvironmentStepInputs(20,70));
                Assert.That(world.Defense.Shots,Is.GreaterThan(0));
                Assert.That(world.Defense.ReadObservedRisk(visible,trapCell),Is.EqualTo(1000));
                Assert.That(world.Defense.ReadObservedRisk(hidden,trapCell),Is.Zero,"An occluded actor never inherits another actor's observation.");
                Assert.That(world.Defense.TryReadSiegeTraversal(visible,out var traversal),Is.True);
                var step=new TraversalStep(new CellCoord(4,0),trapCell);
                Assert.That(world.Navigation.TryGetStepCost(step,traversal,out long informed),Is.True);
                Assert.That(world.Navigation.TryGetStepCost(step,traversal.WithAdditionalCost(null),out long neutral),Is.True);
                Assert.That(informed-neutral,Is.EqualTo(1000));
                var save=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                Assert.That(save.defense.invaders.Single(row=>row.characterId==visible).risks.Length,Is.GreaterThan(0));
                Assert.That(save.defense.invaders.Single(row=>row.characterId==hidden).risks,Is.Empty);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,world,out var restored,out reason),Is.True,reason);world=restored;
                Assert.That(world.Defense.ReadObservedRisk(visible,trapCell),Is.EqualTo(1000));
                Assert.That(world.Defense.ReadObservedRisk(hidden,trapCell),Is.Zero);
                save.defense.invaders.Single(row=>row.characterId==visible).risks[0].remaining=3;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,world,out _,out reason),Is.False);
                world.Tick(2.1,new EnvironmentStepInputs(20,70));
                Assert.That(world.Defense.ReadObservedRisk(visible,trapCell),Is.Zero);
            }
            finally{foreach(var value in temporary)Object.DestroyImmediate(value);}
        }
    }
}
