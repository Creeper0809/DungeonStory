using System;
using DungeonStory.World.Runtime;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Combat;
using DungeonStory.World.Content;
using DungeonStory.World.Equipment;
using DungeonStory.World.Environment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class WeaponPhysiologyMigrationTests
    {
        [Test] public void ActualManaAndSuppressionSurviveJsonRestore_AndBlockedManaDoesNotSpend()
        {
            var world = EquipmentWorldTests.Create(); string actor = EquipmentWorldTests.Actor;
            Assert.That(world.Bodies.TryReadCombatVitals(actor,out var initial), Is.True); Assert.That(initial.MaximumMana, Is.GreaterThan(0));
            // Restore is the public world boundary for this controlled persisted-state fixture.
            var saved=GridWorldPersistence.CaptureForSceneReload(world);
            var body=saved.construction.workers.Single(w=>w.id==actor).body;
            var people=CombatPopulation(body.planId);
            Assert.That(people.TryRestore(actor,default,body,saved.version,out var person),Is.True);
            Assert.That(people.TrySpendCombatMana(actor,8),Is.True);
            Assert.That(people.TryApplyCombatStatus(actor,30,0,2,0,0),Is.True);
            Assert.That(people.TrySpendCombatMana(actor,1),Is.False);
            saved.construction.workers.Single(w=>w.id==actor).body=person.CaptureBody();
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var rebuilt,out var reason),Is.True,reason);
            world=rebuilt;
            world = EquipmentWorldTests.Reload(world);
            Assert.That(world.Bodies.TryReadCombatVitals(actor,out var value), Is.True);
            Assert.That(value.Mana, Is.EqualTo(initial.Mana-8)); Assert.That(value.ManaBlocked, Is.True); Assert.That(value.Suppression, Is.EqualTo(30));
            for(int i=0;i<30;i++) world.Tick(.1,new EnvironmentStepInputs(20,70));
            Assert.That(world.Bodies.TryReadCombatVitals(actor,out value), Is.True);
            Assert.That(value.Mana, Is.GreaterThan(initial.Mana-8)); Assert.That(value.ManaBlocked, Is.False); Assert.That(value.Suppression, Is.Zero);
        }
        [Test] public void OriginalLongswordStatsAndLegacyHandBindingsPreserveTheSamePhysicalItem()
        {
            var world = EquipmentWorldTests.Create(); string actor = EquipmentWorldTests.Actor;
            Assert.That(world.TryGrantStartingEquipmentForSetup(actor,new[]{"equipment-item:weapon:longsword"}), Is.True);
            Assert.That(world.EquipmentQuery.TryReadWeapon(actor,out var weapon), Is.True);
            var verb = weapon.Definition.Verbs[0];
            Assert.That(verb.Damage,Is.EqualTo(10)); Assert.That(verb.Penetration,Is.EqualTo(7)); Assert.That(verb.Seconds,Is.EqualTo(1.05).Within(1e-6));
            Assert.That(weapon.Definition.MaximumRange,Is.EqualTo(1));
            var hands = new List<BodyAttachmentPoint>(); world.Bodies.CollectCompatibleAttachments(actor,"attachment:hand",.25,hands);
            var save = GridWorldPersistence.CaptureForSceneReload(world); save.version = 71;
            save.loadout.equipped[0].bindings = hands.Select(p=>new SavedEquipmentBinding {slot=p.Slot,kind="attachment:hand",minimumFunction=.25}).ToArray();
            save = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(save));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,world,out var restored,out var why),Is.True,why);
            Assert.That(restored.EquipmentQuery.ReadLoadout(actor).Single().Instance,Is.EqualTo(weapon.Instance));
            Assert.That(restored.EquipmentQuery.ReadLoadout(actor).Single().Bindings.Count,Is.EqualTo(1));
            save.version = 72;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,world,out _,out _),Is.False,"Malformed current-version mounts must still be rejected.");
        }
        [Test] public void RawDamageUsesArmorPenetrationAndDurabilityInTheEquipmentOwner()
        {
            double Strike(double penetration) {
                var items = new ItemInstances(_=>true); items.RegisterContainer("bag",new StockInventory(8,requiresIdentity:_=>true));
                var runtime = new EquipmentRuntime(items,new ArmorBody(),_=>"bag",()=>true,null);
                runtime.Configure(new[]{new EquipmentDefinition("plate","plate","plate",new EquipmentLayer("armor",0),
                    new[]{new EquipmentMountRequirement("torso")},new[]{"torso"},new[]{EquipmentFeatures.RatedArmor(100,100,100,100)})});
                Assert.That(items.TryCreate("bag","plate",out var id),Is.True); Assert.That(runtime.TryWearInitial("b",id,out var why),Is.True,why);
                double injury=((IBodyDamageProtection)runtime.Protection).ResolveDamage("b","chest",new BodyDamage(100,penetration,BodyDamageKind.Pierce),100);
                Assert.That(items.TryRead(id,out var item),Is.True); Assert.That(item.Condition,Is.LessThan(1)); return injury;
            }
            Assert.That(Strike(25),Is.EqualTo(25).Within(1e-8)); Assert.That(Strike(200),Is.EqualTo(89).Within(1e-8));
        }
        [Test] public void BluntBleedingDoesNotTriggerAProvisionalCollapseBeforeDamageCommits()
        {
            var world=EquipmentWorldTests.Create(); string actor=EquipmentWorldTests.Actor;
            var save=GridWorldPersistence.CaptureForSceneReload(world);
            var row=save.construction.workers.Single(w=>w.id==actor); row.body.bloodLoss=.54; row.body.incapacity=0;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,world,out var restored,out var why),Is.True,why); world=restored;
            var people=CombatPopulation(row.body.planId);
            Assert.That(people.TryRestore(actor,default,row.body,save.version,out _),Is.True);
            Assert.That(people.TryApplyWeaponDamage(actor,17,new BodyDamage(0,0,BodyDamageKind.Blunt),out var target),Is.True);
            Assert.That(people.Bodies.TryReadVitals(actor,out var before),Is.True); Assert.That(before.IsDowned,Is.False);
            Assert.That(people.TryApplyWeaponDamage(actor,17,new BodyDamage(target.MaxHealth*.1,0,BodyDamageKind.Blunt),out _),Is.True);
            Assert.That(people.Bodies.TryReadVitals(actor,out var after),Is.True);
            Assert.That(after.BloodLoss,Is.GreaterThan(.54).And.LessThan(.55)); Assert.That(after.IsDowned,Is.False);
        }
        private static ActorPopulation CombatPopulation(string defaultPlan)
        {
            var catalog=AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            using var data=new SerializedObject(catalog);
            var plans=data.FindProperty("bodyPlans");
            var source=new BodyPlanSO[plans.arraySize];
            for(int i=0;i<source.Length;i++)source[i]=(BodyPlanSO)plans.GetArrayElementAtIndex(i).objectReferenceValue;
            var walking=(BodyCapacitySO)data.FindProperty("walkingCapacity").objectReferenceValue;
            _=new BodyContentCompiler(source,walking,_=>true,_=>true,out var compiled);
            var people=new ActorPopulation();
            people.BindHealthProgress((_,_)=>1,(_,_)=>{},_=>false,(_,_)=>0);
            people.ConfigureBodies(compiled,defaultPlan,walking.Id);
            return people;
        }
        private sealed class ArmorBody : IBodyAttachments
        {
            public long AttachmentRevision(string a)=>0;
            public string ReadBodyPlan(string a)=>"body";
            public bool HasAttachment(string a,string slot,string kind)=>slot=="chest"&&kind=="torso";
            public bool CanUseAttachment(string a,string slot,double minimum)=>slot=="chest";
            public void CollectCompatibleAttachments(string a,string kind,double minimum,List<BodyAttachmentPoint> points)
            { points.Clear(); if(kind=="torso")points.Add(new BodyAttachmentPoint("chest",1)); }
        }
    }
}
