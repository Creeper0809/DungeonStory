using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.Travel;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
namespace DungeonStory.Tests.WorldContracts
{
    public sealed class HostileCaptureContractTests
    {
        private const string Victim="capture-contract-resident";
        private const string Troop="combat-invader:purification-capture";
        private static readonly EnvironmentStepInputs Air=new(20,70);
        private sealed class Scene
        {
            internal GridWorld World;
            internal string Captor;
            internal Scene()
            {
                var catalog=Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset"));
                Assert.That(catalog,Is.Not.Null);ResidentRoutineSO routine=null;
                try
                {
                    using(var edit=new SerializedObject(catalog))
                    {
                        edit.FindProperty("campaignScenario").objectReferenceValue=null;
                        edit.FindProperty("raidRoute").objectReferenceValue=AssetDatabase.LoadAssetAtPath<RaidRouteSO>("Assets/Settings/World/SandboxContent/Campaign/Capital raid route.asset");
                        routine=Object.Instantiate((ResidentRoutineSO)edit.FindProperty("residentRoutine").objectReferenceValue);
                        using(var needs=new SerializedObject(routine)){ResidentNeedTests.HoldNeedsAtFraction(needs,.8f);needs.FindProperty("startingTraitGroups").arraySize=0;needs.ApplyModifiedPropertiesWithoutUndo();}
                        edit.FindProperty("residentRoutine").objectReferenceValue=routine;edit.ApplyModifiedPropertiesWithoutUndo();
                    }
                    World=catalog.CreateNewGame(20,4,new CellData(TerrainKind.Ground,CellArea.Interior),seed:207,
                        naturalEnvironment:new NaturalEnvironmentSetup(new DungeonStory.World.Liquids.LiquidDefinition("water"),
                            Array.Empty<DungeonStory.World.Liquids.LiquidCellVolume>(),null,null));
                }
                finally{Object.DestroyImmediate(routine);Object.DestroyImmediate(catalog);}
                Assert.That(World.Construction.Workforce.TryAdd(Victim,new CellCoord(7,0),32,bodyPlanId:"body:human",
                    origin:new CharacterOriginProfile(91,Array.Empty<InitialProficiency>(),"포획 검증 주민","beastfolk")),Is.True);
                Assert.That(World.Residents.TryEnroll(Victim),Is.True);
                Assert.That(World.TryGrantStartingEquipmentForSetup(Victim,new[]{"equipment-item:clothing:shirt"}),Is.True);
                Assert.That(World.Defense.TryEnter(Troop,new CellCoord(0,0),new CellCoord(17,0)),Is.True);
                Captor=World.Defense.ReadInvader(0).CharacterId;
            }
            internal void Step()=>World.Tick(.1,Air);
            internal void Until(Func<bool> predicate)
            {for(int i=0;i<1200;i++){if(predicate())return;Step();}Assert.Fail("The actual capture path did not reach its expected state: "+World.Defense.ReadHostileCaptureFailure(Captor));}
            internal bool Carrying()=>World.Defense.TryReadHostileCapture(Captor,out var victim,out bool carried)&&victim==Victim&&carried;
            internal GridWorldSaveData Save()=>GridWorldPersistence.CaptureForSceneReload(World);
            internal void Reload()
            {
                var data=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(Save()));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data,World,out var restored,out var reason),Is.True,reason);World=restored;
            }
        }
        [Test]
        public void RealNonlethalAttackPickupAndCarrySurviveJsonThenBecomeOneCaptiveJourney()
        {
            var scene=new Scene();scene.Until(scene.Carrying);
            Assert.That(scene.World.Bodies.TryReadVitals(Victim,out var vitals),Is.True);Assert.That(vitals.IsDowned,Is.True);
            var identities=new List<ItemInstanceView>();scene.World.IndividualItems.Collect(IndividualContainerKey.Character(Victim),identities);
            string[] ids=identities.Select(item=>item.Id).ToArray();Assert.That(ids.Length,Is.GreaterThan(0));
            Assert.That(scene.World.Construction.Workforce.TryReadWorker(Victim,out var before),Is.True);Assert.That(before.IsCarried,Is.True);
            scene.Reload();Assert.That(scene.Carrying(),Is.True);
            scene.Until(()=>scene.World.Construction.Workforce.HasCapturedResident(Victim));
            Assert.That(scene.World.Construction.Workforce.TryReadWorker(Victim,out _),Is.False);
            var save=scene.Save();var resident=save.construction.workers.Single(worker=>worker.id==Victim);
            Assert.That(scene.World.Medicine.TryReadRescue(Victim,out _),Is.False,"Departure releases the actual local rescue owner before capture.");
            Assert.That(resident.capturedAway,Is.True);Assert.That(resident.body,Is.Not.Null);
            Assert.That(save.fortBodies.Any(body=>body.id==Victim),Is.False,"The workforce record retains the resident's single body save.");
            Assert.That(save.awayBodies.Any(body=>body.id==Victim),Is.False);
            var parties=save.travel.parties;
            var prisoner=parties.Single(party=>party.members.Contains(Victim));
            Assert.That(prisoner.captured,Is.True);Assert.That(prisoner.following,Is.Not.Null.And.Not.Empty);
            Assert.That(parties.Single(party=>party.id==prisoner.following).members,Does.Contain(scene.Captor));
            Assert.That(save.journeyPopulation.origins.Single(origin=>origin.party==prisoner.following).localCaptureReturn,Is.True);
            scene.Reload();Assert.That(scene.World.Construction.Workforce.HasCapturedResident(Victim),Is.True);
            identities.Clear();scene.World.IndividualItems.Collect(IndividualContainerKey.Character(Victim),identities);
            Assert.That(identities.Select(item=>item.Id),Is.EquivalentTo(ids));
            var invalid=scene.Save();invalid.construction.workers.Single(worker=>worker.id==Victim).capturedAway=false;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalid,scene.World,out _,out _),Is.False);
            invalid=scene.Save();invalid.journeyPopulation.origins.Single(origin=>origin.party==prisoner.following).localCaptureReturn=false;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalid,scene.World,out _,out _),Is.False,"The return mission owner must survive save and restore.");
            invalid=scene.Save();invalid.journeyPopulation.origins.Single(origin=>origin.party==prisoner.id).localCaptureReturn=true;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalid,scene.World,out _,out _),Is.False,"A captive cannot claim ownership of the carrier mission.");
        }
        [Test]
        public void CancellingActualCarryReleasesAtItsCurrentPositionAndRestoresWithoutDuplicatingTheResident()
        {
            var scene=new Scene();scene.Until(scene.Carrying);scene.Step();
            Assert.That(scene.World.Defense.TryCancelHostileCapture(scene.Captor),Is.True);
            Assert.That(scene.World.Defense.TryReadHostileCapture(scene.Captor,out _,out _),Is.False);
            Assert.That(scene.World.Construction.Workforce.TryReadWorker(Victim,out var released),Is.True);
            Assert.That(released.IsCarried,Is.False);Assert.That(scene.World.Construction.Workforce.HasCapturedResident(Victim),Is.False);
            Assert.That(scene.World.Construction.Workforce.TryReadMotion(Victim,out var motion),Is.True);Assert.That(motion.Active,Is.True);
            scene.Reload();
            Assert.That(scene.World.Construction.Workforce.TryReadWorker(Victim,out var restored),Is.True);
            Assert.That(restored.IsCarried,Is.False);
            Assert.That(scene.Save().construction.workers.Count(worker=>worker.id==Victim),Is.EqualTo(1));
        }
    }
}
