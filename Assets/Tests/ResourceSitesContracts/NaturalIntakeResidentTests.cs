using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
namespace DungeonStory.Tests.ResourceSitesContracts
{
    public sealed class NaturalIntakeResidentTests
    {
        private const string Guest = "worker";
        private readonly List<UnityEngine.Object> assets = new();
        private T Asset<T>(Action<SerializedObject> edit) where T : ScriptableObject
        { var a=ScriptableObject.CreateInstance<T>(); assets.Add(a); using var s=new SerializedObject(a); edit(s); s.ApplyModifiedPropertiesWithoutUndo(); return a; }
        [TearDown] public void Cleanup(){foreach(var a in assets)UnityEngine.Object.DestroyImmediate(a);assets.Clear();}
        private (ResidentSimulation sim, LiquidSimulation water, Work work, List<string> effects) Scene(double fraction, bool moving=false, bool safeStock=false, bool rawStock=false, bool enroll=true, bool registerNaturalItem=true, IResidentFoodPickup foodPickup=null, ResidentPrimitiveCareKind? primitive=null, IResidentPrimitiveCare primitiveCare=null, double contamination=0, Action<int> observeExposure=null, IResidentServices services=null)
        {
            var need=Asset<ResidentNeedSO>(s=>s.FindProperty("id").stringValue="need:thirst");
            var tag=Asset<WorldTagSO>(s=>s.FindProperty("id").stringValue="#drink");
            var raw=Asset<WorldItemSO>(s=>s.FindProperty("id").stringValue="raw-water");
            ResidentExecutorSO action=Asset<ResidentMealSO>(s=>{
                s.FindProperty("need").objectReferenceValue=need;s.FindProperty("foodTag").objectReferenceValue=tag;
                s.FindProperty("countsAsMeal").boolValue=foodPickup!=null;s.FindProperty("naturalItem").objectReferenceValue=raw;
                s.FindProperty("allowGroundFood").boolValue=foodPickup!=null;
            });
            if(primitive.HasValue) action=Asset<ResidentFacilityUseSO>(s=>{
                s.FindProperty("need").objectReferenceValue=need;s.FindProperty("facilityTag").objectReferenceValue=tag;
                s.FindProperty("usesSleepingPlace").boolValue=primitive==ResidentPrimitiveCareKind.GroundRest;
                s.FindProperty("emergencyAlternative").boolValue=true;s.FindProperty("emergencyKind").enumValueIndex=(int)primitive.Value;
                s.FindProperty("emergencySeconds").floatValue=6;s.FindProperty("emergencyRelief").floatValue=.5f;
                if(primitive==ResidentPrimitiveCareKind.RoughWash)s.FindProperty("emergencyResource").objectReferenceValue=raw;
            });
            var activity=Asset<ResidentActivitySO>(s=>{
                s.FindProperty("id").stringValue="activity:drink";s.FindProperty("action").objectReferenceValue=action;s.FindProperty("baseScore").floatValue=1;
            });
            var roleAction=Asset<CharacterRoleActionSO>(s=>s.FindProperty("actionKey").stringValue=primitive==ResidentPrimitiveCareKind.GroundRest?CharacterActionKeys.Rest:foodPickup!=null?CharacterActionKeys.Eat:CharacterActionKeys.Duty);
            var roleTree=Asset<CharacterRoleTreeSO>(s=>{
                var behaviors=s.FindProperty("behaviors");behaviors.arraySize=1;
                behaviors.GetArrayElementAtIndex(0).objectReferenceValue=roleAction;
            });
            var routine=Asset<ResidentRoutineSO>(s=>{
                s.FindProperty("id").stringValue="routine:drink";
                foreach(var role in new[]{"residentTree","customerTree","guardTree","invaderTree"})
                    s.FindProperty(role).objectReferenceValue=roleTree;
                var n=s.FindProperty("needs");n.arraySize=1;var row=n.GetArrayElementAtIndex(0);
                row.FindPropertyRelative("definition").objectReferenceValue=need;row.FindPropertyRelative("maximum").floatValue=1;
                row.FindPropertyRelative("initialSatisfaction").floatValue=(float)fraction;row.FindPropertyRelative("satisfactionValues").boolValue=true;
                var a=s.FindProperty("activities");a.arraySize=1;a.GetArrayElementAtIndex(0).objectReferenceValue=activity;
            });
            var space=new WorldGridSimulation(3,1,new CellData(TerrainKind.Ground,CellArea.Interior),System.Array.Empty<DungeonStory.World.Environment.GasDefinition>());
            var water=new LiquidSimulation(space.Grid,new LiquidDefinition("water",100,10),new[]{new LiquidCellVolume(new CellCoord(1,0), "water",2)});
            var work=new Work(true){Moving=moving};var effects=new List<string>();
            var sim=new ResidentSimulation(work,services??new Services { Safe=safeStock, Raw=rawStock },space.Grid,null,(_,_,_)=>null,
                ingestedItem:(_,item,units)=>{effects.Add(item);observeExposure?.Invoke(units);},naturalIntake:new Intake(space,water,contamination),foodPickup:foodPickup,primitiveCare:primitiveCare);
            sim.Configure(routine.Compile(_=>true,_=>throw new InvalidOperationException(),Array.Empty<KeyValuePair<string,ResidentNeedSO>>(),hasItem:item=>registerNaturalItem && item==raw));
            if(enroll) Assert.That(sim.Residents.TryEnroll(Guest),Is.True);return(sim,water,work,effects);
        }
        [Test] public void PickupMealConsumesOnlyAfterArrivalAndEatingAndCaptureKeepsPhysicalReservation()
        {
            var food=new FoodPickup(); var(sim,_,work,effects)=Scene(.1,moving:true,foodPickup:food);
            sim.Advance(.1);sim.Advance(4);
            Assert.That(effects,Is.Empty);Assert.That(food.Units,Is.EqualTo(1));
            var saved=sim.Capture();Assert.That(saved.actors[0].activityId,Is.Null.Or.Empty);
            Assert.That(food.Units,Is.EqualTo(1));
            work.Moving=false;sim.Advance(2);Assert.That(effects,Is.Empty);
            sim.Advance(1);Assert.That(effects,Is.EqualTo(new[]{"raw-food"}));Assert.That(food.Units,Is.Zero);
        }
        [Test] public void WarehousePickupApproachesTheFacilityAndConsumesOnlyAfterArrivalAndEating()
        {
            var food=new FoodPickup{Facility="warehouse"};var services=new Services();
            var(sim,_,work,effects)=Scene(.1,moving:true,foodPickup:food,services:services);
            sim.Advance(.1);sim.Advance(4);
            Assert.That(work.FacilityApproaches,Is.Positive);Assert.That(work.LastFacility,Is.EqualTo("warehouse"));
            Assert.That(work.CellMoves,Is.Zero);Assert.That(effects,Is.Empty);Assert.That(food.Reserved,Is.True);
            var saved=sim.Capture();Assert.That(saved.actors[0].activityId,Is.Null.Or.Empty);
            Assert.That(saved.actors[0].table,Is.Null.Or.Empty);Assert.That(saved.actors[0].naturalIntake,Is.False);
            Assert.That(food.Reserved,Is.True);Assert.That(food.Units,Is.EqualTo(1));
            work.Moving=false;sim.Advance(2);Assert.That(effects,Is.Empty);
            sim.Advance(1);
            Assert.That(effects,Is.EqualTo(new[]{"raw-food"}));Assert.That(food.Units,Is.Zero);
            Assert.That(food.Reserved,Is.False);Assert.That(services.EndCalls,Is.Zero,"A pickup owns no service seat.");
        }
        [Test] public void CancellingWarehousePickupReleasesTheExistingPhysicalReservation()
        {
            var food=new FoodPickup{Facility="warehouse"};var services=new Services();
            var(sim,_,_,effects)=Scene(.1,moving:true,foodPickup:food,services:services);
            sim.Advance(.1);Assert.That(food.Reserved,Is.True);
            Assert.That(sim.Residents.TryUnenroll(Guest),Is.True);
            Assert.That(food.Reserved,Is.False);Assert.That(food.Units,Is.EqualTo(1));
            Assert.That(effects,Is.Empty);Assert.That(services.EndCalls,Is.Zero);
        }
        [TestCase(ResidentPrimitiveCareKind.OutdoorDefecation)]
        [TestCase(ResidentPrimitiveCareKind.RoughWash)]
        public void PrimitiveCompletionRequiresActualWorldCommit(ResidentPrimitiveCareKind kind)
        {
            var port=new PrimitiveCare();var(sim,_,_,_)=Scene(.1,primitive:kind,primitiveCare:port);
            sim.Advance(.1);sim.Advance(.1);sim.Advance(5);
            Assert.That(port.Completions,Is.Zero);Assert.That(sim.Capture().actors[0].needs[0].value,Is.EqualTo(.1).Within(.001));
            port.Commit=false;sim.Advance(1);Assert.That(port.Completions,Is.Zero);
            Assert.That(sim.Capture().actors[0].needs[0].value,Is.EqualTo(.1).Within(.001));
            Assert.That(sim.Residents.TryRead(Guest,out var failed)&&failed.SelfCareStatus.Contains("실패"),Is.True);
            port.Commit=true;sim.Advance(1.1);sim.Advance(.1);sim.Advance(6);
            Assert.That(port.Completions,Is.EqualTo(1));Assert.That(sim.Capture().actors[0].needs[0].value,Is.GreaterThan(.1));
        }
        [Test] public void GroundRestRecoversGraduallyAndOrdinaryNeedDoesNotUseEmergencyAlternative()
        {
            var(sim,_,_,_)=Scene(.1,primitive:ResidentPrimitiveCareKind.GroundRest);
            sim.Advance(.1);sim.Advance(.1);sim.Advance(3);
            Assert.That(sim.Capture().actors[0].needs[0].value,Is.EqualTo(.35).Within(.001));
            Assert.That(sim.Residents.TryReadMoodEffectContribution(Guest,out var cost)&&cost<0,Is.True);
            var(ordinary,_,_,_)=Scene(.5,primitive:ResidentPrimitiveCareKind.GroundRest);
            ordinary.Advance(.1);ordinary.Advance(.1);ordinary.Advance(6);
            Assert.That(ordinary.Capture().actors[0].needs[0].value,Is.EqualTo(.5).Within(.001));
        }
        [Test] public void DischargeServiceDefersReliefUntilCompletionAndResumesItsSavedElapsedTime()
        {
            var output=new Services{Safe=true,Deferred=true,CanComplete=false};
            var(sim,_,_,_)=Scene(.1,primitive:ResidentPrimitiveCareKind.RoughWash,services:output);
            sim.Advance(.1);sim.Advance(.1);sim.Advance(2);
            var saved=sim.Capture();
            Assert.That(saved.actors[0].usedSeconds,Is.EqualTo(2));
            Assert.That(saved.actors[0].needs[0].value,Is.EqualTo(.1).Within(.001));
            sim.Advance(3);
            Assert.That(output.Completed,Is.Zero);Assert.That(sim.Capture().actors[0].usedSeconds,Is.EqualTo(2));
            var restoredOutput=new Services{Safe=true,Deferred=true};
            var(loaded,_,_,_)=Scene(.1,enroll:false,primitive:ResidentPrimitiveCareKind.RoughWash,services:restoredOutput);
            loaded.Restore(saved,WorldCheckpoint.CurrentVersion);loaded.Advance(3);
            Assert.That(restoredOutput.Completed,Is.EqualTo(1));
            Assert.That(loaded.Capture().actors[0].needs[0].value,Is.EqualTo(.6).Within(.001));
            Assert.That(sim.Residents.TryUnenroll(Guest),Is.True);
            Assert.That(output.Completed,Is.Zero);
        }
        [Test] public void OrdinaryServiceKeepsPartialRecoveryWhileDischargeServiceCancellationGivesNone()
        {
            var ordinary=new Services{Safe=true};
            var(sim,_,_,_)=Scene(.1,primitive:ResidentPrimitiveCareKind.RoughWash,services:ordinary);
            sim.Advance(.1);sim.Advance(.1);sim.Advance(2);
            Assert.That(sim.Capture().actors[0].needs[0].value,Is.EqualTo(.3).Within(.001));
            var output=new Services{Safe=true,Deferred=true};
            var(cancelled,_,_,_)=Scene(.1,primitive:ResidentPrimitiveCareKind.RoughWash,services:output);
            cancelled.Advance(.1);cancelled.Advance(.1);cancelled.Advance(2);
            Assert.That(cancelled.Residents.TryUnenroll(Guest),Is.True);
            Assert.That(cancelled.Capture().actors[0].needs[0].value,Is.EqualTo(.1).Within(.001));
            Assert.That(output.Completed,Is.Zero);
        }
        private sealed class PrimitiveCare:IResidentPrimitiveCare
        {
            internal bool Commit=true;internal int Completions;
            public bool CanUseAt(CellCoord cell,ResidentPrimitiveCareKind kind,string resource,int units)=>true;
            public bool TryCompleteAt(CellCoord cell,ResidentPrimitiveCareKind kind,string resource,int units,Func<bool> apply)
            {if(!Commit||!apply())return false;Completions++;return true;}
        }
        private sealed class FoodPickup:IResidentFoodPickup
        {
            internal int Units=1;
            internal string Facility;
            internal bool Reserved;
            public string FacilityFor(string actor)=>Facility;
            public bool TryReserve(string actor,ResidentServiceRequest request,out CellCoord cell,out string item)
            {cell=default;item="raw-food";if(Units==0||Reserved||!request.AllowsItem(item))return false;Reserved=true;return true;}
            public bool TrySwitchPickup(string actor,Func<bool> replacement)
            {
                if(!Reserved || replacement==null)return false;
                Reserved=false;
                bool committed=false;
                try { committed=replacement(); return committed; }
                finally { if(!committed)Reserved=true; }
            }
            public bool TryConsume(string actor,Func<string,int,bool> apply)
            {if(!Reserved||Units==0||!apply("raw-food",1))return false;Units--;Reserved=false;return true;}
            public void Cancel(string actor)=>Reserved=false;
        }
        private sealed class Intake:INaturalIntake
        {
            private readonly NaturalIntakeSource source;
            private readonly double contamination;
            internal Intake(WorldGridSimulation s,LiquidSimulation w,double contamination=0)
            {source=new NaturalIntakeSource(s.Grid,s.Navigation,w,"raw-water", "water");this.contamination=contamination;}
            public double ContaminationAt(CellCoord c,string i,int n)=>contamination;
            public bool CanDrinkAt(CellCoord c,string i,int n)=>source.CanDrinkAt(c,i,n);
            public bool TryDrinkAt(CellCoord c,string i,int n,Func<bool> f)=>source.TryDrinkAt(c,i,n,f);
        }
        [Test] public void RealPollutionAddsOnlyIllnessExposureAfterSuccessfulNaturalServing()
        {
            int exposed=0;var(sim,water,_,_)=Scene(.1,contamination:.5,observeExposure:n=>exposed+=n);
            sim.Advance(.1);sim.Advance(.1);
            Assert.That(exposed,Is.EqualTo(3));Assert.That(water.TotalUnits,Is.EqualTo(1));
            Assert.That(sim.Capture().actors[0].needs[0].value,Is.EqualTo(.75).Within(.001));
            int rejectedExposure=0;var(rejected,empty,rejectedWork,_)=Scene(.1,moving:true,contamination:.5,observeExposure:n=>rejectedExposure+=n);
            rejected.Advance(.1);Assert.That(empty.TryWithdraw(new CellCoord(1,0), "water",2,()=>true),Is.True);
            rejectedWork.Moving=false;rejected.Advance(.1);Assert.That(rejectedExposure,Is.Zero);
        }
        [Test] public void EmergencyDrinksRealWaterThroughCommonServingEffect()
        {
            var(s,w,_,effects)=Scene(.1);s.Advance(.1);s.Advance(.1);
            Assert.That(effects,Is.EqualTo(new[]{"raw-water"}));Assert.That(w.TotalUnits,Is.EqualTo(1));
            Assert.That(s.Capture().actors[0].needs[0].value,Is.GreaterThan(.1));
        }
        [Test] public void OrdinaryThirstDoesNotDrinkLake()
        {var(s,w,_,effects)=Scene(.5);s.Advance(.1);s.Advance(.1);Assert.That(effects,Is.Empty);Assert.That(w.TotalUnits,Is.EqualTo(2));}
        [Test] public void SafeStockPrecedesRawStockAndRawStockPrecedesLakeOnlyAtEmergency()
        {
            var(s,w,_,effects)=Scene(.1,safeStock:true,rawStock:true);s.Advance(.1);s.Advance(.1);
            Assert.That(effects,Is.EqualTo(new[]{"safe-water"}));Assert.That(w.TotalUnits,Is.EqualTo(2));
            var(raw,rawWater,_,rawEffects)=Scene(.1,rawStock:true);raw.Advance(.1);raw.Advance(.1);
            Assert.That(rawEffects,Is.EqualTo(new[]{"raw-water"}));Assert.That(rawWater.TotalUnits,Is.EqualTo(2));
            var(ordinary,ordinaryWater,_,ordinaryEffects)=Scene(.5,rawStock:true);ordinary.Advance(.1);ordinary.Advance(.1);
            Assert.That(ordinaryEffects,Is.Empty);Assert.That(ordinaryWater.TotalUnits,Is.EqualTo(2));
        }
        [Test] public void BankIntentSurvivesSaveAndCompetingWithdrawalPreventsEffect()
        {
            var(s,w,work,effects)=Scene(.1,true);s.Advance(.1);
            var saved=JsonUtility.FromJson<ResidentCheckpoint>(JsonUtility.ToJson(s.Capture()));
            Assert.That(saved.actors[0].naturalIntake,Is.True);Assert.That(saved.actors[0].table,Is.Null.Or.Empty);
            var(loaded,loadedWater,loadedWork,loadedEffects)=Scene(.1,true,enroll:false);
            loaded.Restore(saved,WorldCheckpoint.CurrentVersion);loadedWork.Moving=false;loaded.Advance(.1);
            Assert.That(loadedEffects,Is.EqualTo(new[]{"raw-water"}));Assert.That(loadedWater.TotalUnits,Is.EqualTo(1));
            Assert.That(w.TryWithdraw(new CellCoord(1,0), "water",2,()=>true),Is.True);work.Moving=false;s.Advance(.1);Assert.That(effects,Is.Empty);
        }
        [Test] public void UnregisteredNaturalItemIsRejectedAtRoutineCompile()
        { Assert.Throws<ArgumentException>(()=>Scene(.1,registerNaturalItem:false)); }
        [Test] public void NaturalBankIntentRejectsOldVersionAndOutOfMapCoordinates()
        {
            var(s,_,_,_)=Scene(.1,true);s.Advance(.1);
            var saved=JsonUtility.FromJson<ResidentCheckpoint>(JsonUtility.ToJson(s.Capture()));
            var(old,_,_,_)=Scene(.1,true,enroll:false);
            Assert.Throws<ArgumentException>(()=>old.Restore(saved,93));
            var(invalid,_,_,_)=Scene(.1,true,enroll:false);saved.actors[0].naturalBankX=-1;
            Assert.Throws<ArgumentException>(()=>invalid.Restore(saved,WorldCheckpoint.CurrentVersion));
        }
        private sealed class Worker : IRoutineWorker
        {
            public void PauseForItemHandling() { }
            public string Id => Guest;
            public CellCoord Cell => new(0, 0);
            public ResidentAutonomy Autonomy => ResidentAutonomy.Move | ResidentAutonomy.Eat | ResidentAutonomy.Sleep | ResidentAutonomy.Play | ResidentAutonomy.Work;
            public float TravelFraction => 0;
            public string WorkTarget => null;
            public bool HasCargo => false;
            public bool Paused => false;
            public bool AwaitsDispatch => true;
            public bool HasAssignedWork => false;
            public bool CanResumeWork => true;
            public bool CanMoveForActivity => true;
            public bool CanYieldForCare => true;
            public bool CanYieldForSurvivalCare => true;
            public bool CanResumeLocalActivity(bool acceptHeldCargo) => true;
            public bool CanApproachActivity(bool holdingCargo) => true;
            public bool CanTraverse(TraversalStep step) => true;
            public bool TryGetStepDuration(TraversalStep step, out double duration) { duration = 1; return true; }
            public void LearnProficiency(string skill, double xp, double ceiling) { }
        }

