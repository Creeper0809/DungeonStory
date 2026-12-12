using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Combat;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using MouseButton=UnityEngine.InputSystem.LowLevel.MouseButton;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool TacticsOnly=>System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_TACTICS")=="1";
        private static IEnumerable CaptureTactics()
        {
            var results=new List<string>();
            Assert.That(RunWeaponPublicTests(typeof(TacticalControlTests),results),Is.EqualTo(10));
            Assert.That(RunWeaponPublicTests(typeof(CharacterOrdersTests),results),Is.EqualTo(10));
            RunWeaponPublicTests(typeof(WeaponUseMigrationTests),results);
            Assert.That(RunWeaponPublicTests(typeof(BattlefieldContractTests),results),Is.EqualTo(7));
            try{WeaponWorldMigrationTests.ActualOutfittingAndFortCombatKeepAmmoAndPhysicalWeaponAcrossReload();results.Add("PASS WeaponWorldMigrationTests.ActualOutfittingAndFortCombatKeepAmmoAndPhysicalWeaponAcrossReload()");}
            catch(Exception error){results.Add("FAIL WeaponWorldMigrationTests.ActualOutfittingAndFortCombatKeepAmmoAndPhysicalWeaponAcrossReload() "+error);}
            File.WriteAllLines(EvidencePath("tactical-contracts.txt"),results);
            Assert.That(results.Any(s=>s.StartsWith("FAIL ")),Is.False,string.Join("\n",results));
            var world=TacticalControlTests.ArmedCarrier(out string ammo);string actor=EquipmentWorldTests.Actor;
            Assert.That(world.Equipment.TryReloadWeapon(actor,out var reason),Is.True,reason);
            TacticalControlTests.Until(world,()=>world.EquipmentQuery.TryReadWeapon(actor,out var w) && w.Loaded>0);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor,false,out reason),Is.True,reason);
            host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
            var camera=host.WorldCamera;camera.orthographicSize=3.6f;
            camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(7.5f,.5f,0))-camera.transform.forward*20;
            var document=host.GetComponent<UIDocument>();var root=document.rootVisualElement;
            capturedPanel=document.panelSettings;previousUiTarget=capturedPanel.targetTexture;
            uiTarget=new RenderTexture(2560,1440,24,RenderTextureFormat.ARGB32);uiTarget.Create();capturedPanel.targetTexture=uiTarget;
            var previousTarget=camera.targetTexture;camera.targetTexture=uiTarget;
            var previousBehavior=InputSystem.settings.backgroundBehavior;var previousEditor=InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode=InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var mouse=InputSystem.AddDevice<Mouse>("TacticalOrdersQA");
            var banner=new Label("주민 선택 → 징집 → 적 우클릭 → 공격");banner.AddToClassList("toolbar");
            banner.style.top=12;banner.style.bottom=StyleKeyword.Auto;banner.style.left=12;banner.style.right=12;banner.style.fontSize=18;root.Add(banner);
            string folder=EvidencePath("tactical-frames");Directory.CreateDirectory(folder);int frame=0;
            var trace=new List<string>{"tick\tactorCell\tenemyX\treadiness\tloaded\treserved\tcooldown\tactivity\tphase"};
            try
            {
                for(int i=0;i<8;i++)yield return null;
                var people=world.Construction.Workforce.WorkerSnapshots;int index=0;while(people[index].Id!=actor)index++;
                var pose=host.GetComponent<DungeonStory.World.Presentation.GridFacilityView>().GetDisplayedWorkerPosition(people[index],index);
                foreach(var step in Click(pose,MouseButton.Left))yield return step;
                var draft=root.Q<Button>("directed-draft");Assert.That(draft.resolvedStyle.display,Is.Not.EqualTo(DisplayStyle.None));Submit(draft);
                Assert.That(world.CharacterOrderQuery.IsDrafted(actor),Is.True);
                for(int i=0;i<4;i++){TacticalControlTests.Tick(world);yield return null;}
                Capture("drafted");string target=TacticalControlTests.EnterOpponent(world);double initial=TacticalControlTests.BodyHealth(world,target);
                foreach(var step in Click(new Vector2(12.5f,.5f),MouseButton.Right))yield return step;
                Assert.That(root.Q("directed-menu").resolvedStyle.display,Is.Not.EqualTo(DisplayStyle.None));Capture("attack-menu");
                var attack=root.Query<Button>().ToList().First(b=>b.name.StartsWith("directed-order-") && b.text.Contains("공격"));Assert.That(attack.enabledInHierarchy,Is.True);Submit(attack);
                bool down=false;int ticks=0;var outcomes=new List<WeaponOutcome>();int actualHits=0;
                for(;ticks<700;ticks++)
                {
                    TacticalControlTests.Tick(world);yield return null;
                    if(world.CharacterOrderQuery.TryRead(actor,out var order))Assert.That(order.State,Is.Not.EqualTo(DirectedOrderState.Failed),order.Reason);
                    var enemy=Enumerable.Range(0,world.Defense.ActiveCount).Select(world.Defense.ReadInvader).SingleOrDefault(e=>e.CharacterId==target);
                    Assert.That(enemy.CharacterId,Is.EqualTo(target),"Opponent must remain physically present until defeat.");
                    world.EquipmentQuery.TryReadWeapon(actor,out var weapon);world.Construction.Workforce.TryReadWorker(actor,out var worker);
                    banner.text=$"실제 교전 · 장전 {weapon.Loaded}발 / 예약 {weapon.Reserved}발 · 적 신체 준비도 {enemy.Readiness:P0}";
                    if(ticks%5==0)
                    {
                        var saved=DungeonStory.World.Persistence.GridWorldPersistence.CaptureForSceneReload(world);
                        var use=saved.loadout.weapons.FirstOrDefault(w=>w.actor==actor);world.Residents.TryRead(actor,out var activity);
                        trace.Add($"{ticks}\t{worker.Cell}\t{enemy.X}\t{enemy.Readiness}\t{weapon.Loaded}\t{weapon.Reserved}\t{use?.cooldown}\t{activity.ActivityId}\t{activity.Action}");
                    }
                    if(ticks%2==0)Capture("engagement");
                    world.EquipmentQuery.CollectWeaponOutcomes(0,outcomes);actualHits=outcomes.Count(o=>o.Kind==WeaponOutcomeKind.Hit && o.Engagement.Defender==target);
                    if(enemy.IsDowned){down=true;break;}if(actualHits>=2)break;
                }
                Assert.That(TacticalControlTests.BodyHealth(world,target),Is.LessThan(initial));Assert.That(actualHits,Is.GreaterThanOrEqualTo(2),"Repeated real shots must damage the actual body.");
                banner.text=down?"침입자 전투 불능 · 징집 유지":"실제 피격·연속 사격 확인 · 후퇴 지시";Capture("body-damaged");
                double retaliationDamage=0;
                if(!down)
                {
                    Assert.That(world.CharacterOrderCommands.TryCancel(actor,out reason),Is.True,reason);
                    double before=TacticalControlTests.BodyHealth(world,actor);
                    for(int i=0;i<200;i++)
                    {
                        TacticalControlTests.Tick(world);yield return null;
                        retaliationDamage=before-TacticalControlTests.BodyHealth(world,actor);
                        banner.text=$"공격 중지 · 침입자의 실제 반격 확인 · 주민 신체 피해 {retaliationDamage:F2}";
                        if(i%4==0)Capture("counterattack");
                        if(retaliationDamage>0)break;
                    }
                    Assert.That(retaliationDamage,Is.GreaterThan(0),"Aggression intent must become an actual attack on the original resident body.");
                    Capture("resident-hit");
                }
                foreach(var step in Click(new Vector2(1.5f,.5f),MouseButton.Right))yield return step;
                var retreat=root.Query<Button>().ToList().First(b=>b.name.StartsWith("directed-order-") && b.text.Contains("후퇴"));Submit(retreat);
                for(int i=0;i<200;i++)
                {TacticalControlTests.Tick(world);yield return null;if(i%4==0)Capture("retreat");if(world.Construction.Workforce.TryReadWorker(actor,out var worker) && worker.Cell==new CellCoord(1,0))break;}
                Assert.That(world.Construction.Workforce.TryReadWorker(actor,out var finished) && finished.Cell==new CellCoord(1,0),Is.True);
                Submit(draft);Assert.That(world.CharacterOrderQuery.IsDrafted(actor),Is.False);banner.text="징집 해제 · 기존 자율 행동과 운반 복귀";
                for(int i=0;i<5;i++){TacticalControlTests.Tick(world);yield return null;}Capture("undrafted");
                File.WriteAllLines(EvidencePath("tactical-trace.tsv"),trace);
                File.WriteAllText(EvidencePath("tactical-ui.txt"),$"PASS actual resident click/draft, enemy right-click/attack, repeated body damage, actual retaliation damage={retaliationDamage}, retreat and undraft. {ticks+1} shooting ticks, {frame} QHD captures.\n");
            }
            finally{File.WriteAllLines(EvidencePath("tactical-trace.tsv"),trace);banner.RemoveFromHierarchy();InputSystem.RemoveDevice(mouse);InputSystem.settings.backgroundBehavior=previousBehavior;InputSystem.settings.editorInputBehaviorInPlayMode=previousEditor;camera.targetTexture=previousTarget;}
            void Capture(string title)=>CaptureProjectileFrame(camera,Path.Combine(folder,(frame++).ToString("D3")+"-"+title+".png"));
            void Submit(Button button){using(var e=NavigationSubmitEvent.GetPooled()){e.target=button;button.SendEvent(e);}}
            IEnumerable Click(Vector2 point,MouseButton button)
            {
                var screen=camera.WorldToScreenPoint(host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(point.x,point.y,0)));
                InputSystem.QueueStateEvent(mouse,new MouseState{position=new Vector2(screen.x,screen.y)}.WithButton(button));for(int i=0;i<4;i++)yield return null;
                InputSystem.QueueStateEvent(mouse,new MouseState{position=new Vector2(screen.x,screen.y)});for(int i=0;i<4;i++)yield return null;
            }
        }
    }
}
