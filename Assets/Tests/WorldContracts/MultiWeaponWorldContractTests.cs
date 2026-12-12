using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Combat;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Equipment;
using DungeonStory.World.Inventory;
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
    public sealed class MultiWeaponWorldContractTests
    {
        public const string Actor="multi-weapon-resident";
        private const string SwordItem="equipment-item:weapon:longsword", RangedItem="equipment-item:weapon:repeating-crossbow";
        private const string Storage="multi-weapon-stock";
        private const int AmmunitionUnits=32;
        private static readonly EnvironmentStepInputs Ambient=new(20,70,new[]
        {
            new EnvironmentSource(new CellCoord(2,0),"light",100,8),
            new EnvironmentSource(new CellCoord(10,0),"light",100,8),
            new EnvironmentSource(new CellCoord(18,0),"light",100,8)
        });

        [Test]
        public void HomeTacticsSwitchRealBagWeaponsAcrossJsonAndPreserveTheStowedMagazine()
        {
            foreach(var frame in Frames())Assert.That(frame.world,Is.Not.Null);
        }

        // The film and the contract test execute the same .1-second world ticks.
        // The cloned routine holds needs; three explicit light inputs keep the combat readable.
        public static IEnumerable<(GridWorld world,string moment)> Frames()
        {
            var scene=new Scene();
            yield return (scene.World,"장검 착용 · 예비 석궁은 개인 소지품");
            var pickup=new CellCoord(3,0);
            Assert.That(scene.World.Construction.Ground.TryDrop(pickup,scene.Ammo,AmmunitionUnits),Is.True);
            Issue(scene,new OrderTarget("ground",WorkforceSimulation.GroundPileKey(pickup,scene.Ammo)));
            foreach(var frame in Until(scene,()=>Worker(scene).Stage==ConstructionWorkerStage.GroundDeposit,"탄약을 실제로 수거하러 이동"))yield return frame;
            Assert.That(Worker(scene).Bag.Count(scene.Ammo),Is.EqualTo(AmmunitionUnits));
            Assert.That(Worker(scene).Cell,Is.Not.EqualTo(new CellCoord(0,0)),"The ammunition must be physically collected.");
            Assert.That(scene.World.CharacterOrderCommands.TrySetDrafted(Actor,true,out var reason),Is.True,reason);
            foreach(var frame in Until(scene,()=>scene.World.CharacterOrderQuery.TryRead(Actor,out var order) &&
                order.Label=="징집" && order.State==DirectedOrderState.Active,"탄약을 소지한 채 징집"))yield return frame;
            scene.AssertOwnedWeapons();
            Assert.That(Worker(scene).Bag.Count(scene.Ammo),Is.EqualTo(AmmunitionUnits));
            Assert.That(scene.Weapon().Instance,Is.EqualTo(scene.Sword));

            Assert.That(scene.World.Defense.TryEnter(scene.World.Defense.InvaderKinds[0],new CellCoord(18,0),new CellCoord(0,0)),Is.True);
            scene.Target=scene.World.Defense.ReadInvader(scene.World.Defense.ActiveCount-1).CharacterId;
            foreach(var frame in Until(scene,()=>scene.Invader().ArrivalOffsetX==0,"침입자가 외곽에서 실제로 진입"))yield return frame;
            Assert.That(scene.Invader().IsDowned,Is.False);
            Issue(scene,new OrderTarget("tactics",scene.Target,"attack"));
            foreach(var frame in Until(scene,()=>scene.SwitchingTo(scene.Ranged),"원거리 대응 · 석궁을 꺼내는 중"))yield return frame;
            Assert.That(scene.Weapon().Instance,Is.EqualTo(scene.Sword),"The old weapon stays equipped until the switch completes.");
            var switchSave=scene.Save();
            var work=switchSave.loadout.work.Single(row=>row.actor==Actor);
            Assert.That(work.combatSwitch,Is.True);
            Assert.That(work.elapsed,Is.GreaterThan(0).And.LessThan(scene.RangedDefinition.WearSeconds));
            Assert.That(scene.Item(scene.Sword).Reserved,Is.True);
            Assert.That(scene.Item(scene.Ranged).Reserved,Is.True);
            Assert.That(scene.SwitchLogs(scene.RangedDefinition.Label),Is.Zero);
            scene.Reload();
            Assert.That(scene.Save().loadout.work.Single(row=>row.actor==Actor).elapsed,Is.EqualTo(work.elapsed));
            Assert.That(scene.Weapon().Instance,Is.EqualTo(scene.Sword));
            Assert.That(scene.Item(scene.Sword).Reserved,Is.True);
            Assert.That(scene.Item(scene.Ranged).Reserved,Is.True);
            yield return scene.Step("교체 도중 JSON 복원 · 실제 교체를 이어감");
            foreach(var frame in Until(scene,()=>scene.Weapon().Instance==scene.Ranged,"기존 착용 시간만큼 석궁 교체 진행"))yield return frame;
            Assert.That(scene.SwitchLogs(scene.RangedDefinition.Label),Is.EqualTo(1));
            var selection=scene.Save().loadout.weaponSelections.Single(row=>row.actor==Actor);
            Assert.That(selection.holdRemaining,Is.GreaterThan(0).And.LessThanOrEqualTo(scene.RangedSpec.Handling.MinimumHoldSeconds));
            Assert.That(scene.Item(scene.Sword).Reserved,Is.False);
            scene.AssertOwnedWeapons();
            foreach(var frame in Until(scene,()=>scene.Shots(scene.Ranged)>0,"실제 탄약 장전 · 첫 석궁 사격"))yield return frame;
            int fired=scene.Shots(scene.Ranged);
            var magazine=scene.Save().loadout.weapons.Single(row=>row.instance==scene.Ranged);
            Assert.That(magazine.loaded+Worker(scene).Bag.Count(scene.Ammo)+fired,Is.EqualTo(AmmunitionUnits));
            Assert.That(magazine.loaded,Is.GreaterThan(0),"The magazine must retain real rounds for the stowed-weapon check.");
            Assert.That(scene.Invader().IsDowned,Is.False,"The representative opponent must remain available for the close-range procedure.");

            // A player movement order closes the actual distance after the first shot;
            // no actor, invader, body or weapon state is overwritten for the close-range case.
            var opponent=scene.Invader();
            int approach=Math.Clamp((int)Math.Round(opponent.X)-1,0,19);
            Issue(scene,new OrderTarget("tactics",$"{approach}:0","move"));
            foreach(var frame in Until(scene,()=>scene.Distance()<=1,"실제 전술 이동으로 근접"))yield return frame;
            Issue(scene,new OrderTarget("tactics",scene.Target,"attack"));
            foreach(var frame in Until(scene,()=>scene.SwitchingTo(scene.Sword),"가까워진 적 · 장검 재선택"))yield return frame;
            Assert.That(scene.Weapon().Instance,Is.EqualTo(scene.Ranged));
            foreach(var frame in Until(scene,()=>scene.Weapon().Instance==scene.Sword,"장검 교체 완료까지 기존 석궁 유지"))yield return frame;
            Assert.That(scene.SwitchLogs(scene.SwordDefinition.Label),Is.EqualTo(1));
            Assert.That(scene.SwitchLogs(scene.RangedDefinition.Label),Is.EqualTo(1));
            Assert.That(scene.Item(scene.Ranged).Reserved,Is.False);
            Assert.That(scene.Item(scene.Sword).Reserved,Is.True);
            scene.AssertOwnedWeapons();
            var stowed=scene.Save().loadout.weapons.Single(row=>row.instance==scene.Ranged);
            Assert.That(stowed.loaded,Is.EqualTo(magazine.loaded));
            Assert.That(stowed.power,Is.EqualTo(magazine.power));
            Assert.That(stowed.reserved,Is.Zero);
            Assert.That(scene.Save().loadout.returns,Is.Empty,"Combat spares stay in the actor's bag instead of entering outfitter returns.");
            foreach(var frame in Until(scene,()=>scene.Shots(scene.Sword)>0,"장검으로 실제 근접 공격"))yield return frame;
            int rangedShots=scene.Shots(scene.Ranged);
            Assert.That(stowed.loaded+Worker(scene).Bag.Count(scene.Ammo)+rangedShots,Is.EqualTo(AmmunitionUnits));
            scene.Reload();
            var restored=scene.Save().loadout.weapons.Single(row=>row.instance==scene.Ranged);
            Assert.That(restored.loaded,Is.EqualTo(stowed.loaded));
            Assert.That(restored.power,Is.EqualTo(stowed.power));
            Assert.That(restored.reserved,Is.Zero);
            Assert.That(scene.SwitchLogs(scene.RangedDefinition.Label),Is.EqualTo(1));
            Assert.That(scene.SwitchLogs(scene.SwordDefinition.Label),Is.EqualTo(1));
            scene.AssertOwnedWeapons();
            yield return scene.Step("근접 전환 뒤 JSON 복원 · 예비 석궁 탄창 보존");
        }

        private static IEnumerable<(GridWorld world,string moment)> Until(Scene scene,Func<bool> finished,string moment)
        {
            for(int step=0;step<900 && !finished();step++)yield return scene.Step(moment);
            Assert.That(finished(),Is.True,moment+" 단계를 90게임초 안에 마치지 못했습니다.");
        }

        private static void Issue(Scene scene,OrderTarget target)
        {Assert.That(scene.World.CharacterOrderCommands.TryIssue(Actor,target,out var reason),Is.True,reason);}
        private static ConstructionWorkerSnapshot Worker(Scene scene)
        {Assert.That(scene.World.Construction.Workforce.TryReadWorker(Actor,out var worker),Is.True);return worker;}

        private sealed class Scene
        {
            internal GridWorld World;
            internal string Sword,Ranged,Ammo,Target;
            internal EquipmentDefinition SwordDefinition,RangedDefinition;
            internal WeaponSpec RangedSpec;
            private readonly List<WeaponOutcome> outcomes=new();

            internal Scene()
            {
                var source=AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
                Assert.That(source,Is.Not.Null);
                var catalog=Object.Instantiate(source);
                ResidentRoutineSO routine=null;
                try
                {
                    using(var content=new SerializedObject(catalog))
                    {
                        routine=Object.Instantiate((ResidentRoutineSO)content.FindProperty("residentRoutine").objectReferenceValue);
                        using(var settings=new SerializedObject(routine))
                        {
                            ResidentNeedTests.HoldNeedsAtFraction(settings,.8f);
                            settings.FindProperty("startingTraitGroups").arraySize=0;
                            settings.ApplyModifiedPropertiesWithoutUndo();
                        }
                        content.FindProperty("residentRoutine").objectReferenceValue=routine;
                        content.ApplyModifiedPropertiesWithoutUndo();
                    }
                    World=catalog.CreateWorld(20,3,new CellData(TerrainKind.Ground,CellArea.Interior));
                }
                finally{Object.DestroyImmediate(routine);Object.DestroyImmediate(catalog);}
                for(int x=0;x<World.Grid.Width;x++)
                    Assert.That(World.TryChangeBoundary(new BoundaryCoord(x,0,BoundaryAxis.Horizontal),
                        new CellBoundary(BoundaryKind.Floor),out _,out var floorFailure),Is.True,floorFailure.ToString());
                Assert.That(World.Facilities.TryPlaceForSetup(Storage,"warehouse",new CellCoord(12,0),0,out var reason),Is.True,reason);
                var origin=new CharacterOriginProfile(81,Array.Empty<InitialProficiency>(),"무기 교체 주민","beastfolk");
                Assert.That(World.Construction.Workforce.TryAdd(Actor,new CellCoord(0,0),32,bodyPlanId:"body:human",origin:origin),Is.True);
                Assert.That(World.Residents.TryEnroll(Actor),Is.True);
                Assert.That(World.TryGrantStartingEquipmentForSetup(Actor,new[]{
                    "equipment-item:clothing:underwear","equipment-item:clothing:shirt","equipment-item:clothing:trousers",SwordItem,RangedItem}),Is.True);
                SwordDefinition=World.EquipmentQuery.Definitions.Single(row=>row.Item==SwordItem);
                RangedDefinition=World.EquipmentQuery.Definitions.Single(row=>row.Item==RangedItem);
                RangedSpec=RangedDefinition.Features.Single(row=>row.Weapon!=null).Weapon;
                Ammo=RangedSpec.Ammunition[0].Item;
                var possessions=new List<ItemInstanceView>();
                World.IndividualItems.Collect(IndividualContainerKey.Character(Actor),possessions);
                Sword=possessions.Single(row=>row.Item==SwordItem).Id;
                Ranged=possessions.Single(row=>row.Item==RangedItem).Id;
                Assert.That(Weapon().Instance,Is.EqualTo(Sword));
                Assert.That(Item(Ranged).Reserved,Is.False);
                Assert.That(RangedDefinition.WearSeconds,Is.GreaterThan(.1));
                Assert.That(RangedSpec.Handling.MinimumHoldSeconds,Is.GreaterThan(0));
            }

            internal (GridWorld world,string moment) Step(string moment)
            {
                World.Tick(.1,Ambient);
                if(World.CharacterOrderQuery.TryRead(Actor,out var order))
                    Assert.That(order.State,Is.Not.EqualTo(DirectedOrderState.Failed),order.Reason);
                return (World,moment);
            }
            internal GridWorldSaveData Save()=>GridWorldPersistence.CaptureForSceneReload(World);
            internal void Reload()
            {
                int ammunition=Worker(this).Bag.Count(Ammo);
                var saved=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(Save()));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,World,out var restored,out var reason),Is.True,reason);
                World=restored;
                Assert.That(Worker(this).Bag.Count(Ammo),Is.EqualTo(ammunition));
                Assert.That(World.CharacterOrderQuery.IsDrafted(Actor),Is.True);
                AssertOwnedWeapons();
            }
            internal WeaponUseView Weapon(){Assert.That(World.EquipmentQuery.TryReadWeapon(Actor,out var weapon),Is.True);return weapon;}
            internal ItemInstanceView Item(string id){Assert.That(World.IndividualItems.TryRead(id,out var item),Is.True);return item;}
            internal bool SwitchingTo(string instance)=>World.EquipmentQuery.TryReadTask(Actor,out var task) &&
                task.Kind==EquipmentTaskKind.WeaponSwitch && task.Instance==instance && task.Progress>0 && task.Progress<1;
            internal int SwitchLogs(string label)=>World.Residents.GetRecentActivity(Actor)
                .Where(row=>row.KindId=="journal:equipment-changed" && row.Description.Contains("무기 교체 · "+label)).Sum(row=>row.Count);
            internal int Shots(string instance)
            {
                World.EquipmentQuery.CollectWeaponOutcomes(0,outcomes);
                return outcomes.Count(row=>row.Actor==Actor && row.Instance==instance && row.Kind is
                    WeaponOutcomeKind.Hit or WeaponOutcomeKind.Miss or WeaponOutcomeKind.Evaded or WeaponOutcomeKind.Covered or WeaponOutcomeKind.Misfire);
            }
            internal DungeonStory.World.Industry.InvaderView Invader()
            {
                for(int i=0;i<World.Defense.ActiveCount;i++)if(World.Defense.ReadInvader(i).CharacterId==Target)return World.Defense.ReadInvader(i);
                Assert.Fail("The real opponent left the scene before the representative combat procedure completed.");return default;
            }
            internal double Distance()
            {var actor=Worker(this);var other=Invader();double dx=actor.Cell.X-other.X,dy=actor.Cell.Y-other.Y;return Math.Sqrt(dx*dx+dy*dy);}
            internal void AssertOwnedWeapons()
            {
                var possessions=new List<ItemInstanceView>();
                World.IndividualItems.Collect(null,possessions);
                foreach(string id in new[]{Sword,Ranged})
                {
                    Assert.That(possessions.Count(row=>row.Id==id),Is.EqualTo(1));
                    Assert.That(Item(id).Container,Is.EqualTo(IndividualContainerKey.Character(Actor)));
                }
            }
        }
    }
}