        private sealed class Work : IResidentWork
        {
            public bool TryPlanActivityPositionAvoiding(string actor, CellCoord destination, Predicate<CellCoord> allowed, out long cost, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) =>
                throw new NotSupportedException("This intake fixture has no restricted-path navigation.");
            internal bool Moving;
            internal int FacilityApproaches, CellMoves;
            internal string LastFacility;
            private readonly Worker worker = new();
            private readonly bool hasWorker;
            internal Work(bool hasWorker) => this.hasWorker = hasWorker;
            public bool ContainsWorker(string id) => hasWorker && id == Guest;
            public bool HasWork => false;
            public long ExpandedNodes => 0;
            public bool TryObserveForRoutine(string id, out IRoutineWorker view) { view = ContainsWorker(id) ? worker : null; return view != null; }
            public bool ClaimForRoutine(string id, bool restoring, Func<bool> acceptsCommands, Func<bool> mayBuildAfterDelivery) => id == Guest;
            public bool ReleaseFromRoutine(string id) => true;
            public bool InterruptForRoutine(string id) => true;
            public bool TryAssignAvailableWork(string id, FieldWork allowed) => false;
            public void ClearEvacuationRoutes() { }
            public bool TryPlanEvacuation(string id, Predicate<CellCoord> safe, bool allowSearch, out CellCoord destination, out bool deferred) { destination = default; deferred = false; return false; }
            public MovementResult MoveForEvacuation(string id, CellCoord destination, double seconds) => MovementResult.Unreachable;
            public bool TryFindActivityPosition(string actor, Predicate<CellCoord> matches, out CellCoord cell, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) { cell = worker.Cell; return matches(cell); }
            public MovementResult TryMoveForActivity(string id, CellCoord destination, double seconds, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
            {CellMoves++;return Moving ? MovementResult.Moving : MovementResult.Arrived;}
            public bool TryPlanActivityFacility(string id, string facility, out long cost, bool requireSameRoom = false, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) { cost = 0; return true; }
            public void ReadActivityFacilityCosts(string workerId, IReadOnlyList<string> facilities, IList<long?> costs, bool requireSameRoom = false, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
            {
                costs.Clear();
                for (int i = 0; i < facilities.Count; i++)
                    costs.Add(TryPlanActivityFacility(workerId, facilities[i], out long cost, requireSameRoom, acceptHeldCargo) ? cost : (long?)null);
            }
            public bool TrySelectActivityFacility(string workerId, IReadOnlyList<string> facilities, out int selected, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
            {
                selected = -1;
                long best = long.MaxValue;
                for (int i = 0; i < facilities.Count; i++)
                    if (TryPlanActivityFacility(workerId, facilities[i], out long cost, acceptHeldCargo: acceptHeldCargo) && cost < best)
                    { selected = i; best = cost; }
                return selected >= 0;
            }
            public bool TryBeginActivityFacility(string id, string facility, out long cost, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) { cost = 0; return true; }
            public MovementResult TryApproachFacilityForActivity(string id, string facility, double seconds, bool acceptHeldCargo = false, bool requireSameRoom = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
            {FacilityApproaches++;LastFacility=facility;return Moving ? MovementResult.Moving : MovementResult.Arrived;}
            public MovementResult ApproachStationInRoom(string id, string facility, double seconds) => MovementResult.Unreachable;
            public void StopActivityMovement(string id) { }
        }

        private sealed class Services : IResidentServices
        {
            internal bool Raw, Safe, Deferred, CanComplete=true;
            internal int Completed, EndCalls;
            public bool DefersUseRecovery(string location)=>Deferred;
            public bool TryCompleteUse(string location,string actor){if(!CanComplete)return false;Completed++;return true;}
            private string booked;
            public long LayoutRevision => 0;
            public long AvailabilityRevision => LayoutRevision;
            public void ReadLocations(string tag, List<ServiceLocation> locations) { locations.Clear(); if(Raw || Safe) locations.Add(new ServiceLocation("table",default)); }
            public bool HoldsSeat(string actor) => false;
            public string SeatHolder(string service, int slot) => null;
            public bool TrySwitchVisit(string actor, Func<bool> replacement) => replacement();
            public bool TryOffer(string service, ResidentServiceRequest request, out string item) { if(request.FacilityTag!=null){item=null;return Raw||Safe;} item=Raw && request.AllowsItem("raw-water") ? "raw-water" : Safe && request.AllowsItem("safe-water") ? "safe-water" : null; return item!=null; }
            public bool TryBook(string service, string actor, ResidentServiceRequest request, string item, bool restoring = false, bool resumingUse = false) { if(request.ItemTag!=null&&!request.AllowsItem(item))return false; booked=item; return true; }
            public bool TryBeginUse(string service, string actor) => false;
            public bool EndVisit(string service,string actor,bool consume) { EndCalls++;if(booked==null)return false; if(consume){if(booked=="raw-water")Raw=false;else Safe=false;} booked=null;return true; }
        }
    }
}
