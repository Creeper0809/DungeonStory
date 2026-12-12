using System;
using DungeonStory.World.Liquids;
using DungeonStory.World.Residents;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class TrapCombatRotationContractTests
    {
        [Test]
        public static void AuthoredRepeatedKnockbackBuildsResistanceThenBrieflyGatesAndResumesAfterJson()
        {
            var clones=new System.Collections.Generic.List<Object>();
            T Clone<T>(T value)where T:Object{var copy=Object.Instantiate(value);clones.Add(copy);return copy;}
            var catalog=Clone(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset"));
            try
            {
                using(var edit=new SerializedObject(catalog))
                {
                    edit.FindProperty("campaignScenario").objectReferenceValue=null;
                    var facilities=edit.FindProperty("facilities");
                    for(int i=0;i<facilities.arraySize;i++)
                    {
                        var field=facilities.GetArrayElementAtIndex(i);var source=(FacilityBlueprintSO)field.objectReferenceValue;
                        if(source.Id!="combat-facility:knockback")continue;
                        var blueprint=Clone(source);field.objectReferenceValue=blueprint;
                        using var blueprintData=new SerializedObject(blueprint);var features=blueprintData.FindProperty("features");
                        for(int j=0;j<features.arraySize;j++)
                        {
                            var feature=features.GetArrayElementAtIndex(j);if(feature.objectReferenceValue is not FacilityTrapSO original)continue;
                            var trap=Clone(original);feature.objectReferenceValue=trap;
                            using var trapData=new SerializedObject(trap);var frame=Clone((TrapFrameSO)trapData.FindProperty("frame").objectReferenceValue);
                            trapData.FindProperty("frame").objectReferenceValue=frame;
                            using var frameData=new SerializedObject(frame);
                            // One rearm per authority tick isolates individual impulses. A wide sensor keeps the moving body observable.
                            frameData.FindProperty("rearmSeconds").doubleValue=.1;
                            var sensor=Clone((DefenseSensorSO)frameData.FindProperty("area").objectReferenceValue);
                            using(var sensorData=new SerializedObject(sensor)){sensorData.FindProperty("rangeCells").intValue=30;sensorData.ApplyModifiedPropertiesWithoutUndo();}
                            frameData.FindProperty("area").objectReferenceValue=sensor;frameData.ApplyModifiedPropertiesWithoutUndo();trapData.ApplyModifiedPropertiesWithoutUndo();
                        }
                        blueprintData.ApplyModifiedPropertiesWithoutUndo();
                    }
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                var world=catalog.CreateNewGame(40,5,new CellData(TerrainKind.Ground,CellArea.Interior),seed:207,
                    naturalEnvironment:new NaturalEnvironmentSetup(new LiquidDefinition("water"),Array.Empty<LiquidCellVolume>(),null,null));
                Assert.That(world.Facilities.TryPlaceForSetup("repeat-trap","combat-facility:knockback",new CellCoord(5,0),0,out var reason),Is.True,reason);
                Assert.That(world.DefenseTuning.TrySetArmed("repeat-trap",true,out reason),Is.True,reason);
                Assert.That(world.Defense.TryEnter("combat-invader:formation-0",new CellCoord(0,0),new CellCoord(37,0)),Is.True);
                string actor=world.Defense.ReadInvader(0).CharacterId;
                double Velocity()=>GridWorldPersistence.CaptureForSceneReload(world).defense.invaders.Single(row=>row.characterId==actor).motion?.velocityX??0;
                void Step()=>world.Tick(world.WorkStepDurationSeconds,new EnvironmentStepInputs(20,70));
                int previousShots=world.Defense.Shots;
                for(int i=0;i<150 && world.Bodies.ReadCombatStatus(actor,"#combat-balance")==0;i++){previousShots=world.Defense.Shots;Step();}
                double first=Velocity();Assert.That(first,Is.GreaterThan(0));
                int firstShots=world.Defense.Shots;
                Assert.That(firstShots,Is.EqualTo(previousShots+1),"The first observed resistance change must come from exactly one activation.");
                Assert.That(world.Bodies.ReadCombatStatus(actor,"#combat-balance"),Is.EqualTo(1).Within(.001));
                Step();double second=Velocity();double resistance=world.Bodies.ReadCombatStatus(actor,"#combat-balance");
                TestContext.WriteLine(FormattableString.Invariant($"first shots={firstShots} status=1 vx={first:R}; second shots={world.Defense.Shots} status={resistance:R} vx={second:R}; elapsed={world.WorkStepDurationSeconds:R}"));
                Assert.That(world.Defense.Shots,Is.EqualTo(firstShots+1),"The second velocity sample must include exactly one additional activation.");
                Assert.That(resistance,Is.GreaterThan(1));Assert.That(second,Is.GreaterThan(first));
                double friction=AssetDatabase.LoadAssetAtPath<ForcedMotionProfileSO>("Assets/Settings/World/Demo/CombatComposition/Forced motion.asset").Compile().Friction;
                Assert.That(second-first+friction*world.WorkStepDurationSeconds,Is.LessThan(first),"The second actual impulse adds less velocity as resistance accumulates.");
                for(int i=0;i<8 && world.Bodies.ReadCombatStatus(actor,"#combat-steady")==0;i++)Step();
                Assert.That(world.Bodies.ReadCombatStatus(actor,"#combat-balance"),Is.GreaterThanOrEqualTo(3));
                Assert.That(world.Bodies.ReadCombatStatus(actor,"#combat-steady"),Is.GreaterThan(0));
                resistance=world.Bodies.ReadCombatStatus(actor,"#combat-balance");double gated=Velocity();Step();
                Assert.That(world.Bodies.ReadCombatStatus(actor,"#combat-balance"),Is.LessThan(resistance));Assert.That(Velocity(),Is.LessThanOrEqualTo(gated));
                Assert.That(world.DefenseTuning.TrySetArmed("repeat-trap",false,out reason),Is.True,reason);
                double savedResistance=world.Bodies.ReadCombatStatus(actor,"#combat-balance");
                var saved=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var restored,out reason),Is.True,reason);world=restored;
                Assert.That(world.Bodies.ReadCombatStatus(actor,"#combat-balance"),Is.EqualTo(savedResistance).Within(.001));
                Assert.That(world.Bodies.ReadCombatStatus(actor,"#combat-steady"),Is.GreaterThan(0));
                for(int i=0;i<8;i++)Step();
                Assert.That(world.Bodies.ReadCombatStatus(actor,"#combat-steady"),Is.Zero);
                resistance=world.Bodies.ReadCombatStatus(actor,"#combat-balance");Assert.That(resistance,Is.LessThan(savedResistance));
                Assert.That(world.DefenseTuning.TrySetArmed("repeat-trap",true,out reason),Is.True,reason);Step();
                Assert.That(world.Bodies.ReadCombatStatus(actor,"#combat-balance"),Is.GreaterThan(resistance),"A real hit is accepted again after the short steady interval.");
            }
            finally{for(int i=clones.Count-1;i>=0;i--)Object.DestroyImmediate(clones[i]);}
        }
        [Test]
        public static void AuthoredStunIgnoresNearbyResidentAndOnlyStunsEnteringHostile()
        {
            var catalog=Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset"));
            try
            {
                using(var edit=new SerializedObject(catalog))
                {edit.FindProperty("campaignScenario").objectReferenceValue=null;edit.ApplyModifiedPropertiesWithoutUndo();}
                var world=catalog.CreateNewGame(20,5,new CellData(TerrainKind.Ground,CellArea.Interior),seed:207,
                    naturalEnvironment:new NaturalEnvironmentSetup(new LiquidDefinition("water"),Array.Empty<LiquidCellVolume>(),null,null));
                const string resident="trap-friendly-resident";
                Assert.That(world.Construction.Workforce.TryAdd(resident,new CellCoord(5,0),32,bodyPlanId:"body:human",
                    origin:new CharacterOriginProfile(91,Array.Empty<InitialProficiency>(),"함정 검증 주민","beastfolk")),Is.True);
                Assert.That(world.Facilities.TryPlaceForSetup("stun-trap","combat-facility:stun",new CellCoord(5,0),0,out var reason),Is.True,reason);
                Assert.That(world.DefenseTuning.TrySetArmed("stun-trap",true,out reason),Is.True,reason);
                for(int i=0;i<20;i++)world.Tick(world.WorkStepDurationSeconds,new EnvironmentStepInputs(20,70));
                Assert.That(world.Defense.Shots,Is.Zero,"A nearby ally must not activate the actual authored trap.");
                Assert.That(world.Bodies.ReadCombatStatus(resident,"#combat-stun"),Is.Zero);
                Assert.That(world.Defense.TryEnter("combat-invader:formation-0",new CellCoord(0,0),new CellCoord(17,0)),Is.True);
                string enemy=world.Defense.ReadInvader(0).CharacterId;
                for(int i=0;i<300 && world.Bodies.ReadCombatStatus(enemy,"#combat-stun")==0;i++)
                    world.Tick(world.WorkStepDurationSeconds,new EnvironmentStepInputs(20,70));
                Assert.That(world.Defense.Shots,Is.GreaterThan(0));
                Assert.That(world.Bodies.ReadCombatStatus(enemy,"#combat-stun"),Is.GreaterThan(0));
                Assert.That(world.Bodies.ReadCombatStatus(resident,"#combat-stun"),Is.Zero,"The ally remains excluded when an enemy activates the same trap.");
            }
            finally{Object.DestroyImmediate(catalog);}
        }
        [TestCase(0,1)]
        [TestCase(2,-1)]
        public static void AuthoredKnockbackUsesInstalledRotationAfterJsonRestore(int rotation,int sign)
        {
            var catalog=Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset"));
            try
            {
                using(var edit=new SerializedObject(catalog))
                {edit.FindProperty("campaignScenario").objectReferenceValue=null;edit.ApplyModifiedPropertiesWithoutUndo();}
                var world=catalog.CreateNewGame(20,5,new CellData(TerrainKind.Ground,CellArea.Interior),seed:207,
                    naturalEnvironment:new NaturalEnvironmentSetup(new LiquidDefinition("water"),Array.Empty<LiquidCellVolume>(),null,null));
                Assert.That(world.Facilities.TryPlaceForSetup("rotated-trap","combat-facility:knockback",new CellCoord(5,0),rotation,out var reason),Is.True,reason);
                Assert.That(world.DefenseTuning.TrySetArmed("rotated-trap",true,out reason),Is.True,reason);
                var saved=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                Assert.That(saved.industry.facilities.Single(facility=>facility.id=="rotated-trap").rotation,Is.EqualTo(rotation));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var restored,out reason),Is.True,reason);world=restored;
                Assert.That(GridWorldPersistence.CaptureForSceneReload(world).industry.facilities.Single(facility=>facility.id=="rotated-trap").rotation,Is.EqualTo(rotation));
                Assert.That(world.Defense.TryEnter("combat-invader:formation-0",new CellCoord(0,0),new CellCoord(17,0)),Is.True);
                string actor=world.Defense.ReadInvader(0).CharacterId;
                for(int tick=0;tick<300;tick++)
                {
                    world.Tick(.05,new EnvironmentStepInputs(20,70));
                    if(!world.Defense.TryReadMotion(actor,out var motion)||!motion.Active)continue;
                    var imparted=GridWorldPersistence.CaptureForSceneReload(world).defense.invaders.Single(invader=>invader.characterId==actor).motion;
                    Assert.That(imparted.velocityX*sign,Is.GreaterThan(0),"The actual trap must impart velocity before the next movement tick.");
                    world.Tick(world.WorkStepDurationSeconds,new EnvironmentStepInputs(20,70));
                    Assert.That(world.Defense.TryReadMotion(actor,out var next),Is.True);
                    Assert.That((next.X-motion.X)*sign,Is.GreaterThan(0),"The authored local direction must rotate with the installed facility.");return;
                }
                Assert.Fail("The actual authored trap did not impart motion to its entering target.");
            }
            finally{Object.DestroyImmediate(catalog);}
        }
    }
}
