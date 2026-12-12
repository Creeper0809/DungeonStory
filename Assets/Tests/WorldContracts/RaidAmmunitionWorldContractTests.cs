using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Combat;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
namespace DungeonStory.Tests.WorldContracts
{
    public sealed class RaidAmmunitionWorldContractTests
    {
        private static readonly EnvironmentStepInputs Air=new(20,70);
        private static GridWorldSaveData Save(GridWorld world)=>JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
        private static SavedFortGarrison Garrison(GridWorldSaveData save,string origin)=>save.campaign.fort==origin?save.campaign:save.campaign.otherGarrisons.Single(row=>row.fort==origin);
        private static int Stock(GridWorldSaveData save,string origin,string item)=>Garrison(save,origin).supplyStock.Where(row=>row.item==item).Sum(row=>row.units);
        private static int Bag(GridWorldSaveData save,string actor,string item)=>save.personalCountedStock.Single(row=>row.actor==actor).stock.Where(row=>row.item==item).Sum(row=>row.units);
        private static void Until(GridWorld world,Func<bool> predicate,string message)
        {for(int i=0;i<2400&&!predicate();i++)world.Tick(.1,Air);Assert.That(predicate(),Is.True,message);}
        [Test]
        public void ActualOriginAmmunitionDepartsInTheSameBagAndIsConsumedByARealRetaliatoryHit()
        {
            var world=RaidSupplyWorldContractTests.Create(out var origin);
            var initial=Save(world);
            Until(world,()=>world.CaptureCheckpoint(false).defense.raidSchedule.Any(row=>row.dispatched&&row.remaining==2),"The real finite-stock roster must depart with its ammunition.");
            var departed=Save(world);var plan=departed.defense.raidSchedule.Single();
            string gunner=plan.members.Single(row=>row.kind=="combat-invader:formation-2").character;
            Assert.That(world.EquipmentQuery.TryReadWeapon(gunner,out var use),Is.True);
            Assert.That(use.Definition.MagazineCapacity,Is.GreaterThan(0));string ammo=use.Definition.Ammunition[0].Item;
            int issued=plan.provisions.Single(row=>row.kind=="combat-invader:formation-2"&&row.item==ammo).unitsPerMember;
            Assert.That(issued,Is.GreaterThan(0));Assert.That(Bag(departed,gunner,ammo),Is.EqualTo(issued));
            Assert.That(Stock(departed,origin,ammo),Is.EqualTo(Stock(initial,origin,ammo)-issued));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(departed,world,out var restored,out var reason),Is.True,reason);world=restored;
            Assert.That(Bag(Save(world),gunner,ammo),Is.EqualTo(issued));
            Until(world,()=>world.CaptureCheckpoint(false).defense.invaders.Any(row=>row.characterId==gunner&&row.arrivalOffset==0),"The same armed traveller must physically enter.");
            const string defender="finite-ammo-contract-defender";
            Assert.That(world.Construction.Workforce.TryAdd(defender,new CellCoord(6,0),25,
                origin:new CharacterOriginProfile(37,Array.Empty<InitialProficiency>(),species:"human")),Is.True);
            Assert.That(world.Residents.TryEnroll(defender),Is.True);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(defender,true,out reason),Is.True,reason);
            double health=TacticalControlTests.BodyHealth(world,defender);
            // A real resident attack creates the raider's existing retaliation intent.
            Assert.That(world.CharacterOrderCommands.TryIssue(defender,new OrderTarget("tactics",gunner,"attack"),out reason),Is.True,reason);
            var outcomes=new List<WeaponOutcome>();
            bool Hit()
            {world.EquipmentQuery.CollectWeaponOutcomes(0,outcomes);return outcomes.Any(row=>row.Actor==gunner&&row.Engagement.Defender==defender&&row.Kind==WeaponOutcomeKind.Hit);}
            Until(world,Hit,"The actual supplied projectile weapon must reload and hit its real aggressor.");
            Assert.That(outcomes.Any(row=>row.Actor==gunner&&row.Kind==WeaponOutcomeKind.Reloaded),Is.True);
            Assert.That(TacticalControlTests.BodyHealth(world,defender),Is.LessThan(health));
            Assert.That(world.EquipmentQuery.TryReadWeapon(gunner,out use),Is.True);
            Assert.That(use.Ammunition,Is.EqualTo(ammo));
            var fired=Save(world);
            Assert.That(Bag(fired,gunner,ammo)+use.Loaded,Is.LessThan(issued),"A real hit must spend finite bag/magazine ammunition.");
            Assert.That(Stock(fired,origin,ammo),Is.EqualTo(Stock(departed,origin,ammo)),"Firing cannot conjure or withdraw remote depot ammunition.");
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(fired,world,out restored,out reason),Is.True,reason);
            Assert.That(Bag(Save(restored),gunner,ammo),Is.EqualTo(Bag(fired,gunner,ammo)));
        }
    }
}
