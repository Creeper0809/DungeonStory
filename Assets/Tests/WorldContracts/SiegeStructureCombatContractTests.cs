using System;
using System.Linq;
using DungeonStory.World.Liquids;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Combat;
using DungeonStory.World.Content;
using DungeonStory.World.Navigation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
namespace DungeonStory.Tests.WorldContracts
{
    public static class SiegeStructureCombatContractTests
    {
        [TestCase(false)] [TestCase(true)]
        public static void RemovedWorkerClimbTransfersCurrentPositionBeforeAnImmediateJsonSave(bool descending)
        {
            const string actor=EquipmentWorldTests.Actor;
            var catalog=AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var environment=new NaturalEnvironmentSetup(new LiquidDefinition("water",1000,1,1),Array.Empty<LiquidCellVolume>(),null,null);
            var world=catalog.CreateWorld(16,8,new CellData(TerrainKind.Ground,CellArea.Interior),naturalEnvironment:environment);
            for(int x=0;x<16;x++)Assert.That(world.TryChangeBoundary(new BoundaryCoord(x,6,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Floor),out _,out _),Is.True);
            var bottom=new CellCoord(0,0);var top=new CellCoord(0,6);
            Assert.That(world.TryAddTraversalLink(new TraversalLink("worker-climb",bottom,top,TraversalKind.Stairs,600,openingWidth:1),out _),Is.True);
            Assert.That(world.Construction.Workforce.TryAdd(actor,descending?top:bottom,32),Is.True);
            Assert.That(world.Residents.TryEnroll(actor),Is.True);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor,true,out var reason),Is.True,reason);
            Assert.That(world.CharacterOrderCommands.TryIssue(actor,new OrderTarget("tactics",descending?"0:0":"0:6","move"),out reason),Is.True,reason);
            double Y()
            {
                Assert.That(world.Construction.Workforce.TryReadWorker(actor,out var body),Is.True);
                return body.Cell.Y+((body.NextCell??body.Cell).Y-body.Cell.Y)*body.TravelFraction+body.TravelLift;
            }
            TacticalControlTests.Until(world,()=>Y()>1&&Y()<5);double y=Y();
            world.Construction.Workforce.DetachRemovedTraversalLink("worker-climb");
            Assert.That(world.Construction.Workforce.TryReadMotion(actor,out var untouched)&&!untouched.Active,Is.True);
            Assert.That(world.TryRemoveTraversalLink("worker-climb",out _),Is.True);
            Assert.That(world.Construction.Workforce.TryReadMotion(actor,out var motion)&&motion.Active,Is.True);
            Assert.That(motion.Y,Is.EqualTo(y).Within(1e-5));
            world=CharacterOrdersTests.Reload(world);
            Assert.That(world.Construction.Workforce.TryReadMotion(actor,out var restored)&&restored.Active,Is.True);
            Assert.That(restored.Y,Is.EqualTo(motion.Y));
            TacticalControlTests.Tick(world);
            Assert.That(world.Construction.Workforce.TryReadMotion(actor,out var falling),Is.True);Assert.That(falling.Y,Is.LessThan(restored.Y));
        }

        [TestCase(false)] [TestCase(true)]
        public static void DraftedWeaponDestroysTheActualDeckAndRemovesItsSupport(bool reload)
        {
            const string actor=EquipmentWorldTests.Actor,target="siege-boundary/1/3/2";
            var catalog=AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var environment=new NaturalEnvironmentSetup(new LiquidDefinition("water",1000,1,1),Array.Empty<LiquidCellVolume>(),null,null);
            var world=catalog.CreateWorld(16,6,new CellData(TerrainKind.Ground,CellArea.Interior),naturalEnvironment:environment);
            var deck=world.Construction.BoundaryDefinitions.Single(d=>d.Id=="boundary:combat-plank-deck");
            for(int x=0;x<7;x++)
            {
                var edge=new BoundaryCoord(x,2,BoundaryAxis.Horizontal);
                var boundary=x==3?new CellBoundary(BoundaryKind.Floor,profile:deck.Profile):new CellBoundary(BoundaryKind.Floor);
                Assert.That(world.TryChangeBoundary(edge,boundary,out _,out var error),Is.True,error.ToString());
            }
            Assert.That(world.Construction.TrySetBoundaryAutomaticRepair(new BoundaryCoord(3,2,BoundaryAxis.Horizontal),false,out _),Is.True);
            Assert.That(world.Construction.Workforce.TryAdd(actor,new CellCoord(2,2),32),Is.True);
            Assert.That(world.Residents.TryEnroll(actor),Is.True);
            // The fixture needs sustained physical damage within its bounded run, plus
            // a partial first hit so the reload case can capture real remaining integrity.
            var weapon=world.EquipmentQuery.Definitions.Where(d=>d.Features.Any(f=>f.Weapon!=null&&f.Weapon.MagazineCapacity==0&&f.Weapon.ManaCost==0&&
                    (f.Weapon.Traits&WeaponTraits.Powered)==0&&f.Weapon.Verbs.All(v=>v.Kind==WeaponAttackKind.Melee&&v.Damage<deck.HitPoints*.25)))
                .OrderByDescending(d=>d.Features.First(f=>f.Weapon!=null).Weapon.Verbs.Max(v=>v.Damage/v.Seconds)).First();
            Assert.That(world.TryGrantStartingEquipmentForSetup(actor,new[]{weapon.Item}),Is.True);
            Assert.That(world.TryReadSiegeStructure(target,out var before),Is.True);
            Assert.That(world.Navigation.FindPath(new CellCoord(2,2),new CellCoord(4,2),new TraversalPolicy()).Status,Is.EqualTo(PathStatus.Success));
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor,true,out var reason),Is.True,reason);
            Assert.That(world.CharacterOrderCommands.TryIssue(actor,new OrderTarget("tactics",target,"attack"),out reason),Is.True,reason);
            TacticalControlTests.Until(world,()=>world.TryReadSiegeStructure(target,out var value)&&value.Health<before.Health);
            if(reload)
            {
                Assert.That(world.TryReadSiegeStructure(target,out var damaged),Is.True);
                world=CharacterOrdersTests.Reload(world);
                Assert.That(world.TryReadSiegeStructure(target,out var restored),Is.True);
                Assert.That(restored.Health,Is.EqualTo(damaged.Health));
            }
            // The last hit finishes the target, so no further directed-order success is required.
            for(int i=0;i<1800&&world.TryReadSiegeStructure(target,out _);i++)TacticalControlTests.Tick(world);
            bool remains=world.TryReadSiegeStructure(target,out var remaining);
            world.CharacterOrderQuery.TryRead(actor,out var finalOrder);
            Assert.That(remains,Is.False,$"weapon={weapon.Item}; remainingHP={remaining.Health}; order={finalOrder.State}; reason={finalOrder.Reason}");
            Assert.That(world.Construction.TryReadBoundaryIntegrity(new BoundaryCoord(3,2,BoundaryAxis.Horizontal),out var broken)&&broken.Broken,Is.True);
            Assert.That(world.Navigation.FindPath(new CellCoord(2,2),new CellCoord(4,2),new TraversalPolicy()).Status,Is.Not.EqualTo(PathStatus.Success));
        }
    }
}
